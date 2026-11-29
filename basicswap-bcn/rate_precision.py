#!/usr/bin/env python3
"""BasicSwap: check bids by amounts, not by a rate rounded to one unit of coin_to. bcn-p2p, MIT.
usage: rate_precision.py BASICSWAP_REPO_DIR   (idempotent; also run by register_bcn.py)

Offers and bids carry amount_from and amount_to on the wire; each node derives `rate` locally as an
integer in units of coin_to per whole coin_from. For a coin worth less than one unit of coin_to
(BCN ~6.6e-10 BTC, Nov 2026) that rate is 0, so validateBidAmount refused every such bid
("Bid rate must be greater than zero") and an offer selling BCN for BTC at market could not be taken.
Bids are now checked against the offer's own amounts (cross multiplication, same 0.01% tolerance,
at least one unit of coin_to); partial bids get amount_to in proportion to the offer's amounts.
Local change only: messages and other nodes are unaffected. Candidate for upstream BasicSwap."""
import sys


def patch(root, path, pairs, replace_all=False):
    p = root + "/" + path
    s = open(p).read()
    for old, new in pairs:
        if new in s:
            continue
        if old not in s:
            sys.exit(f"{path}: anchor not found: {old!r}")
        s = s.replace(old, new) if replace_all else s.replace(old, new, 1)
    open(p, "w").write(s)
    print("patched", path, "(rate precision)")


def apply(root):
    patch(root, "basicswap/basicswap.py", [
        ("    def validateBidAmount(self, offer, bid_amount: int, bid_rate: int) -> None:\n"
         "        ensure(bid_rate > 0, \"Bid rate must be greater than zero\")\n",
         "    def amountsMatchOfferRate(self, offer, bid_amount: int, bid_amount_to: int) -> bool:\n"
         "        # Compare amounts, not rates rounded to one unit of coin_to per coin_from (0 for very\n"
         "        # cheap coins). Tolerance as ratesMatch: 0.01%, and at least one unit of coin_to.\n"
         "        lhs: int = bid_amount_to * offer.amount_from\n"
         "        rhs: int = offer.amount_to * bid_amount\n"
         "        return abs(lhs - rhs) <= max(rhs // 10000, offer.amount_from)\n"
         "\n"
         "    def validateBidAmount(\n"
         "        self, offer, bid_amount: int, bid_rate: int, bid_amount_to: int = None\n"
         "    ) -> None:\n"
         "        by_amounts: bool = (\n"
         "            bid_amount_to is not None and bool(offer.amount_to) and bool(offer.amount_from)\n"
         "        )\n"
         "        if by_amounts:\n"
         "            ensure(bid_amount_to > 0, \"Bid amount to must be greater than zero\")\n"
         "        else:\n"
         "            ensure(bid_rate > 0, \"Bid rate must be greater than zero\")\n"),
        ("        if not offer.rate_negotiable:\n"
         "            ensure(\n"
         "                self.ratesMatch(bid_rate, offer.rate, offer.rate),\n"
         "                \"Rate mismatch.\",\n"
         "            )\n",
         "        if not offer.rate_negotiable:\n"
         "            ensure(\n"
         "                (\n"
         "                    self.amountsMatchOfferRate(offer, bid_amount, bid_amount_to)\n"
         "                    if by_amounts\n"
         "                    else self.ratesMatch(bid_rate, offer.rate, offer.rate)\n"
         "                ),\n"
         "                \"Rate mismatch.\",\n"
         "            )\n"),
        # partial bids: amount_to in proportion to the offer's amounts, not via the rounded rate
        ("                if amount == offer.amount_from\n"
         "                else (amount * offer.rate) // ci_from.COIN()\n",
         "                if amount == offer.amount_from\n"
         "                else (\n"
         "                    (amount * offer.amount_to) // offer.amount_from\n"
         "                    if offer.amount_to and offer.amount_from\n"
         "                    else (amount * offer.rate) // ci_from.COIN()\n"
         "                )\n"),
        # amount_to above is already exact to one unit; adjusting the amount towards the rounded rate
        # would move it away again (by ~0.4% at ~100 litoshi per BCN)
        ("            if extra_options.get(\"adjust_amount_for_rate\", True):\n",
         "            if extra_options.get(\"adjust_amount_for_rate\", True) and not (\n"
         "                offer.amount_to and offer.amount_from\n"
         "            ):\n"),
        # callers pass the bid's amount_to
        ("        amount, amount_to, bid_rate = self.setBidAmounts(\n"
         "            amount, offer, extra_options, ci_from\n"
         "        )\n"
         "        self.validateBidAmount(offer, amount, bid_rate)\n",
         "        amount, amount_to, bid_rate = self.setBidAmounts(\n"
         "            amount, offer, extra_options, ci_from\n"
         "        )\n"
         "        self.validateBidAmount(offer, amount, bid_rate, amount_to)\n"),
        ("                self.validateBidAmount(offer, amount, bid_rate)\n",
         "                self.validateBidAmount(offer, amount, bid_rate, amount_to)\n"),
        ("        bid_rate: int = ci_from.make_int(bid_data.amount_to / bid_data.amount, r=1)\n"
         "        self.validateBidAmount(offer, bid_data.amount, bid_rate)\n",
         "        bid_rate: int = ci_from.make_int(bid_data.amount_to / bid_data.amount, r=1)\n"
         "        self.validateBidAmount(offer, bid_data.amount, bid_rate, bid_data.amount_to)\n"),
        ("        self.validateBidAmount(offer, bid_data.amount_from, bid_rate)\n",
         "        self.validateBidAmount(offer, bid_data.amount_from, bid_rate, bid_data.amount_to)\n"),
    ], replace_all=True)

    # The JSON API recomputed an offer's amount_to from the rounded rate: show the offer's own amount_to
    patch(root, "basicswap/js_server.py", [
        ('            "amount_to": ci_to.format_amount(\n'
         '                (o.amount_from * o.rate) // ci_from.COIN()\n'
         '            ),\n',
         '            "amount_to": ci_to.format_amount(\n'
         '                o.amount_to if o.amount_to else (o.amount_from * o.rate) // ci_from.COIN()\n'
         '            ),\n'),
    ])



if __name__ == "__main__":
    apply(sys.argv[1].rstrip("/"))
