use std::net::SocketAddr;

use apptunnel_tcp_proxy::{
    local_ipv4_addresses, log, relay, Proxy, DEFAULT_LISTEN_HOST, LISTEN_PORT,
};
use socket2::{Domain, Protocol, Socket, Type};

fn main() {
    // Plain message and exit code 1 (the default would print the error's Debug form).
    if let Err(e) = run() {
        eprintln!("{e}");
        std::process::exit(1);
    }
}

fn run() -> std::io::Result<()> {
    let host = std::env::var("APPTUNNEL_PROXY_HOST").unwrap_or_else(|_| DEFAULT_LISTEN_HOST.into());
    // One thread by default: the proxy is I/O-bound and the VM is small. Set APPTUNNEL_PROXY_WORKERS=2+ to use more cores.
    let workers: usize = std::env::var("APPTUNNEL_PROXY_WORKERS")
        .ok()
        .and_then(|v| v.parse().ok())
        .unwrap_or(1);
    let rt = if workers <= 1 {
        tokio::runtime::Builder::new_current_thread()
            .enable_all()
            .build()?
    } else {
        tokio::runtime::Builder::new_multi_thread()
            .worker_threads(workers)
            .enable_all()
            .build()?
    };
    rt.block_on(async move {
        let mut own = local_ipv4_addresses().map_err(|e| {
            std::io::Error::other(format!(
                "cannot list this host's IPv4 addresses ({e}); a systemd unit needs AF_NETLINK in RestrictAddressFamilies"
            ))
        })?;
        if !own.contains(&host) {
            own.push(host.clone());
        }
        log(&format!("own addresses: {}", own.join(", ")));
        let proxy = Proxy::production(own);
        let addr: SocketAddr = format!("{host}:{LISTEN_PORT}").parse().map_err(|e| {
            std::io::Error::new(
                std::io::ErrorKind::InvalidInput,
                format!("APPTUNNEL_PROXY_HOST: {e}"),
            )
        })?;
        let sock = Socket::new(Domain::for_address(addr), Type::STREAM, Some(Protocol::TCP))?;
        sock.set_reuse_address(true)?;
        sock.set_nonblocking(true)?;
        sock.bind(&addr.into())?;
        sock.listen(256)?;
        let listener = tokio::net::TcpListener::from_std(sock.into())?;
        log(&format!("listening on {addr}"));
        loop {
            tokio::select! {
                accepted = listener.accept() => match accepted {
                    Ok((stream, _)) => { tokio::spawn(relay(proxy.clone(), stream, None)); }
                    Err(e) => log(&format!("accept failed: {e}")),
                },
                _ = tokio::signal::ctrl_c() => return Ok(()),
            }
        }
    })
}
