#!/usr/bin/env python3
"""2-of-3 key-split escrow for CryptoNote (BCN legacy keys) - TEST ONLY.

Seller S, buyer B, arbitrator A each hold a long-term ed25519 keypair.
Pairwise shares k_XY = Hs("bcn-p2p-escrow" || trade_id || x*Y) mod l
(each pair computes the same value by Diffie-Hellman).
Escrow spend secret  x = k_SB + k_SA + k_BA  (mod l)  -> nobody knows all three.
Any two parties together know all three shares.
Escrow view secret   v = random, chosen by seller, given to all three.

Output: JSON with import strings for walletd --import-keys
(256 hex = spend_pub | view_pub | spend_sec | view_sec, spend_sec=0 -> view-only).
"""
import hashlib, json, os, sys

q = 2**255 - 19
l = 2**252 + 27742317777372353535851937790883648493
d = -121665 * pow(121666, q - 2, q) % q
I = pow(2, (q - 1) // 4, q)

def inv(x): return pow(x, q - 2, q)

def xrecover(y):
    xx = (y * y - 1) * inv(d * y * y + 1)
    x = pow(xx, (q + 3) // 8, q)
    if (x * x - xx) % q: x = x * I % q
    if x % 2: x = q - x
    return x

By = 4 * inv(5) % q
G = (xrecover(By), By, 1, xrecover(By) * By % q)  # extended coords
O = (0, 1, 1, 0)

def add(P, Q):
    x1, y1, z1, t1 = P; x2, y2, z2, t2 = Q
    A = (y1 - x1) * (y2 - x2) % q; B = (y1 + x1) * (y2 + x2) % q
    C = t1 * 2 * d * t2 % q; D = z1 * 2 * z2 % q
    E, F, Gg, H = B - A, D - C, D + C, B + A
    return (E * F % q, Gg * H % q, F * Gg % q, E * H % q)

def mul(s, P):
    R = O
    while s:
        if s & 1: R = add(R, P)
        P = add(P, P); s >>= 1
    return R

def enc(P):
    x, y, z, _ = P; zi = inv(z); x = x * zi % q; y = y * zi % q
    return (y | ((x & 1) << 255)).to_bytes(32, 'little')

def dec(b):
    y = int.from_bytes(b, 'little'); s = y >> 255; y &= (1 << 255) - 1
    x = xrecover(y)
    if (x & 1) != s: x = q - x
    P = (x, y, 1, x * y % q)
    return P

def sc(b): return int.from_bytes(b, 'little') % l
def sc_hex(s): return s.to_bytes(32, 'little').hex()
def rnd(): return sc(os.urandom(64)) or 1
def pub(s): return enc(mul(s, G))

def share(trade_id, my_sec, their_pub_bytes):
    dh = enc(mul(my_sec, dec(their_pub_bytes)))
    return sc(hashlib.sha512(b"bcn-p2p-escrow" + trade_id + dh).digest())

def imp(spend_pub, view_pub, spend_sec, view_sec):
    return spend_pub.hex() + view_pub.hex() + sc_hex(spend_sec) + sc_hex(view_sec)

def main():
    trade_id = os.urandom(16)
    keys = {n: rnd() for n in "SBA"}           # long-term secrets
    P = {n: pub(s) for n, s in keys.items()}  # published long-term pubs

    # each party computes the shares it can (two of three)
    known = {}
    for me in "SBA":
        known[me] = {}
        for other in "SBA":
            if other == me: continue
            pair = "".join(sorted(me + other))
            known[me][pair] = share(trade_id, keys[me], P[other])
    # pairwise DH must agree
    for pair in ("AB", "AS", "BS"):
        a, b = pair
        assert known[a][pair] == known[b][pair], pair
    shares = {p: known[p[0]][p] for p in ("AB", "AS", "BS")}
    # published share commitments K_XY = k_XY*G, escrow pub = sum
    K = {p: mul(s, G) for p, s in shares.items()}
    X = add(add(K["AB"], K["AS"]), K["BS"])
    x_full = sum(shares.values()) % l
    assert enc(mul(x_full, G)) == enc(X)

    v = rnd(); V = pub(v)
    Xb = enc(X)

    def combine(p1, p2):
        got = dict(known[p1]); got.update(known[p2])
        assert len(got) == 3
        return sum(got.values()) % l

    out = {
        "trade_id": trade_id.hex(),
        "escrow_spend_pub": Xb.hex(),
        "escrow_view_pub": V.hex(),
        "view_only": imp(Xb, V, 0, v),
        "release_buyer_plus_seller": imp(Xb, V, combine("B", "S"), v),
        "dispute_arbitrator_plus_seller": imp(Xb, V, combine("A", "S"), v),
        "dispute_arbitrator_plus_buyer": imp(Xb, V, combine("A", "B"), v),
    }
    # negative: a single party's two shares do NOT give the escrow key
    for me in "SBA":
        part = sum(known[me].values()) % l
        out["single_party_" + me + "_matches"] = enc(mul(part, G)) == Xb
    # helper: plain random legacy wallets (miner, seller payout, buyer payout)
    for name in ("miner", "seller", "buyer"):
        s, vv = rnd(), rnd()
        out["wallet_" + name] = imp(pub(s), pub(vv), s, vv)
    json.dump(out, sys.stdout, indent=1)

if __name__ == "__main__":
    main()
