#!/bin/bash
# Installs the MAIN-network arbitrator of the first trial (small sums: at most 50 000 BCN per trade and 50 trades
# in 24 hours, checked in bcnp2p.py). It holds no coins and runs no wallet: only its keys, the local relay of the
# stand (ws://127.0.0.1:7447) and the main node on 127.0.0.1:8081 (for the clock). Keys stay in /var/lib/bcn-p2p-main.
# Run as root with bcnp2p.py and nostr.py next to this script. Prints the arbitrator's public keys (main-arbiters.json).
set -eu
S=$(cd "$(dirname "$0")" && pwd)
B=/opt/bcn-p2p-main; D=/var/lib/bcn-p2p-main; U=bcnp2pmain
id $U >/dev/null 2>&1 || useradd --system --home $D --shell /usr/sbin/nologin $U
install -d -o root -g root -m 755 $B $B/bin
install -o root -g root -m 644 "$S/bcnp2p.py" "$S/nostr.py" $B/
install -o root -g root -m 755 /opt/bcn-p2p-test/bin/bcn-escrow $B/bin/
install -d -o $U -g $U -m 700 $D
run() { runuser -u $U -- "$@"; }
if [ ! -f $D/arb/config.json ]; then
    run python3 -I $B/bcnp2p.py -d $D/arb init --name bcn-main-arb1 --net main --relay ws://127.0.0.1:7447 \
        --walletd http://127.0.0.1:1 --node 127.0.0.1:8081 --bin $B/bin --arbiters $D/arbiters.json >/dev/null
fi
run python3 -I - <<'EOF'
import json, subprocess
w = json.loads(subprocess.run(["python3", "-I", "/opt/bcn-p2p-main/bcnp2p.py", "-d", "/var/lib/bcn-p2p-main/arb", "whoami"],
                              capture_output=True, text=True, check=True).stdout)
json.dump([{"name": w["name"], "nostr": w["nostr"], "escrow": w["escrow"]}], open("/var/lib/bcn-p2p-main/arbiters.json", "w"), indent=1)
EOF
chmod 600 $D/arb/config.json
cat > /etc/systemd/system/bcn-p2p-main-arb.service <<EOF
[Unit]
Description=BCN P2P main network: arbitrator (trial, small sums)
After=network.target bcn-p2p-test-relay.service
[Service]
User=$U
WorkingDirectory=$D
ExecStart=/usr/bin/python3 -I $B/bcnp2p.py -d $D/arb sync --watch 10
Restart=always
RestartSec=15
TimeoutStopSec=60
CPUQuota=20%
MemoryMax=100M
Nice=10
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
ReadWritePaths=$D
IPAddressDeny=any
IPAddressAllow=localhost
[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl enable --now bcn-p2p-main-arb
cat $D/arbiters.json
