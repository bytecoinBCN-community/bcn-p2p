#!/usr/bin/env python3
"""2-of-3 key-split escrow on an Amethyst address - TEST ONLY.
Amethyst address keys: S_i = (a0 + delta_i)*G + s*H, Sv = v*S_i, where a0 and v come from
view_seed (view level, shared by all three) and s is the spend secret (split).
s = k_SB + k_SA + k_BA (pairwise DH shares, as in escrow.py).
Output: env strings for patched walletd (BCN_ESCROW_AMETHYST)."""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from escrow import mul, add, enc, pub, rnd, share, l, q, G

def limbs(v): return sum(x << (51 * i) for i, x in enumerate(v))
Hx = limbs([1238364572342387, 511019468147982, 2037248038744755, 1790205373038460, 1715834670489604]) % q
Hy = limbs([342040195458443, 1746005628638707, 1484107488641719, 1009716338237674, 354016121901985]) % q
H = (Hx, Hy, 1, Hx * Hy % q)
assert (-Hx * Hx + Hy * Hy - 1 - (-121665 * pow(121666, q - 2, q)) * Hx * Hx * Hy * Hy) % q == 0, "H not on curve"

trade_id = os.urandom(16)
keys = {n: rnd() for n in "SBA"}
P = {n: pub(s) for n, s in keys.items()}
known = {me: {"".join(sorted(me + o)): share(trade_id, keys[me], P[o]) for o in "SBA" if o != me} for me in "SBA"}
for pair in ("AB", "AS", "BS"):
    assert known[pair[0]][pair] == known[pair[1]][pair]
shares = {p: known[p[0]][p] for p in ("AB", "AS", "BS")}
s = sum(shares.values()) % l
# public commitments k_XY*H -> sH, computable by every party without knowing s
sH_pt = add(add(mul(shares["AB"], H), mul(shares["AS"], H)), mul(shares["BS"], H))
sH = enc(sH_pt)
assert sH == enc(mul(s, H))
view_seed = os.urandom(32)

def combine(a, b):
    got = dict(known[a]); got.update(known[b]); return sum(got.values()) % l

out = {"trade_id": trade_id.hex(), "sH": sH.hex(),
       "env_view_only": view_seed.hex() + "H" + sH.hex()}
for name, (a, b) in {"release_buyer_plus_seller": "BS", "dispute_arbitrator_plus_seller": "AS",
                     "dispute_arbitrator_plus_buyer": "AB"}.items():
    out["env_" + name] = view_seed.hex() + "S" + combine(a, b).to_bytes(32, "little").hex()
for me in "SBA":  # one party alone -> wrong key
    part = sum(known[me].values()) % l
    out["env_single_" + me] = view_seed.hex() + "S" + part.to_bytes(32, "little").hex()
json.dump(out, sys.stdout, indent=1)
