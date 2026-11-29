using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BcnP2P
{
    // The only place that reads amounts. What a person types goes through Typed; what comes from an offer, a trade file
    // or a command must be canonical ("1000.5"): no commas, spaces, signs or exponents. Same rule in cli/bcnp2p.py.
    public static class Amounts
    {
        static readonly Regex Canon = new Regex(@"\A[0-9]{1,12}(\.[0-9]{1,18})?\z");
        public const decimal MaxBcn = 184467440737m;   // the whole BCN supply

        public static int Decimals(string coin)
        {
            switch (coin)
            {
                case "BCN": case "BTC": case "LTC": return 8;
                case "XMR": return 12;
                case "ETH": return 18;
                case "GRAM": return 9;
                default: return coin != null && coin.StartsWith("USDT") ? 6 : 18;
            }
        }

        // null unless canonical, positive and not finer than the coin
        public static decimal? Parse(string s, string coin)
        {
            decimal d;
            if (s == null || !Canon.IsMatch(s) || !decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d) || d <= 0) return null;
            if (decimal.Round(d, Decimals(coin)) != d || (coin == "BCN" && d > MaxBcn)) return null;
            return d;
        }

        // Typed text: spaces between digit groups are fine, a comma is a decimal sign. "1,000" could mean 1 or 1000, and
        // "1.000,5" mixes both signs: ambiguous is set and nothing is guessed.
        public static decimal? Typed(string s, string coin, out bool ambiguous)
        {
            ambiguous = false;
            s = Regex.Replace(s ?? "", @"[\s  ]", "");
            int commas = s.Split(',').Length - 1, dots = s.Split('.').Length - 1;
            if (commas + dots > 1 || Regex.IsMatch(s, @"\A[1-9][0-9]{0,2},[0-9]{3}\z")) { ambiguous = true; return null; }
            return Parse(s.Replace(',', '.'), coin);
        }

        public static string Text(decimal d) { return d.ToString("0.##################", CultureInfo.InvariantCulture); }

        // Smaller payments are dust: ordinary nodes do not relay them (Bitcoin Core and Litecoin Core defaults, P2PKH output).
        public static decimal Min(string coin) { return coin == "BTC" ? 0.00000546m : coin == "LTC" ? 0.0000546m : 0m; }
        public static bool Dust(string coin, decimal total) { return total < Min(coin); }

        // Below this (USD) the network fee may eat a good part of the payment. Rough figures: a warning only.
        static readonly Dictionary<string, double> FeeUsd = new Dictionary<string, double> {
            { "BTC", 5 }, { "ETH", 5 }, { "USDT-TRC20", 10 }, { "USDT-TON", 1 }, { "LTC", 0.5 }, { "XMR", 0.5 }, { "GRAM", 0.5 } };
        public static bool Small(MarketData md, string coin, decimal total)
        {
            double k, f;
            return md != null && md.CoinUsd.TryGetValue(coin, out k) && FeeUsd.TryGetValue(coin, out f) && (double)total * k < f;
        }
    }
}
