using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using DnsSwitcher.Core;
using DnsSwitcher.Sys;

namespace DnsSwitcher.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();
        private const string Guid1 = "{12345678-ABCD-4EF0-8123-0123456789AB}";

        // ---- fakes ----
        private sealed class FakeRunner : ICommandRunner
        {
            public readonly List<CommandStep> Ran = new List<CommandStep>();
            public Func<CommandStep, int> Behaviour = s => 0;
            public int Run(CommandStep step) { Ran.Add(step); return Behaviour(step); }
        }

        private sealed class MemoryStore : IBackupStore
        {
            public readonly Dictionary<string, Backup> Items = new Dictionary<string, Backup>();
            public void Save(Backup b) { Items[b.AdapterId] = b; }
            public Backup Load(string id) => Items.TryGetValue(id, out var b) ? b : null;
            public bool Exists(string id) => Items.ContainsKey(id);
            public void Delete(string id) { Items.Remove(id); }
        }

        private sealed class FakeApplier : IDnsApplier
        {
            public readonly List<DnsRequest> Requests = new List<DnsRequest>();
            public Func<int, ApplyResult> Behaviour = n => new ApplyResult { Success = true, CacheCleared = true };
            public ApplyResult Apply(int ifIndex, DnsRequest r) { Requests.Add(r); return Behaviour(Requests.Count); }
        }

        private static IPAddress Ip(string s) => IPAddress.Parse(s);
        private static DnsSetting St(params string[] ips) => DnsSetting.Static(ips.Select(Ip));
        private static AdapterInfo Adapter(DnsSetting v4, DnsSetting v6 = null, bool known = true) =>
            new AdapterInfo { Id = Guid1, Name = "Wi-Fi", Description = "Sample", Index = 12, HasIPv6 = v6 != null, V4 = v4, V6 = v6, Known = known };
        private static string Cmd(CommandStep s) => s.ToString();

        private static int Main(string[] args)
        {
            // ---- providers ----
            Run("Provider addresses are exactly the documented ones", () =>
            {
                void P(string id, string v4a, string v4b, string v6a, string v6b)
                {
                    var p = ProviderCatalog.Find(id);
                    Assert(p != null, id);
                    Assert(p.V4.SequenceEqual(new[] { v4a, v4b }), id + " v4");
                    Assert(p.V6.SequenceEqual(new[] { v6a, v6b }), id + " v6");
                }
                P("cloudflare", "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001");
                P("cloudflare-families", "1.1.1.2", "1.0.0.2", "2606:4700:4700::1112", "2606:4700:4700::1002");
                P("google", "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844");
                P("quad9", "9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9");
                P("opendns", "208.67.222.222", "208.67.220.220", "2620:119:35::35", "2620:119:53::53");
                Assert(ProviderCatalog.Find("auto").IsAutomatic && ProviderCatalog.All.Count == 6);
            });
            Run("Provider ids are unique and every address parses with the right family", () =>
            {
                Assert(ProviderCatalog.All.Select(p => p.Id).Distinct().Count() == ProviderCatalog.All.Count);
                foreach (var p in ProviderCatalog.All)
                {
                    Assert(p.V4Addresses.All(a => a.AddressFamily == AddressFamily.InterNetwork));
                    Assert(p.V6Addresses.All(a => a.AddressFamily == AddressFamily.InterNetworkV6));
                    Assert(p.V4.Length == p.V6.Length);
                }
            });
            Run("Probe addresses: only provider servers are allowed", () =>
            {
                Assert(ProviderCatalog.IsProbeAddress(Ip("1.1.1.1")) && ProviderCatalog.IsProbeAddress(Ip("2620:fe::fe")));
                Assert(!ProviderCatalog.IsProbeAddress(Ip("192.0.2.1")) && !ProviderCatalog.IsProbeAddress(Ip("8.8.8.9")) && !ProviderCatalog.IsProbeAddress(null));
                var threw = false;
                try { DnsProbe.Measure(Ip("192.0.2.53")); } catch (InvalidOperationException) { threw = true; }
                Assert(threw, "probe to a non-provider address was not refused");
            });
            Run("Provider matching by current IPv4 setting", () =>
            {
                Assert(ProviderCatalog.Match(St("1.1.1.1", "1.0.0.1")).Id == "cloudflare");
                Assert(ProviderCatalog.Match(DnsSetting.Auto()).Id == "auto");
                Assert(ProviderCatalog.Match(St("1.0.0.1", "1.1.1.1")) == null, "order matters");
                Assert(ProviderCatalog.Match(St("192.0.2.9")) == null && ProviderCatalog.Match(null) == null);
            });

            // ---- address validation ----
            Run("Valid IPv4 addresses are accepted", () =>
            {
                foreach (var ok in new[] { "1.1.1.1", " 8.8.4.4 ", "192.0.2.53", "10.0.0.1", "149.112.112.112", "223.255.255.254" })
                    Assert(IpInput.TryParseV4(ok, out var ip, out _) && ip != null, ok);
            });
            Run("Invalid IPv4 addresses are rejected with a message", () =>
            {
                foreach (var bad in new[] { "", " ", null, "1", "1.1.1", "1.1.1.1.1", "256.1.1.1", "1.1.1.256", "01.1.1.1", "1.1.1.01", "a.b.c.d", "1.1.1.1/24", "1.1.1.1:53", "1.1.1.1 8.8.8.8",
                    "1,1,1,1", "0.0.0.0", "127.0.0.1", "255.255.255.255", "224.0.0.1", "240.0.0.1", "169.254.1.1", "-1.1.1.1", "1.1.1.1;calc", "1.1.1.1&x", "\u0663.1.1.1", "1.1.1.1\n2.2.2.2", "0x08.8.8.8", "2606:4700:4700::1111" })
                {
                    Assert(!IpInput.TryParseV4(bad, out var ip, out var err) && ip == null && !string.IsNullOrEmpty(err), "accepted: " + (bad ?? "null"));
                }
            });
            Run("Valid IPv6 addresses are accepted", () =>
            {
                foreach (var ok in new[] { "2606:4700:4700::1111", "2001:4860:4860::8888", "2620:fe::fe", "2001:db8::53", " 2620:119:35::35 ", "fd00::1" })
                    Assert(IpInput.TryParseV6(ok, out var ip, out _) && ip.AddressFamily == AddressFamily.InterNetworkV6, ok);
            });
            Run("Invalid IPv6 addresses are rejected", () =>
            {
                foreach (var bad in new[] { "", null, "::", "::1", "fe80::1", "fe80::1%12", "ff02::1", "fec0::1", "::ffff:1.2.3.4", "1.1.1.1", "2606:4700:4700::1111/64", "[2606:4700::1]",
                    "2606:4700:4700::gggg", "2001:db8::1 2001:db8::2", "2001:db8::1;x", "12345::1", ":::", "2001:db8::1\n2001:db8::2" })
                    Assert(!IpInput.TryParseV6(bad, out var ip, out var err) && ip == null && !string.IsNullOrEmpty(err), "accepted: " + (bad ?? "null"));
            });

            // ---- command building (the exact commands that WOULD run) ----
            Run("Plan: IPv4 static with two servers uses set then add index=2", () =>
            {
                var steps = DnsPlanner.Plan(12, new DnsRequest { V4 = St("1.1.1.1", "1.0.0.1") });
                Assert(steps.Count == 2);
                Assert(Cmd(steps[0]) == "netsh interface ipv4 set dnsservers name=12 source=static address=1.1.1.1 validate=no", Cmd(steps[0]));
                Assert(Cmd(steps[1]) == "netsh interface ipv4 add dnsservers name=12 address=1.0.0.1 index=2 validate=no", Cmd(steps[1]));
                Assert(steps.All(s => s.Tool == Tool.Netsh && s.Critical));
            });
            Run("Plan: IPv6 static", () =>
            {
                var steps = DnsPlanner.Plan(5, new DnsRequest { V6 = St("2606:4700:4700::1111", "2606:4700:4700::1001") });
                Assert(Cmd(steps[0]) == "netsh interface ipv6 set dnsservers name=5 source=static address=2606:4700:4700::1111 validate=no", Cmd(steps[0]));
                Assert(Cmd(steps[1]) == "netsh interface ipv6 add dnsservers name=5 address=2606:4700:4700::1001 index=2 validate=no", Cmd(steps[1]));
            });
            Run("Plan: automatic uses source=dhcp, for IPv4 and IPv6", () =>
            {
                var steps = DnsPlanner.Plan(12, new DnsRequest { V4 = DnsSetting.Auto(), V6 = DnsSetting.Auto() });
                Assert(steps.Count == 2);
                Assert(Cmd(steps[0]) == "netsh interface ipv4 set dnsservers name=12 source=dhcp", Cmd(steps[0]));
                Assert(Cmd(steps[1]) == "netsh interface ipv6 set dnsservers name=12 source=dhcp", Cmd(steps[1]));
            });
            Run("Plan: an untouched family produces no steps; both families give IPv4 first", () =>
            {
                var both = DnsPlanner.Plan(3, new DnsRequest { V4 = St("9.9.9.9"), V6 = St("2620:fe::fe") });
                Assert(both.Count == 2 && Cmd(both[0]).Contains("ipv4") && Cmd(both[1]).Contains("ipv6"));
                Assert(DnsPlanner.Plan(3, new DnsRequest { V6 = DnsSetting.Auto() }).All(s => Cmd(s).Contains("ipv6")));
            });
            Run("Plan: a restored static list of three servers keeps the order", () =>
            {
                var steps = DnsPlanner.Plan(9, new DnsRequest { V4 = St("192.0.2.1", "192.0.2.2", "192.0.2.3") });
                Assert(steps.Count == 3 && Cmd(steps[2]) == "netsh interface ipv4 add dnsservers name=9 address=192.0.2.3 index=3 validate=no");
            });
            Run("Plan: flush step is ipconfig /flushdns and not critical", () =>
            {
                var f = DnsPlanner.FlushStep();
                Assert(Cmd(f) == "ipconfig /flushdns" && !f.Critical);
            });
            Run("Plan: bad input is refused", () =>
            {
                Throws(() => DnsPlanner.Plan(0, new DnsRequest { V4 = St("1.1.1.1") }));
                Throws(() => DnsPlanner.Plan(-4, new DnsRequest { V4 = St("1.1.1.1") }));
                Throws(() => DnsPlanner.Plan(5, new DnsRequest()));
                Throws(() => DnsPlanner.Plan(5, null));
                Throws(() => DnsPlanner.Plan(5, new DnsRequest { V4 = DnsSetting.Static(new IPAddress[0]) }));
            });
            Run("Every provider plan only contains safe tokens", () =>
            {
                foreach (var p in ProviderCatalog.All)
                {
                    var req = new DnsRequest { V4 = p.IsAutomatic ? DnsSetting.Auto() : DnsSetting.Static(p.V4Addresses), V6 = p.IsAutomatic ? DnsSetting.Auto() : DnsSetting.Static(p.V6Addresses) };
                    foreach (var s in DnsPlanner.Plan(12, req)) CommandLine.Join(s.Args);
                }
            });
            Run("CommandLine.Join rejects anything that is not a plain token", () =>
            {
                Assert(CommandLine.Join(new[] { "interface", "ipv4", "name=12" }) == "interface ipv4 name=12");
                foreach (var bad in new[] { "a b", "a;b", "a&b", "a|b", "\"x\"", "a\nb", "%PATH%", "a>b", "a^b", "", "$(x)", "`x`", "a'b", "a\\b" })
                    Throws(() => CommandLine.Join(new[] { "ok", bad }), "accepted: " + bad);
                Throws(() => CommandLine.Join(new string[0]));
                Throws(() => CommandLine.Join(new string[] { null }));
            });

            // ---- elevated arguments ----
            Run("Build and parse round trip for every provider", () =>
            {
                foreach (var p in ProviderCatalog.All)
                    foreach (var v6 in new[] { true, false })
                    {
                        var text = ElevatedArgs.Build(new ElevatedAction { Kind = ActionKind.Apply, AdapterId = Guid1, ProviderId = p.Id, IncludeV6 = v6 });
                        var parsed = ElevatedArgs.Parse(text.Split(' '));
                        Assert(parsed.Item2 == null && parsed.Item1 != null, text);
                        Assert(parsed.Item1.ProviderId == p.Id && parsed.Item1.IncludeV6 == v6 && parsed.Item1.AdapterId == Guid1);
                    }
            });
            Run("Build exact text", () =>
            {
                Assert(ElevatedArgs.Build(new ElevatedAction { Kind = ActionKind.Apply, AdapterId = Guid1, ProviderId = "google", IncludeV6 = true }) == "--apply --adapter=" + Guid1 + " --dns=google --ipv6=1");
                Assert(ElevatedArgs.Build(new ElevatedAction { Kind = ActionKind.Undo, AdapterId = Guid1 }) == "--undo --adapter=" + Guid1);
            });
            Run("Custom servers round trip", () =>
            {
                var a = new ElevatedAction { Kind = ActionKind.Apply, AdapterId = Guid1, ProviderId = "custom", CustomV4 = { Ip("198.51.100.53"), Ip("203.0.113.53") }, CustomV6 = { Ip("2001:db8::53") } };
                var text = ElevatedArgs.Build(a);
                Assert(text == "--apply --adapter=" + Guid1 + " --dns=custom --v4=198.51.100.53,203.0.113.53 --v6=2001:db8::53", text);
                var p = ElevatedArgs.Parse(text.Split(' ')).Item1;
                Assert(p != null && p.CustomV4.Count == 2 && p.CustomV6.Count == 1);
                var req = p.ToRequest(true);
                Assert(req.V4.Servers.Count == 2 && req.V6.Servers[0].Equals(Ip("2001:db8::53")));
                Assert(p.ToRequest(false).V6 == null, "IPv6 is skipped when the adapter has none");
            });
            Run("Parse rejects hostile or malformed arguments (never executes anything)", () =>
            {
                var hostile = new[]
                {
                    new[] { "--apply" },
                    new[] { "--apply", "--adapter=Wi-Fi", "--dns=google" },
                    new[] { "--apply", "--adapter=" + Guid1 + "&calc", "--dns=google" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=evil" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=google;calc" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=google", "--v4=1.1.1.1" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=custom" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=custom", "--v4=1.1.1.1,2.2.2.2,3.3.3.3" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=custom", "--v4=1.1.1.1,1.1.1.1" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=custom", "--v4=1.1.1.1, 8.8.8.8" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=custom", "--v4=127.0.0.1" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=custom", "--v4=evil.example.com" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=custom", "--v6=fe80::1" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=custom", "--v4=1.1.1.1", "--ipv6=1" },
                    new[] { "--apply", "--adapter=" + Guid1, "--dns=google", "--ipv6=yes" },
                    new[] { "--apply", "--undo", "--adapter=" + Guid1 },
                    new[] { "--apply", "--apply", "--adapter=" + Guid1, "--dns=google" },
                    new[] { "--apply", "--adapter=" + Guid1, "--adapter=" + Guid1, "--dns=google" },
                    new[] { "--undo", "--adapter=" + Guid1, "--dns=google" },
                    new[] { "--undo" },
                    new[] { "--unknown" },
                    new[] { "--apply=1", "--adapter=" + Guid1, "--dns=google" },
                    new[] { "netsh", "interface", "ip", "set" },
                    new[] { "--adapter=" + Guid1, "--dns=google" },
                    new[] { "" },
                    new string[] { null },
                };
                foreach (var h in hostile)
                {
                    var r = ElevatedArgs.Parse(h);
                    Assert(r.Item1 == null && !string.IsNullOrEmpty(r.Item2), "accepted: " + string.Join(" ", h.Select(x => x ?? "null")));
                }
            });
            Run("No arguments means no action and no error", () =>
            {
                var r = ElevatedArgs.Parse(new string[0]);
                Assert(r.Item1 == null && r.Item2 == null);
                r = ElevatedArgs.Parse(null);
                Assert(r.Item1 == null && r.Item2 == null);
            });
            Run("Adapter ids: only real GUIDs in braces", () =>
            {
                Assert(ElevatedArgs.IsValidAdapterId(Guid1) && ElevatedArgs.IsValidAdapterId(Guid1.ToLowerInvariant()));
                foreach (var bad in new[] { null, "", "12345678-ABCD-4EF0-8123-0123456789AB", "{12345678-ABCD-4EF0-8123-0123456789AB}x", "{1234}", "Wi-Fi", "{12345678-ABCD-4EF0-8123-0123456789AB}\n", "12" })
                    Assert(!ElevatedArgs.IsValidAdapterId(bad), "accepted " + bad);
                Throws(() => ElevatedArgs.Build(new ElevatedAction { Kind = ActionKind.Apply, AdapterId = "Wi-Fi", ProviderId = "google" }));
                Throws(() => ElevatedArgs.Build(new ElevatedAction { Kind = ActionKind.Apply, AdapterId = Guid1, ProviderId = "nope" }));
            });
            Run("Provider requests: addresses come from the catalog, IPv6 only when asked and available", () =>
            {
                var a = new ElevatedAction { Kind = ActionKind.Apply, AdapterId = Guid1, ProviderId = "quad9", IncludeV6 = true };
                var r = a.ToRequest(true);
                Assert(r.V4.Servers.Select(s => s.ToString()).SequenceEqual(new[] { "9.9.9.9", "149.112.112.112" }));
                Assert(r.V6.Servers.Select(s => s.ToString()).SequenceEqual(new[] { "2620:fe::fe", "2620:fe::9" }));
                Assert(a.ToRequest(false).V6 == null);
                a.IncludeV6 = false;
                Assert(a.ToRequest(true).V6 == null);
                var auto = new ElevatedAction { Kind = ActionKind.Apply, AdapterId = Guid1, ProviderId = "auto", IncludeV6 = true }.ToRequest(true);
                Assert(auto.V4.Mode == DnsMode.Automatic && auto.V6.Mode == DnsMode.Automatic);
            });

            // ---- name servers / adapters ----
            Run("Registry NameServer values parse", () =>
            {
                Assert(NameServers.Parse("1.1.1.1,1.0.0.1", AddressFamily.InterNetwork).Count == 2);
                Assert(NameServers.Parse("1.1.1.1 1.0.0.1", AddressFamily.InterNetwork).Count == 2);
                Assert(NameServers.Parse("", AddressFamily.InterNetwork).Count == 0 && NameServers.Parse(null, AddressFamily.InterNetwork).Count == 0);
                Assert(NameServers.Parse("1.1.1.1,junk,2606:4700:4700::1111", AddressFamily.InterNetwork).Count == 1);
                Assert(NameServers.Parse("2606:4700:4700::1111,1.1.1.1", AddressFamily.InterNetworkV6).Count == 1);
            });
            Run("Windows placeholder IPv6 DNS entries are ignored", () =>
            {
                var all = new[] { Ip("fec0:0:0:ffff::1"), Ip("fec0:0:0:ffff::2"), Ip("2001:db8::1"), Ip("192.0.2.1") };
                var v6 = NameServers.Real(all, AddressFamily.InterNetworkV6);
                Assert(v6.Count == 1 && v6[0].Equals(Ip("2001:db8::1")));
                Assert(NameServers.Real(all, AddressFamily.InterNetwork).Count == 1);
            });
            Run("Virtual and non-physical adapters are recognised", () =>
            {
                foreach (var v in new[] { "Hyper-V Virtual Ethernet Adapter", "vEthernet (Default Switch)", "VMware Virtual Ethernet Adapter for VMnet8", "TAP-Windows Adapter V9", "VirtualBox Host-Only Ethernet Adapter",
                    "WireGuard Tunnel", "Bluetooth Device (Personal Area Network)", "Tailscale Tunnel", "Fortinet VPN Virtual Adapter" })
                    Assert(AdapterFilter.IsVirtual(v, v), v);
                foreach (var real in new[] { "Intel(R) Wi-Fi 6 AX201 160MHz", "Realtek PCIe GbE Family Controller", "Intel(R) Ethernet Connection (7) I219-V", "Sample Wireless Adapter" })
                    Assert(!AdapterFilter.IsVirtual("Wi-Fi", real), real);
                var t = System.Net.NetworkInformation.NetworkInterfaceType.Loopback;
                Assert(!AdapterFilter.IsSupportedType(t) && !AdapterFilter.IsSupportedType(System.Net.NetworkInformation.NetworkInterfaceType.Tunnel));
                Assert(AdapterFilter.IsSupportedType(System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211) && AdapterFilter.IsSupportedType(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet));
            });
            Run("Setting descriptions and comparison", () =>
            {
                Assert(DnsSetting.Auto().Describe() == "Automatic (from router)");
                Assert(DnsSetting.Auto(new[] { Ip("192.0.2.1") }).Describe() == "Automatic (from router): 192.0.2.1");
                Assert(St("1.1.1.1", "1.0.0.1").Describe() == "1.1.1.1, 1.0.0.1");
                Assert(St("1.1.1.1").SameAs(St("1.1.1.1")) && !St("1.1.1.1").SameAs(St("1.1.1.1", "1.0.0.1")) && !St("1.1.1.1").SameAs(DnsSetting.Auto()));
                Assert(DnsSetting.Auto().SameAs(DnsSetting.Auto(new[] { Ip("192.0.2.1") })), "automatic ignores the handed-out list");
            });

            // ---- backup file ----
            Run("Backup round trip: automatic, static and no IPv6", () =>
            {
                foreach (var b in new[]
                {
                    new Backup { AdapterId = Guid1, V4 = DnsSetting.Auto(), V6 = DnsSetting.Auto() },
                    new Backup { AdapterId = Guid1, V4 = St("192.0.2.1", "192.0.2.2", "198.51.100.7"), V6 = St("2001:db8::1") },
                    new Backup { AdapterId = Guid1, V4 = St("1.1.1.1"), V6 = null },
                })
                {
                    var back = Backup.Parse(b.Serialize());
                    Assert(back != null && back.AdapterId == Guid1 && back.V4.SameAs(b.V4) && ((back.V6 == null) == (b.V6 == null)) && (b.V6 == null || back.V6.SameAs(b.V6)));
                }
            });
            Run("Backup parser rejects damaged or tampered files", () =>
            {
                var good = new Backup { AdapterId = Guid1, V4 = St("1.1.1.1"), V6 = null }.Serialize();
                Assert(Backup.Parse(good) != null);
                foreach (var bad in new[] { null, "", "junk", good.Replace("v4=static 1.1.1.1", "v4=static calc.exe"), good.Replace("v4=static 1.1.1.1", "v4=skip"),
                    good.Replace("adapter=" + Guid1, "adapter=Wi-Fi"), good.Replace("static 1.1.1.1", "static 1.1.1.1;x"), good.Replace("Backup 1", "Backup 2"), good.Replace("static 1.1.1.1", "static 2001:db8::1"),
                    good + "extra=1\n", good.Replace("v6=skip", "v6=static 1.1.1.1"), good.Replace("static 1.1.1.1", "static ") })
                    Assert(Backup.Parse(bad) == null, "accepted: " + (bad ?? "null"));
            });
            Run("File store: save, load, replace, delete, and refuse bad ids", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "wuh-dns-test-" + System.Guid.NewGuid().ToString("N"));
                try
                {
                    var store = new FileBackupStore(dir);
                    Assert(!store.Exists(Guid1) && store.Load(Guid1) == null);
                    store.Save(new Backup { AdapterId = Guid1, V4 = St("192.0.2.1"), V6 = null });
                    Assert(store.Exists(Guid1) && store.Load(Guid1).V4.Servers[0].Equals(Ip("192.0.2.1")));
                    store.Save(new Backup { AdapterId = Guid1, V4 = DnsSetting.Auto(), V6 = null });
                    Assert(store.Load(Guid1).V4.Mode == DnsMode.Automatic);
                    Assert(Directory.GetFiles(dir).Length == 1, "no leftover temp file");
                    File.WriteAllText(Directory.GetFiles(dir)[0], "garbage");
                    Assert(store.Load(Guid1) == null, "damaged file is ignored");
                    store.Delete(Guid1);
                    Assert(Directory.GetFiles(dir).Length == 0);
                    Throws(() => store.Load("..\\..\\evil"));
                    Throws(() => store.Save(new Backup { AdapterId = "..\\x", V4 = DnsSetting.Auto() }));
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            Run("Default backup folder is inside LocalAppData\\WindowsUtilityHub\\DnsSwitcher", () =>
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var field = typeof(FileBackupStore).GetField("_folder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var folder = (string)field.GetValue(new FileBackupStore());
                Assert(folder == Path.Combine(local, "WindowsUtilityHub", "DnsSwitcher"));
            });

            // ---- applying with a fake runner ----
            Run("NetshDnsApplier runs the plan in order, then flushes the cache", () =>
            {
                var runner = new FakeRunner();
                var r = new NetshDnsApplier(runner).Apply(12, new DnsRequest { V4 = St("8.8.8.8", "8.8.4.4"), V6 = St("2001:4860:4860::8888", "2001:4860:4860::8844") });
                Assert(r.Success && r.CacheCleared);
                Assert(runner.Ran.Select(Cmd).SequenceEqual(new[]
                {
                    "netsh interface ipv4 set dnsservers name=12 source=static address=8.8.8.8 validate=no",
                    "netsh interface ipv4 add dnsservers name=12 address=8.8.4.4 index=2 validate=no",
                    "netsh interface ipv6 set dnsservers name=12 source=static address=2001:4860:4860::8888 validate=no",
                    "netsh interface ipv6 add dnsservers name=12 address=2001:4860:4860::8844 index=2 validate=no",
                    "ipconfig /flushdns",
                }));
            });
            Run("A failing step stops the run, reports its exit code, and does not flush", () =>
            {
                var runner = new FakeRunner { Behaviour = s => s.Args.Contains("add") ? 1 : 0 };
                var r = new NetshDnsApplier(runner).Apply(12, new DnsRequest { V4 = St("8.8.8.8", "8.8.4.4"), V6 = St("2001:4860:4860::8888") });
                Assert(!r.Success && r.ExitCode == 1 && r.FailedStep != null);
                Assert(runner.Ran.Count == 2 && runner.Ran.All(s => s.Tool == Tool.Netsh));
            });
            Run("A failing flush is reported but the change still counts as applied", () =>
            {
                var runner = new FakeRunner { Behaviour = s => s.Tool == Tool.Ipconfig ? 1 : 0 };
                var r = new NetshDnsApplier(runner).Apply(12, new DnsRequest { V4 = DnsSetting.Auto() });
                Assert(r.Success && !r.CacheCleared);
            });

            // ---- service workflow ----
            Run("Apply saves a backup of the exact previous static list, then applies", () =>
            {
                var store = new MemoryStore(); var applier = new FakeApplier();
                var before = Adapter(St("192.0.2.1", "192.0.2.2"), DnsSetting.Auto());
                var req = new DnsRequest { AdapterId = Guid1, V4 = St("1.1.1.1", "1.0.0.1") };
                var after = Adapter(St("1.1.1.1", "1.0.0.1"), DnsSetting.Auto());
                var o = new DnsService(applier, store, id => after).Apply(before, req);
                Assert(o.Status == ServiceStatus.Success && o.Verified && o.CacheCleared);
                var b = store.Load(Guid1);
                Assert(b.V4.SameAs(St("192.0.2.1", "192.0.2.2")) && b.V6.Mode == DnsMode.Automatic);
                Assert(applier.Requests.Count == 1 && applier.Requests[0] == req);
            });
            Run("Apply from automatic records automatic, and Undo restores it then deletes the backup", () =>
            {
                var store = new MemoryStore(); var applier = new FakeApplier();
                var original = Adapter(DnsSetting.Auto(new[] { Ip("192.0.2.1") }), DnsSetting.Auto());
                var current = original;
                var svc = new DnsService(applier, store, id => current);
                current = Adapter(St("9.9.9.9", "149.112.112.112"), St("2620:fe::fe", "2620:fe::9"));
                svc.Apply(original, new DnsRequest { AdapterId = Guid1, V4 = current.V4, V6 = current.V6 });
                Assert(store.Load(Guid1).V4.Mode == DnsMode.Automatic);
                var changed = current;
                current = original;
                var o = svc.Undo(changed);
                Assert(o.Status == ServiceStatus.Success && o.Verified);
                Assert(applier.Requests.Last().V4.Mode == DnsMode.Automatic && applier.Requests.Last().V6.Mode == DnsMode.Automatic);
                Assert(!store.Exists(Guid1), "backup removed after a verified undo");
            });
            Run("Undo without a backup does nothing", () =>
            {
                var applier = new FakeApplier();
                var o = new DnsService(applier, new MemoryStore(), id => null).Undo(Adapter(DnsSetting.Auto()));
                Assert(o.Status == ServiceStatus.NoBackup && applier.Requests.Count == 0);
            });
            Run("Undo on an adapter that lost IPv6 skips the IPv6 step", () =>
            {
                var store = new MemoryStore(); var applier = new FakeApplier();
                store.Save(new Backup { AdapterId = Guid1, V4 = DnsSetting.Auto(), V6 = St("2001:db8::1") });
                new DnsService(applier, store, id => Adapter(DnsSetting.Auto())).Undo(Adapter(St("1.1.1.1")));
                Assert(applier.Requests[0].V6 == null);
            });
            Run("A failed apply is rolled back to the previous settings", () =>
            {
                var store = new MemoryStore();
                var applier = new FakeApplier { Behaviour = n => n == 1 ? new ApplyResult { Success = false, ExitCode = 1, FailedStep = "IPV4: server 2" } : new ApplyResult { Success = true } };
                var before = Adapter(St("192.0.2.1"), DnsSetting.Auto());
                var o = new DnsService(applier, store, id => before).Apply(before, new DnsRequest { AdapterId = Guid1, V4 = St("1.1.1.1", "1.0.0.1") });
                Assert(o.Status == ServiceStatus.Failed && o.RolledBack && o.ExitCode == 1);
                Assert(applier.Requests.Count == 2 && applier.Requests[1].V4.SameAs(St("192.0.2.1")) && applier.Requests[1].V6.Mode == DnsMode.Automatic);
            });
            Run("If the previous settings were not readable there is no backup and no rollback guess", () =>
            {
                var store = new MemoryStore();
                var applier = new FakeApplier { Behaviour = n => new ApplyResult { Success = false, ExitCode = 1, FailedStep = "x" } };
                var before = Adapter(DnsSetting.Auto(), null, known: false);
                var o = new DnsService(applier, store, id => before).Apply(before, new DnsRequest { AdapterId = Guid1, V4 = St("1.1.1.1") });
                Assert(o.Status == ServiceStatus.Failed && !o.RolledBack && applier.Requests.Count == 1 && !store.Exists(Guid1));
            });
            Run("A change that did not take effect is reported as not verified", () =>
            {
                var before = Adapter(St("192.0.2.1"));
                var o = new DnsService(new FakeApplier(), new MemoryStore(), id => before).Apply(before, new DnsRequest { AdapterId = Guid1, V4 = St("1.1.1.1") });
                Assert(o.Status == ServiceStatus.Success && !o.Verified);
            });
            Run("Applying what is already set does not overwrite the saved backup", () =>
            {
                var store = new MemoryStore();
                store.Save(new Backup { AdapterId = Guid1, V4 = DnsSetting.Auto(), V6 = null });
                var cur = Adapter(St("1.1.1.1", "1.0.0.1"));
                new DnsService(new FakeApplier(), store, id => cur).Apply(cur, new DnsRequest { AdapterId = Guid1, V4 = St("1.1.1.1", "1.0.0.1") });
                Assert(store.Load(Guid1).V4.Mode == DnsMode.Automatic);
            });

            // ---- DNS packets ----
            Run("DNS query bytes are exactly right for example.com", () =>
            {
                var q = DnsPacket.BuildQuery(0xABCD, "example.com");
                var expected = new byte[] { 0xAB, 0xCD, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0, 7, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e', 3, (byte)'c', (byte)'o', (byte)'m', 0, 0, 1, 0, 1 };
                Assert(q.SequenceEqual(expected), BitConverter.ToString(q));
                Throws(() => DnsPacket.BuildQuery(1, "localhost"));
                Throws(() => DnsPacket.BuildQuery(1, "a..com"));
                Throws(() => DnsPacket.BuildQuery(1, new string('a', 64) + ".com"));
            });
            Run("DNS reply checking", () =>
            {
                byte[] R(ushort id, int flags, int answers) => new byte[] { (byte)(id >> 8), (byte)id, (byte)(flags >> 8), (byte)flags, 0, 1, (byte)(answers >> 8), (byte)answers, 0, 0, 0, 0 };
                Assert(DnsPacket.CheckReply(R(7, 0x8180, 1), 12, 7) == DnsReply.Answer);
                Assert(DnsPacket.CheckReply(R(7, 0x8180, 0), 12, 7) == DnsReply.NoAnswer);
                Assert(DnsPacket.CheckReply(R(7, 0x8183, 0), 12, 7) == DnsReply.ServerError);
                Assert(DnsPacket.CheckReply(R(8, 0x8180, 1), 12, 7) == DnsReply.WrongReply);
                Assert(DnsPacket.CheckReply(R(7, 0x0100, 1), 12, 7) == DnsReply.WrongReply, "a query is not a reply");
                Assert(DnsPacket.CheckReply(new byte[5], 5, 7) == DnsReply.Malformed && DnsPacket.CheckReply(null, 0, 7) == DnsReply.Malformed);
                Assert(DnsPacket.CheckReply(R(7, 0x8180, 1), 99, 7) == DnsReply.Malformed);
            });

            // ---- sample data ----
            Run("Sample data uses documentation addresses and made-up GUIDs only", () =>
            {
                foreach (var name in new[] { "1", "speed", "custom" })
                    foreach (var a in SampleData.Adapters(name))
                    {
                        Assert(a.Id.StartsWith("{00000000-"));
                        foreach (var ip in a.V4.Servers.Concat(a.V6.Servers))
                            Assert(ProviderCatalog.IsProbeAddress(ip) || ip.ToString().StartsWith("192.0.2.") || ip.ToString().StartsWith("198.51.100.") || ip.ToString().StartsWith("203.0.113."));
                    }
                Assert(SampleData.Speeds().Count == 5);
            });

            if (args.Contains("--live")) Live();

            Console.WriteLine();
            Console.WriteLine(_passed + " passed, " + Failures.Count + " failed");
            foreach (var f in Failures) Console.WriteLine("FAILED: " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        /// <summary>Read-only checks against the real system. Nothing is changed, and no names, addresses or settings are printed.</summary>
        private static void Live()
        {
            Console.WriteLine();
            Console.WriteLine("Live tests (read-only, results shown as counts or yes/no only)");
            Run("LIVE: adapters can be listed and every one has a valid GUID and index", () =>
            {
                var all = AdapterReader.Read(true);
                var shown = AdapterReader.Read(false);
                Console.WriteLine("       connected adapters incl. virtual: " + all.Count + ", shown by default: " + shown.Count);
                Assert(all.Count >= shown.Count);
                foreach (var a in all)
                    Assert(ElevatedArgs.IsValidAdapterId(a.Id) && a.Index > 0 && a.V4 != null && (a.HasIPv6 == (a.V6 != null)));
                Assert(shown.All(a => !a.IsVirtual));
            });
            Run("LIVE: DNS settings could be read for each adapter (registry)", () =>
            {
                var all = AdapterReader.Read(true);
                Console.WriteLine("       adapters with readable settings: " + all.Count(a => a.Known) + " of " + all.Count);
                Console.WriteLine("       adapters using static IPv4 DNS: " + all.Count(a => a.V4.Mode == DnsMode.Static) + ", automatic: " + all.Count(a => a.V4.Mode == DnsMode.Automatic));
                Assert(all.All(a => a.Known));
            });
            Run("LIVE: one adapter can be re-read by its id, an unknown id gives nothing", () =>
            {
                var first = AdapterReader.Read(true).FirstOrDefault();
                if (first != null) Assert(AdapterReader.ReadOne(first.Id)?.Index == first.Index);
                Assert(AdapterReader.ReadOne("{00000000-0000-4000-8000-0000000000FF}") == null);
            });
            Run("LIVE: the real file store writes only below a temporary test folder", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "wuh-dns-live-" + System.Guid.NewGuid().ToString("N"));
                try
                {
                    var s = new FileBackupStore(dir);
                    s.Save(new Backup { AdapterId = Guid1, V4 = DnsSetting.Auto(), V6 = null });
                    Assert(s.Exists(Guid1));
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
            Run("LIVE: speed test sends a lookup to each built-in provider (informational: depends on your network)", () =>
            {
                var answered = 0; var total = 0;
                foreach (var p in ProviderCatalog.All.Where(x => !x.IsAutomatic))
                {
                    total++;
                    var ms = DnsProbe.Measure(p.V4Addresses.First());
                    if (ms.HasValue) { answered++; Assert(ms.Value >= 1 && ms.Value < 1500); }
                }
                Console.WriteLine("       providers that answered: " + answered + " of " + total);
            });
        }

        private static void Throws(Action a, string message = "expected an exception")
        {
            try { a(); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) { return; }
            throw new Exception(message);
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("  ok   " + name);
            }
            catch (Exception ex)
            {
                Failures.Add(name + ": " + ex.Message);
                Console.WriteLine("  FAIL " + name + ": " + ex.Message);
            }
        }

        private static void Assert(bool condition, string message = "assertion failed")
        {
            if (!condition) throw new Exception(message);
        }
    }
}
