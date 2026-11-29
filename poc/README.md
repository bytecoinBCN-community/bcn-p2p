# BCN P2P escrow — proof of concept (testnet)

2-of-3 escrow (seller S, buyer B, arbitrator A) without on-chain multisig.
bytecoind 3.5.1 has only `OutputKey` outputs (no multisig, no scripts), so the
"multisig" is done off-chain:

- pairwise shares `k_XY = H(DH(x, Y))`, escrow spend secret `x = k_SB + k_SA + k_BA`
- every party knows 2 of 3 shares, any two parties know all 3
- escrow = ordinary **legacy** address (spend pub = sum of share pubs, view key shared by all)
- walletd: `--create-wallet --wallet-type=legacy --import-keys`
  (256 hex: spend_pub | view_pub | spend_sec | view_sec; spend_sec = 0 → view-only)

## Result 2026-11-18 (166, isolated `--net=test` node, image bytecoin:3.5.1-noble)

| Check | Result |
|---|---|
| any 2 parties → same key, single party → no | ok |
| walletd rejects wrong spend secret for escrow pub | ok ("does not match corresponding public key") |
| view-only escrow wallet sees the deposit | ok, 1000 BCN |
| trade 1: S gives share to B, B sweeps | ok, B got 999.99842 BCN |
| trade 2: dispute, A + S refund S | ok, S got 999.99842 BCN |
| trade 3: dispute, A + B pay B (re-run from scratch, all 3 trades) | ok, B got 999.99842 BCN |
| view-only wallet sees the escrow being spent | **no** — still shows 1000 BCN (no key images without spend secret) |

## Amethyst escrow (bcnZ… address), 2026-11-18

Amethyst address: `S_i = (a0 + delta_i)·G + s·H`, `Sv = v·S_i`; `a0`, `v` come from `view_seed`
(shared by all three), the spend secret `s = k_SB + k_SA + k_BA` is split. Every party computes
`sH` from the share commitments `k_XY·H` without knowing `s`.

Stock walletd builds Amethyst keys only from a BIP39 mnemonic, so the test uses a patched
walletd (`patch_walletd.py`, image `bytecoin:escrowtest`): env `BCN_ESCROW_AMETHYST` replaces
`view_seed` and `s` (or `sH` for view-only). Payer and payee wallets are stock walletd.

| Check | Result |
|---|---|
| any one party alone → different address (S, B, A) | ok |
| seller (stock Amethyst wallet) funds escrow, view-only sees 1000 BCN | ok |
| trade 1: B + S combine, sweep to stock Amethyst wallet | ok, 999.99842 BCN, ring size 2 |
| trade 2: dispute A + B, sweep with anonymity 3 | ok, 999.99842 BCN, ring size 4 |
| view-only escrow wallet sees the spend | **yes** — balance drops to 0 (unlike legacy) |

The view-only wallet in the test skips the `sH` proof (`view_secrets_signature`); a real app must
make it jointly (2-party Schnorr on the split `s`) or keep its own view-only logic.

Not tested: mainnet. Not reviewed by a cryptographer — test only.

## Files
- `escrow.py` — key-split math (pure Python ed25519), writes trade JSON with import strings
- `lib.sh` — docker helpers (containers `p2pt-*`, testnet ports 9080/9081, walletd 9171–9174)
- `step1.sh` — node + wallets; `flow.py TRADE.json KEY PAYOUT LABEL` — full trade
- `escrow_am.py`, `flow_am.py TRADE.json KEY PAYOUT LABEL [ANONYMITY]` — Amethyst variant
- `patch_walletd.py` + `Dockerfile.escrow` — patched walletd (build ≈10 min on 166); `ring.py TXHASH` — ring size
- On 166: `/srv/hdd/tests/p2p-escrow` (containers removed after the test; image `bytecoin:escrowtest` kept)
