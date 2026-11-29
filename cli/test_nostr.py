#!/usr/bin/env python3
"""Self-checks for nostr.py: BIP-340 vector 0, NIP-44 round trip, gift wrap round trip."""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nostr

sk = "%064x" % 3
assert nostr.pubkey(sk).upper() == "F9308A019258C31049344F85F89D5229B531C845836F99B08601F113BCE036F9"
sig = nostr.schnorr_sign(sk, bytes(32), bytes(32))
assert sig.upper() == ("E907831F80848D1069A5371B402410364BDF1C5F8307B0084C55F1CE2DCA8215"
                       "25F66A4A85EA8B71E482A74F382D2CE5EBEEE8FDB2172F477DF4900D310536C0"), sig
assert nostr.schnorr_verify(nostr.pubkey(sk), bytes(32), sig)
assert not nostr.schnorr_verify(nostr.pubkey(sk), b"\1" * 32, sig)
a, b = nostr.new_secret(), nostr.new_secret()
ck = nostr.conversation_key(a, nostr.pubkey(b))
assert ck == nostr.conversation_key(b, nostr.pubkey(a))
for n in (1, 31, 32, 33, 300, 5000):
    m = "x" * n
    assert nostr.nip44_decrypt(nostr.nip44_encrypt(m, ck), ck) == m
w = nostr.gift_wrap(a, nostr.pubkey(b), 14, "привіт", [["p", nostr.pubkey(b)]])
r = nostr.gift_unwrap(b, w)
assert r["content"] == "привіт" and r["pubkey"] == nostr.pubkey(a) and w["pubkey"] != nostr.pubkey(a)
try:
    nostr.gift_unwrap(nostr.new_secret(), w); raise SystemExit("wrong key decrypted")
except ValueError:
    pass
print("nostr self-test OK")
