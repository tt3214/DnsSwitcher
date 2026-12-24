# DNS Switcher

Switch your PC between DNS providers, and go back with one click.
Part of Windows Utility Hub. One small `.exe`, no installer.

## Features
| Action | Notes |
|---|---|
| Adapters | Lists connected Wi-Fi and Ethernet adapters and their current DNS ("Automatic (from router)" for DHCP). VPN, virtual machine, Bluetooth and tunnel adapters are hidden unless you tick the box. |
| Providers | Automatic (DHCP), Cloudflare (1.1.1.1 / 1.0.0.1), Cloudflare for Families, malware blocking (1.1.1.2 / 1.0.0.2), Google (8.8.8.8 / 8.8.4.4), Quad9 (9.9.9.9 / 149.112.112.112), OpenDNS (208.67.222.222 / 208.67.220.220). Each has IPv6 too (see below). |
| Custom | Up to two IPv4 and two IPv6 servers. Loopback, 0.0.0.0, multicast, link-local and malformed addresses are refused. |
| Test speed | Sends one small lookup for example.com straight to each built-in provider (UDP port 53, 1.5 s timeout) and shows the median of up to three times. |
| Apply | Confirmation first, then Windows asks for administrator permission and DNS Switcher restarts to apply. |
| Undo | Puts back the exact previous setting (automatic, or the exact static list) of that adapter. |

IPv6 servers: Cloudflare 2606:4700:4700::1111 / ::1001, Cloudflare for Families ::1112 / ::1002, Google 2001:4860:4860::8888 / ::8844, Quad9 2620:fe::fe / 2620:fe::9, OpenDNS 2620:119:35::35 / 2620:119:53::53.

## What it changes
Only the DNS servers of the adapter you chose, with `netsh interface ipv4|ipv6 set|add dnsservers name=<interface index> ... validate=no` (or `source=dhcp` for automatic), and then `ipconfig /flushdns`. Nothing else.

## How it works
- Adapters and settings are read with .NET and the Tcpip registry keys (read-only, no admin needed).
- The elevated copy only accepts `--apply --adapter={GUID} --dns=<provider id>` (plus `--ipv6=0|1`, or validated `--v4=`/`--v6=` for custom) or `--undo --adapter={GUID}`. Anything else is refused. Provider addresses come from the built-in list, never from the arguments.
- Commands are run as argument lists from the Windows system folder, never as shell text built from user input. Only the exit codes are used.
- If a step fails, the previous settings are put back. After a change the adapter is read again to confirm.
- The previous settings are kept in `%LOCALAPPDATA%\WindowsUtilityHub\DnsSwitcher\` on this PC only. Nothing is sent anywhere except the optional speed test.

## Limitations
- Does not set up DNS over HTTPS. Windows may keep its own encrypted-DNS settings for known servers.
- Adapters on a company network may have DNS forced by policy.
- Undo remembers only the last change per adapter.

## Build and test
```powershell
cd source; dotnet build -c Release            # bin\Release\net48\DnsSwitcher.exe
cd ..\tests; dotnet run -c Release            # unit tests
dotnet run -c Release -- --live               # read-only checks of the real system, prints counts only
```
Tests never change DNS or any network setting. Applying is tested with fakes that record the exact commands.

## Screenshots
`WUH_SAMPLE=speed` (also `custom`, or any other value) shows made-up adapters and speeds so screenshots never reveal real network details. Without it the app reads Windows.

## Download and verify
- Download `DnsSwitcher.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/DnsSwitcher/releases/latest).
- Check the file before running it: `(Get-FileHash .\DnsSwitcher.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/dns-switcher

## Licence
[MIT](LICENSE).
