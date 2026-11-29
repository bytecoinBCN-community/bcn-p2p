# BCN P2P public TEST stand (25.11.2026)

Testnet only: the coins have no value. Runs on the VPS in `/opt/bcn-p2p-test` (data `/var/lib/bcn-p2p-test`, user `bcnp2ptest`).

| Service `bcn-p2p-test-…` | What | Port (127.0.0.1) |
|---|---|---|
| node | bytecoind 3.5.1 `--net=test`, own isolated chain | 9081 (P2P 9080) |
| relay | `relay_public.py`: kinds 38383 and 1059, 7 days, limits | 7447 |
| wallet, miner | miner wallet; a block about every 2 min | 9371 |
| faucet | 3000 test BCN, once a day per address, 50 a day in all | 7448 |
| arb1, arb2, arb3 | `bcnp2p.py sync --watch`; a person decides disputes | – |

Every service has CPU and memory limits and, through systemd, may talk to localhost only.

**State: public since 25.11.2026** at `p2p-test.bytecoin.community` (nginx + Let's Encrypt): `wss://…/relay`, `https://…:443` (node),
`POST https://…/faucet`. The internal ports are closed from outside. nginx before the change: `/root/nginx-before-p2p-test-20261125.tgz`.
The app uses these addresses and the stand's arbitrators for a new profile (testnet only; `gui/src/stand-arbiters.json` must match
the stand's `arbiters.json`). In test mode it refuses a walletd or node on the main network.

The app starts its own test wallet and has a faucet button (25.11.2026). Not done: a load test.

Known limits:
- Testnet difficulty is 1, so anyone with RPC access can mine or reorganise the test chain. If it breaks: stop the services,
  delete `node/` and the wallets, run `install.sh`.
- Decide a dispute: `runuser -u bcnp2ptest -- python3 -I /opt/bcn-p2p-test/bcnp2p.py -d /var/lib/bcn-p2p-test/arbN resolve TRADE buyer|seller`

Tests 25.11.2026: `test_relay.py` on the VPS, 13 checks, ALL OK. `gui/stand_test.ps1` through an ssh tunnel, ALL OK:
release and dispute, 999.99842 BCN received each; faucet coins were spendable after 10 min.

Over the internet (TLS), 25.11.2026: the same `stand_test.ps1` with the public addresses and the app's embedded arbitrators,
from one PC, ALL OK. The app was rebuilt with the TLS fix while this run waited for the faucet coins, before its first trade.

Remove everything: `systemctl disable --now 'bcn-p2p-test-*'`, delete `/etc/systemd/system/bcn-p2p-test-*`, the two directories and the user.
