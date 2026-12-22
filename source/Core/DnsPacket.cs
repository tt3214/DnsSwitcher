using System;
using System.Collections.Generic;
using System.Text;

namespace DnsSwitcher.Core
{
    public enum DnsReply { Answer, NoAnswer, ServerError, WrongReply, Malformed }

    /// <summary>A minimal DNS query (type A, class IN) and a check of the reply. Used only for the speed test.</summary>
    public static class DnsPacket
    {
        public static byte[] BuildQuery(ushort id, string host)
        {
            var labels = (host ?? "").Split('.');
            if (labels.Length < 2) throw new ArgumentException("Host name needs at least two labels.");
            var bytes = new List<byte> { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (var label in labels)
            {
                var raw = Encoding.ASCII.GetBytes(label);
                if (raw.Length == 0 || raw.Length > 63) throw new ArgumentException("Bad label length.");
                bytes.Add((byte)raw.Length);
                bytes.AddRange(raw);
            }
            bytes.Add(0);
            bytes.AddRange(new byte[] { 0, 1, 0, 1 }); // QTYPE A, QCLASS IN
            return bytes.ToArray();
        }

        public static DnsReply CheckReply(byte[] reply, int length, ushort expectedId)
        {
            if (reply == null || length < 12 || length > reply.Length) return DnsReply.Malformed;
            var id = (ushort)((reply[0] << 8) | reply[1]);
            var flags = (reply[2] << 8) | reply[3];
            if (id != expectedId || (flags & 0x8000) == 0) return DnsReply.WrongReply;
            if ((flags & 0x000F) != 0) return DnsReply.ServerError;
            var answers = (reply[6] << 8) | reply[7];
            return answers > 0 ? DnsReply.Answer : DnsReply.NoAnswer;
        }
    }
}
