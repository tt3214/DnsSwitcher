using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace DnsSwitcher.Core
{
    public sealed class Provider
    {
        public string Id { get; }
        public string Name { get; }
        public string Note { get; }
        public string[] V4 { get; }
        public string[] V6 { get; }

        public Provider(string id, string name, string note, string[] v4, string[] v6)
        { Id = id; Name = name; Note = note; V4 = v4; V6 = v6; }

        public bool IsAutomatic => V4.Length == 0;
        public IEnumerable<IPAddress> V4Addresses => V4.Select(IPAddress.Parse);
        public IEnumerable<IPAddress> V6Addresses => V6.Select(IPAddress.Parse);
    }

    /// <summary>The built-in DNS providers. Addresses are fixed here and are never taken from user input or arguments.</summary>
    public static class ProviderCatalog
    {
        public const string AutoId = "auto";
        public const string CustomId = "custom";

        public static readonly IReadOnlyList<Provider> All = new List<Provider>
        {
            new Provider(AutoId, "Automatic (DHCP)", "Uses the DNS servers your router hands out. This is the Windows default.", new string[0], new string[0]),
            new Provider("cloudflare", "Cloudflare", "Fast and privacy-focused.",
                new[] { "1.1.1.1", "1.0.0.1" }, new[] { "2606:4700:4700::1111", "2606:4700:4700::1001" }),
            new Provider("cloudflare-families", "Cloudflare for Families (blocks malware)", "Blocks known malware sites.",
                new[] { "1.1.1.2", "1.0.0.2" }, new[] { "2606:4700:4700::1112", "2606:4700:4700::1002" }),
            new Provider("google", "Google Public DNS", "Widely used and reliable.",
                new[] { "8.8.8.8", "8.8.4.4" }, new[] { "2001:4860:4860::8888", "2001:4860:4860::8844" }),
            new Provider("quad9", "Quad9", "Blocks known malicious sites. Run by a non-profit.",
                new[] { "9.9.9.9", "149.112.112.112" }, new[] { "2620:fe::fe", "2620:fe::9" }),
            new Provider("opendns", "OpenDNS", "From Cisco. Optional filtering.",
                new[] { "208.67.222.222", "208.67.220.220" }, new[] { "2620:119:35::35", "2620:119:53::53" }),
        };

        public static Provider Find(string id) => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));

        /// <summary>The only addresses the speed test may ever send a query to.</summary>
        public static bool IsProbeAddress(IPAddress address) =>
            address != null && All.Any(p => p.V4Addresses.Concat(p.V6Addresses).Any(a => a.Equals(address)));

        /// <summary>Which provider the given servers match exactly (IPv4 list), or null.</summary>
        public static Provider Match(DnsSetting v4)
        {
            if (v4 == null) return null;
            if (v4.Mode == DnsMode.Automatic) return Find(AutoId);
            return All.FirstOrDefault(p => !p.IsAutomatic && p.V4Addresses.SequenceEqual(v4.Servers));
        }
    }
}
