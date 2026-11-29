#!/bin/bash
# helpers for the isolated BCN testnet escrow test on 166 (all containers prefixed p2pt-)
set -e
D=/srv/hdd/tests/p2p-escrow
IMG=bytecoin:3.5.1-noble
U=$(id -u):$(id -g)
J="python3 -I $D/rpc.py"
key() { python3 -I -c "import json,sys;print(json.load(open('$D/trade1.json'))[sys.argv[1]])" "$1"; }

node_start() {
  mkdir -p $D/node
  sudo docker run -d --name p2pt-node --network host --user $U -v $D:/data --entrypoint bytecoind $IMG \
    --net=test --data-folder=/data/node --bytecoind-bind-address=127.0.0.1:9081 \
    --p2p-bind-address=127.0.0.1:9080 --p2p-external-port=0
}

# wallet_create NAME IMPORTKEYSHEX
wallet_create() {
  rm -f $D/$1.wallet; mkdir -p $D/wd-$1
  printf '%s\nx\nx\n' "$2" | sudo docker run --rm -i --network host --user $U -v $D:/data --entrypoint walletd $IMG \
    --net=test --wallet-file=/data/$1.wallet --create-wallet --wallet-type=legacy --import-keys \
    --data-folder=/data/wd-$1 2>&1 | grep -v '^$' | tail -2
}

# wallet_run NAME PORT
wallet_run() {
  mkdir -p $D/wd-$1
  sudo docker rm -f p2pt-w-$1 >/dev/null 2>&1 || true
  sudo docker run -d --name p2pt-w-$1 --network host --user $U -v $D:/data --entrypoint sh $IMG -c \
    "printf 'x\n\n' | walletd --net=test --wallet-file=/data/$1.wallet --data-folder=/data/wd-$1 \
    --bytecoind-remote-address=127.0.0.1:9081 --walletd-bind-address=127.0.0.1:$2" >/dev/null
}

wallet_stop() { sudo docker rm -f p2pt-w-$1 >/dev/null 2>&1 || true; }

mine() { # mine N ADDRESS
  sudo docker run --rm --network host --entrypoint minerd $IMG --wallet-address=$2 --bytecoind-address=127.0.0.1:9081 --limit=$1 2>&1 | tail -1
}

height() { $J 9081 get_status | python3 -I -c "import json,sys;print(json.load(sys.stdin)['top_block_height'])"; }

cleanup() { sudo docker rm -f $(sudo docker ps -aq --filter name=p2pt-) 2>/dev/null || true; }
