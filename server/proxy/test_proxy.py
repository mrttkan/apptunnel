"""Local relay smoke test; uses an injected destination resolver."""
import asyncio
import importlib.util
import os
import pathlib
import sys
import unittest


class ProxyQuickAckTests(unittest.IsolatedAsyncioTestCase):
    async def test_pump_rearms_quickack_on_socket_it_just_read(self):
        source = pathlib.Path(__file__).with_name("apptunnel-tcp-proxy.py")
        spec = importlib.util.spec_from_file_location("apptunnel_proxy_quickack", source)
        proxy = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(proxy)

        class Reader:
            def __init__(self):
                self.calls = 0
            async def read(self, _size):
                self.calls += 1
                return b"data" if self.calls == 1 else b""

        class Writer:
            def __init__(self):
                self.data = bytearray()
            def write(self, data):
                self.data.extend(data)
            async def drain(self):
                pass
            def is_closing(self):
                return True

        class Socket:
            def __init__(self):
                self.calls = []
            def setsockopt(self, *args):
                self.calls.append(args)

        reader, writer, source_socket = Reader(), Writer(), Socket()
        await proxy.pump(reader, writer, source_socket, [0, 0], 0)
        self.assertEqual(writer.data, b"data")
        self.assertEqual(len(source_socket.calls), 1)


@unittest.skipIf(sys.platform == "win32", "Linux socket relay test")
class ProxyRelayTests(unittest.IsolatedAsyncioTestCase):
    async def test_relay_and_half_close(self):
        source = pathlib.Path(__file__).with_name("apptunnel-tcp-proxy.py")
        spec = importlib.util.spec_from_file_location("apptunnel_proxy", source)
        proxy = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(proxy)
        received = bytearray()

        async def echo(reader, writer):
            received.extend(await reader.read())
            writer.write(b"reply:" + received)
            await writer.drain()
            writer.write_eof()
            writer.close()

        upstream = await asyncio.start_server(echo, "127.0.0.1", 0)
        port = upstream.sockets[0].getsockname()[1]
        proxy.allowed_destination = lambda ip, p, own_addresses=(): True
        resolver = lambda _sock: ("127.0.0.1", port)
        relay_server = await asyncio.start_server(lambda r, w: proxy.relay(r, w, resolver, client_ip="127.0.0.2"), "127.0.0.1", 0)
        relay_port = relay_server.sockets[0].getsockname()[1]
        try:
            reader, writer = await asyncio.open_connection("127.0.0.1", relay_port)
            writer.write(b"hello")
            await writer.drain()
            writer.write_eof()
            self.assertEqual(b"reply:hello", await asyncio.wait_for(reader.read(), 2))
            writer.close()
            await writer.wait_closed()
            await asyncio.sleep(0.2)
            self.assertNotIn("127.0.0.2", proxy.counts)
        finally:
            relay_server.close(); upstream.close()
            await relay_server.wait_closed(); await upstream.wait_closed()

    async def _run(self, upstream_handler, client_action, **overrides):
        source = pathlib.Path(__file__).with_name("apptunnel-tcp-proxy.py")
        spec = importlib.util.spec_from_file_location("apptunnel_proxy_x", source)
        proxy = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(proxy)
        for key, value in overrides.items():
            setattr(proxy, key, value)
        upstream = await asyncio.start_server(upstream_handler, "127.0.0.1", 0)
        port = upstream.sockets[0].getsockname()[1]
        proxy.allowed_destination = lambda ip, p, own_addresses=(): True
        relay_server = await asyncio.start_server(
            lambda r, w: proxy.relay(r, w, lambda _s: ("127.0.0.1", port), client_ip="127.0.0.3"), "127.0.0.1", 0)
        try:
            reader, writer = await asyncio.open_connection("127.0.0.1", relay_server.sockets[0].getsockname()[1])
            result = await client_action(reader, writer)
            await asyncio.sleep(0.3)
            return result, dict(proxy.counts)
        finally:
            relay_server.close(); upstream.close()

    async def test_probe_that_closes_without_sending_is_released_at_once(self):
        closed = asyncio.Event()

        async def banner_then_hold(reader, writer):
            writer.write(b"banner"); await writer.drain()
            await reader.read()          # sees the proxy's close
            closed.set()
            await asyncio.sleep(30)      # a server that never closes its own side

        async def client(reader, writer):
            data = await asyncio.wait_for(reader.read(6), 2)
            writer.close(); await writer.wait_closed()
            return data

        result, counts = await self._run(banner_then_hold, client)
        self.assertEqual(result, b"banner")
        self.assertTrue(closed.is_set())
        self.assertEqual(counts, {})

    async def test_silent_client_is_dropped_after_timeout(self):
        async def banner_then_hold(reader, writer):
            writer.write(b"banner"); await writer.drain()
            await asyncio.sleep(30)

        async def client(reader, writer):
            await reader.read(6)
            return await asyncio.wait_for(reader.read(), 3)   # proxy must close on us

        result, counts = await self._run(banner_then_hold, client, NO_CLIENT_DATA_TIMEOUT=0.5)
        self.assertEqual(result, b"")
        self.assertEqual(counts, {})

    async def test_talking_client_survives_the_silent_timeout(self):
        async def echo_forever(reader, writer):
            while data := await reader.read(100):
                writer.write(data); await writer.drain()

        async def client(reader, writer):
            writer.write(b"a"); await writer.drain()
            await reader.read(1)
            await asyncio.sleep(1.0)
            writer.write(b"b"); await writer.drain()
            data = await asyncio.wait_for(reader.read(1), 2)
            writer.close()
            return data

        result, _ = await self._run(echo_forever, client, NO_CLIENT_DATA_TIMEOUT=0.3)
        self.assertEqual(result, b"b")


class DestinationPolicyTests(unittest.TestCase):
    def test_mail_submission_ports_are_refused(self):
        source = pathlib.Path(__file__).with_name("apptunnel-tcp-proxy.py")
        spec = importlib.util.spec_from_file_location("apptunnel_proxy_policy", source)
        proxy = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(proxy)
        for port in (25, 465, 587):
            self.assertFalse(proxy.allowed_destination("8.8.8.8", port))
        self.assertTrue(proxy.allowed_destination("8.8.8.8", 443))
        self.assertFalse(proxy.allowed_destination("10.0.0.5", 443))


class ListenAddressTests(unittest.TestCase):
    def test_listen_host_comes_from_environment(self):
        source = pathlib.Path(__file__).with_name("apptunnel-tcp-proxy.py")
        os.environ["APPTUNNEL_PROXY_HOST"] = "10.77.0.1"
        try:
            spec = importlib.util.spec_from_file_location("apptunnel_proxy_env", source)
            proxy = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(proxy)
            self.assertEqual(proxy.LISTEN_HOST, "10.77.0.1")
        finally:
            del os.environ["APPTUNNEL_PROXY_HOST"]

if __name__ == "__main__":
    unittest.main()
