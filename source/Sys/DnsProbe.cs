using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using DnsSwitcher.Core;

namespace DnsSwitcher.Sys
{
    /// <summary>Times a DNS lookup sent straight to one provider server (UDP port 53). Read-only. Refuses any address that is not a built-in provider.</summary>
    public static class DnsProbe
    {
        public const string TestHost = "example.com";
        private static readonly Random Rng = new Random();

        /// <summary>Median round-trip time in milliseconds of up to 3 lookups, or null if the server did not answer.</summary>
        public static int? Measure(IPAddress server, int timeoutMs = 1500)
        {
            if (!ProviderCatalog.IsProbeAddress(server)) throw new InvalidOperationException("Only built-in provider servers can be tested.");
            var times = new System.Collections.Generic.List<double>();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var t = Once(server, timeoutMs);
                if (t == null) { if (attempt == 0) return null; break; }
                times.Add(t.Value);
            }
            if (times.Count == 0) return null;
            times.Sort();
            return Math.Max(1, (int)Math.Round(times[times.Count / 2]));
        }

        private static double? Once(IPAddress server, int timeoutMs)
        {
            ushort id;
            lock (Rng) id = (ushort)Rng.Next(0, 65536);
            var query = DnsPacket.BuildQuery(id, TestHost);
            try
            {
                using (var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs })
                {
                    var buffer = new byte[512];
                    var sw = Stopwatch.StartNew();
                    socket.SendTo(query, new IPEndPoint(server, 53));
                    EndPoint from = new IPEndPoint(server.AddressFamily == AddressFamily.InterNetwork ? IPAddress.Any : IPAddress.IPv6Any, 0);
                    var n = socket.ReceiveFrom(buffer, ref from);
                    sw.Stop();
                    if (!((IPEndPoint)from).Address.Equals(server)) return null;
                    return DnsPacket.CheckReply(buffer, n, id) == DnsReply.Answer ? sw.Elapsed.TotalMilliseconds : (double?)null;
                }
            }
            catch (SocketException) { return null; }
        }
    }
}
