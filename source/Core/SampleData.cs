using System.Collections.Generic;
using System.Net;

namespace DnsSwitcher.Core
{
    /// <summary>Made-up adapters and speeds for screenshots (WUH_SAMPLE=name), so a real PC's details are never shown.</summary>
    public static class SampleData
    {
        public static List<AdapterInfo> Adapters(string name)
        {
            var current = name == "speed" || name == "custom"
                ? DnsSetting.Static(ProviderCatalog.Find("cloudflare").V4Addresses)
                : DnsSetting.Auto(new[] { IPAddress.Parse("192.0.2.1") });
            var currentV6 = name == "speed" || name == "custom"
                ? DnsSetting.Static(ProviderCatalog.Find("cloudflare").V6Addresses)
                : DnsSetting.Auto();
            return new List<AdapterInfo>
            {
                new AdapterInfo
                {
                    Id = "{00000000-0000-4000-8000-000000000001}", Name = "Wi-Fi", Description = "Sample Wireless Adapter", Index = 11,
                    IsWireless = true, HasIPv6 = true, V4 = current, V6 = currentV6,
                },
                new AdapterInfo
                {
                    Id = "{00000000-0000-4000-8000-000000000002}", Name = "Ethernet", Description = "Sample Gigabit Ethernet", Index = 7,
                    HasIPv6 = true, V4 = DnsSetting.Auto(new[] { IPAddress.Parse("198.51.100.1") }), V6 = DnsSetting.Auto(),
                },
            };
        }

        /// <summary>Made-up speed results in milliseconds by provider id (null = no answer).</summary>
        public static Dictionary<string, int?> Speeds() => new Dictionary<string, int?>
        {
            { "cloudflare", 14 }, { "cloudflare-families", 16 }, { "google", 21 }, { "quad9", 29 }, { "opendns", 38 },
        };
    }
}
