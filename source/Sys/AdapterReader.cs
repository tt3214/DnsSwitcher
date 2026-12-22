using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using DnsSwitcher.Core;
using Microsoft.Win32;

namespace DnsSwitcher.Sys
{
    /// <summary>Reads the connected network adapters and their DNS settings. Read-only.</summary>
    public static class AdapterReader
    {
        public static List<AdapterInfo> Read(bool includeVirtual)
        {
            var result = new List<AdapterInfo>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || !AdapterFilter.IsSupportedType(nic.NetworkInterfaceType)) continue;
                var info = Describe(nic);
                if (info == null) continue;
                if (info.IsVirtual && !includeVirtual) continue;
                result.Add(info);
            }
            return result.OrderByDescending(a => a.IsWireless).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static AdapterInfo ReadOne(string id)
        {
            return Read(true).FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        private static AdapterInfo Describe(NetworkInterface nic)
        {
            if (!ElevatedArgs.IsValidAdapterId(nic.Id)) return null;
            IPInterfaceProperties props;
            try { props = nic.GetIPProperties(); } catch (NetworkInformationException) { return null; }

            int index = 0;
            var hasV6 = false;
            try { index = props.GetIPv4Properties().Index; } catch (Exception ex) when (ex is NetworkInformationException || ex is PlatformNotSupportedException) { }
            try { var p6 = props.GetIPv6Properties(); hasV6 = true; if (index == 0) index = p6.Index; } catch (Exception ex) when (ex is NetworkInformationException || ex is PlatformNotSupportedException) { }
            if (index <= 0) return null;

            var effective = props.DnsAddresses.ToList();
            var known = true;
            var v4 = Build(nic.Id, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\", AddressFamily.InterNetwork, effective, ref known);
            DnsSetting v6 = hasV6
                ? Build(nic.Id, @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces\", AddressFamily.InterNetworkV6, effective, ref known)
                : null;

            return new AdapterInfo
            {
                Id = nic.Id.ToUpperInvariant(),
                Name = nic.Name,
                Description = nic.Description,
                Index = index,
                IsWireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                IsVirtual = AdapterFilter.IsVirtual(nic.Name, nic.Description),
                HasIPv6 = hasV6,
                V4 = v4,
                V6 = v6,
                Known = known,
            };
        }

        private static DnsSetting Build(string guid, string keyPath, AddressFamily family, List<IPAddress> effective, ref bool known)
        {
            string nameServer = null;
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(keyPath + guid))
                {
                    if (key == null) known = false;
                    else nameServer = key.GetValue("NameServer") as string;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)
            {
                known = false;
            }
            var staticList = NameServers.Parse(nameServer, family);
            if (staticList.Count > 0) return DnsSetting.Static(staticList);
            return DnsSetting.Auto(NameServers.Real(effective, family));
        }
    }
}
