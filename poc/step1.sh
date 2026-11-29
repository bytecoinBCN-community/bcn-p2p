#!/bin/bash
# step 1: escrow keys, isolated testnet node, wallets created from keys
cd /srv/hdd/tests/p2p-escrow; source ./lib.sh
cleanup
rm -rf node wd-* *.wallet
python3 -I escrow.py > trade1.json
grep -E 'single_party|escrow_spend_pub' trade1.json
python3 -I -c "import json;d=json.load(open('trade1.json'));print('same key for all 3 two-party combos:', len({d['release_buyer_plus_seller'],d['dispute_arbitrator_plus_seller'],d['dispute_arbitrator_plus_buyer']})==1)"
node_start >/dev/null
for i in $(seq 30); do sleep 2; h=$(height 2>/dev/null) && break; done
echo "testnet height: $h"
for w in miner seller buyer; do echo "== $w"; wallet_create $w "$(key wallet_$w)"; done
echo "== escrow view-only (spend secret = 0)"; wallet_create escrow_view "$(key view_only)"
echo "== partial key check: walletd must reject a wrong spend secret for the escrow pub"
python3 -I - <<'EOF' > bad.keys
import json; d=json.load(open('trade1.json')); s=d['release_buyer_plus_seller']
bad=s[:128]+('%064x'%0)[:0]+ (int.from_bytes(bytes.fromhex(s[128:192]),'little')+1).to_bytes(32,'little').hex()+s[192:]
print(bad)
EOF
wallet_create escrow_bad "$(cat bad.keys)" || true
