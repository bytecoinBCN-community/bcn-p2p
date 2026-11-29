# -*- coding: utf-8 -*-

# Bytecoin (BCN) markets for the BasicSwap UI. bcn-p2p, TEST VERSION.
# Distributed under the MIT software license.
#
# BCN trades thinly (Nov 2026: HitBTC BCN/USDT, BCN/BTC, BCN/ETH, days between
# trades), so one aggregate price hides a lot. This module lists every market
# with its own price converted to USDT, bid/ask, volumes and the time of the
# last trade, and derives a reference price only from markets that really traded
# in the last 7 days, weighted by their 7-day USDT volume:
#   - 3 or more such markets: weighted median (one outlier market does not move it);
#   - 1 or 2: weighted average;
#   - none: plain median of the last prices, marked as indicative.
# Each market and CoinGecko's aggregate get their deviation from that reference.
# Served at /json/bcnmarkets; fetched through swap_client.readURL (Tor if enabled).

import datetime as dt
import json
import threading
import time

HITBTC = "https://api.hitbtc.com/api/3/public"
HITBTC_SYMBOLS = ("BCNUSDT", "BCNBTC", "BCNETH")
QUOTE_TO_USDT = {"USDT": None, "BTC": "BTCUSDT", "ETH": "ETHUSDT"}
HEADERS = {"User-Agent": "Mozilla/5.0", "Connection": "close"}

CACHE_SECONDS = 300
CHART_CACHE_SECONDS = 3600
ACTIVE_DAYS = 7  # a market counts for the reference price if it traded within this window
WARN_PCT = 10.0
ALERT_PCT = 25.0
WIDE_SPREAD_PCT = 10.0


def _ts(iso: str) -> float:
    return dt.datetime.fromisoformat(iso.replace("Z", "+00:00")).timestamp()


def _f(v):
    try:
        return float(v)
    except (TypeError, ValueError):
        return None


def weighted_median(pairs):
    """pairs: [(value, weight)] with weight > 0."""
    pairs = sorted(pairs)
    total = sum(w for _, w in pairs)
    acc = 0.0
    for v, w in pairs:
        acc += w
        if acc >= total / 2:
            return v
    return pairs[-1][0] if pairs else None


def median(values):
    values = sorted(values)
    n = len(values)
    if n == 0:
        return None
    return values[n // 2] if n % 2 else (values[n // 2 - 1] + values[n // 2]) / 2


def level_for(dev_pct):
    if dev_pct is None:
        return "unknown"
    a = abs(dev_pct)
    return "alert" if a >= ALERT_PCT else "warn" if a >= WARN_PCT else "ok"


class BCNMarkets:
    def __init__(self, swap_client):
        self._sc = swap_client
        self._mx = threading.Lock()
        self._data = None
        self._data_at = 0.0
        self._chart = None
        self._chart_at = 0.0

    def _get(self, url, headers=HEADERS):
        return json.loads(self._sc.readURL(url, timeout=10, headers=headers))

    # ------------------------------------------------------------- HitBTC
    def _hitbtc(self, now, errors):
        markets = []
        syms = self._get(f"{HITBTC}/symbol?symbols=" + ",".join(HITBTC_SYMBOLS))
        syms = {k: v for k, v in syms.items() if v.get("status") == "working"}
        if not syms:
            return markets
        conv_syms = sorted({QUOTE_TO_USDT[v["quote_currency"]] for v in syms.values()
                            if QUOTE_TO_USDT.get(v["quote_currency"])})
        tick = self._get(f"{HITBTC}/ticker?symbols=" + ",".join(list(syms) + conv_syms))
        conv_now = {"USDT": 1.0}
        for q, s in QUOTE_TO_USDT.items():
            if s and s in tick:
                conv_now[q] = _f(tick[s]["last"])
        # daily closes of the conversion pairs, for history and old volumes
        conv_days = {"USDT": {}}
        for q, s in QUOTE_TO_USDT.items():
            if s and s in conv_syms:
                try:
                    conv_days[q] = {c["timestamp"][:10]: _f(c["close"])
                                    for c in self._get(f"{HITBTC}/candles/{s}?period=D1&limit=32")}
                except Exception as e:
                    errors.append(f"HitBTC {s} candles: {e}")
                    conv_days[q] = {}

        for s, info in sorted(syms.items()):
            quote = info["quote_currency"]
            k = conv_now.get(quote)
            if k is None:
                errors.append(f"HitBTC {s}: no {quote}/USDT rate")
                continue
            t = tick.get(s, {})
            m = {
                "exchange": "HitBTC",
                "pair": info.get("name", s),
                "symbol": s,
                "quote": quote,
                "url": f"https://hitbtc.com/{info['base_currency'].lower()}-to-{quote.lower()}",
                "quote_usdt": k,
                "fetched_at": _ts(t["timestamp"]) if t.get("timestamp") else now,
            }
            last = _f(t.get("last"))
            bid, ask = _f(t.get("bid")), _f(t.get("ask"))
            m["last"] = last
            m["price_usdt"] = last * k if last else None
            m["bid_usdt"] = bid * k if bid else None
            m["ask_usdt"] = ask * k if ask else None
            m["spread_pct"] = ((ask - bid) / ask * 100) if (bid and ask) else None
            m["volume_24h_bcn"] = _f(t.get("volume")) or 0.0
            m["volume_24h_usdt"] = (_f(t.get("volume_quote")) or 0.0) * k
            open_ = _f(t.get("open"))
            m["change_24h_pct"] = ((last - open_) / open_ * 100) if (last and open_) else None
            try:
                tr = self._get(f"{HITBTC}/trades/{s}?limit=1")
                m["last_trade_at"] = _ts(tr[0]["timestamp"]) if tr else None
                m["last_trade_price_usdt"] = _f(tr[0]["price"]) * k if tr else None
            except Exception as e:
                errors.append(f"HitBTC {s} trades: {e}")
                m["last_trade_at"] = None
            history, vol7, vol30, vol7_bcn = [], 0.0, 0.0, 0.0
            since = dt.datetime.fromtimestamp(now - 30 * 86400, dt.timezone.utc).strftime("%Y-%m-%dT00:00:00Z")
            try:
                # candles exist only for days with trades: ask for the last 30 calendar days
                for c in self._get(f"{HITBTC}/candles/{s}?period=D1&from={since}&limit=31"):
                    if now - _ts(c["timestamp"]) > 30 * 86400 + 86400:
                        continue
                    day = c["timestamp"][:10]
                    kd = conv_days.get(quote, {}).get(day) if quote != "USDT" else 1.0
                    kd = kd or k
                    close = _f(c["close"])
                    vq = (_f(c["volume_quote"]) or 0.0) * kd
                    age_days = (now - _ts(c["timestamp"])) / 86400
                    if age_days <= ACTIVE_DAYS:
                        vol7 += vq
                        vol7_bcn += _f(c["volume"]) or 0.0
                    vol30 += vq
                    if close:
                        history.append([int(_ts(c["timestamp"]) * 1000), close * kd])
            except Exception as e:
                errors.append(f"HitBTC {s} candles: {e}")
            m["volume_7d_usdt"] = vol7
            m["volume_7d_bcn"] = vol7_bcn
            m["volume_30d_usdt"] = vol30
            m["history"] = sorted(history)
            lt = m.get("last_trade_at")
            m["active"] = bool(lt and now - lt <= ACTIVE_DAYS * 86400 and vol7 > 0)
            markets.append(m)
        return markets

    # ----------------------------------------------------------- CoinGecko
    def _coingecko(self):
        root, headers = self._sc._coingeckoAuth()
        js = self._get(f"{root}/simple/price?ids=bytecoin&vs_currencies=usd&include_24hr_vol=true"
                       "&include_24hr_change=true&include_last_updated_at=true", headers)
        v = js.get("bytecoin", {})
        if "usd" not in v:
            return None
        return {
            "name": "CoinGecko",
            "url": "https://www.coingecko.com/en/coins/bytecoin",
            "price_usd": _f(v["usd"]),
            "volume_24h_usd": _f(v.get("usd_24h_vol")),
            "change_24h_pct": _f(v.get("usd_24h_change")),
            "updated_at": v.get("last_updated_at"),
        }

    def _coingecko_chart(self, now):
        if self._chart is not None and now - self._chart_at < CHART_CACHE_SECONDS:
            return self._chart
        root, headers = self._sc._coingeckoAuth()
        js = self._get(f"{root}/coins/bytecoin/market_chart?vs_currency=usd&days=30", headers)
        self._chart = js.get("prices", [])
        self._chart_at = now
        return self._chart

    # ------------------------------------------------------------- result
    def _build(self):
        now = time.time()
        errors = []
        try:
            markets = self._hitbtc(now, errors)
        except Exception as e:
            errors.append(f"HitBTC: {e}")
            markets = []
        try:
            cg = self._coingecko()
        except Exception as e:
            errors.append(f"CoinGecko: {e}")
            cg = None
        try:
            cg_chart = self._coingecko_chart(now)
        except Exception as e:
            errors.append(f"CoinGecko chart: {e}")
            cg_chart = self._chart or []

        active = [(m["last_trade_price_usdt"] or m["price_usdt"], m["volume_7d_usdt"])
                  for m in markets if m["active"] and (m.get("last_trade_price_usdt") or m["price_usdt"])]
        if len(active) >= 3:
            # robust to one outlier market
            ref = weighted_median(active)
            basis = f"median of {len(active)} markets with trades in the last {ACTIVE_DAYS} days, weighted by 7-day volume"
            indicative = False
        elif active:
            # a median of one or two markets would just pick the larger one
            ref = sum(p * w for p, w in active) / sum(w for _, w in active)
            basis = (f"average of {len(active)} market(s) with trades in the last {ACTIVE_DAYS} days, "
                     "weighted by 7-day volume")
            indicative = False
        else:
            prices = [m["price_usdt"] for m in markets if m["price_usdt"]]
            ref = median(prices) if prices else (cg["price_usd"] if cg else None)
            basis = (f"median of last prices; no market traded in the last {ACTIVE_DAYS} days" if prices
                     else "CoinGecko only")
            indicative = True

        warnings = []  # one per market / source: {"level": "warn" | "alert", "text": ...}
        for m in markets:
            p = m["price_usdt"]
            m["deviation_pct"] = ((p - ref) / ref * 100) if (p and ref) else None
            m["level"] = level_for(m["deviation_pct"])
            reasons, level = [], "warn"
            if m["level"] in ("warn", "alert"):
                reasons.append(f"price {m['deviation_pct']:+.1f}% from the reference")
                level = m["level"]
            if m["spread_pct"] is not None and m["spread_pct"] >= WIDE_SPREAD_PCT:
                reasons.append(f"bid/ask spread {m['spread_pct']:.0f}%")
            if not m["active"]:
                reasons.append(f"no trades in the last {ACTIVE_DAYS} days")
            if reasons:
                warnings.append({"level": level, "text": f"{m['exchange']} {m['pair']}: " + "; ".join(reasons)})
        if cg:
            cg["deviation_pct"] = ((cg["price_usd"] - ref) / ref * 100) if ref else None
            cg["level"] = level_for(cg["deviation_pct"])
            if cg["level"] in ("warn", "alert"):
                warnings.append({"level": cg["level"], "text":
                                 f"CoinGecko price {cg['deviation_pct']:+.1f}% from the exchange reference "
                                 "(BasicSwap prices BCN from CoinGecko while that price is fresh, "
                                 "otherwise from this reference)"})
        vol24 = sum(m["volume_24h_usdt"] for m in markets)
        if markets and vol24 == 0:
            warnings.insert(0, {"level": "warn", "text": "No BCN trades in the last 24 hours on any tracked exchange"})

        return {
            "updated_at": now,
            "reference": {"price_usdt": ref, "basis": basis, "indicative": indicative},
            "volume_24h_usdt": vol24,
            "volume_7d_usdt": sum(m["volume_7d_usdt"] for m in markets),
            "markets": markets,
            "coingecko": cg,
            "coingecko_chart": cg_chart,
            "thresholds": {"warn_pct": WARN_PCT, "alert_pct": ALERT_PCT, "active_days": ACTIVE_DAYS},
            "warnings": warnings,
            "errors": errors,
        }

    def get(self, force: bool = False) -> dict:
        with self._mx:
            age = time.time() - self._data_at
            if self._data is None or age >= CACHE_SECONDS or (force and age >= 30):
                self._data = self._build()
                self._data_at = time.time()
            return self._data


def _instance(sc) -> BCNMarkets:
    m = getattr(sc, "_bcn_markets", None)
    if m is None:
        m = sc._bcn_markets = BCNMarkets(sc)
    return m


def fetchBCNMarketsRates(swap_client, coins_list, currency_to, oldest_valid_update: int) -> dict:
    """BasicSwap rate source "bcn-markets": the exchange reference price for coins whose
    rate_ids name it (BCN). Listed after CoinGecko, so it fills in when CoinGecko's
    BCN price is stale (CoinGecko updates thin coins only every hour or two)."""
    from basicswap.chainparams import Coins, Fiat

    if currency_to != Fiat.USD:  # USDT is taken as USD
        return {}
    wanted = [c for c in coins_list if c == Coins.BCN]
    if not wanted:
        return {}
    d = _instance(swap_client).get()
    ref = (d.get("reference") or {}).get("price_usdt")
    if not ref or d["updated_at"] < oldest_valid_update:
        return {}
    return {Coins.BCN: (ref, d.get("volume_24h_usdt"), None)}


def js_bcnmarkets(self, url_split, post_string, is_json) -> bytes:
    """POST /json/bcnmarkets[/refresh]  (POST-only like every route BasicSwap does not list for GET)"""
    m = _instance(self.server.swap_client)
    force = len(url_split) > 3 and url_split[3] == "refresh"
    return bytes(json.dumps(m.get(force=force)), "UTF-8")
