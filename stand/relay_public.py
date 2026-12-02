#!/usr/bin/env python3
"""Nostr relay of the public BCN P2P TEST stand: cli/relay.py with limits. Behind nginx (TLS, per-IP limits).
Keeps only what the apps need (kinds 38383 and 1059 of BCN P2P, 4859 of BasicSwap) for 7 days, in memory, with a snapshot file.
Usage: relay_public.py PORT SNAPSHOT"""
import asyncio, base64, hashlib, json, os, struct, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nostr

MAX_FRAME, MAX_EVENT, MAX_TAGS = 128 * 1024, 64 * 1024, 64
MAX_EVENTS, MAX_BYTES, TTL = 20000, 48 * 1024 * 1024, 7 * 86400
MAX_CONN, MAX_SUBS, MAX_FILTERS, MAX_RESULT = 300, 8, 4, 2000
RATE, BURST = 3.0, 40                     # messages per second per connection
IDLE, WBUF = 300, 8 * 1024 * 1024
KINDS = (38383, 1059, 4859)               # BCN P2P offers, BCN P2P private messages, BasicSwap messages

EVENTS = {}     # id -> (event, received, size)
SUBS = {}       # writer -> {sub id: filters}
total, dirty = 0, False


def good_event(ev):
    return (isinstance(ev, dict) and ev.get("kind") in KINDS and isinstance(ev.get("content"), str)
            and all(isinstance(ev.get(k), str) and len(ev[k]) == n for k, n in (("id", 64), ("pubkey", 64), ("sig", 128)))
            and type(ev.get("created_at")) is int and ev["created_at"] < time.time() + 900
            and isinstance(ev.get("tags"), list) and len(ev["tags"]) <= MAX_TAGS
            and all(isinstance(t, list) and t and all(isinstance(x, str) for x in t) for t in ev["tags"]))


def good_filter(f):
    if not isinstance(f, dict) or len(f) > 8: return False
    for k, v in f.items():
        if k in ("since", "until", "limit"):
            if type(v) is not int: return False
        elif k == "kinds":
            if not isinstance(v, list) or len(v) > 20 or any(type(x) is not int for x in v): return False
        elif not isinstance(v, list) or len(v) > 500 or any(not isinstance(x, str) for x in v): return False
    return True


def matches(ev, f):
    if "ids" in f and ev["id"] not in f["ids"]: return False
    if "authors" in f and ev["pubkey"] not in f["authors"]: return False
    if "kinds" in f and ev["kind"] not in f["kinds"]: return False
    if "since" in f and ev["created_at"] < f["since"]: return False
    if "until" in f and ev["created_at"] > f["until"]: return False
    return all(any(len(t) > 1 and t[0] == k[1:] and t[1] in v for t in ev["tags"]) for k, v in f.items() if k.startswith("#"))


def drop(i):
    global total, dirty
    total -= EVENTS.pop(i)[2]; dirty = True


def store(ev, received=None):
    global total, dirty
    size = len(json.dumps(ev))
    if size > MAX_EVENT: return False
    if ev["kind"] == 38383:     # replaceable by author + d
        d = nostr.tag(ev, "d") or ""
        for i, (old, _, _) in list(EVENTS.items()):
            if old["kind"] == 38383 and old["pubkey"] == ev["pubkey"] and (nostr.tag(old, "d") or "") == d:
                if old["created_at"] > ev["created_at"]: return False
                drop(i)
    EVENTS[ev["id"]] = (ev, received or int(time.time()), size)
    total += size; dirty = True
    while len(EVENTS) > MAX_EVENTS or total > MAX_BYTES: drop(next(iter(EVENTS)))   # oldest received first
    return True


async def read_frame(r):
    b0, b1 = await asyncio.wait_for(r.readexactly(2), IDLE)
    n = b1 & 0x7F
    if n == 126: n = struct.unpack(">H", await r.readexactly(2))[0]
    elif n == 127: n = struct.unpack(">Q", await r.readexactly(8))[0]
    if n > MAX_FRAME or not b1 & 0x80: raise ValueError("frame")      # clients must mask
    mask = await asyncio.wait_for(r.readexactly(4), 30)
    data = await asyncio.wait_for(r.readexactly(n), 30)
    key = (mask * (n // 4 + 1))[:n]
    return b0, (int.from_bytes(data, "big") ^ int.from_bytes(key, "big")).to_bytes(n, "big")


def frame(obj):
    data = json.dumps(obj).encode(); n = len(data)
    return bytes([0x81]) + (bytes([n]) if n < 126 else bytes([126]) + struct.pack(">H", n) if n < 65536
                            else bytes([127]) + struct.pack(">Q", n)) + data


def broadcast(ev):
    for cw, subs in list(SUBS.items()):
        if cw.transport.get_write_buffer_size() > WBUF: cw.transport.abort(); continue   # too slow
        for sid, fs in subs.items():
            if any(matches(ev, f) for f in fs): cw.write(frame(["EVENT", sid, ev]))


async def client(r, w):
    try:
        head = await asyncio.wait_for(r.readuntil(b"\r\n\r\n"), 15)
        key = [l.split(b":", 1)[1].strip() for l in head.split(b"\r\n") if l.lower().startswith(b"sec-websocket-key:")]
        if not key or len(SUBS) >= MAX_CONN:
            body = b"BCN P2P test relay\n"
            w.write(b"HTTP/1.1 " + (b"200 OK" if not key else b"503 Busy") + b"\r\nConnection: close\r\nContent-Length: %d\r\n\r\n" % len(body) + body)
            await w.drain(); return
        acc = base64.b64encode(hashlib.sha1(key[0] + b"258EAFA5-E914-47DA-95CA-C5AB0DC85B11").digest())
        w.write(b"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + acc + b"\r\n\r\n")
        SUBS[w] = {}
        tokens, last, text = float(BURST), time.monotonic(), b""
        while True:
            b0, data = await read_frame(r)
            now = time.monotonic(); tokens = min(BURST, tokens + (now - last) * RATE); last = now
            tokens -= 1
            if tokens < 0: w.write(frame(["NOTICE", "rate limit"])); await w.drain(); return
            op = b0 & 0x0F
            if op == 8: return
            if op == 9:
                if len(data) > 125: return
                w.write(bytes([0x8A, len(data)]) + data); await w.drain(); continue
            if op not in (0, 1): continue
            text = data if op == 1 else text + data      # fragmented messages
            if len(text) > MAX_FRAME: return
            if not b0 & 0x80: continue
            m = json.loads(text); text = b""
            if not isinstance(m, list) or len(m) < 2: return
            if m[0] == "EVENT":
                ev = m[1]
                if not good_event(ev):
                    w.write(frame(["OK", str(ev.get("id", ""))[:64] if isinstance(ev, dict) else "", False, "blocked: not accepted here"]))
                elif ev["id"] in EVENTS: w.write(frame(["OK", ev["id"], True, "duplicate:"]))
                elif not nostr.verify_event(ev): w.write(frame(["OK", ev["id"], False, "invalid: bad signature"]))
                else:
                    ok = store(ev); w.write(frame(["OK", ev["id"], ok, "" if ok else "blocked: too large or older"]))
                    if ok: broadcast(ev)
            elif m[0] == "REQ":
                sid, fs = m[1], m[2:]
                if not isinstance(sid, str) or len(sid) > 64 or not fs or len(fs) > MAX_FILTERS or not all(map(good_filter, fs)) \
                        or (sid not in SUBS[w] and len(SUBS[w]) >= MAX_SUBS):
                    w.write(frame(["CLOSED", str(sid)[:64], "blocked: too many or bad filters"])); await w.drain(); continue
                SUBS[w][sid] = fs
                res = sorted((e for e, _, _ in EVENTS.values() if any(matches(e, f) for f in fs)), key=lambda e: -e["created_at"])
                lim = max(0, min([MAX_RESULT] + [f["limit"] for f in fs if "limit" in f]))
                for ev in reversed(res[:lim]):
                    w.write(frame(["EVENT", sid, ev])); await asyncio.wait_for(w.drain(), 30)
                w.write(frame(["EOSE", sid]))
            elif m[0] == "CLOSE" and isinstance(m[1], str): SUBS[w].pop(m[1], None)
            await asyncio.wait_for(w.drain(), 30)
    except Exception:
        pass        # a broken client is simply dropped
    finally:
        SUBS.pop(w, None)
        w.close()


def save(path):
    with open(path + ".tmp", "w") as f: json.dump([[e, t] for e, t, _ in EVENTS.values()], f)
    os.replace(path + ".tmp", path)


async def keeper(path):
    global dirty
    while True:
        await asyncio.sleep(60)
        old = time.time() - TTL
        for i in [i for i, (_, t, _) in EVENTS.items() if t < old]: drop(i)
        if dirty: dirty = False; save(path)


async def main(port, path):
    if os.path.exists(path):
        for ev, t in json.load(open(path)): store(ev, t)
    import signal
    stop = asyncio.Event()
    asyncio.get_running_loop().add_signal_handler(signal.SIGTERM, stop.set)
    srv = await asyncio.start_server(client, "127.0.0.1", port, limit=MAX_FRAME)
    task = asyncio.create_task(keeper(path))
    print("relay on 127.0.0.1:%d, %d events" % (port, len(EVENTS)), flush=True)
    await stop.wait()
    task.cancel(); srv.close(); save(path)


if __name__ == "__main__":
    asyncio.run(main(int(sys.argv[1]), sys.argv[2]))
