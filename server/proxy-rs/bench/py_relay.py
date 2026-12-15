"""Runs the real relay() of the Python proxy with the destination fixed to a local echo target.

    python3 py_relay.py <proxy .py file> <listen port> <upstream port>

Same listener settings as the proxy's main() (backlog 256, BUFFER_SIZE stream limit); only the
destination resolver and the destination policy are replaced, as in test_proxy.py.
"""
import asyncio
import importlib.util
import sys

path, listen_port, upstream_port = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
spec = importlib.util.spec_from_file_location("proxy_under_test", path)
proxy = importlib.util.module_from_spec(spec)
spec.loader.exec_module(proxy)
proxy.allowed_destination = lambda *args, **kwargs: True


async def main():
    server = await asyncio.start_server(
        lambda r, w: proxy.relay(r, w, destination_resolver=lambda _sock: ("127.0.0.1", upstream_port)),
        "127.0.0.1", listen_port, backlog=256, limit=proxy.BUFFER_SIZE)
    async with server:
        await server.serve_forever()


asyncio.run(main())
