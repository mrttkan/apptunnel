//! Relay runner, echo target and load generator for comparing the Rust and Python proxies.
//! bench/run.sh drives it; every load mode prints one line of `key=value` pairs.
//!
//!   bench relay <listen_port> <upstream_port>      Rust relay, fixed destination, one thread
//!   bench echo <port>                              echo target
//!   bench bulk <port> <conns> <secs>               write 64 KiB chunks, count echoed bytes
//!   bench ping <port> <conns> <bytes> <hz> <secs>  request/response latency (hz 0 = flat out)
//!   bench hold <port> <conns> <secs>               keep connections open (memory test)

use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::Arc;
use std::time::{Duration, Instant};

use apptunnel_tcp_proxy::{relay, Limits, Proxy};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpSocket, TcpStream};
use tokio::runtime::{Builder, Runtime};

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let arg = |i: usize| -> u64 {
        args.get(i)
            .and_then(|v| v.parse().ok())
            .unwrap_or_else(|| panic!("argument {i} must be a number"))
    };
    match args.first().map(String::as_str) {
        Some("relay") => single().block_on(run_relay(arg(1) as u16, arg(2) as u16)),
        Some("echo") => multi().block_on(run_echo(arg(1) as u16)),
        Some("bulk") => multi().block_on(bulk(arg(1) as u16, arg(2) as usize, arg(3))),
        Some("ping") => multi().block_on(ping(
            arg(1) as u16,
            arg(2) as usize,
            arg(3) as usize,
            arg(4),
            arg(5),
        )),
        Some("hold") => multi().block_on(hold(arg(1) as u16, arg(2) as usize, arg(3))),
        _ => eprintln!("usage: bench relay|echo|bulk|ping|hold ... (see the source)"),
    }
}

fn single() -> Runtime {
    Builder::new_current_thread().enable_all().build().unwrap()
}

fn multi() -> Runtime {
    Builder::new_multi_thread().enable_all().build().unwrap()
}

/// The production relay with the destination fixed to the echo target (no iptables needed).
async fn run_relay(listen: u16, upstream: u16) {
    let proxy = Proxy::new(
        Limits::default(),
        Arc::new(move |_| Ok(("127.0.0.1".to_string(), upstream))),
        Arc::new(|_, _| Ok(true)),
    );
    let listener = TcpListener::bind(("127.0.0.1", listen)).await.unwrap();
    loop {
        let (s, _) = listener.accept().await.unwrap();
        tokio::spawn(relay(proxy.clone(), s, None));
    }
}

async fn run_echo(port: u16) {
    let listener = TcpListener::bind(("127.0.0.1", port)).await.unwrap();
    loop {
        let (mut s, _) = listener.accept().await.unwrap();
        let _ = s.set_nodelay(true);
        tokio::spawn(async move {
            let (mut r, mut w) = s.split();
            let _ = tokio::io::copy(&mut r, &mut w).await;
        });
    }
}

/// Connections from 127.0.0.1, 127.0.0.2, ...: the proxy allows 200 per client address.
async fn connect(port: u16, index: usize) -> TcpStream {
    let sock = TcpSocket::new_v4().unwrap();
    let source = std::net::Ipv4Addr::new(127, 0, 0, 1 + (index / 150) as u8);
    sock.bind((source, 0).into()).unwrap();
    let s = sock.connect(([127, 0, 0, 1], port).into()).await.unwrap();
    s.set_nodelay(true).unwrap();
    s
}

async fn bulk(port: u16, conns: usize, secs: u64) {
    let received = Arc::new(AtomicU64::new(0));
    let deadline = Instant::now() + Duration::from_secs(secs);
    let mut tasks = Vec::new();
    for i in 0..conns {
        let (mut r, mut w) = connect(port, i).await.into_split();
        let received = received.clone();
        tasks.push(tokio::spawn(async move {
            let chunk = vec![7u8; 64 * 1024];
            while Instant::now() < deadline {
                if w.write_all(&chunk).await.is_err() {
                    break;
                }
            }
            let _ = w.shutdown().await;
        }));
        tasks.push(tokio::spawn(async move {
            let mut buf = vec![0u8; 64 * 1024];
            // Read until EOF so the writer never blocks on full buffers; count only until the deadline.
            while let Ok(n) = r.read(&mut buf).await {
                if n == 0 {
                    break;
                }
                if Instant::now() < deadline {
                    received.fetch_add(n as u64, Ordering::Relaxed);
                }
            }
        }));
    }
    for t in tasks {
        let _ = t.await;
    }
    let mb = received.load(Ordering::Relaxed) as f64 / 1e6;
    println!("mb_per_s={:.0}", mb / secs as f64);
}

async fn ping(port: u16, conns: usize, bytes: usize, hz: u64, secs: u64) {
    let deadline = Instant::now() + Duration::from_secs(secs);
    let mut tasks = Vec::new();
    for i in 0..conns {
        let mut s = connect(port, i).await;
        tasks.push(tokio::spawn(async move {
            let msg = vec![1u8; bytes];
            let mut back = vec![0u8; bytes];
            let mut lat = Vec::new();
            let mut tick = (hz > 0).then(|| {
                let mut t = tokio::time::interval(Duration::from_micros(1_000_000 / hz));
                t.set_missed_tick_behavior(tokio::time::MissedTickBehavior::Delay);
                t
            });
            while Instant::now() < deadline {
                if let Some(t) = tick.as_mut() {
                    t.tick().await;
                }
                let start = Instant::now();
                if s.write_all(&msg).await.is_err() || s.read_exact(&mut back).await.is_err() {
                    break;
                }
                lat.push(start.elapsed().as_micros() as u32);
            }
            lat
        }));
    }
    let mut all = Vec::new();
    for t in tasks {
        all.extend(t.await.unwrap());
    }
    all.sort_unstable();
    let pct = |p: f64| all.get(((all.len() as f64 * p) as usize).min(all.len().saturating_sub(1)));
    println!(
        "msgs_per_s={:.0} p50_us={} p99_us={} p999_us={}",
        all.len() as f64 / secs as f64,
        pct(0.50).copied().unwrap_or(0),
        pct(0.99).copied().unwrap_or(0),
        pct(0.999).copied().unwrap_or(0),
    );
}

async fn hold(port: u16, conns: usize, secs: u64) {
    let mut open = Vec::new();
    for i in 0..conns {
        let mut s = connect(port, i).await;
        // One byte each way: the relay has connected upstream and both buffers are in use.
        let mut b = [0u8; 1];
        s.write_all(&[1]).await.unwrap();
        s.read_exact(&mut b).await.unwrap();
        open.push(s);
    }
    println!("open={}", open.len());
    tokio::time::sleep(Duration::from_secs(secs)).await;
}
