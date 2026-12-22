using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace DnsSwitcher.Core
{
    /// <summary>The DNS settings an adapter had before the last change, so it can be put back.</summary>
    public sealed class Backup
    {
        public string AdapterId { get; set; }
        public DnsSetting V4 { get; set; }
        /// <summary>Null when the adapter had no IPv6.</summary>
        public DnsSetting V6 { get; set; }

        private const string Header = "WUH-DnsSwitcher-Backup 1";

        public string Serialize() =>
            Header + "\nadapter=" + AdapterId + "\nv4=" + Line(V4) + "\nv6=" + Line(V6) + "\n";

        private static string Line(DnsSetting s) =>
            s == null ? "skip" : s.Mode == DnsMode.Automatic ? "auto" : "static " + string.Join(",", s.Servers.Select(i => i.ToString()));

        /// <summary>Strict parse; returns null for anything that is not a well-formed backup.</summary>
        public static Backup Parse(string text)
        {
            if (text == null) return null;
            var lines = text.Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToArray();
            if (lines.Length != 4 || lines[0] != Header) return null;
            if (!lines[1].StartsWith("adapter=") || !ElevatedArgs.IsValidAdapterId(lines[1].Substring(8))) return null;
            if (!lines[2].StartsWith("v4=") || !lines[3].StartsWith("v6=")) return null;
            if (!TryParseSetting(lines[2].Substring(3), AddressFamily.InterNetwork, out var v4) || v4 == null) return null;
            if (!TryParseSetting(lines[3].Substring(3), AddressFamily.InterNetworkV6, out var v6)) return null;
            return new Backup { AdapterId = lines[1].Substring(8).ToUpperInvariant(), V4 = v4, V6 = v6 };
        }

        private static bool TryParseSetting(string text, AddressFamily family, out DnsSetting setting)
        {
            setting = null;
            if (text == "skip") return true;
            if (text == "auto") { setting = DnsSetting.Auto(); return true; }
            if (!text.StartsWith("static ")) return false;
            var list = new List<IPAddress>();
            foreach (var token in text.Substring(7).Split(','))
                if (IPAddress.TryParse(token, out var ip) && ip.AddressFamily == family && !(ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.ScopeId != 0)) list.Add(ip);
                else return false;
            if (list.Count == 0 || list.Count > 8) return false;
            setting = DnsSetting.Static(list);
            return true;
        }

        public static Backup From(AdapterInfo a) => new Backup { AdapterId = a.Id, V4 = a.V4, V6 = a.V6 };

        public DnsRequest ToRequest() => new DnsRequest { AdapterId = AdapterId, V4 = V4, V6 = V6 };
    }
}
