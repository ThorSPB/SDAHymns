#!/usr/bin/env python3
"""
SDAHymns update beacon: running apps learn about a new release within seconds, without polling.

Every running app keeps one Server-Sent Events connection open to
https://thorsp.net/sdahymns/updates/ (nginx -> this server's unix socket). On connect it gets the
newest version at once; when the release workflow has uploaded a new version it POSTs /notify and
every connected app gets the new version pushed. The app then asks Velopack (GitHub) for the update
itself: the beacon only says *that* there is one (D17).

  GET  /         the event stream: "event: version / data: {"version":"0.17.1"}", a comment every 25 s
  GET  /latest   {"version": "0.17.1"}: the apps' fast check at startup
  POST /notify   {"version": "0.17.1"}, header "Authorization: Bearer <BEACON_TOKEN>": the release workflow

Run: beacon.py --socket /run/sdahymns-beacon/beacon.sock --state ~/.local/state/sdahymns-beacon/latest.json
with BEACON_TOKEN in the environment (systemd EnvironmentFile). Standard library only.
"""
import argparse
import asyncio
import hmac
import json
import os
import pathlib
import re
import sys
import urllib.request

VERSION = re.compile(r"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$")
MAX_CLIENTS = 2000
HEARTBEAT_S = 25
HEADER_TIMEOUT_S = 10
MAX_BODY = 1024

clients: set[asyncio.Queue] = set()
latest = {"version": None}


def load_state(path: pathlib.Path) -> None:
    try:
        version = json.loads(path.read_text()).get("version")
        if isinstance(version, str) and VERSION.match(version):
            latest["version"] = version
            return
    except (OSError, ValueError):
        pass
    # First start: what GitHub calls the latest release.
    try:
        req = urllib.request.Request(
            "https://api.github.com/repos/ThorSPB/SDAHymns/releases/latest",
            headers={"Accept": "application/vnd.github+json", "User-Agent": "sdahymns-beacon"},
        )
        with urllib.request.urlopen(req, timeout=10) as r:
            tag = json.load(r).get("tag_name", "")
        version = tag.lstrip("v")
        if VERSION.match(version):
            latest["version"] = version
            save_state(path)
    except (OSError, ValueError) as e:
        print(f"beacon: no state and GitHub unreachable ({e}); waiting for /notify", file=sys.stderr)


def save_state(path: pathlib.Path) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_suffix(".tmp")
    tmp.write_text(json.dumps({"version": latest["version"]}))
    tmp.replace(path)


def event(version: str | None) -> bytes:
    return f"event: version\ndata: {json.dumps({'version': version})}\n\n".encode()


async def respond(writer, status: str, body: bytes, content_type="application/json") -> None:
    writer.write(
        f"HTTP/1.1 {status}\r\nContent-Type: {content_type}\r\nContent-Length: {len(body)}\r\n"
        f"Cache-Control: no-store\r\nConnection: close\r\n\r\n".encode() + body
    )
    await writer.drain()


async def stream(writer) -> None:
    if len(clients) >= MAX_CLIENTS:
        await respond(writer, "503 Service Unavailable", b'{"error":"busy"}')
        return
    queue: asyncio.Queue = asyncio.Queue(maxsize=8)
    clients.add(queue)
    try:
        writer.write(
            b"HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\n"
            b"X-Accel-Buffering: no\r\nConnection: keep-alive\r\n\r\n"
            b"retry: 10000\n\n" + event(latest["version"])
        )
        await writer.drain()
        while True:
            try:
                data = await asyncio.wait_for(queue.get(), HEARTBEAT_S)
            except asyncio.TimeoutError:
                data = b": ping\n\n"  # keeps proxies from closing an idle stream
            writer.write(data)
            await writer.drain()
    except (ConnectionError, asyncio.CancelledError):
        pass
    finally:
        clients.discard(queue)


async def notify(writer, headers: dict, body: bytes, token: str, state: pathlib.Path) -> None:
    given = headers.get("authorization", "")
    if not token or not hmac.compare_digest(given.encode(), f"Bearer {token}".encode()):
        await respond(writer, "401 Unauthorized", b'{"error":"token"}')
        return
    try:
        version = json.loads(body).get("version", "")
    except ValueError:
        version = ""
    if not isinstance(version, str) or not VERSION.match(version):
        await respond(writer, "400 Bad Request", b'{"error":"version"}')
        return
    latest["version"] = version
    save_state(state)
    message = event(version)
    for queue in list(clients):
        if queue.full():
            continue  # a client that stopped reading misses this; it reconnects and gets the latest
        queue.put_nowait(message)
    print(f"beacon: {version} announced to {len(clients)} app(s)", file=sys.stderr)
    await respond(writer, "200 OK", json.dumps({"version": version, "told": len(clients)}).encode())


async def handle(reader, writer, token: str, state: pathlib.Path) -> None:
    try:
        head = await asyncio.wait_for(reader.readuntil(b"\r\n\r\n"), HEADER_TIMEOUT_S)
        lines = head.decode("latin-1").split("\r\n")
        method, path, _ = lines[0].split(" ", 2)
        headers = {}
        for line in lines[1:]:
            if ":" in line:
                k, v = line.split(":", 1)
                headers[k.strip().lower()] = v.strip()
        path = path.split("?", 1)[0]
        if method == "GET" and path in ("/", ""):
            await stream(writer)
        elif method == "GET" and path == "/latest":
            await respond(writer, "200 OK", json.dumps({"version": latest["version"]}).encode())
        elif method == "POST" and path == "/notify":
            length = int(headers.get("content-length", "0") or 0)
            if length > MAX_BODY:
                await respond(writer, "413 Payload Too Large", b"{}")
                return
            body = await asyncio.wait_for(reader.readexactly(length), HEADER_TIMEOUT_S) if length else b""
            await notify(writer, headers, body, token, state)
        else:
            await respond(writer, "404 Not Found", b"{}")
    except (asyncio.TimeoutError, asyncio.IncompleteReadError, asyncio.LimitOverrunError, ValueError, ConnectionError):
        pass
    finally:
        try:
            writer.close()
            await writer.wait_closed()
        except (ConnectionError, OSError):
            pass


async def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--socket", required=True)
    ap.add_argument("--state", required=True, type=pathlib.Path)
    args = ap.parse_args()
    token = os.environ.get("BEACON_TOKEN", "")
    if not token:
        print("beacon: BEACON_TOKEN is not set; /notify will refuse everything", file=sys.stderr)
    load_state(args.state.expanduser())
    try:
        os.unlink(args.socket)
    except FileNotFoundError:
        pass
    server = await asyncio.start_unix_server(
        lambda r, w: handle(r, w, token, args.state.expanduser()), path=args.socket, limit=16 * 1024
    )
    os.chmod(args.socket, 0o660)
    print(f"beacon: serving {args.socket}, latest {latest['version']}", file=sys.stderr)
    async with server:
        await server.serve_forever()


if __name__ == "__main__":
    asyncio.run(main())
