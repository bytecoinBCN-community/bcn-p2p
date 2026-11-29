#!/bin/bash
# Installs the public BCN P2P TEST stand. Everything listens on 127.0.0.1 only; nginx (nginx.conf here) is added
# separately once the DNS name exists. Own user, CPU and memory limits: the production node and pool come first.
# Testnet only: there are no real coins in any of these wallets.
set -eu
B=/opt/bcn-p2p-test; D=/var/lib/bcn-p2p-test
id bcnp2ptest >/dev/null 2>&1 || useradd --system --home $D --shell /usr/sbin/nologin bcnp2ptest
install -d -o bcnp2ptest -g bcnp2ptest -m 750 $D $D/node $D/wd
chown -R root:root $B; chmod -R go-w $B

unit() { # NAME "COMMAND" CPU% MEM AFTER
cat > /etc/systemd/system/bcn-p2p-test-$1.service <<EOF
[Unit]
Description=BCN P2P test stand: $1
After=network.target $5
[Service]
User=bcnp2ptest
WorkingDirectory=$D
ExecStart=$2
Restart=always
RestartSec=15
TimeoutStopSec=60
CPUQuota=$3
MemoryMax=$4
Nice=10
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
ReadWritePaths=$D
EOF
[ "${6:-}" = local ] && printf 'IPAddressDeny=any\nIPAddressAllow=localhost\n' >> /etc/systemd/system/bcn-p2p-test-$1.service
printf '[Install]\nWantedBy=multi-user.target\n' >> /etc/systemd/system/bcn-p2p-test-$1.service
}
N="bcn-p2p-test-node.service"
unit node   "$B/bin/bytecoind --net=test --data-folder=$D/node --bytecoind-bind-address=127.0.0.1:9081 --p2p-bind-address=127.0.0.1:9080 --p2p-external-port=0" 50% 700M "" local
unit relay  "/usr/bin/python3 -I $B/relay_public.py 7447 $D/relay.json" 40% 400M "" local
unit wallet "$B/wallet.sh" 30% 300M $N local
unit miner  "$B/miner.sh" 25% 600M $N local
unit faucet "/usr/bin/python3 -I $B/faucet.py 7448 9371" 10% 100M bcn-p2p-test-wallet.service local
for i in 1 2 3; do unit arb$i "/usr/bin/python3 -I $B/bcnp2p.py -d $D/arb$i sync --watch 10" 20% 100M bcn-p2p-test-relay.service local; done
systemctl daemon-reload

run() { runuser -u bcnp2ptest -- "$@"; }
if [ ! -f $D/miner.wallet ]; then
    mn=$(run $B/bin/walletd --create-mnemonic | tail -1)
    printf '%s\n\nx\nx\n' "$mn" | run $B/bin/walletd --net=test --wallet-file=$D/miner.wallet --create-wallet --data-folder=$D/wd >/dev/null
fi
systemctl enable --now bcn-p2p-test-node bcn-p2p-test-relay
for i in $(seq 60); do curl -sf -o /dev/null -X POST -d '{"jsonrpc":"2.0","id":1,"method":"get_status","params":{}}' http://127.0.0.1:9081/json_rpc && break; sleep 2; done
systemctl enable --now bcn-p2p-test-wallet
for i in 1 2 3; do
    [ -f $D/arb$i/config.json ] || run python3 -I $B/bcnp2p.py -d $D/arb$i init --name test-arb$i --relay ws://127.0.0.1:7447 \
        --walletd http://127.0.0.1:9371 --node 127.0.0.1:9081 --bin $B/bin --arbiters $D/arbiters.json >/dev/null
done
python3 -I - <<'EOF'
import json, subprocess
out = []
for i in (1, 2, 3):
    r = subprocess.run(["runuser", "-u", "bcnp2ptest", "--", "python3", "-I", "/opt/bcn-p2p-test/bcnp2p.py", "-d", "/var/lib/bcn-p2p-test/arb%d" % i, "whoami"],
                       capture_output=True, text=True, check=True)
    w = json.loads(r.stdout.strip().splitlines()[-1])
    out.append({"name": w["name"], "nostr": w["nostr"], "escrow": w["escrow"]})
json.dump(out, open("/var/lib/bcn-p2p-test/arbiters.json", "w"), indent=1)
EOF
chown bcnp2ptest:bcnp2ptest $D/arbiters.json
systemctl enable --now bcn-p2p-test-miner bcn-p2p-test-faucet bcn-p2p-test-arb1 bcn-p2p-test-arb2 bcn-p2p-test-arb3
sleep 5
systemctl list-units 'bcn-p2p-test-*' --no-legend --plain | awk '{print $1, $3, $4}'
cat $D/arbiters.json
