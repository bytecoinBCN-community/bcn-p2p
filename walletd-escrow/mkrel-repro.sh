#!/bin/sh
# Release archive from the reproducible build (Dockerfile.repro), then the full swap suite with these binaries.
set -e
W=/srv/hdd/tests/repro2-20261202; O=$W/rel; rm -rf $O; mkdir -p $O/bytecoin-3.5.1-p2
cp $W/out1/bytecoind $W/out1/walletd $O/bytecoin-3.5.1-p2/
cd $O && touch -d '2026-12-01 00:00Z' bytecoin-3.5.1-p2 bytecoin-3.5.1-p2/*
tar --sort=name --mtime='2026-12-01 00:00Z' --owner=0 --group=0 --numeric-owner --mode=u+rwX,go+rX,go-w -cf - bytecoin-3.5.1-p2 | gzip -n -9 > bytecoin-3.5.1-p2-linux64.tar.gz
sha256sum bytecoin-3.5.1-p2-linux64.tar.gz
tar -tzvf bytecoin-3.5.1-p2-linux64.tar.gz
echo archive-done