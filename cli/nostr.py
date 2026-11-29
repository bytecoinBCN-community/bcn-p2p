"""Minimal Nostr for bcn-p2p (Python stdlib only). TEST VERSION.

NIP-01 events (BIP-340 Schnorr on secp256k1), NIP-44 v2 encryption, NIP-59 gift wrap,
and a small blocking websocket client (RFC 6455, client side).
"""
import base64, hashlib, hmac, json, os, random, socket, ssl, struct, time
from urllib.parse import urlparse

# ---------------------------------------------------------------- secp256k1 / BIP-340
P = 2**256 - 2**32 - 977
N = 0xFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEBAAEDCE6AF48A03BBFD25E8CD0364141
G = (0x79BE667EF9DCBBAC55A06295CE870B07029BFCDB2DCE28D959F2815B16F81798,
     0x483ADA7726A3C4655DA4FBFC0E1108A8FD17B448A68554199C47D08FFB10D4B8)


def _add(p1, p2):
    if p1 is None: return p2
    if p2 is None: return p1
    if p1[0] == p2[0] and (p1[1] + p2[1]) % P == 0: return None
    if p1 == p2:
        lam = 3 * p1[0] * p1[0] * pow(2 * p1[1], -1, P) % P
    else:
        lam = (p2[1] - p1[1]) * pow(p2[0] - p1[0], -1, P) % P
    x = (lam * lam - p1[0] - p2[0]) % P
    return (x, (lam * (p1[0] - x) - p1[1]) % P)


def _mul(pt, k):
    r = None
    while k:
        if k & 1: r = _add(r, pt)
        pt = _add(pt, pt)
        k >>= 1
    return r


def _lift_x(x):
    if x >= P: return None
    c = (pow(x, 3, P) + 7) % P
    y = pow(c, (P + 1) // 4, P)
    if y * y % P != c: return None
    return (x, y if y % 2 == 0 else P - y)


def _th(tag, msg):
    t = hashlib.sha256(tag.encode()).digest()
    return hashlib.sha256(t + t + msg).digest()


def _b(x): return x.to_bytes(32, "big")
def _i(b): return int.from_bytes(b, "big")


def new_secret():
    while True:
        k = _i(os.urandom(32))
        if 0 < k < N: return _b(k).hex()


def pubkey(sk_hex):
    return _b(_mul(G, _i(bytes.fromhex(sk_hex)))[0]).hex()


def schnorr_sign(sk_hex, msg, aux=None):
    d0 = _i(bytes.fromhex(sk_hex))
    Pp = _mul(G, d0)
    d = d0 if Pp[1] % 2 == 0 else N - d0
    aux = os.urandom(32) if aux is None else aux
    t = _b(d ^ _i(_th("BIP0340/aux", aux)))
    k0 = _i(_th("BIP0340/nonce", t + _b(Pp[0]) + msg)) % N
    if k0 == 0: raise ValueError("bad nonce")
    R = _mul(G, k0)
    k = k0 if R[1] % 2 == 0 else N - k0
    e = _i(_th("BIP0340/challenge", _b(R[0]) + _b(Pp[0]) + msg)) % N
    return (_b(R[0]) + _b((k + e * d) % N)).hex()


def schnorr_verify(pk_hex, msg, sig_hex):
    try:
        Pp = _lift_x(_i(bytes.fromhex(pk_hex)))
        sig = bytes.fromhex(sig_hex)
    except ValueError:
        return False
    if Pp is None or len(sig) != 64: return False
    r, s = _i(sig[:32]), _i(sig[32:])
    if r >= P or s >= N: return False
    e = _i(_th("BIP0340/challenge", sig[:32] + _b(Pp[0]) + msg)) % N
    R = _add(_mul(G, s), _mul(Pp, N - e))
    return R is not None and R[1] % 2 == 0 and R[0] == r


# ---------------------------------------------------------------- NIP-01 events
def event_id(ev):
    s = json.dumps([0, ev["pubkey"], ev["created_at"], ev["kind"], ev["tags"], ev["content"]],
                   separators=(",", ":"), ensure_ascii=False)
    return hashlib.sha256(s.encode()).hexdigest()


def make_event(sk_hex, kind, content, tags=(), created_at=None):
    ev = {"pubkey": pubkey(sk_hex), "created_at": int(created_at or time.time()), "kind": kind,
          "tags": [list(t) for t in tags], "content": content}
    ev["id"] = event_id(ev)
    ev["sig"] = schnorr_sign(sk_hex, bytes.fromhex(ev["id"]))
    return ev


def verify_event(ev):
    try:
        return event_id(ev) == ev["id"] and schnorr_verify(ev["pubkey"], bytes.fromhex(ev["id"]), ev["sig"])
    except (KeyError, TypeError, ValueError):
        return False


def tag(ev, name):
    for t in ev.get("tags", []):
        if len(t) > 1 and t[0] == name: return t[1]
    return None


# ---------------------------------------------------------------- NIP-44 v2
def _rotl(v, c): return ((v << c) & 0xFFFFFFFF) | (v >> (32 - c))


def _qr(s, a, b, c, d):
    s[a] = (s[a] + s[b]) & 0xFFFFFFFF; s[d] = _rotl(s[d] ^ s[a], 16)
    s[c] = (s[c] + s[d]) & 0xFFFFFFFF; s[b] = _rotl(s[b] ^ s[c], 12)
    s[a] = (s[a] + s[b]) & 0xFFFFFFFF; s[d] = _rotl(s[d] ^ s[a], 8)
    s[c] = (s[c] + s[d]) & 0xFFFFFFFF; s[b] = _rotl(s[b] ^ s[c], 7)


def chacha20(key, nonce, data, counter=0):
    const = struct.unpack("<4I", b"expand 32-byte k")
    k = struct.unpack("<8I", key)
    n = struct.unpack("<3I", nonce)
    out = bytearray()
    for blk in range(0, len(data), 64):
        st = list(const + k + (counter,) + n)
        w = st[:]
        for _ in range(10):
            _qr(w, 0, 4, 8, 12); _qr(w, 1, 5, 9, 13); _qr(w, 2, 6, 10, 14); _qr(w, 3, 7, 11, 15)
            _qr(w, 0, 5, 10, 15); _qr(w, 1, 6, 11, 12); _qr(w, 2, 7, 8, 13); _qr(w, 3, 4, 9, 14)
        ks = struct.pack("<16I", *[(w[i] + st[i]) & 0xFFFFFFFF for i in range(16)])
        chunk = data[blk:blk + 64]
        out += bytes(x ^ y for x, y in zip(chunk, ks))
        counter += 1
    return bytes(out)


def _hkdf_expand(prk, info, length):
    out, t, i = b"", b"", 1
    while len(out) < length:
        t = hmac.new(prk, t + info + bytes([i]), hashlib.sha256).digest()
        out += t
        i += 1
    return out[:length]


def conversation_key(sk_hex, pk_hex):
    pt = _lift_x(_i(bytes.fromhex(pk_hex)))
    if pt is None: raise ValueError("bad public key")
    shared_x = _b(_mul(pt, _i(bytes.fromhex(sk_hex)))[0])
    return hmac.new(b"nip44-v2", shared_x, hashlib.sha256).digest()


def _padded_len(n):
    if n <= 32: return 32
    nxt = 1 << ((n - 1).bit_length())
    chunk = 32 if nxt <= 256 else nxt // 8
    return chunk * ((n - 1) // chunk + 1)


def nip44_encrypt(plaintext, conv_key, nonce=None):
    pt = plaintext.encode()
    if not 1 <= len(pt) <= 65535: raise ValueError("plaintext length")
    nonce = nonce or os.urandom(32)
    keys = _hkdf_expand(conv_key, nonce, 76)
    padded = struct.pack(">H", len(pt)) + pt + b"\0" * (_padded_len(len(pt)) - len(pt))
    ct = chacha20(keys[:32], keys[32:44], padded)
    mac = hmac.new(keys[44:], nonce + ct, hashlib.sha256).digest()
    return base64.b64encode(b"\x02" + nonce + ct + mac).decode()


def nip44_decrypt(payload, conv_key):
    raw = base64.b64decode(payload)
    if len(raw) < 99 or raw[0] != 2: raise ValueError("unknown NIP-44 version")
    nonce, ct, mac = raw[1:33], raw[33:-32], raw[-32:]
    keys = _hkdf_expand(conv_key, nonce, 76)
    if not hmac.compare_digest(mac, hmac.new(keys[44:], nonce + ct, hashlib.sha256).digest()):
        raise ValueError("bad MAC")
    padded = chacha20(keys[:32], keys[32:44], ct)
    n = struct.unpack(">H", padded[:2])[0]
    if n == 0 or len(padded) != 2 + _padded_len(n): raise ValueError("bad padding")
    return padded[2:2 + n].decode()


# ---------------------------------------------------------------- NIP-59 gift wrap
def _past(): return int(time.time()) - random.randint(0, 2 * 86400)


def gift_wrap(sender_sk, recipient_pk, kind, content, tags=()):
    rumor = {"pubkey": pubkey(sender_sk), "created_at": int(time.time()), "kind": kind,
             "tags": [list(t) for t in tags], "content": content}
    rumor["id"] = event_id(rumor)
    seal = make_event(sender_sk, 13, nip44_encrypt(json.dumps(rumor), conversation_key(sender_sk, recipient_pk)),
                      created_at=_past())
    eph = new_secret()
    return make_event(eph, 1059, nip44_encrypt(json.dumps(seal), conversation_key(eph, recipient_pk)),
                      tags=[["p", recipient_pk]], created_at=_past())


def gift_unwrap(my_sk, wrap):
    """Returns the rumor (with verified author in 'pubkey') or raises ValueError."""
    if wrap.get("kind") != 1059 or not verify_event(wrap): raise ValueError("bad wrap")
    seal = json.loads(nip44_decrypt(wrap["content"], conversation_key(my_sk, wrap["pubkey"])))
    if seal.get("kind") != 13 or not verify_event(seal): raise ValueError("bad seal")
    rumor = json.loads(nip44_decrypt(seal["content"], conversation_key(my_sk, seal["pubkey"])))
    if rumor.get("pubkey") != seal["pubkey"] or event_id(rumor) != rumor.get("id"):
        raise ValueError("rumor author does not match seal")
    return rumor


# ---------------------------------------------------------------- websocket client
class WS:
    def __init__(self, url, timeout=10):
        u = urlparse(url)
        port = u.port or (443 if u.scheme == "wss" else 80)
        s = socket.create_connection((u.hostname, port), timeout=timeout)
        if u.scheme == "wss":
            s = ssl.create_default_context().wrap_socket(s, server_hostname=u.hostname)
        key = base64.b64encode(os.urandom(16)).decode()
        s.sendall(("GET %s HTTP/1.1\r\nHost: %s\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                   "Sec-WebSocket-Key: %s\r\nSec-WebSocket-Version: 13\r\n\r\n" % (u.path or "/", u.netloc, key)).encode())
        head = b""
        while b"\r\n\r\n" not in head:
            c = s.recv(1)
            if not c: raise ConnectionError("relay closed during handshake")
            head += c
        if b" 101 " not in head.split(b"\r\n")[0]: raise ConnectionError("relay refused websocket: %r" % head[:80])
        self.s = s

    def _recvn(self, n):
        b = b""
        while len(b) < n:
            c = self.s.recv(n - len(b))
            if not c: raise ConnectionError("relay closed")
            b += c
        return b

    def send(self, obj):
        data = json.dumps(obj).encode()
        n = len(data)
        hdr = bytes([0x81]) + (bytes([0x80 | n]) if n < 126 else bytes([0x80 | 126]) + struct.pack(">H", n)
                               if n < 65536 else bytes([0x80 | 127]) + struct.pack(">Q", n))
        mask = os.urandom(4)
        self.s.sendall(hdr + mask + bytes(b ^ mask[i % 4] for i, b in enumerate(data)))

    def recv(self, timeout=10):
        self.s.settimeout(timeout)
        msg = b""
        while True:
            b0, b1 = self._recvn(2)
            n = b1 & 0x7F
            if n == 126: n = struct.unpack(">H", self._recvn(2))[0]
            elif n == 127: n = struct.unpack(">Q", self._recvn(8))[0]
            mask = self._recvn(4) if b1 & 0x80 else None
            data = self._recvn(n)
            if mask: data = bytes(b ^ mask[i % 4] for i, b in enumerate(data))
            op = b0 & 0x0F
            if op == 8: raise ConnectionError("relay closed")
            if op == 9: self.s.sendall(bytes([0x8A, 0x80]) + os.urandom(4)); continue
            if op in (0, 1, 2): msg += data
            if b0 & 0x80 and op in (0, 1, 2): return json.loads(msg)

    def close(self):
        try: self.s.close()
        except OSError: pass


def publish(relays, ev):
    ok = 0
    for url in relays:
        try:
            ws = WS(url)
            ws.send(["EVENT", ev])
            while True:
                m = ws.recv()
                if m[0] == "OK" and m[1] == ev["id"]:
                    ok += bool(m[2]); break
            ws.close()
        except (OSError, ConnectionError, ValueError):
            pass
    return ok


def query(relays, filters, timeout=10):
    seen = {}
    for url in relays:
        try:
            ws = WS(url)
            sub = os.urandom(4).hex()
            ws.send(["REQ", sub] + list(filters))
            while True:
                m = ws.recv(timeout)
                if m[0] == "EVENT" and m[1] == sub and verify_event(m[2]): seen[m[2]["id"]] = m[2]
                elif m[0] in ("EOSE", "CLOSED") and m[1] == sub: break
            ws.send(["CLOSE", sub])
            ws.close()
        except (OSError, ConnectionError, ValueError):
            pass
    return sorted(seen.values(), key=lambda e: e["created_at"])
