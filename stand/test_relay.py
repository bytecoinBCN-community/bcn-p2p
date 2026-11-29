#!/usr/bin/env python3
"""Abuse test of relay_public.py. Run on the stand host: test_relay.py [ws://127.0.0.1:7447]"""
import base64, json, os, socket, struct, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nostr
URL = sys.argv[1] if len(sys.argv) > 1 else "ws://127.0.0.1:7447"
ok_all = True


def check(c, what):
    global ok_all
    ok_all &= bool(c); print("[%s] %s" % ("ok" if c else "FAIL", what))


def raw():
    s = socket.create_connection(("127.0.0.1", 7447), timeout=10)
    s.sendall(b"GET / HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: " + base64.b64encode(os.urandom(16)) + b"\r\n\r\n")
    h = b""
    while b"\r\n\r\n" not in h: h += s.recv(1)
    return s


def tx(s, obj, opcode=0x81):
    d = obj if isinstance(obj, bytes) else json.dumps(obj).encode(); n = len(d)
    hdr = bytes([opcode]) + (bytes([0x80 | n]) if n < 126 else bytes([0x80 | 126]) + struct.pack(">H", n) if n < 65536 else bytes([0x80 | 127]) + struct.pack(">Q", n))
    s.sendall(hdr + b"\0\0\0\0" + d)


def rx(s):
    def rd(n):
        b = b""
        while len(b) < n:
            c = s.recv(n - len(b))
            if not c: raise EOFError
            b += c
        return b
    b = rd(2); n = b[1]
    if n == 126: n = struct.unpack(">H", rd(2))[0]
    elif n == 127: n = struct.unpack(">Q", rd(8))[0]
    return json.loads(rd(n))


def closed(s):
    try:
        while True: rx(s)
    except (EOFError, ConnectionError): return True
    except (OSError, ValueError): return False


sk = nostr.new_secret()
ev = lambda kind=1059, content="x", tags=(("p", "ab" * 32),): nostr.make_event(sk, kind, content, [list(t) for t in tags])
check(nostr.publish([URL], ev()), "a gift wrap is accepted")
s = raw(); tx(s, ["EVENT", ev(kind=1)]); check(rx(s)[2] is False, "other kinds are refused")
e = ev(); e["content"] = "changed"; tx(s, ["EVENT", e]); check(rx(s)[2] is False, "a bad signature is refused")
tx(s, ["EVENT", ev(content="y" * 70000)]); check(rx(s)[2] is False, "an event over 64 KB is refused")
tx(s, ["EVENT", {"kind": 1059, "tags": 5}]); check(rx(s)[2] is False, "a malformed event is refused")
tx(s, ["REQ", "a"] + [{}] * 9); check(rx(s)[0] == "CLOSED", "too many filters are refused")
tx(s, ["REQ", "a", {"kinds": "zz"}]); check(rx(s)[0] == "CLOSED", "a malformed filter is refused")
m = json.dumps(["EVENT", ev()]).encode(); tx(s, m[:100], 0x01); tx(s, m[100:], 0x80); check(rx(s)[2] is True, "a fragmented message is accepted")
s.sendall(bytes([0x81, 0xFF]) + struct.pack(">Q", 1 << 40)); check(closed(s), "a huge frame closes the connection")
s = raw(); tx(s, b"not json"); check(closed(s), "broken JSON closes the connection")
s = raw()
try:
    for _ in range(80): tx(s, ["CLOSE", "q"])
except OSError: pass
check(closed(s), "a flood closes the connection")
off = ev(kind=38383, tags=(("d", "t1"), ("y", "relay-test"))); check(nostr.publish([URL], off), "an offer is accepted")
time.sleep(1.1); off2 = ev(kind=38383, content="new", tags=(("d", "t1"), ("y", "relay-test"))); nostr.publish([URL], off2)
got = nostr.query([URL], [{"kinds": [38383], "#y": ["relay-test"], "authors": [nostr.pubkey(sk)]}])
check([x["id"] for x in got] == [off2["id"]], "a newer offer replaces the older one")
print("RESULT:", "ALL OK" if ok_all else "FAILED"); sys.exit(0 if ok_all else 1)
