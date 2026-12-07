#!/usr/bin/env python3
"""Transparent split-TCP proxy for AppTunnel WireGuard clients."""
import asyncio
import ipaddress
import logging
import os
import socket
import struct
import time
from collections import Counter

LISTEN_HOST = os.environ.get("APPTUNNEL_PROXY_HOST", "10.66.66.1")
LISTEN_PORT = 15820
SO_ORIGINAL_DST = 80
BUFFER_SIZE = 4096
CONNECT_TIMEOUT = 5
MAX_PER_CLIENT = 200
NO_CLIENT_DATA_TIMEOUT = 60
HALF_CLOSE_GRACE = 10
CLOSE_TIMEOUT = 3
counts: Counter[str] = Counter()
logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")


def original_destination(sock):
    """Resolve Linux SO_ORIGINAL_DST; kept injectable for local tests."""
    raw = sock.getsockopt(socket.SOL_IP, SO_ORIGINAL_DST, 16)
    family = struct.unpack_from("=H", raw)[0]
    port = struct.unpack_from("!H", raw, 2)[0]
    if family != socket.AF_INET:
        raise OSError("only IPv4 original destinations are supported")
    return socket.inet_ntoa(raw[4:8]), port


# Mail submission ports: a leaked peer profile must not turn the server into a spam relay.
# The same ports are dropped in the WireGuard FORWARD chain (server/setup.sh).
BLOCKED_PORTS = frozenset({25, 465, 587})


def allowed_destination(ip, port, own_addresses=()):
    address = ipaddress.ip_address(ip)
    if address.version != 4 or not address.is_global or ip in own_addresses:
        return False
    return port > 0 and port not in BLOCKED_PORTS


def tune(sock):
    sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_KEEPALIVE, 1)
    quickack = getattr(socket, "TCP_QUICKACK", 12)
    try:
        sock.setsockopt(socket.IPPROTO_TCP, quickack, 1)
    except OSError:
        pass


def rearm_quickack(sock):
    try:
        sock.setsockopt(socket.IPPROTO_TCP, getattr(socket, "TCP_QUICKACK", 12), 1)
    except OSError:
        pass


def local_ipv4_addresses():
    """Enumerate this VM's assigned IPv4 addresses without external packages."""
    addresses = {"127.0.0.1"}
    try:
        import fcntl
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
            for _, name in socket.if_nameindex():
                request = struct.pack("256s", name.encode()[:15])
                try:
                    response = fcntl.ioctl(sock.fileno(), 0x8915, request)  # SIOCGIFADDR
                    addresses.add(socket.inet_ntoa(response[20:24]))
                except OSError:
                    continue
    except (ImportError, OSError):
        pass
    return addresses


async def pump(reader, writer, read_sock, byte_counter, counter_index):
    try:
        while data := await reader.read(BUFFER_SIZE):
            byte_counter[counter_index] += len(data)
            writer.write(data)
            await writer.drain()
            rearm_quickack(read_sock)
    finally:
        try:
            if not writer.is_closing():
                writer.write_eof()
                await writer.drain()
        except (AttributeError, OSError, RuntimeError):
            try:
                writer.get_extra_info("socket").shutdown(socket.SHUT_WR)
            except (AttributeError, OSError):
                pass


async def relay(client_reader, client_writer, destination_resolver=original_destination,
                own_addresses=(), client_ip=None):
    client_sock = client_writer.get_extra_info("socket")
    client_ip = client_ip or client_writer.get_extra_info("peername")[0]
    destination = "unknown"
    start = time.monotonic()
    sent = [0, 0]
    upstream_writer = None
    reason = None
    connected = False
    counts[client_ip] += 1
    try:
        if counts[client_ip] > MAX_PER_CLIENT:
            return
        destination = destination_resolver(client_sock)
        ip, port = destination
        if not allowed_destination(ip, port, own_addresses):
            raise PermissionError(f"refusing private or local destination {ip}:{port}")
        upstream_reader, upstream_writer = await asyncio.wait_for(
            asyncio.open_connection(ip, port), CONNECT_TIMEOUT)
        upstream_sock = upstream_writer.get_extra_info("socket")
        tune(client_sock)
        tune(upstream_sock)
        connected = True
        logging.info("connect client=%s destination=%s:%d", client_ip, ip, port)
        tasks = [
            asyncio.ensure_future(pump(client_reader, upstream_writer, client_sock, sent, 0)),
            asyncio.ensure_future(pump(upstream_reader, client_writer, upstream_sock, sent, 1)),
        ]
        try:
            # A client that never sends anything is a latency probe or a dead peer, not a game session.
            done, pending = await asyncio.wait(tasks, timeout=NO_CLIENT_DATA_TIMEOUT,
                                               return_when=asyncio.FIRST_COMPLETED)
            if not done and sent[0] == 0:
                reason = "no client data"
            else:
                if not done:
                    done, pending = await asyncio.wait(tasks, return_when=asyncio.FIRST_COMPLETED)
                # One direction finished: give the other a short grace period, never an open-ended wait.
                if pending:
                    await asyncio.wait(pending, timeout=0 if sent[0] == 0 else HALF_CLOSE_GRACE)
        finally:
            for task in tasks:
                task.cancel()
            for result in await asyncio.gather(*tasks, return_exceptions=True):
                if isinstance(result, Exception) and reason is None:
                    reason = str(result) or type(result).__name__
    except Exception as exc:
        reason = str(exc) or type(exc).__name__
        if not connected:
            logging.info("connect failed client=%s destination=%s reason=%s", client_ip, destination, reason)
    finally:
        # Bookkeeping first: nothing below may keep the per-client counter from being released.
        counts[client_ip] -= 1
        if counts[client_ip] <= 0:
            del counts[client_ip]
        logging.info("close client=%s destination=%s duration=%.3f bytes_up=%d bytes_down=%d reason=%s",
                     client_ip, destination, time.monotonic() - start, sent[0], sent[1], reason or "eof")
        for writer in (upstream_writer, client_writer):
            if writer is None:
                continue
            try:
                writer.close()
                await asyncio.wait_for(writer.wait_closed(), CLOSE_TIMEOUT)
            except Exception:
                try:
                    writer.transport.abort()
                except Exception:
                    pass


async def main():
    own_addresses = local_ipv4_addresses() | {LISTEN_HOST}
    server = await asyncio.start_server(
        lambda r, w: relay(r, w, own_addresses=own_addresses), LISTEN_HOST, LISTEN_PORT,
        backlog=256, limit=BUFFER_SIZE)
    async with server:
        await server.serve_forever()


if __name__ == "__main__":
    try:
        asyncio.run(main())
    except KeyboardInterrupt:
        pass
