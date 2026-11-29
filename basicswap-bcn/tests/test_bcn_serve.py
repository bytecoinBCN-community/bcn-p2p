#!/usr/bin/env python3
# -*- coding: utf-8 -*-

# Keeps the BTC/BCN BasicSwap test environment of test_bcn.py running for outside
# clients (the BCN P2P app's SwapProtocol). bcn-p2p, TEST VERSION, MIT.
#
# Clients 0 and 1 serve the BasicSwap HTTP/JSON API on 127.0.0.1:1800 and :1801,
# share regtest Particl/Bitcoin chains and one BCN testnet node; blocks keep coming.
# Runs until the file $TEST_DIR/stop exists or BCN_SERVE_MINUTES pass.
#   BCN_BINDIR=... TEST_DIR=/dev/shm/bsxserve pytest -s tests/basicswap/extended/test_bcn_serve.py

import logging
import os
import time

from basicswap.basicswap import Coins
from tests.basicswap.test_xmr import TEST_DIR, test_delay_event
from tests.basicswap.extended.test_bcn import Test as BcnTest


class Test(BcnTest):
    __test__ = True

    def test_01_ads_btc_bcn(self):
        pass

    def test_02_ads_bcn_btc(self):
        pass

    def test_03_ads_btc_bcn_both_refund(self):
        pass

    def test_04_ads_bcn_btc_both_refund(self):
        pass

    def test_05_ads_btc_bcn_swipe_refund(self):
        pass

    def test_06_ads_bcn_btc_swipe_refund(self):
        pass

    def test_99_serve(self):
        for i in (0, 1):
            sc = self.swap_clients[i]
            logging.info("SERVE client %d: BCN %s", i, sc.ci(Coins.BCN).getMainWalletAddress())
        stop = os.path.join(TEST_DIR, "stop")
        end = time.time() + 60 * int(os.getenv("BCN_SERVE_MINUTES", "60"))
        logging.info("SERVE READY: API on 127.0.0.1:1800 and :1801; touch %s to stop", stop)
        while time.time() < end and not os.path.exists(stop) and not test_delay_event.is_set():
            time.sleep(2)
        logging.info("SERVE STOP")


BcnTest.__test__ = False  # imported here only as a base class: do not run its swap tests again
