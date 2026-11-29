// Trade protocols (SPEC §6.1). The protocol is a property of the offer: Nostr tags "proto" and "pv".
// An offer without them is escrow v1 (clients before 22.11.2026). Same rules as cli/bcnp2p.py (PROTOCOLS).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BcnP2P
{
    public interface ITradeProtocol
    {
        string Id { get; }        // value of the "proto" tag
        int Current { get; }      // version new offers use
        int[] Versions { get; }   // versions this client can take
        bool Available { get; }   // false: listed, not taken or created ("coming soon")
    }

    // 2-of-3 escrow with an arbitrator (SPEC §3.2); the state machine is Engine for now.
    public sealed class EscrowProtocol : ITradeProtocol
    {
        public string Id { get { return "escrow"; } }
        public int Current { get { return 2; } }
        public int[] Versions { get { return new[] { 1, 2 }; } }
        public bool Available { get { return true; } }
    }

    // Atomic swap through the user's own BasicSwap (SPEC §3.1, mode A; EngineSwap.cs).
    // Available once a BasicSwap API address is set in Settings.
    public sealed class SwapProtocol : ITradeProtocol
    {
        public string Id { get { return "swap"; } }
        public int Current { get { return 1; } }
        public int[] Versions { get { return new[] { 1 }; } }
        public bool Available { get { return Protocols.SwapEnabled; } }
    }

    public static class Protocols
    {
        public static bool SwapEnabled;  // set from Settings.BasicSwapUrl
        public static readonly ITradeProtocol[] All = { new EscrowProtocol(), new SwapProtocol() };

        public static ITradeProtocol Get(string id) { return All.FirstOrDefault(p => p.Id == id); }

        public static int ParsePv(string s)
        {
            int v;
            return s == null ? 1 : int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : -1;
        }

        public static bool Supported(string proto, int pv)
        {
            var p = Get(proto);
            return p != null && p.Available && Array.IndexOf(p.Versions, pv) >= 0;
        }

        // v1 is the escrow id of older clients, unchanged; v2 binds the protocol and its version,
        // so a trade id of one protocol is never valid in another.
        public static string TradeId(string offer, string nm, string nt, string proto, int pv)
        {
            if (proto == "escrow" && pv == 1) return Engine.Sha("bcn-p2p-trade-v1|" + offer + "|" + nm + "|" + nt);
            return Engine.Sha("bcn-p2p-trade-v2|" + proto + "|" + pv.ToString(CultureInfo.InvariantCulture) + "|" + offer + "|" + nm + "|" + nt);
        }
    }
}
