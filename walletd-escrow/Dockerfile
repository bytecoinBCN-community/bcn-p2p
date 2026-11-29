# bytecoin 3.5.1 walletd with bcn-p2p escrow wallet type + bcn-escrow tool (Ubuntu 24.04)
# Build context: dir with ./bytecoin (patched) and ./lmdb, as in /opt/bcn-port on 166.
FROM ubuntu:24.04 AS build
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
        build-essential cmake libboost-dev libssl-dev libudev-dev \
    && rm -rf /var/lib/apt/lists/*
RUN A=$(gcc -print-multiarch) && mkdir -p /src/openssl/include \
    && ln -s /usr/include/openssl /src/openssl/include/openssl \
    && ln -s /usr/include/$A/openssl/opensslconf.h /src/openssl/include/opensslconf.h \
    && ln -s /usr/lib/$A/libssl.a /src/openssl/libssl.a && ln -s /usr/lib/$A/libcrypto.a /src/openssl/libcrypto.a
COPY lmdb /src/lmdb
COPY bytecoin /src/bytecoin
ARG JOBS=3
WORKDIR /src/bytecoin/build
RUN cmake .. && make -j${JOBS} walletd bcn-escrow && strip ../bin/walletd ../bin/bcn-escrow

FROM bytecoin:3.5.1-noble
COPY --from=build /src/bytecoin/bin/walletd /src/bytecoin/bin/bcn-escrow /usr/local/bin/
