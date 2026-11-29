#!/usr/bin/env python3
"""Attacker tool for the forged-message tests (gui/forged_test.ps1). TEST ONLY, never for real trades.
  keys                                         -> {"sk", "pk"} new Nostr key
  esckeys BIN                                  -> {"secret", "public"} new escrow key (bcn-escrow keygen)
  send RELAY FROM_SK TO_PK JSON [KIND]         -> gift-wrapped protocol message (KIND 4383) or chat (14)
  spoof RELAY ATTACKER_SK CLAIMED_PK TO_PK JSON -> message whose inner author claims CLAIMED_PK, sealed by the attacker
  tid OFFER NONCE_M NONCE_T                    -> escrow v2 trade id"""
import json, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nostr  # noqa: E402
import bcnp2p  # noqa: E402


def spoof_wrap(attacker_sk, claimed_pk, to_pk, kind, content):
    # a NIP-59 wrap whose rumor names another author: the seal is signed by the attacker,
    # so a correct client must reject it (rumor.pubkey != seal.pubkey)
    import time
    rumor = {"pubkey": claimed_pk, "created_at": int(time.time()), "kind": kind, "tags": [["p", to_pk]], "content": content}
    rumor["id"] = nostr.event_id(rumor)
    seal = nostr.make_event(attacker_sk, 13, nostr.nip44_encrypt(json.dumps(rumor), nostr.conversation_key(attacker_sk, to_pk)))
    eph = nostr.new_secret()
    return nostr.make_event(eph, 1059, nostr.nip44_encrypt(json.dumps(seal), nostr.conversation_key(eph, to_pk)), tags=[["p", to_pk]])


def main(a):
    # "b64:..." arguments are base64 (JSON passed through ssh without quoting trouble)
    import base64
    a = [base64.b64decode(x[4:]).decode() if x.startswith("b64:") else x for x in a]
    cmd = a[0]
    if cmd == "keys":
        sk = nostr.new_secret(); print(json.dumps({"sk": sk, "pk": nostr.pubkey(sk)}))
    elif cmd == "esckeys":
        r = subprocess.run([os.path.join(a[1], "bcn-escrow"), "keygen"], capture_output=True, text=True)
        print(r.stdout.strip().splitlines()[-1])
    elif cmd == "send":
        kind = int(a[5]) if len(a) > 5 else bcnp2p.K_MSG
        n = nostr.publish([a[1]], nostr.gift_wrap(a[2], a[3], kind, a[4], tags=[["p", a[3]]]))
        print("sent" if n else "not accepted")
    elif cmd == "spoof":
        n = nostr.publish([a[1]], spoof_wrap(a[2], a[3], a[4], bcnp2p.K_MSG, a[5]))
        print("sent" if n else "not accepted")
    elif cmd == "tid":
        print(bcnp2p.trade_id_of(a[1], a[2], a[3], "escrow", 2))
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main(sys.argv[1:])
