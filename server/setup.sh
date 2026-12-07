#!/usr/bin/env bash
set -euo pipefail

CONF=/etc/wireguard/wg-bdo.conf
WG_DIR=/etc/wireguard
SERVER_KEY="$WG_DIR/server-bdo.key"
SYSCTL_FILE=/etc/sysctl.d/99-wg-bdo.conf
FORWARD_STATE=/etc/wireguard/wg-bdo.ip-forward-original

if [[ $EUID -ne 0 ]]; then printf '%b\n' 'Bu beti\304\237i sudo ile \303\247al\304\261\305\237t\304\261r\304\261n.' >&2; exit 1; fi
command -v apt-get >/dev/null || { echo "Bu betik Ubuntu/Debian icindir (apt-get gerekli)." >&2; exit 1; }
export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y wireguard-tools qrencode
if [[ -e $SYSCTL_FILE ]] && ! grep -Fxq 'net.ipv4.ip_forward=1' "$SYSCTL_FILE"; then
  echo "$SYSCTL_FILE exists with different content; leaving it unchanged." >&2
  exit 1
fi
install -d -m 0700 "$WG_DIR"
if [[ ! -s $SERVER_KEY ]]; then umask 077; wg genkey > "$SERVER_KEY"; fi
chmod 600 "$SERVER_KEY"
SERVER_PUBLIC=$(wg pubkey < "$SERVER_KEY")

if [[ -e $CONF ]]; then
  echo "$CONF zaten mevcut; mevcut eşleri koruyarak tekrar oluşturulmayacak."
else
  umask 077
  cat > "$CONF" <<EOF
[Interface]
Address = 10.66.66.1/24
ListenPort = 51820
PrivateKey = $(cat "$SERVER_KEY")
MTU = 1380
PostUp = iptables -I INPUT -p udp --dport 51820 -j ACCEPT; iptables -I INPUT -i wg-bdo -j DROP; iptables -I INPUT -i wg-bdo -p icmp -d 10.66.66.1 -j ACCEPT; iptables -I FORWARD -i wg-bdo -o enp0s6 -j ACCEPT; iptables -I FORWARD -i enp0s6 -o wg-bdo -m state --state RELATED,ESTABLISHED -j ACCEPT; iptables -I FORWARD -i wg-bdo -p tcp -m multiport --dports 25,465,587 -j DROP; iptables -I FORWARD -i wg-bdo -d 10.0.0.0/8 -j DROP; iptables -I FORWARD -i wg-bdo -d 172.16.0.0/12 -j DROP; iptables -I FORWARD -i wg-bdo -d 192.168.0.0/16 -j DROP; iptables -I FORWARD -i wg-bdo -d 169.254.0.0/16 -j DROP; iptables -I FORWARD -i wg-bdo -d 100.64.0.0/10 -j DROP; iptables -t nat -I POSTROUTING -s 10.66.66.0/24 -o enp0s6 -j MASQUERADE; iptables -t mangle -I FORWARD -i wg-bdo -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu; iptables -t mangle -I FORWARD -o wg-bdo -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu
PostDown = iptables -D INPUT -i wg-bdo -p icmp -d 10.66.66.1 -j ACCEPT; iptables -D INPUT -i wg-bdo -j DROP; iptables -D INPUT -p udp --dport 51820 -j ACCEPT; iptables -D FORWARD -i wg-bdo -o enp0s6 -j ACCEPT; iptables -D FORWARD -i enp0s6 -o wg-bdo -m state --state RELATED,ESTABLISHED -j ACCEPT; iptables -D FORWARD -i wg-bdo -p tcp -m multiport --dports 25,465,587 -j DROP; iptables -D FORWARD -i wg-bdo -d 10.0.0.0/8 -j DROP; iptables -D FORWARD -i wg-bdo -d 172.16.0.0/12 -j DROP; iptables -D FORWARD -i wg-bdo -d 192.168.0.0/16 -j DROP; iptables -D FORWARD -i wg-bdo -d 169.254.0.0/16 -j DROP; iptables -D FORWARD -i wg-bdo -d 100.64.0.0/10 -j DROP; iptables -t nat -D POSTROUTING -s 10.66.66.0/24 -o enp0s6 -j MASQUERADE; iptables -t mangle -D FORWARD -i wg-bdo -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu; iptables -t mangle -D FORWARD -o wg-bdo -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu
EOF
  chmod 600 "$CONF"
fi

install -d -m 0755 /etc/sysctl.d
if [[ ! -e $FORWARD_STATE ]]; then
  sysctl -n net.ipv4.ip_forward > "$FORWARD_STATE"
  chmod 600 "$FORWARD_STATE"
fi
if [[ ! -e $SYSCTL_FILE ]]; then
cat > "$SYSCTL_FILE" <<'EOF'
# Managed by BDO Tunnel
net.ipv4.ip_forward=1
EOF
chmod 644 "$SYSCTL_FILE"
fi
sysctl -w net.ipv4.ip_forward=1 >/dev/null
systemctl enable --now wg-quick@wg-bdo
printf 'WireGuard server public key: %s\n' "$SERVER_PUBLIC"
systemctl --no-pager --full status wg-quick@wg-bdo
wg show wg-bdo
