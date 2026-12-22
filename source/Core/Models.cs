using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace DnsSwitcher.Core
{
    public enum DnsMode { Automatic, Static }

    /// <summary>One address family's DNS setting: automatic (DHCP) or a fixed list.</summary>
    public sealed class DnsSetting
    {
        public DnsMode Mode { get; private set; }
        /// <summary>For Static: the configured servers, in order. For Automatic: the servers currently handed out (display only).</summary>
        public IReadOnlyList<IPAddress> Servers { get; private set; }

        public static DnsSetting Auto(IEnumerable<IPAddress> effective = null) =>
            new DnsSetting { Mode = DnsMode.Automatic, Servers = (effective ?? Enumerable.Empty<IPAddress>()).ToList() };

        public static DnsSetting Static(IEnumerable<IPAddress> servers) =>
            new DnsSetting { Mode = DnsMode.Static, Servers = servers.ToList() };

        /// <summary>Same intent: both automatic, or the same fixed list in the same order.</summary>
        public bool SameAs(DnsSetting other)
        {
            if (other == null || Mode != other.Mode) return false;
            return Mode == DnsMode.Automatic || Servers.SequenceEqual(other.Servers);
        }

        public string Describe()
        {
            if (Mode == DnsMode.Static) return string.Join(", ", Servers.Select(s => s.ToString()));
            return Servers.Count == 0 ? "Automatic (from router)" : "Automatic (from router): " + string.Join(", ", Servers.Select(s => s.ToString()));
        }
    }

    public sealed class AdapterInfo
    {
        /// <summary>The adapter GUID in braces, for example {XXXXXXXX-XXXX-...}.</summary>
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public int Index { get; set; }
        public bool IsWireless { get; set; }
        public bool IsVirtual { get; set; }
        public bool HasIPv6 { get; set; }
        public DnsSetting V4 { get; set; }
        /// <summary>Null when the adapter has no IPv6.</summary>
        public DnsSetting V6 { get; set; }
        /// <summary>False when the previous settings could not be read reliably (then no Undo is possible).</summary>
        public bool Known { get; set; } = true;

        public string Display => Name + "  -  " + Description;
    }

    /// <summary>What to set. A null family is left untouched.</summary>
    public sealed class DnsRequest
    {
        public string AdapterId { get; set; }
        public DnsSetting V4 { get; set; }
        public DnsSetting V6 { get; set; }

        public bool IsAlreadyApplied(AdapterInfo a) =>
            (V4 == null || V4.SameAs(a.V4)) && (V6 == null || V6.SameAs(a.V6));
    }

    public enum Tool { Netsh, Ipconfig }

    /// <summary>One program to run: a tool plus its argument list. Never a shell string.</summary>
    public sealed class CommandStep
    {
        public Tool Tool { get; set; }
        public string[] Args { get; set; }
        /// <summary>If a critical step fails, the change is treated as failed.</summary>
        public bool Critical { get; set; } = true;
        public string Description { get; set; }
        public override string ToString() => Tool.ToString().ToLowerInvariant() + " " + string.Join(" ", Args);
    }
}
