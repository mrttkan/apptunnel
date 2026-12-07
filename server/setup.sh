#!/usr/bin/env bash
# Installs the AppTunnel WireGuard server. Usage: sudo ./setup.sh <public IP or hostname>
set -euo pipefail
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$HERE/lib.sh"
apptunnel_require_root

if [[ ! -f $APPTUNNEL_ENV ]]; then
  [[ $# -eq 1 ]] || { echo "Usage: sudo $0 <public IP or hostname> (first run creates $APPTUNNEL_ENV)" >&2; exit 2; }
  install -d -m 0755 "$(dirname "$APPTUNNEL_ENV")"
  printf 'PUBLIC_ENDPOINT=%s\n# WAN_IFACE=eth0\n# WG_IFACE=wg-apptunnel\n# WG_SUBNET=10.66.66.0/24\n# WG_PORT=51820\n' "$1" > "$APPTUNNEL_ENV"
  chmod 644 "$APPTUNNEL_ENV"
fi
apptunnel_load
apptunnel_require_endpoint
command -v apt-get >/dev/null || { echo "This script is for Ubuntu/Debian (apt-get required)." >&2; exit 1; }

export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y wireguard-tools qrencode
if [[ -e $SYSCTL_FILE ]] && ! grep -Fxq 'net.ipv4.ip_forward=1' "$SYSCTL_FILE"; then
  echo "$SYSCTL_FILE exists with different content; leaving it unchanged." >&2
  exit 1
fi
install -d -m 0700 "$WG_DIR"
if [[ ! -s $WG_KEY ]]; then umask 077; wg genkey > "$WG_KEY"; fi
chmod 600 "$WG_KEY"
SERVER_PUBLIC=$(wg pubkey < "$WG_KEY")

I=$WG_IFACE W=$WAN_IFACE
RULES=(
  "INPUT -p udp --dport $WG_PORT -j ACCEPT"
  "INPUT -i $I -j DROP"
  "INPUT -i $I -p icmp -d $WG_SERVER_IP -j ACCEPT"
  "FORWARD -i $I -o $W -j ACCEPT"
  "FORWARD -i $W -o $I -m state --state RELATED,ESTABLISHED -j ACCEPT"
  "FORWARD -i $I -p tcp -m multiport --dports 25,465,587 -j DROP"
  "FORWARD -i $I -d 10.0.0.0/8 -j DROP"
  "FORWARD -i $I -d 172.16.0.0/12 -j DROP"
  "FORWARD -i $I -d 192.168.0.0/16 -j DROP"
  "FORWARD -i $I -d 169.254.0.0/16 -j DROP"
  "FORWARD -i $I -d 100.64.0.0/10 -j DROP"
  "-t nat POSTROUTING -s $WG_SUBNET -o $W -j MASQUERADE"
  "-t mangle FORWARD -i $I -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu"
  "-t mangle FORWARD -o $I -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu"
)
rule_cmd() { # $1 = -I|-D, $2 = rule. "-t nat CHAIN ..." becomes "iptables -t nat -I CHAIN ..."
  local action=$1 rule=$2
  if [[ $rule == "-t "* ]]; then
    local rest=${rule#-t }
    local table=${rest%% *}
    echo "iptables -t $table $action ${rest#* }"
  else
    echo "iptables $action $rule"
  fi
}
POSTUP="" POSTDOWN=""
for r in "${RULES[@]}"; do POSTUP+="$(rule_cmd -I "$r"); "; done
for (( i=${#RULES[@]}-1; i>=0; i-- )); do POSTDOWN+="$(rule_cmd -D "${RULES[$i]}"); "; done

if [[ -e $WG_CONF ]]; then
  echo "$WG_CONF already exists; keeping it (and its peers) unchanged."
else
  umask 077
  cat > "$WG_CONF" <<EOF
[Interface]
Address = $WG_SERVER_IP/24
ListenPort = $WG_PORT
PrivateKey = $(cat "$WG_KEY")
MTU = 1380
PostUp = ${POSTUP%; }
PostDown = ${POSTDOWN%; }
EOF
  chmod 600 "$WG_CONF"
fi

install -d -m 0755 /etc/sysctl.d
if [[ ! -e $FORWARD_STATE ]]; then sysctl -n net.ipv4.ip_forward > "$FORWARD_STATE"; chmod 600 "$FORWARD_STATE"; fi
if [[ ! -e $SYSCTL_FILE ]]; then printf '# Managed by AppTunnel\nnet.ipv4.ip_forward=1\n' > "$SYSCTL_FILE"; chmod 644 "$SYSCTL_FILE"; fi
sysctl -w net.ipv4.ip_forward=1 >/dev/null
systemctl enable --now "wg-quick@$WG_IFACE"
printf 'WireGuard server public key: %s\n' "$SERVER_PUBLIC"
systemctl --no-pager --full status "wg-quick@$WG_IFACE"
wg show "$WG_IFACE"
