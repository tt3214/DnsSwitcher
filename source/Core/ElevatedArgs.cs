using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace DnsSwitcher.Core
{
    public enum ActionKind { Apply, Undo }

    /// <summary>What the elevated copy has been asked to do, after strict validation.</summary>
    public sealed class ElevatedAction
    {
        public ActionKind Kind { get; set; }
        public string AdapterId { get; set; }
        /// <summary>A built-in provider id, "auto" or "custom". Not used for Undo.</summary>
        public string ProviderId { get; set; }
        /// <summary>Also change IPv6 (built-in providers and automatic).</summary>
        public bool IncludeV6 { get; set; }
        public List<IPAddress> CustomV4 { get; set; } = new List<IPAddress>();
        public List<IPAddress> CustomV6 { get; set; } = new List<IPAddress>();

        /// <summary>Builds the request. For Undo the request comes from the saved backup instead, so this returns null.</summary>
        public DnsRequest ToRequest(bool adapterHasIPv6)
        {
            if (Kind == ActionKind.Undo) return null;
            if (ProviderId == ProviderCatalog.CustomId)
                return new DnsRequest
                {
                    AdapterId = AdapterId,
                    V4 = CustomV4.Count > 0 ? DnsSetting.Static(CustomV4) : null,
                    V6 = CustomV6.Count > 0 && adapterHasIPv6 ? DnsSetting.Static(CustomV6) : null,
                };
            var p = ProviderCatalog.Find(ProviderId);
            if (p == null) return null;
            return new DnsRequest
            {
                AdapterId = AdapterId,
                V4 = p.IsAutomatic ? DnsSetting.Auto() : DnsSetting.Static(p.V4Addresses),
                V6 = IncludeV6 && adapterHasIPv6 ? (p.IsAutomatic ? DnsSetting.Auto() : DnsSetting.Static(p.V6Addresses)) : null,
            };
        }
    }

    /// <summary>The only arguments the elevated copy accepts. Anything else is ignored and reported, never executed.</summary>
    public static class ElevatedArgs
    {
        private static readonly Regex Guid = new Regex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}\z", RegexOptions.CultureInvariant);

        public static bool IsValidAdapterId(string id) => id != null && Guid.IsMatch(id);

        public static string Build(ElevatedAction a)
        {
            if (!IsValidAdapterId(a.AdapterId)) throw new ArgumentException("Invalid adapter.");
            var parts = new List<string> { a.Kind == ActionKind.Undo ? "--undo" : "--apply", "--adapter=" + a.AdapterId };
            if (a.Kind == ActionKind.Apply)
            {
                if (a.ProviderId != ProviderCatalog.CustomId && ProviderCatalog.Find(a.ProviderId) == null) throw new ArgumentException("Unknown provider.");
                parts.Add("--dns=" + a.ProviderId);
                if (a.ProviderId == ProviderCatalog.CustomId)
                {
                    if (a.CustomV4.Count > 0) parts.Add("--v4=" + string.Join(",", a.CustomV4.Select(i => i.ToString())));
                    if (a.CustomV6.Count > 0) parts.Add("--v6=" + string.Join(",", a.CustomV6.Select(i => i.ToString())));
                }
                else parts.Add("--ipv6=" + (a.IncludeV6 ? "1" : "0"));
            }
            return CommandLine.Join(parts.ToArray());
        }

        /// <summary>Returns (null, null) when there are no arguments at all, (action, null) when valid, (null, message) when not.</summary>
        public static Tuple<ElevatedAction, string> Parse(string[] args)
        {
            if (args == null || args.Length == 0) return Tuple.Create<ElevatedAction, string>(null, null);
            const string bad = "The start-up options were not understood, so nothing was changed.";
            var a = new ElevatedAction { IncludeV6 = false };
            bool haveKind = false, haveAdapter = false, haveDns = false;
            var seen = new HashSet<string>();
            foreach (var arg in args)
            {
                if (arg == null) return Fail(bad);
                var eq = arg.IndexOf('=');
                var key = eq < 0 ? arg : arg.Substring(0, eq);
                var value = eq < 0 ? null : arg.Substring(eq + 1);
                if (!seen.Add(key)) return Fail(bad);
                switch (key)
                {
                    case "--apply": if (value != null || haveKind) return Fail(bad); a.Kind = ActionKind.Apply; haveKind = true; break;
                    case "--undo": if (value != null || haveKind) return Fail(bad); a.Kind = ActionKind.Undo; haveKind = true; break;
                    case "--adapter":
                        if (!IsValidAdapterId(value)) return Fail(bad);
                        a.AdapterId = value.ToUpperInvariant(); haveAdapter = true; break;
                    case "--dns":
                        if (value != ProviderCatalog.CustomId && ProviderCatalog.Find(value) == null) return Fail(bad);
                        a.ProviderId = value; haveDns = true; break;
                    case "--ipv6":
                        if (value != "0" && value != "1") return Fail(bad);
                        a.IncludeV6 = value == "1"; break;
                    case "--v4":
                        if (!TryList(value, true, a.CustomV4)) return Fail(bad); break;
                    case "--v6":
                        if (!TryList(value, false, a.CustomV6)) return Fail(bad); break;
                    default: return Fail(bad);
                }
            }
            if (!haveKind || !haveAdapter) return Fail(bad);
            if (a.Kind == ActionKind.Undo)
                return seen.Count == 2 ? Tuple.Create<ElevatedAction, string>(a, null) : Fail(bad);
            if (!haveDns) return Fail(bad);
            var custom = a.ProviderId == ProviderCatalog.CustomId;
            if (custom && (a.CustomV4.Count + a.CustomV6.Count == 0 || seen.Contains("--ipv6"))) return Fail(bad);
            if (!custom && (a.CustomV4.Count + a.CustomV6.Count > 0)) return Fail(bad);
            return Tuple.Create<ElevatedAction, string>(a, null);
        }

        private static Tuple<ElevatedAction, string> Fail(string m) => Tuple.Create<ElevatedAction, string>(null, m);

        private static bool TryList(string value, bool v4, List<IPAddress> into)
        {
            if (string.IsNullOrEmpty(value)) return false;
            var items = value.Split(',');
            if (items.Length > 2) return false;
            foreach (var item in items)
            {
                IPAddress ip; string err;
                if (item != item.Trim() || !(v4 ? IpInput.TryParseV4(item, out ip, out err) : IpInput.TryParseV6(item, out ip, out err))) return false;
                if (into.Contains(ip)) return false;
                into.Add(ip);
            }
            return true;
        }
    }
}
