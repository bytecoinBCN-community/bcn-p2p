#!/bin/bash
# Miner and faucet wallet of the test stand (testnet coins only; password "x").
D=/var/lib/bcn-p2p-test
printf 'x\n\n' | exec /opt/bcn-p2p-test/bin/walletd --net=test --wallet-file=$D/miner.wallet --data-folder=$D/wd \
    --bytecoind-remote-address=127.0.0.1:9081 --walletd-bind-address=127.0.0.1:9371
