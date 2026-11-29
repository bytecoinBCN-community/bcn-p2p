# -*- coding: utf-8 -*-

# Bytecoin (BCN) for BasicSwap: basicswap-prepare and basicswap-run support.
# bcn-p2p, TEST VERSION. Distributed under the MIT software license.
#
# The release is a small archive with bytecoind and walletd 3.5.1 built with the
# bcn-p2p walletd patches (0001 escrow wallets, 0002 --creation-timestamp for
# imported keys). Stock bcndev walletd 3.5.1 cannot be used: it rescans the whole
# chain for every swap wallet. The build is not GPG-signed yet; prepare checks
# it against a sha256 pinned here (override with BCN_RELEASE_SHA256).

import os
import signal
import subprocess

from basicswap.interface.bcn.chainparams import params
from basicswap.interface.prepare_util import (
    CoinPrepareModule,
    PrepareContext,
    getFileHash,
)

BCN_VERSION = os.getenv("BCN_VERSION", "3.5.1")
BCN_VERSION_TAG = os.getenv("BCN_VERSION_TAG", "-p2")
BCN_RELEASE_BASE_URL = os.getenv(
    "BCN_RELEASE_BASE_URL",
    # Not published yet: set BCN_RELEASE_URL or put the archive into the bin dir.
    f"https://github.com/bytecoinBCN-community/bcn-p2p/releases/download/v{BCN_VERSION}{BCN_VERSION_TAG}",
)
BCN_RELEASE_URL = os.getenv("BCN_RELEASE_URL", "")
# sha256 of the release archives, by file name
# (Linux x86_64 only for now; BasicSwap runs on Windows through WSL or Docker.)
BCN_RELEASE_HASHES = {
    "bytecoin-3.5.1-p2-linux64.tar.gz": "5320503eb37e11f4398564b69eb0a255561d07cd204a0584dff57d4b0931bbf2",
}

BCN_RPC_HOST = os.getenv("BCN_RPC_HOST", "127.0.0.1")
# Own ports, so a bytecoind/walletd already running on 8080/8081/8070 is left alone
BCN_RPC_PORT = int(os.getenv("BCN_RPC_PORT", 38081))
BCN_P2P_PORT = int(os.getenv("BCN_P2P_PORT", 38080))
BCN_WALLET_RPC_PORT = int(os.getenv("BCN_WALLET_RPC_PORT", 38070))
# No BCN wallet was ever derived from a BasicSwap seed before this coin was added,
# so new and restored wallets only need to scan from here (1 Nov 2026 UTC).
DEFAULT_BCN_RESTORE_TIMESTAMP = int(
    os.getenv("DEFAULT_BCN_RESTORE_TIMESTAMP", 1793491200)
)


def bcn_net(chain: str) -> str:
    # BCN has no regtest; BasicSwap regtest runs on BCN --net=test
    return "main" if chain == "mainnet" else "test"


def bytecoindArgs(coin_settings: dict, chain: str) -> list:
    rpchost = coin_settings.get("rpchost", BCN_RPC_HOST)
    args = [
        "--net=" + bcn_net(chain),
        "--data-folder=" + os.path.join(coin_settings["datadir"], "node"),
        "--bytecoind-bind-address={}:{}".format(rpchost, coin_settings["rpcport"]),
        "--p2p-bind-address=0.0.0.0:{}".format(coin_settings.get("p2pport", BCN_P2P_PORT)),
        "--p2p-external-port={}".format(coin_settings.get("p2pport", BCN_P2P_PORT)),
    ]
    if chain == "regtest":
        args[3] = "--p2p-bind-address=127.0.0.1:{}".format(
            coin_settings.get("p2pport", BCN_P2P_PORT)
        )
        args[4] = "--p2p-external-port=0"
    return args


class _BytecoindProcess(subprocess.Popen):
    # basicswap-run stops daemons with SIGINT; bytecoind 3.5.1 ignores it and
    # exits cleanly on SIGTERM.
    def send_signal(self, sig):
        if os.name != "nt" and sig == signal.SIGINT:
            sig = signal.SIGTERM
        super().send_signal(sig)


def startBytecoind(coin_settings: dict, chain: str, daemon_cls):
    """Start bytecoind for basicswap-run. daemon_cls is bin/run.py's Daemon."""
    exe = os.path.join(
        os.path.expanduser(coin_settings["bindir"]),
        "bytecoind" + (".exe" if os.name == "nt" else ""),
    )
    node_dir = os.path.join(os.path.expanduser(coin_settings["datadir"]), "node")
    os.makedirs(node_dir, exist_ok=True)
    log = open(os.path.join(node_dir, "core_stdout.log"), "a")
    proc = _BytecoindProcess(
        [exe] + bytecoindArgs(coin_settings, chain),
        stdin=subprocess.PIPE,
        stdout=log,
        stderr=subprocess.STDOUT,
        cwd=node_dir,
    )
    return daemon_cls(proc, [log], "bytecoind")


class BCNPrepare(CoinPrepareModule):
    def getConfigSegment(self, ctx: PrepareContext) -> dict:
        datadir = os.getenv("BCN_DATA_DIR", os.path.join(ctx.data_dir, self.name))
        return {
            "connection_type": "rpc",
            "manage_daemon": ctx.should_manage_daemon("BCN"),
            "rpchost": BCN_RPC_HOST,
            "rpcport": BCN_RPC_PORT + ctx.port_offset,
            "p2pport": BCN_P2P_PORT + ctx.port_offset,
            # The main swap wallet's walletd; swap wallets get free ports.
            # walletd listens on 127.0.0.1 only; BasicSwap requires the auth fields.
            "walletrpcport": BCN_WALLET_RPC_PORT + ctx.port_offset,
            "walletrpchost": "127.0.0.1",
            "walletrpcuser": "",
            "walletrpcpassword": "",
            "datadir": datadir,
            "bindir": os.path.join(ctx.bin_dir, self.name),
            "blocks_confirmed": 5,  # walletd DEFAULT_CONFIRMATIONS
            "restore_timestamp": DEFAULT_BCN_RESTORE_TIMESTAMP,
            "anonymity": 3,
            "max_swap_wallets": 3,
            "rpctimeout": 60,
            "walletrpctimeout": 300,
            "walletrpctimeoutlong": 600,
            "core_version_no": self.version + self.version_tag,
        }

    def _release_filename(self, ctx: PrepareContext) -> str:
        return f"bytecoin-{self.version}{self.version_tag}-linux64.tar.gz"

    def downloadCore(self, ctx, bin_dir, signing_key_name, extra_opts) -> tuple:
        if "x86_64-linux" not in ctx.bin_arch:
            raise ValueError(f"No Bytecoin build for {ctx.bin_arch} yet (Linux x86_64 only)")
        release_filename = self._release_filename(ctx)
        release_path = os.path.join(bin_dir, release_filename)
        if not os.path.exists(release_path):
            url = BCN_RELEASE_URL or f"{BCN_RELEASE_BASE_URL}/{release_filename}"
            ctx.download_release(url, release_path, extra_opts)
        return release_path, None, None

    def verifyCoreHash(self, ctx, release_path: str, assert_path) -> str:
        name = os.path.basename(release_path)
        expect = os.getenv("BCN_RELEASE_SHA256", "") or BCN_RELEASE_HASHES.get(name, "")
        release_hash = getFileHash(release_path)
        ctx.logger.info(f"{name} hash: {release_hash}")
        if release_hash != expect:
            raise ValueError(f"Bytecoin release {name}: sha256 {release_hash} does not match pinned {expect}")
        ctx.logger.info("Bytecoin release hash matches the pinned hash.")
        return release_hash

    def verifyCoreSignature(self, ctx, gpg, release_path, assert_path, assert_sig_path,
                            signing_key_name, extra_opts) -> None:
        ctx.logger.warning("Bytecoin test build is not GPG-signed; checked by pinned sha256 only.")

    def getExtractBins(self) -> list:
        return ["bytecoind", "walletd"]

    def extractCore(self, ctx, bin_dir, release_path, extra_opts) -> None:
        self.extractCoreByBasename(ctx, bin_dir, release_path, extra_opts)

    def prepareDataDir(self, ctx, settings, chain, extra_opts) -> None:
        core_settings = settings["chainclients"][self.name]
        for sub in ("", "node", "wallets"):
            os.makedirs(os.path.join(core_settings["datadir"], sub), exist_ok=True)

    def startsInitDaemon(self) -> bool:
        # walletd creates the wallet from keys offline; prepare's generic daemon
        # start passes bitcoin-style arguments bytecoind does not accept.
        return False

    def getPostInitWarning(self, ctx: PrepareContext) -> str | None:
        return (
            "NOTE - Bytecoin support is a TEST VERSION (bcn-p2p): not reviewed, "
            "do not use on mainnet with real funds."
        )


prepare_module = BCNPrepare(
    name=params["name"],
    ticker=params["ticker"],
    version=BCN_VERSION,
    version_tag=BCN_VERSION_TAG,
    signers={"bcn-p2p": ()},
)
