//! Transparent split-TCP proxy for AppTunnel WireGuard clients (Rust port of
//! `server/proxy/apptunnel-tcp-proxy.py`). Same port, limits, timeouts and log lines.

pub mod policy;

use std::collections::HashMap;
use std::io;
use std::net::SocketAddr;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

use socket2::SockRef;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::tcp::{OwnedReadHalf, OwnedWriteHalf};
use tokio::net::TcpStream;
use tokio::task::JoinHandle;

pub const LISTEN_PORT: u16 = 15820;
pub const DEFAULT_LISTEN_HOST: &str = "10.66.66.1";
/// Python used 4 KiB. 8 KiB keeps per-connection memory small and halves the syscalls.
pub const BUFFER_SIZE: usize = 8 * 1024;

/// Limits and timeouts; `Default` gives the values of the Python proxy.
#[derive(Clone, Debug)]
pub struct Limits {
    pub connect_timeout: Duration,
    pub max_per_client: usize,
    pub no_client_data_timeout: Duration,
    pub half_close_grace: Duration,
}

impl Default for Limits {
    fn default() -> Self {
        Limits {
            connect_timeout: Duration::from_secs(5),
            max_per_client: 200,
            no_client_data_timeout: Duration::from_secs(60),
            half_close_grace: Duration::from_secs(10),
        }
    }
}

pub type Resolver = Arc<dyn Fn(&TcpStream) -> io::Result<(String, u16)> + Send + Sync>;
pub type Policy = Arc<dyn Fn(&str, u16) -> Result<bool, String> + Send + Sync>;

/// Shared state for every connection of one listener.
pub struct Proxy {
    pub limits: Limits,
    pub resolver: Resolver,
    pub policy: Policy,
    counts: Mutex<HashMap<String, usize>>,
}

impl Proxy {
    pub fn new(limits: Limits, resolver: Resolver, policy: Policy) -> Arc<Self> {
        Arc::new(Proxy {
            limits,
            resolver,
            policy,
            counts: Mutex::new(HashMap::new()),
        })
    }

    /// The production setup: SO_ORIGINAL_DST and the ported destination policy.
    pub fn production(own_addresses: Vec<String>) -> Arc<Self> {
        let own = Arc::new(own_addresses);
        Proxy::new(
            Limits::default(),
            Arc::new(original_destination),
            Arc::new(move |ip, port| policy::allowed_destination(ip, port as i64, &own)),
        )
    }

    /// Open connections per client, as in the Python `counts` Counter (tests read it).
    pub fn open_connections(&self) -> HashMap<String, usize> {
        self.counts.lock().unwrap().clone()
    }
}

/// Linux SO_ORIGINAL_DST (set by the iptables REDIRECT rule). IPv4 only, like the Python proxy.
pub fn original_destination(sock: &TcpStream) -> io::Result<(String, u16)> {
    let addr = SockRef::from(sock).original_dst()?;
    match addr.as_socket() {
        Some(SocketAddr::V4(v4)) => Ok((v4.ip().to_string(), v4.port())),
        _ => Err(io::Error::other(
            "only IPv4 original destinations are supported",
        )),
    }
}

/// This VM's IPv4 addresses plus 127.0.0.1, as `local_ipv4_addresses()` in Python.
///
/// getifaddrs(3) runs over a netlink socket in glibc, so a systemd unit with
/// `RestrictAddressFamilies=AF_INET AF_UNIX` makes it fail. The error is returned instead of being
/// swallowed: an empty list would quietly reduce the own-address check to 127.0.0.1.
pub fn local_ipv4_addresses() -> io::Result<Vec<String>> {
    let mut out = vec!["127.0.0.1".to_string()];
    for i in if_addrs::get_if_addrs()? {
        if let std::net::IpAddr::V4(a) = i.ip() {
            let s = a.to_string();
            if !out.contains(&s) {
                out.push(s);
            }
        }
    }
    Ok(out)
}

pub fn tune(sock: &TcpStream) {
    let _ = sock.set_nodelay(true);
    let s = SockRef::from(sock);
    let _ = s.set_keepalive(true);
    let _ = s.set_quickack(true);
}

/// Log line in Python's `logging` format ("%(asctime)s %(levelname)s %(message)s"), UTC.
pub fn log(msg: &str) {
    let now = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default();
    let secs = now.as_secs() as i64;
    let (days, sod) = (secs.div_euclid(86_400), secs.rem_euclid(86_400));
    // Civil date from days since 1970-01-01 (Howard Hinnant's algorithm).
    let z = days + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = doy - (153 * mp + 2) / 5 + 1;
    let m = if mp < 10 { mp + 3 } else { mp - 9 };
    let y = yoe + era * 400 + if m <= 2 { 1 } else { 0 };
    eprintln!(
        "{y:04}-{m:02}-{d:02} {:02}:{:02}:{:02},{:03} INFO {msg}",
        sod / 3600,
        sod % 3600 / 60,
        sod % 60,
        now.subsec_millis()
    );
}

/// Copy one direction; on any end, half-close the writer (Python's `write_eof`).
async fn pump(
    mut reader: OwnedReadHalf,
    mut writer: OwnedWriteHalf,
    counter: Arc<AtomicU64>,
) -> io::Result<()> {
    let mut buf = vec![0u8; BUFFER_SIZE];
    let result = async {
        loop {
            let n = reader.read(&mut buf).await?;
            if n == 0 {
                return Ok(());
            }
            counter.fetch_add(n as u64, Ordering::Relaxed);
            writer.write_all(&buf[..n]).await?;
            // Linux turns QUICKACK off again after a while; re-arm on the socket we just read.
            let _ = SockRef::from(reader.as_ref()).set_quickack(true);
        }
    }
    .await;
    let _ = writer.shutdown().await;
    result
}

/// Python's `str(tuple)`, so the log lines match: ('1.2.3.4', 443)
fn tuple_repr(ip: &str, port: u16) -> String {
    format!("('{ip}', {port})")
}

/// Handle one redirected client connection.
pub async fn relay(proxy: Arc<Proxy>, client: TcpStream, client_ip: Option<String>) {
    let client_ip = client_ip
        .or_else(|| client.peer_addr().ok().map(|a| a.ip().to_string()))
        .unwrap_or_else(|| "unknown".into());
    let start = Instant::now();
    let up = Arc::new(AtomicU64::new(0));
    let down = Arc::new(AtomicU64::new(0));
    let mut destination = "unknown".to_string();
    let mut reason: Option<String> = None;

    let over_limit = {
        let mut c = proxy.counts.lock().unwrap();
        let n = c.entry(client_ip.clone()).or_insert(0);
        *n += 1;
        *n > proxy.limits.max_per_client
    };

    if !over_limit {
        if let Err(e) = run(
            &proxy,
            client,
            &client_ip,
            &mut destination,
            &up,
            &down,
            &mut reason,
        )
        .await
        {
            reason = Some(e.reason.clone());
            if !e.connected {
                log(&format!(
                    "connect failed client={client_ip} destination={destination} reason={}",
                    e.reason
                ));
            }
        }
    }
    // Bookkeeping first, as in Python: nothing may keep the per-client counter from being released.
    {
        let mut c = proxy.counts.lock().unwrap();
        if let Some(n) = c.get_mut(&client_ip) {
            *n -= 1;
            if *n == 0 {
                c.remove(&client_ip);
            }
        }
    }
    log(&format!(
        "close client={client_ip} destination={destination} duration={:.3} bytes_up={} bytes_down={} reason={}",
        start.elapsed().as_secs_f64(),
        up.load(Ordering::Relaxed),
        down.load(Ordering::Relaxed),
        reason.as_deref().unwrap_or("eof")
    ));
    // Sockets close when dropped (the Python version waited up to 3 s for wait_closed, then aborted).
}

struct RelayError {
    reason: String,
    connected: bool,
}

fn fail(reason: impl Into<String>) -> RelayError {
    RelayError {
        reason: reason.into(),
        connected: false,
    }
}

async fn run(
    proxy: &Proxy,
    client: TcpStream,
    client_ip: &str,
    destination: &mut String,
    up: &Arc<AtomicU64>,
    down: &Arc<AtomicU64>,
    reason: &mut Option<String>,
) -> Result<(), RelayError> {
    let (ip, port) = (proxy.resolver)(&client).map_err(|e| fail(e.to_string()))?;
    *destination = tuple_repr(&ip, port);
    if !(proxy.policy)(&ip, port).map_err(fail)? {
        return Err(fail(format!(
            "refusing private or local destination {ip}:{port}"
        )));
    }
    let upstream = match tokio::time::timeout(
        proxy.limits.connect_timeout,
        TcpStream::connect((ip.as_str(), port)),
    )
    .await
    {
        Err(_) => return Err(fail("TimeoutError")),
        Ok(Err(e)) => return Err(fail(e.to_string())),
        Ok(Ok(s)) => s,
    };
    tune(&client);
    tune(&upstream);
    log(&format!(
        "connect client={client_ip} destination={ip}:{port}"
    ));

    let (cr, cw) = client.into_split();
    let (ur, uw) = upstream.into_split();
    let mut tasks: [Option<JoinHandle<io::Result<()>>>; 2] = [
        Some(tokio::spawn(pump(cr, uw, up.clone()))),
        Some(tokio::spawn(pump(ur, cw, down.clone()))),
    ];

    // A client that never sends anything is a latency probe or a dead peer, not a game session.
    let first =
        tokio::time::timeout(proxy.limits.no_client_data_timeout, first_done(&mut tasks)).await;
    let first = match first {
        Ok(r) => Some(r),
        Err(_) if up.load(Ordering::Relaxed) == 0 => {
            *reason = Some("no client data".into());
            None
        }
        Err(_) => Some(first_done(&mut tasks).await),
    };
    if let Some(r) = first {
        record(r, reason);
        // One direction finished: give the other a short grace period, never an open-ended wait.
        let grace = if up.load(Ordering::Relaxed) == 0 {
            Duration::ZERO
        } else {
            proxy.limits.half_close_grace
        };
        if let Ok(r) = tokio::time::timeout(grace, first_done(&mut tasks)).await {
            record(r, reason);
        }
    }
    for t in tasks.iter_mut().flatten() {
        t.abort();
    }
    for t in tasks.iter_mut() {
        if let Some(h) = t.take() {
            let _ = h.await; // wait for the abort so both halves are dropped (sockets closed)
        }
    }
    Ok(())
}

fn record(r: io::Result<()>, reason: &mut Option<String>) {
    if let Err(e) = r {
        if reason.is_none() {
            *reason = Some(e.to_string());
        }
    }
}

/// Wait for whichever remaining pump finishes first and take it out of `tasks`.
async fn first_done(tasks: &mut [Option<JoinHandle<io::Result<()>>>; 2]) -> io::Result<()> {
    std::future::poll_fn(|cx| {
        for slot in tasks.iter_mut() {
            if let Some(h) = slot {
                if let std::task::Poll::Ready(r) = std::pin::Pin::new(h).poll(cx) {
                    *slot = None;
                    let result = r.unwrap_or_else(|e| Err(io::Error::other(e)));
                    return std::task::Poll::Ready(result);
                }
            }
        }
        if tasks.iter().all(|t| t.is_none()) {
            return std::task::Poll::Ready(Ok(()));
        }
        std::task::Poll::Pending
    })
    .await
}

use std::future::Future;
