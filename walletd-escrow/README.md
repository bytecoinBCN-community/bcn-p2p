# walletd escrow core (bcn-p2p)

Patch for bytecoin 3.5.1 (base: `/opt/bcn-port/bytecoin` on 166, commit 15aa563 "Build on Ubuntu 24.04").
Replaces the PoC env-var hack (`poc/patch_walletd.py`). **Test version — not reviewed by a cryptographer.**

## What it adds

1. **`walletd --create-wallet --wallet-type=escrow --import-keys`** — Amethyst wallet from split escrow keys, no mnemonic.
   - 128 hex `view_seed ‖ s` → full escrow wallet (can spend). Stored as `view_seed` + `escrow_spend_key`.
   - 256 hex `view_seed ‖ sH ‖ proof(c ‖ r)` → view-only. The proof is checked; the file uses the
     standard view-only layout, so **stock walletd 3.5.1 opens it** (tested).
2. **`bcn-escrow`** — stateless CLI, one JSON object per command:
   `keygen`, `share`, `sum-secrets`, `sum-points`, `address`, `new-view-seed`,
   `proof-nonce`, `proof-check-commit`, `proof-challenge`, `proof-respond`, `proof-combine`,
   `import-full`, `import-view`. See `bcn-escrow --help`.

Share: `k_XY = keccak_scalar("bcn-p2p-escrow-share-v1" ‖ trade_id ‖ x·Y)`. Escrow `s = Σ k_XY`, `sH = Σ k_XY·H`.
Joint proof of `sH` (Schnorr, same equation as `crypto::check_proof_H`): each signer i commits to
`R_i = k_i·H` (keccak commit first, then reveal), `c = Hs(sH ‖ ΣR_i)`, `r_i = k_i − c·x_i`, `r = Σ r_i`.
With S and B signing: `x_S = k_SB + k_SA`, `x_B = k_BA` — the arbitrator does not need to be online.

3. **`0002`: legacy `--import-keys` honours `--creation-timestamp`** (one line in `WalletLegacy.cpp`).
   Stock 3.5.1 set the oldest timestamp to 0 for imported keys ("Alas, will scan entire blockchain"); with a
   timestamp it even failed to create the file ("records do not match"). Needed for atomic swaps via BasicSwap,
   where every swap opens a fresh imported legacy wallet.

**Callers must pass `--creation-timestamp`.** Without it any imported wallet (legacy or escrow) syncs from genesis.
`cli/bcnp2p.py` and `gui/src/Engine.cs` now pass trade start − 1 day (sync also rounds down to 30 days).

## Changed files

`CMakeLists.txt` (+1 target), `src/Core/WalletHDsqlite.{hpp,cpp}` (EscrowKeys, ctor, load branch),
`src/main_walletd.cpp` (wallet type), new `src/main_escrow.cpp`. 84 lines changed + new tool.
`0002`: `src/Core/WalletLegacy.cpp`, 1 line.

## Test 2026-11-21 — creation timestamp (`ts_test.py`, mainnet node on 166, view-only random keys)

| walletd | import | result after 90 s |
| --- | --- | --- |
| stock | no timestamp | wallet at block 136 343 of 3 665 752 (full scan: hours) |
| stock | ts = now − 1 d, create then run | create fails: "records do not match" |
| stock | ts = now − 1 d, `--launch-after-command` | no answer in 90 s |
| 0002 | ts = now − 1 d, both ways | synced to tip in 10 s |

Testnet: a legacy wallet created with ts = now − 1 d (launch-after-command) sees 123 BCN sent afterwards, also after restart.

## Build (166)

```
cp -a /opt/bcn-port/bytecoin /opt/bcn-port/lmdb BUILD/ && cd BUILD/bytecoin && git apply 0001-*.patch 0002-*.patch
cp Dockerfile BUILD/ && sudo docker build -t bytecoin:escrow-core BUILD   # ≈10 min
```

### Windows x64 (mingw-w64 cross-build, `Dockerfile.win`) — TEST BUILD

Same patched source tree; produces `walletd.exe` + `bcn-escrow.exe` (static, no DLLs) for the GUI (`gui/node`).

```
cp Dockerfile.win BUILD/ && sudo docker build -f BUILD/Dockerfile.win -t bytecoin:escrow-win BUILD   # ≈25 min (OpenSSL from source)
sudo docker create --name wx bytecoin:escrow-win x && sudo docker cp wx:/walletd.exe . && sudo docker cp wx:/bcn-escrow.exe . && sudo docker rm wx
```

What the Dockerfile works around (bytecoin 3.5.1 only had MSVC build files):
OpenSSL 3.0 (Ubuntu source package) built `mingw64 no-shared no-asm -Dsecure_getenv=getenv` (Ubuntu's FIPS patch calls
`secure_getenv`; the AVX-512 asm breaks mingw SEH) · MSVC flags `/we4715`, `-Ot` → gcc equivalents · `#include <Windows.h>` etc.
lower-cased · `_WIN32_WINNT` 0x0601 · Windows system libs + `-static` linked · header-only Boost.
Built 2026-11-20 on 166: walletd.exe sha256 `9509d555…acafa`, bcn-escrow.exe `75b2bbce…acb80`; both start on Windows 11,
`--wallet-type=escrow` present. Rebuilt 2026-11-21 with 0002 (images `bytecoin:escrow-core2`, `bytecoin:escrow-win2`):
walletd.exe `e51adc8e…4cde99`, bcn-escrow.exe `8a7bcab8…bb40a2`.

## Test result 2026-11-19 (`poc/flow_core.py`, isolated testnet) — ALL OK

Shares agree pairwise · same sH and address at all three parties · no single party gets the key ·
joint S+B proof verifies, partial proof rejected · walletd rejects tampered proof · stock walletd opens
the view-only file · deposit seen · buyer rebuilds s after release · sweep to Amethyst wallet with ring 4 ·
view-only (stock walletd) sees the escrow spent.

Note: on a young testnet walletd silently uses fewer decoys than requested (ring 2–3 at height 60–120).
