#!/bin/bash
# One testnet block about every 2 minutes; 60 blocks at once on a new chain.
ask() { curl -sf -X POST -d "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"$2\",\"params\":{}}" "http://127.0.0.1:$1/json_rpc"; }
until ADDR=$(ask 9371 get_addresses | grep -oE '"[A-Za-z0-9]{90,120}"' | head -1 | tr -d '"') && [ -n "$ADDR" ]; do sleep 5; done
H=$(ask 9081 get_status | grep -oE '"top_block_height": ?[0-9]+' | grep -oE '[0-9]+$')
[ "${H:-0}" -lt 60 ] && /opt/bcn-p2p-test/bin/minerd --wallet-address=$ADDR --bytecoind-address=127.0.0.1:9081 --limit=60 >/dev/null 2>&1
while true; do
    timeout 600 /opt/bcn-p2p-test/bin/minerd --wallet-address=$ADDR --bytecoind-address=127.0.0.1:9081 --limit=1 >/dev/null 2>&1
    sleep 110
done
