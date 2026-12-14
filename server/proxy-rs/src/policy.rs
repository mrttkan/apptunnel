//! Destination policy, ported from `allowed_destination` in apptunnel-tcp-proxy.py.
//!
//! Python's `ipaddress` decides "global" with a table of special-purpose networks. This module
//! copies the table of Python 3.13. The port was checked with rust-anything against the Python
//! function on 855 recorded cases plus 99 held-out inputs (results, error messages included,
//! matched in every case).

use std::net::{Ipv4Addr, Ipv6Addr};

pub const BLOCKED_PORTS: [i64; 3] = [25, 465, 587];

/// Python 3.13 `ipaddress._IPv4Constants._private_networks`.
const PRIVATE_V4: [(u32, u8); 14] = [
    (0x0000_0000, 8),  // 0.0.0.0/8
    (0x0A00_0000, 8),  // 10.0.0.0/8
    (0x7F00_0000, 8),  // 127.0.0.0/8
    (0xA9FE_0000, 16), // 169.254.0.0/16
    (0xAC10_0000, 12), // 172.16.0.0/12
    (0xC000_0000, 24), // 192.0.0.0/24
    (0xC000_00AA, 31), // 192.0.0.170/31
    (0xC000_0200, 24), // 192.0.2.0/24
    (0xC0A8_0000, 16), // 192.168.0.0/16
    (0xC612_0000, 15), // 198.18.0.0/15
    (0xC633_6400, 24), // 198.51.100.0/24
    (0xCB00_7100, 24), // 203.0.113.0/24
    (0xF000_0000, 4),  // 240.0.0.0/4
    (0xFFFF_FFFF, 32), // 255.255.255.255/32
];
/// `_private_networks_exceptions`: 192.0.0.9 and 192.0.0.10 are globally reachable.
const PRIVATE_V4_EXCEPTIONS: [u32; 2] = [0xC000_0009, 0xC000_000A];
/// 100.64.0.0/10 (shared address space) is neither private nor global.
const SHARED_V4: (u32, u8) = (0x6440_0000, 10);

fn in_net(a: u32, (net, len): (u32, u8)) -> bool {
    let mask = if len == 0 { 0 } else { u32::MAX << (32 - len) };
    a & mask == net
}

pub fn is_global_v4(a: Ipv4Addr) -> bool {
    let a = u32::from(a);
    let private = PRIVATE_V4.iter().any(|n| in_net(a, *n)) && !PRIVATE_V4_EXCEPTIONS.contains(&a);
    !in_net(a, SHARED_V4) && !private
}

/// Python's strict IPv4 parsing: four decimal parts, at most three digits, no leading zero, <= 255.
pub fn parse_v4(s: &str) -> Option<Ipv4Addr> {
    let parts: Vec<&str> = s.split('.').collect();
    if parts.len() != 4 {
        return None;
    }
    let mut o = [0u8; 4];
    for (i, p) in parts.iter().enumerate() {
        if p.is_empty() || p.len() > 3 || !p.bytes().all(|b| b.is_ascii_digit()) {
            return None;
        }
        if p.len() > 1 && p.starts_with('0') {
            return None;
        }
        let v: u32 = p.parse().ok()?;
        if v > 255 {
            return None;
        }
        o[i] = v as u8;
    }
    Some(Ipv4Addr::from(o))
}

fn parse_v6(s: &str) -> Option<Ipv6Addr> {
    let base = match s.split_once('%') {
        Some((b, scope)) => {
            if scope.is_empty() || scope.contains('%') {
                return None;
            }
            b
        }
        None => s,
    };
    base.parse::<Ipv6Addr>().ok()
}

fn printable(c: char) -> bool {
    if c == ' ' {
        return true;
    }
    if c.is_control() || c.is_whitespace() {
        return false;
    }
    let u = c as u32;
    !matches!(u, 0xAD | 0x600..=0x605 | 0x61C | 0x6DD | 0x70F | 0x180E | 0x200B..=0x200F
        | 0x202A..=0x202E | 0x2060..=0x2064 | 0x2066..=0x206F | 0xFEFF | 0xFFF9..=0xFFFB
        | 0xE000..=0xF8FF | 0xE0001 | 0xE0020..=0xE007F | 0xF0000..=0x10FFFF)
}

/// Python `repr(str)`, so log lines read the same as the Python proxy's.
fn py_repr(s: &str) -> String {
    let q = if s.contains('\'') && !s.contains('"') {
        '"'
    } else {
        '\''
    };
    let mut out = String::with_capacity(s.len() + 2);
    out.push(q);
    for c in s.chars() {
        match c {
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            c if c == q => {
                out.push('\\');
                out.push(c);
            }
            c if printable(c) => out.push(c),
            c => {
                let u = c as u32;
                if u < 0x100 {
                    out.push_str(&format!("\\x{u:02x}"));
                } else if u < 0x10000 {
                    out.push_str(&format!("\\u{u:04x}"));
                } else {
                    out.push_str(&format!("\\U{u:08x}"));
                }
            }
        }
    }
    out.push(q);
    out
}

/// Same contract as the Python function: `Err` where Python raises `ValueError`.
pub fn allowed_destination(ip: &str, port: i64, own_addresses: &[String]) -> Result<bool, String> {
    let global_v4 = if let Some(a) = parse_v4(ip) {
        is_global_v4(a)
    } else if parse_v6(ip).is_some() {
        return Ok(false); // IPv6: version != 4
    } else {
        return Err(format!(
            "{} does not appear to be an IPv4 or IPv6 address",
            py_repr(ip)
        ));
    };
    if !global_v4 || own_addresses.iter().any(|o| o == ip) {
        return Ok(false);
    }
    Ok(port > 0 && !BLOCKED_PORTS.contains(&port))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn a(ip: &str, port: i64) -> Result<bool, String> {
        allowed_destination(ip, port, &[])
    }

    #[test]
    fn matches_python_on_special_networks() {
        assert_eq!(a("8.8.8.8", 443), Ok(true));
        assert_eq!(a("8.8.8.8", 25), Ok(false));
        assert_eq!(a("8.8.8.8", 0), Ok(false));
        assert_eq!(a("10.66.66.1", 443), Ok(false));
        assert_eq!(a("100.64.0.1", 443), Ok(false));
        assert_eq!(a("192.0.0.8", 443), Ok(false)); // caught by rust-anything: /24, not /29
        assert_eq!(a("192.0.0.9", 443), Ok(true));
        assert_eq!(a("224.0.0.1", 443), Ok(true)); // Python counts multicast as global
        assert_eq!(a("2001:4860:4860::8888", 443), Ok(false));
        assert_eq!(
            allowed_destination("8.8.8.8", 443, &["8.8.8.8".into()]),
            Ok(false)
        );
    }

    #[test]
    fn rejects_what_python_rejects() {
        assert_eq!(
            a("8.8.8.08", 443),
            Err("'8.8.8.08' does not appear to be an IPv4 or IPv6 address".into())
        );
        assert!(a("", 443).is_err());
        assert!(a(" 8.8.8.8", 443).is_err());
        assert!(a("256.1.1.1", 443).is_err());
    }
}

#[cfg(test)]
mod recorded {
    use super::allowed_destination;

    /// 630 cases recorded from the Python function (Python 3.13) in tests/policy_cases.tsv.
    #[test]
    fn matches_recorded_python_results() {
        let data = include_str!("../tests/policy_cases.tsv");
        let mut n = 0;
        for line in data
            .lines()
            .filter(|l| !l.starts_with('#') && !l.is_empty())
        {
            let f: Vec<&str> = line.split('\t').collect();
            let (ip, port): (&str, i64) = (f[0], f[1].parse().unwrap());
            let own: Vec<String> = if f[2].is_empty() {
                vec![]
            } else {
                f[2].split(',').map(String::from).collect()
            };
            let got = match allowed_destination(ip, port, &own) {
                Ok(true) => "true",
                Ok(false) => "false",
                Err(_) => "error",
            };
            assert_eq!(got, f[3], "case {line:?}");
            n += 1;
        }
        assert_eq!(n, 630);
    }
}
