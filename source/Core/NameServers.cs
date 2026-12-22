using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace DnsSwitcher.Core
{
    public static class NameServers
    {
        /// <summary>Parses the registry NameServer value (separated by commas, spaces or semicolons). Invalid entries are skipped.</summary>
        public static List<IPAddress> Parse(string value, AddressFamily family)
        {
            var result = new List<IPAddress>();
            if (string.IsNullOrWhiteSpace(value)) return result;
            foreach (var token in value.Split(new[] { ',', ' ', ';', '\t', '\0' }, System.StringSplitOptions.RemoveEmptyEntries))
                if (IPAddress.TryParse(token, out var ip) && ip.AddressFamily == family && !(ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.ScopeId != 0))
                    result.Add(ip);
            return result;
        }

        /// <summary>Windows reports fec0:0:0:ffff::1-3 as placeholder IPv6 DNS servers when none are set. They are not real.</summary>
        public static bool IsWindowsPlaceholderV6(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetworkV6) return false;
            var b = ip.GetAddressBytes();
            return b[0] == 0xfe && b[1] == 0xc0 && b[6] == 0xff && b[7] == 0xff;
        }

        public static List<IPAddress> Real(IEnumerable<IPAddress> all, AddressFamily family) =>
            all.Where(a => a.AddressFamily == family && !IsWindowsPlaceholderV6(a)).ToList();
    }

    public static class AdapterFilter
    {
        private static readonly string[] VirtualWords =
        {
            "virtual", "vmware", "hyper-v", "vethernet", "virtualbox", "vbox", "tap-windows", "tap-", "wintun", "wireguard",
            "openvpn", "vpn", "tailscale", "zerotier", "hamachi", "loopback", "pseudo", "bluetooth", "docker", "wsl", "npcap", "teredo", "6to4", "isatap",
        };

        public static bool IsVirtual(string name, string description)
        {
            var text = ((name ?? "") + " " + (description ?? "")).ToLowerInvariant();
            return VirtualWords.Any(text.Contains);
        }

        /// <summary>Only real network cards: Ethernet (any speed) and Wi-Fi. Tunnels, loopback and mobile dial-up are skipped.</summary>
        public static bool IsSupportedType(System.Net.NetworkInformation.NetworkInterfaceType type)
        {
            switch (type)
            {
                case System.Net.NetworkInformation.NetworkInterfaceType.Ethernet:
                case System.Net.NetworkInformation.NetworkInterfaceType.GigabitEthernet:
                case System.Net.NetworkInformation.NetworkInterfaceType.FastEthernetT:
                case System.Net.NetworkInformation.NetworkInterfaceType.FastEthernetFx:
                case System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211:
                    return true;
                default:
                    return false;
            }
        }
    }
}
