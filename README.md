# BCN P2P — peer-to-peer Bytecoin exchange (experimental)

Trade BCN for BTC, XMR, LTC, ETH, USDT (TRC-20, TON) or GRAM directly with another person. No account, no fee,
no company in the middle: offers and messages go through Nostr relays, and the seller's BCN wait in a **2-of-3
escrow** (buyer, seller, arbitrator) until the buyer has paid.

> **Experimental, small sums only.** The escrow scheme has not yet been reviewed by an independent cryptographer.
> For now the app and the arbitrator allow at most **50 000 BCN per trade** and **50 trades in 24 hours**.

## Download

Windows 10/11 x64, portable: [Releases](https://github.com/bytecoinBCN-community/bcn-p2p/releases) →
`BCNP2P-<version>-win-portable.zip`. Check it against `SHA256SUMS`. The archive has a README in English, Español,
Bahasa Indonesia, Português, Türkçe, Українська, Tiếng Việt and 中文 — the languages of the app and of
[bytecoin.community](https://bytecoin.community/).

You also need [BCN Wallet](https://github.com/bytecoinBCN-community/bcn-wallet) 1.1.2 or newer with
*Settings → Allow BCN P2P* turned on (or your own `walletd`). Use a new wallet holding only what you plan to trade.

## How a trade works

1. **Offer.** A maker publishes an offer (amount of BCN, price in another coin) on the relays. Offers live 24 hours.
2. **Take.** A taker accepts it. Both apps and the arbitrator build the escrow key together; nobody holds it whole.
3. **Deposit.** The seller sends the BCN to the escrow address; the buyer's app waits for confirmations.
4. **Payment.** The buyer pays the other coin to the seller's address and presses *I have paid*.
5. **Release.** The seller releases; the buyer's app claims the BCN into the buyer's wallet.
   If the buyer does not pay, the buyer can cancel and the seller takes the BCN back.
   In a dispute, the arbitrator gives the missing key part to the side that is right.

Two of the three key parts move the coins: the arbitrator alone can never take them.

## Repository

| Folder | What |
| --- | --- |
| `gui/` | the Windows app (WPF, .NET Framework 4.8, built with `build.ps1`; `build.ps1 -Main` = main-network build) |
| `cli/` | the same protocol as a Python console program; it also runs the arbitrator |
| `walletd-escrow/` | patches to Bytecoin 3.5.1 `walletd`: the escrow wallet type and the `bcn-escrow` tool |
| `stand/` | the public test stand (testnet node, faucet, relay, arbitrators) and the main-network relay/arbitrator setup |
| `basicswap-bcn/` | BCN for BasicSwap: atomic swaps BCN ↔ BTC/LTC (tested on testnet only, not in the main build yet) |
| `poc/` | the first proof of concept of the escrow |
| `docs/` | user handbook in the 8 site languages (`p2p-handbook-<lang>.html`, screenshots in `img/<lang>/`): history of trustless exchange, comparison with other P2P exchanges, a first trade step by step; `build-pdf.ps1 -Langs <lang>` builds the PDF; atomic-swap handbook v2 `swap-handbook-<lang>.html` (screenshots in `img2/`), built with `build-pdf.ps1 -Langs <lang> -Src swap-handbook -Out BCN-swap-handbook -Ver v2` |
| `SPEC.md` | the protocol |

Tests and how they were run are described in `gui/README.md` and `basicswap-bcn/README.md`.

## Licence

LGPL-3.0 (see `LICENSE` and `COPYING`). `walletd.exe` and `bcn-escrow.exe` in the release are Bytecoin 3.5.1
(LGPL-3.0) with the patches in `walletd-escrow/`.
