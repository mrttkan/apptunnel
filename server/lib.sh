#!/usr/bin/env bash
# The variables set here are used by the scripts that source this file, which ShellCheck
# cannot see from lib.sh alone.
# shellcheck disable=SC2034
# Shared settings for the AppTunnel server scripts. Source it; do not run it.
# Values come from $APPTUNNEL_ENV (default /etc/apptunnel/apptunnel.env); see server/README.md.

APPTUNNEL_ENV=${APPTUNNEL_ENV:-/etc/apptunnel/apptunnel.env}

apptunnel_load() {
  if [[ -f $APPTUNNEL_ENV ]]; then
    # shellcheck disable=SC1090
    source "$APPTUNNEL_ENV"
  fi
  WG_IFACE=${WG_IFACE:-wg-apptunnel}
  WG_SUBNET=${WG_SUBNET:-10.66.66.0/24}
  WG_PORT=${WG_PORT:-51820}
  WAN_IFACE=${WAN_IFACE:-$(ip -o -4 route show default 2>/dev/null | awk '{print $5; exit}')}
  if [[ ! $WG_SUBNET =~ ^([0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3})\.0/24$ ]]; then
    echo "WG_SUBNET must be an IPv4 /24 ending in .0 (got: $WG_SUBNET)" >&2
    return 1
  fi
  WG_NET=${BASH_REMATCH[1]}
  WG_SERVER_IP="$WG_NET.1"
  if [[ -z $WAN_IFACE ]]; then
    echo "Could not detect the internet-facing interface; set WAN_IFACE in $APPTUNNEL_ENV" >&2
    return 1
  fi
  WG_DIR=/etc/wireguard
  WG_CONF="$WG_DIR/$WG_IFACE.conf"
  WG_KEY="$WG_DIR/$WG_IFACE.key"
  CLIENT_DIR="$WG_DIR/apptunnel-clients"
  DISABLED_DIR="$WG_DIR/apptunnel-disabled"
  SYSCTL_FILE=/etc/sysctl.d/99-apptunnel.conf
  FORWARD_STATE="$WG_DIR/$WG_IFACE.ip-forward-original"
}

apptunnel_require_endpoint() {
  if [[ -z ${PUBLIC_ENDPOINT:-} ]]; then
    echo "PUBLIC_ENDPOINT is not set. Put PUBLIC_ENDPOINT=<public IP or hostname> in $APPTUNNEL_ENV" >&2
    return 1
  fi
}

# Peer ekleyen/silen betikler aynı anda çalışırsa ikisi de aynı boş adresi seçebilir ya da
# biri diğerinin yazdığı yapılandırmayı ezebilir. Bu kilit onları sıraya sokar.
apptunnel_lock() {
  local lock_file=${APPTUNNEL_LOCK:-/run/apptunnel.lock}
  exec 9>"$lock_file"
  if ! flock -w "${APPTUNNEL_LOCK_WAIT:-30}" 9; then
    echo "Another AppTunnel peer operation is still running ($lock_file); try again." >&2
    return 1
  fi
}

apptunnel_require_root() {
  if [[ $EUID -ne 0 ]]; then echo "Run this script with sudo." >&2; exit 1; fi
}
