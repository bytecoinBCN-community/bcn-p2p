#!/usr/bin/env python3
"""Tiny in-memory Nostr relay for bcn-p2p tests (NIP-01 subset, stdlib asyncio). TEST ONLY.
Usage: relay.py [host] [port]   (default 127.0.0.1 7447)"""
import asyncio, base64, hashlib, json, struct, sys
sys.path.insert(0, __import__("os").path.dirname(__file__))
import nostr

EVENTS = {}
SUBS = {}  # writer -> {sub_id: filters}


def matches(ev, f):
    if "ids" in f and ev["id"] not in f["ids"]: return False
    if "authors" in f and ev["pubkey"] not in f["authors"]: return False
    if "kinds" in f and ev["kind"] not in f["kinds"]: return False
    if "since" in f and ev["created_at"] < f["since"]: return False
    if "until" in f and ev["created_at"] > f["until"]: return False
    for k, vals in f.items():
        if k.startswith("#") and not any(len(t) > 1 and t[0] == k[1:] and t[1] in vals for t in ev["tags"]):
            return False
    return True


def store(ev):
    k = ev["kind"]
    if 30000 <= k < 40000 or 10000 <= k < 20000 or k in (0, 3):
        d = nostr.tag(ev, "d") or "" if k >= 30000 else ""
        for old in [e for e in EVENTS.values() if e["kind"] == k and e["pubkey"] == ev["pubkey"]
                    and (k < 30000 or (nostr.tag(e, "d") or "") == d)]:
            if old["created_at"] > ev["created_at"]: return False
            del EVENTS[old["id"]]
    EVENTS[ev["id"]] = ev
    return True


async def read_frame(r):
    b0, b1 = await r.readexactly(2)
    n = b1 & 0x7F
    if n == 126: n = struct.unpack(">H", await r.readexactly(2))[0]
    elif n == 127: n = struct.unpack(">Q", await r.readexactly(8))[0]
    mask = await r.readexactly(4) if b1 & 0x80 else b"\0\0\0\0"
    data = bytes(b ^ mask[i % 4] for i, b in enumerate(await r.readexactly(n)))
    return b0 & 0x0F, data


def frame(obj):
    data = json.dumps(obj).encode()
    n = len(data)
    hdr = bytes([0x81]) + (bytes([n]) if n < 126 else bytes([126]) + struct.pack(">H", n) if n < 65536
                           else bytes([127]) + struct.pack(">Q", n))
    return hdr + data


async def client(r, w):
    try:
        head = await r.readuntil(b"\r\n\r\n")
        key = [l.split(b":", 1)[1].strip() for l in head.split(b"\r\n") if l.lower().startswith(b"sec-websocket-key")]
        if not key:
            w.write(b"HTTP/1.1 200 OK\r\nContent-Length: 15\r\n\r\nbcn-p2p relay\r\n"); await w.drain(); return
        acc = base64.b64encode(hashlib.sha1(key[0] + b"258EAFA5-E914-47DA-95CA-C5AB0DC85B11").digest())
        w.write(b"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                b"Sec-WebSocket-Accept: " + acc + b"\r\n\r\n")
        SUBS[w] = {}
        while True:
            op, data = await read_frame(r)
            if op == 8: break
            if op == 9: w.write(bytes([0x8A, len(data)]) + data); continue
            if op != 1: continue
            m = json.loads(data)
            if m[0] == "EVENT":
                ev = m[1]
                if not nostr.verify_event(ev):
                    w.write(frame(["OK", ev.get("id", ""), False, "invalid: bad signature"])); continue
                new = ev["id"] not in EVENTS and store(ev)
                w.write(frame(["OK", ev["id"], True, ""]))
                if new:
                    for cw, subs in list(SUBS.items()):
                        for sid, fs in subs.items():
                            if any(matches(ev, f) for f in fs): cw.write(frame(["EVENT", sid, ev]))
            elif m[0] == "REQ":
                sid, fs = m[1], m[2:]
                SUBS[w][sid] = fs
                res = sorted((e for e in EVENTS.values() if any(matches(e, f) for f in fs)),
                             key=lambda e: -e["created_at"])
                lim = min([f.get("limit", 10**9) for f in fs] or [10**9])
                for ev in reversed(res[:lim]): w.write(frame(["EVENT", sid, ev]))
                w.write(frame(["EOSE", sid]))
            elif m[0] == "CLOSE":
                SUBS[w].pop(m[1], None)
            await w.drain()
    except (asyncio.IncompleteReadError, ConnectionError, ValueError, IndexError):
        pass
    finally:
        SUBS.pop(w, None)
        w.close()


async def main():
    host = sys.argv[1] if len(sys.argv) > 1 else "127.0.0.1"
    port = int(sys.argv[2]) if len(sys.argv) > 2 else 7447
    srv = await asyncio.start_server(client, host, port)
    print("bcn-p2p test relay on ws://%s:%d" % (host, port), flush=True)
    async with srv: await srv.serve_forever()

if __name__ == "__main__":
    asyncio.run(main())
