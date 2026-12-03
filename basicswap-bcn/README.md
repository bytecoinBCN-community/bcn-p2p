# Bytecoin (BCN) for BasicSwap — TEST VERSION

Adds BCN as a coin without scripts to [BasicSwap](https://github.com/basicswap/basicswap) (MIT), so BCN can be
swapped trustlessly for BTC/LTC with adaptor signatures — mode A of the BCN P2P exchange (`../SPEC.md`).
Base: BasicSwap v0.19.2 (10.11.2026). Not reviewed, not for mainnet.

## How

BCN is CryptoNote like Monero: ed25519 keys, address = spend key + view key. So `BCNInterface` subclasses
`XMRInterface` and inherits the key sums, the DLEAG proof (ed25519 ↔ secp256k1) and the address encoding
(prefix 6 = BCN legacy address). Rewritten for Bytecoin 3.5.1:

| Monero (inherited code expects) | BCN |
| --- | --- |
| monerod | bytecoind JSON-RPC (`get_status`, `get_raw_transaction`, `get_block_header`, `send_transaction`) |
| monero-wallet-rpc, many wallets per process | `walletd.py`: one walletd process per wallet (main, lock watcher, lock spender) |
| `generate_from_keys` + `restore_height` | `walletd --wallet-type=legacy --import-keys` + `--creation-timestamp` = time of that block − 1 day (needs walletd with `../walletd-escrow/0002` patch) |
| `sweep_all` with `do_not_relay` | `create_transaction` with `subtract_fee_from_amount`, not sent |
| pending outgoing txs in the wallet | sent lock txids kept in `sent_lock_txs.json` (walletd does not list them) |
| subaddresses | none: the main address is reused (stays recoverable from the BasicSwap seed) |

Files:
- `basicswap/interface/bcn/` — `chainparams.py`, `walletd.py`, `bcn.py` (the interface), `core.py`
  (basicswap-prepare / basicswap-run support).
- `basicswap/static/images/coins/Bytecoin*.png` — coin icons (100 and 20 px).
- `basicswap/interface/bcn/markets.py`, `basicswap/templates/bcn_market.html`,
  `basicswap/static/js/pages/bcn-market.js` — BCN market panel and price source (see below).
- `register_bcn.py REPO` — install: copies the two folders above into a BasicSwap checkout and patches it.
  Idempotent. Patches: `Coins.BCN = 19`, scriptless and Monero-like (`xmr_based_coins`: keys from the seed,
  one main address), `createInterface`, chain poll thread, stop of walletd in `finalise()`; prepare
  (`--withcoins=bytecoin`), run (starts bytecoind); web UI (wallet page, coin lists, RPC page, notifications).
- `tests/test_bcn.py` — swap tests in BasicSwap's own harness; copy to `tests/basicswap/extended/`.

## Install

```
python3 register_bcn.py /path/to/basicswap
basicswap-prepare --withcoins=bytecoin            # or --addcoin=bytecoin for an existing install
basicswap-run
```

- **Release.** prepare downloads `bytecoin-3.5.1-p2-linux64.tar.gz` (bytecoind + walletd built with the
  `../walletd-escrow` patches 0001 and 0002) and checks it against the sha256 pinned in `core.py`. It is not
  GPG-signed and not published yet. Until it is, use one of:
  - `BCN_RELEASE_URL=file:///path/to/archive`;
  - put the archive into `<bindir>/bytecoin/`.

  Linux x86_64 only; on Windows BasicSwap runs through WSL or Docker.
- **Ports.** bytecoind uses 38081 (RPC) and 38080 (P2P); the main walletd uses 38070. A node or wallet you
  already run on 8080/8081/8070 is left alone. `BCN_RPC_PORT`, `BCN_P2P_PORT`, `BCN_WALLET_RPC_PORT` change them.
  To use an existing bytecoind, set `manage_daemon: false` and `rpcport` in `basicswap.json`.
- **First sync.** The wallet is created from the BasicSwap seed without a node (walletd imports the keys
  offline). It syncs from 1 Nov 2026 (`restore_timestamp`): no BCN wallet was derived from a BasicSwap seed
  before that.
- **Shutdown.** basicswap-run stops bytecoind with SIGTERM: bytecoind 3.5.1 ignores the SIGINT it sends to
  other daemons.

walletd processes belong to `BCNInterface`. They stop on BasicSwap shutdown and on Python exit. A walletd is
never started on a port that is already taken: the stale process would answer with another wallet.

## Test 2026-11-22 — `test_bcn_iface.py`, isolated BCN testnet on 166 — ALL OK

Coin B side of a swap without the rest of BasicSwap: walletd address == BasicSwap `encode_address` ·
key sums and DLEAG · lock tx sent, second call returns it (no double send) · `findTxB` through a view-only legacy
wallet created from the restore height sees the lock, flags a wrong amount · spend tx built with the summed key,
published, coins back minus fee · second spend finds the existing one · fee estimate, max lock amount, wallet info.

## Test 2026-11-22 — `tests/test_bcn.py`, full swaps in BasicSwap's harness on 166

Built like `tests/basicswap/extended/test_wow.py`: three BasicSwap clients with Particl + Bitcoin regtest
nodes, plus one isolated BCN `--net=test` bytecoind shared by all clients (each client has its own walletd).
BCN main wallets come from the BasicSwap seed. Blocks: BTC ~1/s, BCN ~1 per 2 s, mined in their own thread.

```
BCN_BINDIR=<bytecoind, minerd, walletd with 0002> TEST_DIR=/dev/shm/bsxbcn \
  pytest -v -s tests/basicswap/extended/test_bcn.py
```

| Test | Path |
| --- | --- |
| test_01_ads_btc_bcn | BTC → BCN, success |
| test_02_ads_bcn_btc | BCN → BTC (reverse bid), success |
| test_03_ads_btc_bcn_both_refund | invalid BCN lock: both sides refunded, BCN lock recovered with the summed key |
| test_04_ads_bcn_btc_both_refund | the same, reverse bid |
| test_05_ads_btc_bcn_swipe_refund | follower stops after coin A lock, leader does not spend the refund: follower swipes it |
| test_06_ads_bcn_btc_swipe_refund | the same, reverse bid |

Result: **6 passed in 11 min 9 s** (`rc=0`); no walletd/bytecoind left running afterwards.
Again after the install/UI changes to `bcn.py`: **6 passed in 10 min 41 s**; after wallet encryption:
**6 passed in 10 min 49 s**; after the market/price changes: **6 passed in 11 min 9 s**.
The states each side went through match BasicSwap's sequence diagrams (`compare_bid_states`).

Found on the way:
- A walletd left from an earlier run kept the main wallet port. The new walletd could not bind,
  but the old one answered, so BasicSwap talked to a wrong wallet ("Wallet main address mismatch!").
  Fixed: port check, stop in `finalise()` and at exit.
- Mining BCN inside `coins_loop` slowed Bitcoin to 1 block per 4 s, so the swipe tests timed out → own thread.
- Both-refund with a 20-block lock is a race at these block rates: the refund can confirm before the BCN lock is
  seen. The BCN lock was still recovered, only a bid state was skipped. The tests use 32 (the helper's default).

## Test 2026-11-22 — install and web UI, regtest on 166

Clean data dir in RAM, BCN release from a local `file://` URL:
- `basicswap-prepare --regtest --withcoins=bytecoin`: release downloaded, sha256 matches the pin, bytecoind and
  walletd extracted, settings written, the BCN main wallet created from the seed without a node.
- `basicswap-run` started bytecoind, BasicSwap saw the node (version 3050100); 20 blocks mined to the
  main address.
- Web UI, checked in the browser:
  - Wallets page: Bytecoin card with icon, balance and pending amount, "Full Node".
  - Wallet page: main address with QR, heights, "Estimate BCN Fee" (12.5 BCN → fee 0.0116 BCN, 1 tx),
    history with confirmations.
  - New offer: Bytecoin in both coin lists; a BCN → PART offer (100 BCN for 1 PART) went through
    Trade → Terms → Review (swap type Adaptor Sig, BCN fee rate from `get_status`) and was published.
  - RPC page: "Bytecoin" (bytecoind) and "Bytecoin Wallet" (walletd), `get_status` answered.
- Stop with Ctrl+C: nothing left running. A second full run from scratch gave the same result.

Screenshots: `screenshots/wallet-bcn.jpg`, `screenshots/offer-published.jpg`.

Found on the way:
- bytecoind ignored basicswap-run's SIGINT and kept the RPC port, so the next start failed (code 102) and
  talked to the old node → SIGTERM.
- Wallet history showed "0 Confirmations": the UI reads monero-wallet-rpc fields → `confirmations` and a
  positive `amount` with type in/out.
- Testnet only: after a restart the short `--net=test` chain started again from block 1. Not seen with real
  chains; worth checking on a longer testnet.

## Wallet encryption

All BCN wallet files use the BasicSwap password: the main wallet and the swap wallet caches.
- **Changing it.** walletd re-encrypts a file only offline (`--set-password`, stdin: old, new, new), so
  `changeWalletPassword` stops the walletd processes and re-encrypts every file.
  - A swap cache that does not take the change is deleted: it is re-created from the swap keys when needed.
  - The same happens when a swap cache turns up with another password.
- **Wrong password.** walletd exits with code 207 ("Wallet file invalid or wrong password"); the interface
  raises an "invalid password" error, as BasicSwap expects from Monero.
- **XMR-like behaviour:**
  - setting the first password leaves the wallet locked;
  - `lockWallet` stops all walletd processes;
  - `getWalletInfo` reports encrypted/locked;
  - `isWalletEncrypted` = the wallet does not open without a password.
- **Encrypted Particl, unencrypted BCN wallet** (created earlier, or a change that stopped partway):
  `unlockWallet(..., encrypt_if_unencrypted=True)` gives it the password.
- **prepare** with `WALLET_ENCRYPTION_PWD` encrypts the BCN wallet right after creating it.

### Test 2026-11-22 — `test_bcn_pw.py` (BCN testnet) — ALL OK

| Step | Checked |
| --- | --- |
| 1 | an unencrypted wallet plus a swap watcher cache |
| 2 | first password: the wallet is locked, `isWalletEncrypted` = yes, `getWalletInfo` shows locked, it does not open |
| 3 | unlock: same address, balance, the swap cache opens with the new password |
| 4 | change pw1 → pw2; a wrong old password is refused and pw2 still works |
| 5 | a wrong password on unlock gives an "invalid password" error |
| 6 | password removed, then `encrypt_if_unencrypted` sets it again |
| 7 | a swap cache with another password is re-created and still finds the lock |
| 8 | lock leaves no walletd running |

### Test 2026-11-22 — encrypted BasicSwap, regtest on 166

1. `WALLET_ENCRYPTION_PWD=… basicswap-prepare --withcoins=bytecoin`: the BCN wallet file is encrypted
   (it does not open without the password and opens with it).
2. `basicswap-run` starts locked; the BCN wallet stays closed.
3. Web UI unlock: a wrong password is refused; the right one unlocks Particl and BCN (address, "Locked: False").
4. 20 blocks mined, then the password was changed in the UI ("Change/Set Password").
   - The BCN wallet works and shows the balance.
   - On disk the old password no longer opens the file, the new one does.
5. Restart, unlock with the new password through `/json/unlock`: BCN is encrypted and unlocked, same address.

## BCN market and price

BCN trades thinly. In Nov 2026 only HitBTC lists it (BCN/USDT, BCN/BTC, BCN/ETH), with days between trades
and prices up to ~50% apart between pairs. CoinGecko has an aggregate price ($0.0000445, 24h volume $0.10) but
lists no exchange, and updates it only every 1–2 hours. One number hides all of that, so there are two parts:

**1. BCN Market panel** (wallet page of BCN; `interface/bcn/markets.py`, `templates/bcn_market.html`,
`static/js/pages/bcn-market.js`, data from `POST /json/bcnmarkets`, cached 5 min):
- **Reference price in USDT**, from markets that traded in the last 7 days, weighted by 7-day USDT volume:
  - 3 or more such markets: weighted median, so one outlier market does not move it;
  - 1 or 2: weighted average;
  - none: median of last prices, marked *indicative*.
- **Every pair:** last price in its own quote; price, bid and ask converted to USDT (BTC/ETH via HitBTC's
  BTCUSDT/ETHUSDT); spread; volume 24 h and 7 d; time of the last trade; deviation from the reference.
- **CoinGecko row**, with its update time and deviation.
- **Warnings**, one line per market:
  - price ≥ 10% from the reference (≥ 25% red);
  - bid/ask spread ≥ 10%;
  - no trades in 7 days;
  - no trades in 24 h anywhere;
  - CoinGecko off the exchange reference.
- **Converter:** BCN amount → USDT at the reference and at each market's price.
- **Chart, 30 days:**
  - CoinGecko line;
  - daily closes of each pair in USDT, as points only (days without trades have no candle);
  - the reference as a dashed line.
- Fetched through BasicSwap's `readURL`, so through Tor when BasicSwap uses Tor.
- Updated every 5 min; the Refresh button forces it, at most every 30 s.

**2. BasicSwap's own price system:**
- `rate_ids`: CoinGecko `bytecoin`, plus a new rate source **"BCN markets (HitBTC)"** (`bcn-markets`) at the
  end of the source list. BasicSwap drops CoinGecko prices older than 15 min, which is most of the time for
  BCN; then it falls back to the exchange reference.
- So the offers-page price card, its chart and the MARKET +/- column of the order book have a BCN price.
  The new source can be switched off in Settings like the others.
- UI fixes:
  - the chart's price axis showed "$0" for prices below $0.0005: now 3 significant digits;
  - the BTC line of the card (0.00000000 at 8 decimals) is hidden for BCN.

Checked on 166 (regtest instance, live mainnet market data, 22.11.2026):
- Panel: reference 0.0000362 USDT (2 markets with trades this week); BCN/BTC +22.6%, BCN/USDT −17.4%,
  BCN/ETH +512% (idle 32 days), CoinGecko +22.9%; 7-day volume $23.23, 24-hour volume $0.
- Offers page: BCN card $0.00003619, chart axis readable.

Screenshots: `screenshots/market-panel.jpg`, `screenshots/market-chart.jpg`, `screenshots/offers-price-card.jpg`.

Limits:
- Only HitBTC as an exchange source: no other public API listed BCN when checked (Gate, TradeOgre, NonKYC,
  MEXC, CoinEx, CoinPaprika).
- USDT is taken as USD.
- The panel and its texts are in English, like the rest of the BasicSwap UI.

## Serving the test env to apps — `tests/test_bcn_serve.py` (23.11.2026)

Same setup as `test_bcn.py`, but it keeps running: clients 0 and 1 serve the JSON API on 127.0.0.1:1800 and :1801.
Stop it by touching `$TEST_DIR/stop`, or wait `BCN_SERVE_MINUTES`. The BCN P2P app's swap test (`../gui/swap_test.ps1`)
drives both clients from Windows through an ssh tunnel.

Found with it: stock BasicSwap could not swap BCN for BTC at market price, see the next section.

## Rate precision — `rate_precision.py`, `0001-rate-precision.patch` (23.11.2026)

**Problem.** Offers and bids carry `amount_from` and `amount_to` on the wire. Each node derives `rate` locally: an integer
in units of coin_to per whole coin_from. BCN is worth ~6.6e-10 BTC (Nov 2026), less than 1 satoshi, so that rate is 0.
`validateBidAmount` then refused every bid on such an offer ("Bid rate must be greater than zero"), and compared rates
rounded to whole satoshi. Selling BCN for BTC at market was impossible; buying BCN for BTC worked (rate in BCN per BTC).

**Fix (local, no message or protocol change; other nodes are unaffected):**
- **Checks by amounts.** `validateBidAmount` gets the bid's `amount_to` and checks it against the offer's own amounts by
  cross multiplication: `|bid_to·offer_from − offer_to·bid_amount| ≤ max(0.01%, one unit of coin_to)`. That is the same
  tolerance as `ratesMatch`. All five callers pass `amount_to`. Without it, the old rate check runs.
- **Partial bids.** `amount_to` is proportional to the offer's amounts, no longer computed from the rounded rate.
- **No more adjusting toward the rounded rate.** It would move an exact `amount_to` away again: about 0.4% at ~100 litoshi per BCN.
- **JSON API.** `/json/offers` shows the offer's own `amount_to` (it showed 0 for such offers).

**Files.**
- `rate_precision.py REPO` applies it; `register_bcn.py` runs it.
- `0001-rate-precision.patch` is the same change as a `git diff` against BasicSwap `d9313b2` (v0.19.2), for upstream.
  2 files, +36/−11.

**Tests 23.11.2026:**
- `test_07_ads_bcn_btc_market_price`: 2 500 000 BCN for 0.0017 BTC, offer rate 0 — swap completed.
- `test_08_ads_bcn_btc_market_price_partial`: half of 5 000 000 BCN / 0.0034 BTC — completed.
- BasicSwap's own unit tests on the patched code (`test_other`, `test_multibid`, `test_bidplanner`, `test_batch_lock`,
  `test_offer_tracking`): 289 passed.

## Mainnet preparation (02.12.2026)

- **Confirmations.** On mainnet a coin B (BCN) lock counts after at least 20 confirmations (`MAINNET_MIN_CONFIRMATIONS`;
  prepare writes 20, `bcn.py` raises a lower setting): few miners, and a short reorg happened on 13.11.2026.
- **Withdrawals to Amethyst addresses.** `isValidAddress` accepts legacy (prefix 6, swap wallets) and, on mainnet,
  Amethyst addresses (prefix 572238, "bcnZ…", what BCN Wallet creates). Before, a user could not withdraw to them.
- **Cap.** Mainnet offers at most 20 000 BCN (`BCN_MAINNET_MAX_BCN`, 0 = no cap), as swaps in the BCN P2P app (community test from 02.12.2026: 20 000 BCN per swap, 20 swaps a day).
- **Remote node.** `BCN_REMOTE_NODE=https://node.bytecoin.community:443` at prepare: no own bytecoind (≈ 40 GB). The swap
  wallets then see the chain through that node, so it must be trusted (own node, or the community node for small sums).
- **Reproducible release.** `../walletd-escrow/Dockerfile.repro` pins the Ubuntu 24.04 image by digest and every package
  to the Ubuntu snapshot of 2026-12-01; two no-cache builds gave identical bytecoind, walletd, bcn-escrow and minerd.
  `../walletd-escrow/mkrel-repro.sh` packs them with fixed times, owners and modes:
  `bytecoin-3.5.1-p2-linux64.tar.gz` sha256 `1a699ad92d85db6c07eb766077c4b1ddd5ff494afb1b721eaffc48d674c62afc`
  (pinned in `core.py`; the same under umask 022 and 077). The earlier test archive (`5320503e…`) could not be rebuilt
  from the recipe: its build pulled whatever package versions were current.
- **Patch 0002 fixed.** The published patch had LF line endings where `WalletLegacy.cpp` has CRLF and did not apply to a
  clean tree; regenerated from the tree (`../walletd-escrow/0002-…patch`, old copy `.bak-lf`).
- Tests 02.12.2026 on 166: mainnet checks (`bcn_mainnet_check.py`: confirmations, remote node over HTTPS, both address
  kinds, cap) ALL OK; full swap suite `test_bcn.py` **8 passed** (15 min), and again **8 passed** (16 min) with the
  reproducible binaries (`BCN_BINDIR` = the Dockerfile.repro output).

## BCN ↔ LTC (02.12.2026)

`tests/test_bcn_ltc.py` (copy next to `test_bcn.py`): the six adaptor-signature paths with Litecoin regtest as coin A —
success both ways, both refunded both ways, swipe both ways — **6 passed**, and the inherited BTC tests again (14 passed,
33 min). The first run timed out in 3 tests although both sides completed seconds later: the side that finishes second
waits for 10 BCN blocks; the LTC class now waits longer (`extra_wait_time`, own success path).

## Native Windows (02.12.2026, Hyper-V VM, Windows 11)

BasicSwap 0.19.2 + this module ran on Windows without WSL/Docker, mainnet, BCN through the community node, LTC light
(Electrum): both synced, Particl syncing. What it took, i.e. what a Windows package must bring:
- **Python 3.13** (python.org, signed by the PSF).
- **coincurve** of BasicSwap (`basicswap_v0.4`, with libsecp256k1 extensions) has no Windows wheel and compiles only with
  MSVC (Visual Studio Build Tools, ≈ 6 GB). Built once: `coincurve-21.0.4-cp313-cp313-win_amd64.whl`
  sha256 `0ce006e5592fdd14300ec143d9c2e81ec9111d8142d485538ed60c454fd3584c` — a package ships this, users need no compiler.
- **GnuPG** (gnupg.org `gnupg-w32`, signed by g10 Code): prepare checks the Particl and Litecoin releases with `gpg`.
- **BCN binaries for Windows**: `core.py` now takes `bytecoin-3.5.1-p2-win64.zip` (bytecoind.exe + walletd.exe) on
  win64 — the test build of 22.11.2026 (sha256 `c7e73959…82b8`), not yet reproducible like the Linux one.
- **SIGHUP**: `basicswap/bin/run.py` registered it unconditionally, so basicswap-run stopped at start on Windows
  (AttributeError) — a BasicSwap bug, fixed by `windows_compat.py` (upstream report needs the user's OK).
- **Certificates**: Python does not fetch missing Windows root certificates; downloads from GitHub failed until the sites
  were opened once with PowerShell, and the price sources (CoinGecko, Kraken, …) failed. Fix, checked in the VM:
  `pip install certifi` and start BasicSwap with `SSL_CERT_FILE=<venv>\Lib\site-packages\certifi\cacert.pem`
  (no code change); CoinGecko answered 200 with it, `CERTIFICATE_VERIFY_FAILED` without. A package ships certifi and
  sets the variable in its start script.
- **bytecoin 3.5.1-p3 win64** (reproducible, sha256 `7b3eece6…8dd0`) ran in the VM: bytecoind.exe synced 18 569 blocks in
  2 min from 2 peers; walletd.exe created an amethyst wallet and an escrow wallet (keys from bcn-escrow.exe keygen) and
  both followed the community node to the top block. Candidate to replace the p2 test build above.
- Prepare could not stop `particld.exe` in time (120 s) — no process left behind, but to be looked at.

## First mainnet swap attempt, 02.12.2026 (166 ↔ Windows VM, Nostr only, Particl unsynced on both)

0.01 LTC (VM, offer) ↔ 500 BCN (166, bid), `lockhrs=3`. Offer, bid (multi-part), accept and the key/signature exchange
all went over our relay; the VM locked the LTC (`530f79c5…0e80`). Then 166 refused to lock the BCN:
`refund timelock too close: 10675 < 10800`. BasicSwap sends coin B only while the coin A refund timelock has at least
`max(sc_lock_release_min_margin, sc_lock_spend_min_margin)` (1 h) + the confirm allowance of coin B left; with 20 BCN
confirmations that is 3 h, so a 3 h lock can never pass with BCN as coin B. The LTC goes back to the VM through the
refund path after the timelock (both nodes keep running). **Use at least 6 h (default 24 h) for BCN offers**; to do:
refuse or warn at offer time when the lock is shorter than the coin B margin.

## First mainnet swap, 02.12.2026: completed

Same setup, `lockhrs=24`: offer 0.01 LTC (VM) ↔ 500 BCN (166) over Nostr only, Particl unsynced (0 blocks in the VM).
LTC locked 14:44, BCN locked `c2d65044…e703` (166, 12:44 UTC), 20 BCN confirmations, LTC redeemed by 166, BCN redeemed
by the VM: both sides "Completed" ≈ 1 h 30 min after the bid. The VM received 499.99842 BCN (500 minus the BCN fee),
166 received the 0.01 LTC. So a BasicSwap node needs particld running, not synced, to swap BCN over Nostr.

## Windows package (winpkg/, 02.12.2026)

`winpkg/build-pkg.ps1` makes a portable `BasicSwap-BCN-<ver>-win64.zip` (≈ 45 MB): Python 3.13 with BasicSwap 0.19.2 +
this module + coincurve/certifi/python-gnupg, GnuPG (portable), bytecoin-3.5.1-p3-win64.zip, and `Prepare.cmd` /
`Start.cmd` / `env.cmd` (data in `%LOCALAPPDATA%\BasicSwap-BCN`, BCN via the community node, BTC and LTC light,
Nostr relay `wss://p2p.bytecoin.community/relay`, `SSL_CERT_FILE` = certifi). Checked from a clean folder in the VM:
prepare downloaded Bitcoin Core 31.1 (signature checked), took Particl/Litecoin, matched the p3 pin, added Nostr; Start
brought BTC, LTC and BCN to 100 % and the relay connected; no certificate errors.

## PC ↔ VM test with the single archive, 03.12.2026

Two swaps at once between this PC and the VM (both from the BCN P2P 0.1.1 archive, data in `%LOCALAPPDATA%`):
- Both stopped right after the LTC locks: `walletd ... exited (code 3)`, "basic_string: construction from null". The
  swap wallet's data folder `<99-char address>.wd` plus walletd's `wallet_cache\<64 hex>-view-only\...` passed Windows'
  MAX_PATH (the 02.12 swap worked from the short `C:\bsx\data`). Fix in `walletd.py`: on Windows a long data folder
  becomes `wallets\wd\<sha256(name)[:16]>`. Recovery without losing anything: new module, clean restart (web shutdown),
  then on the bid page "edit" state back to 9 (Script coin locked): BasicSwap re-queued the BCN lock and went on.
- particld doing its initial sync answered RPC too slowly ("timed out, method: getwalletinfo") and the offer failed.
  The package now sets `connect=0`, `listen=0`, `dnsseed=0` for Particl and disables SMSG (Nostr only).
- BasicSwap needs MORE than 0.001 LTC/BTC (`min_amount` 100000 units); the app now says it before asking.
- BCN withdraw over the API needs `sweepall` (not `subfee`).

## Not done yet

- Propose `0001-rate-precision.patch` to BasicSwap (needs the user's OK; it publishes code under the project's name).
- More market sources when BCN is listed elsewhere; P2P deals from the BCN P2P app as a source.
- Publish the release archive (GitHub release of the community org) and sign it.
- Windows: no bytecoind.exe with the patches in the archive yet (BasicSwap itself needs WSL or Docker there).
- Settings page: no BCN-specific options (remote node list, as Monero has).
- BCN wallets are test-only: no review, no mainnet run.
