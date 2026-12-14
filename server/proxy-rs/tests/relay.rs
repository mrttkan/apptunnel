//! The same scenarios as server/proxy/test_proxy.py, against the Rust relay.

use std::sync::Arc;
use std::time::Duration;

use apptunnel_tcp_proxy::{relay, Limits, Proxy};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use tokio::time::{sleep, timeout};

/// Starts a relay listener whose resolver always points at `upstream_port` and whose policy allows it.
async fn start_relay(
    upstream_port: u16,
    limits: Limits,
    client_ip: &'static str,
) -> (Arc<Proxy>, u16) {
    let proxy = Proxy::new(
        limits,
        Arc::new(move |_| Ok(("127.0.0.1".to_string(), upstream_port))),
        Arc::new(|_, _| Ok(true)),
    );
    let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
    let port = listener.local_addr().unwrap().port();
    let p = proxy.clone();
    tokio::spawn(async move {
        loop {
            let (s, _) = listener.accept().await.unwrap();
            tokio::spawn(relay(p.clone(), s, Some(client_ip.to_string())));
        }
    });
    (proxy, port)
}

async fn upstream<F, Fut>(handler: F) -> u16
where
    F: Fn(TcpStream) -> Fut + Send + Sync + 'static,
    Fut: std::future::Future<Output = ()> + Send + 'static,
{
    let l = TcpListener::bind("127.0.0.1:0").await.unwrap();
    let port = l.local_addr().unwrap().port();
    tokio::spawn(async move {
        loop {
            let (s, _) = l.accept().await.unwrap();
            tokio::spawn(handler(s));
        }
    });
    port
}

#[tokio::test]
async fn relay_and_half_close() {
    let up = upstream(|mut s| async move {
        let mut got = Vec::new();
        s.read_to_end(&mut got).await.unwrap();
        let mut reply = b"reply:".to_vec();
        reply.extend(got);
        s.write_all(&reply).await.unwrap();
        s.shutdown().await.unwrap();
    })
    .await;
    let (proxy, port) = start_relay(up, Limits::default(), "127.0.0.2").await;
    let mut c = TcpStream::connect(("127.0.0.1", port)).await.unwrap();
    c.write_all(b"hello").await.unwrap();
    c.shutdown().await.unwrap();
    let mut got = Vec::new();
    timeout(Duration::from_secs(2), c.read_to_end(&mut got))
        .await
        .unwrap()
        .unwrap();
    assert_eq!(got, b"reply:hello");
    drop(c);
    sleep(Duration::from_millis(200)).await;
    assert!(proxy.open_connections().is_empty());
}

#[tokio::test]
async fn probe_that_closes_without_sending_is_released_at_once() {
    let (tx, mut rx) = tokio::sync::mpsc::unbounded_channel();
    let up = upstream(move |mut s| {
        let tx = tx.clone();
        async move {
            s.write_all(b"banner").await.unwrap();
            let mut sink = Vec::new();
            let _ = s.read_to_end(&mut sink).await; // sees the proxy's close
            tx.send(()).unwrap();
            sleep(Duration::from_secs(30)).await; // never closes its own side
        }
    })
    .await;
    let (proxy, port) = start_relay(up, Limits::default(), "127.0.0.3").await;
    let mut c = TcpStream::connect(("127.0.0.1", port)).await.unwrap();
    let mut b = [0u8; 6];
    timeout(Duration::from_secs(2), c.read_exact(&mut b))
        .await
        .unwrap()
        .unwrap();
    assert_eq!(&b, b"banner");
    drop(c);
    timeout(Duration::from_secs(2), rx.recv())
        .await
        .unwrap()
        .unwrap();
    sleep(Duration::from_millis(300)).await;
    assert!(proxy.open_connections().is_empty());
}

#[tokio::test]
async fn silent_client_is_dropped_after_timeout() {
    let up = upstream(|mut s| async move {
        s.write_all(b"banner").await.unwrap();
        sleep(Duration::from_secs(30)).await;
    })
    .await;
    let limits = Limits {
        no_client_data_timeout: Duration::from_millis(500),
        ..Limits::default()
    };
    let (proxy, port) = start_relay(up, limits, "127.0.0.4").await;
    let mut c = TcpStream::connect(("127.0.0.1", port)).await.unwrap();
    let mut b = [0u8; 6];
    c.read_exact(&mut b).await.unwrap();
    let mut rest = Vec::new();
    timeout(Duration::from_secs(3), c.read_to_end(&mut rest))
        .await
        .unwrap()
        .unwrap();
    assert!(rest.is_empty());
    sleep(Duration::from_millis(300)).await;
    assert!(proxy.open_connections().is_empty());
}

#[tokio::test]
async fn talking_client_survives_the_silent_timeout() {
    let up = upstream(|mut s| async move {
        let mut buf = [0u8; 100];
        loop {
            let n = s.read(&mut buf).await.unwrap_or(0);
            if n == 0 {
                break;
            }
            s.write_all(&buf[..n]).await.unwrap();
        }
    })
    .await;
    let limits = Limits {
        no_client_data_timeout: Duration::from_millis(300),
        ..Limits::default()
    };
    let (_proxy, port) = start_relay(up, limits, "127.0.0.5").await;
    let mut c = TcpStream::connect(("127.0.0.1", port)).await.unwrap();
    c.write_all(b"a").await.unwrap();
    let mut one = [0u8; 1];
    c.read_exact(&mut one).await.unwrap();
    sleep(Duration::from_secs(1)).await;
    c.write_all(b"b").await.unwrap();
    timeout(Duration::from_secs(2), c.read_exact(&mut one))
        .await
        .unwrap()
        .unwrap();
    assert_eq!(&one, b"b");
}

#[tokio::test]
async fn per_client_limit_is_enforced_and_released() {
    let up = upstream(|mut s| async move {
        let mut sink = Vec::new();
        let _ = s.read_to_end(&mut sink).await;
    })
    .await;
    let limits = Limits {
        max_per_client: 2,
        ..Limits::default()
    };
    let (proxy, port) = start_relay(up, limits, "127.0.0.6").await;
    let mut held = Vec::new();
    for _ in 0..2 {
        let mut c = TcpStream::connect(("127.0.0.1", port)).await.unwrap();
        c.write_all(b"x").await.unwrap();
        held.push(c);
    }
    sleep(Duration::from_millis(200)).await;
    let mut third = TcpStream::connect(("127.0.0.1", port)).await.unwrap();
    let mut rest = Vec::new();
    // Over the limit: the proxy closes this one at once.
    timeout(Duration::from_secs(2), third.read_to_end(&mut rest))
        .await
        .unwrap()
        .unwrap();
    assert_eq!(proxy.open_connections().get("127.0.0.6"), Some(&2));
    drop(held);
    sleep(Duration::from_millis(300)).await;
    assert!(proxy.open_connections().is_empty());
}

#[tokio::test]
async fn refused_destination_is_closed_without_connecting() {
    let proxy = Proxy::production(vec!["127.0.0.1".into()]);
    let proxy = Proxy::new(
        proxy.limits.clone(),
        Arc::new(|_| Ok(("10.0.0.1".to_string(), 80))),
        proxy.policy.clone(),
    );
    let l = TcpListener::bind("127.0.0.1:0").await.unwrap();
    let port = l.local_addr().unwrap().port();
    let p = proxy.clone();
    tokio::spawn(async move {
        let (s, _) = l.accept().await.unwrap();
        relay(p, s, Some("127.0.0.7".into())).await;
    });
    let mut c = TcpStream::connect(("127.0.0.1", port)).await.unwrap();
    let mut rest = Vec::new();
    timeout(Duration::from_secs(2), c.read_to_end(&mut rest))
        .await
        .unwrap()
        .unwrap();
    assert!(rest.is_empty());
    sleep(Duration::from_millis(100)).await;
    assert!(proxy.open_connections().is_empty());
}
