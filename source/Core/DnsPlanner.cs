using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DnsSwitcher.Core
{
    /// <summary>Turns a request into the exact commands that would be run. Pure data: nothing is executed here.</summary>
    public static class DnsPlanner
    {
        public static List<CommandStep> Plan(int ifIndex, DnsRequest request)
        {
            if (ifIndex <= 0 || ifIndex > 100000) throw new ArgumentOutOfRangeException(nameof(ifIndex));
            if (request == null || (request.V4 == null && request.V6 == null)) throw new ArgumentException("Nothing to apply.");
            var steps = new List<CommandStep>();
            AddFamily(steps, ifIndex, "ipv4", request.V4);
            AddFamily(steps, ifIndex, "ipv6", request.V6);
            return steps;
        }

        public static CommandStep FlushStep() => new CommandStep
        {
            Tool = Tool.Ipconfig,
            Args = new[] { "/flushdns" },
            Critical = false,
            Description = "Clear the DNS cache",
        };

        private static void AddFamily(List<CommandStep> steps, int ifIndex, string family, DnsSetting setting)
        {
            if (setting == null) return;
            var name = "name=" + ifIndex.ToString(CultureInfo.InvariantCulture);
            if (setting.Mode == DnsMode.Automatic)
            {
                steps.Add(new CommandStep
                {
                    Tool = Tool.Netsh,
                    Args = new[] { "interface", family, "set", "dnsservers", name, "source=dhcp" },
                    Description = family.ToUpperInvariant() + ": automatic (DHCP)",
                });
                return;
            }
            var servers = setting.Servers.Select(s => s.ToString()).ToList();
            if (servers.Count == 0 || servers.Count > 8) throw new ArgumentException("A static setting needs 1 to 8 servers.");
            steps.Add(new CommandStep
            {
                Tool = Tool.Netsh,
                Args = new[] { "interface", family, "set", "dnsservers", name, "source=static", "address=" + servers[0], "validate=no" },
                Description = family.ToUpperInvariant() + ": first server",
            });
            for (var i = 1; i < servers.Count; i++)
                steps.Add(new CommandStep
                {
                    Tool = Tool.Netsh,
                    Args = new[] { "interface", family, "add", "dnsservers", name, "address=" + servers[i], "index=" + (i + 1).ToString(CultureInfo.InvariantCulture), "validate=no" },
                    Description = family.ToUpperInvariant() + ": server " + (i + 1),
                });
        }
    }
}
