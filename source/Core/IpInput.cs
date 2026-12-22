using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace DnsSwitcher.Core
{
    /// <summary>Strict validation of DNS server addresses typed by the user (or read from start-up arguments).</summary>
    public static class IpInput
    {
        private static readonly Regex V4Shape = new Regex(@"^[0-9]{1,3}(\.[0-9]{1,3}){3}\z", RegexOptions.CultureInvariant);
        private static readonly Regex V6Shape = new Regex(@"^[0-9A-Fa-f:.]{2,45}\z", RegexOptions.CultureInvariant);

        public static bool TryParseV4(string text, out IPAddress ip, out string error)
        {
            ip = null; error = null;
            text = text?.Trim();
            if (string.IsNullOrEmpty(text) || !V4Shape.IsMatch(text)) { error = "is not an IPv4 address like 1.1.1.1."; return false; }
            var parts = text.Split('.');
            if (parts.Any(p => p.Length > 1 && p[0] == '0')) { error = "has a number with a leading zero. Write 1.1.1.1, not 001.001.001.001."; return false; }
            if (parts.Any(p => int.Parse(p) > 255)) { error = "has a number above 255."; return false; }
            var a = IPAddress.Parse(text);
            var b = a.GetAddressBytes();
            if (b[0] == 0) { error = "cannot be used (starts with 0)."; return false; }
            if (b[0] == 127) { error = "is a loopback address and cannot be used as a DNS server."; return false; }
            if (b[0] >= 224) { error = "is a reserved or multicast address."; return false; }
            if (b[0] == 169 && b[1] == 254) { error = "is a self-assigned address and cannot be used."; return false; }
            ip = a;
            return true;
        }

        public static bool TryParseV6(string text, out IPAddress ip, out string error)
        {
            ip = null; error = null;
            text = text?.Trim();
            if (string.IsNullOrEmpty(text) || !text.Contains(":") || !V6Shape.IsMatch(text)) { error = "is not an IPv6 address like 2606:4700:4700::1111."; return false; }
            if (!IPAddress.TryParse(text, out var a) || a.AddressFamily != AddressFamily.InterNetworkV6) { error = "is not a valid IPv6 address."; return false; }
            if (a.Equals(IPAddress.IPv6Any) || a.Equals(IPAddress.IPv6Loopback)) { error = "cannot be used as a DNS server."; return false; }
            if (a.IsIPv6Multicast || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv4MappedToIPv6) { error = "is not a usable public or local IPv6 address."; return false; }
            ip = a;
            return true;
        }
    }
}
