# DNS Switcher: testing record

Only results that were actually observed are recorded here.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Date | 2026-12-20/21 |
| Rights | Standard (not elevated) process |

## Safety rule during development
No DNS or network setting of the test PC was changed, no `ipconfig /flushdns` was run, and the real applier was never executed.

## Automated tests
`cd tests; dotnet run -c Release -- --live`: 51 passed, 0 failed (46 unit, 5 live).
- Unit tests: the exact provider addresses (IPv4 and IPv6); the speed-test target allow-list (a non-provider address is refused); strict IPv4 and IPv6 validation with many hostile inputs;
  the exact netsh and ipconfig commands the app would run (static, second server with `index=2`, three servers, DHCP, IPv6, untouched family), as data;
  argument-list safety (spaces, `;`, `&`, quotes, newlines rejected); the elevated start-up arguments (round trip, 26 hostile or malformed forms refused);
  registry NameServer parsing and Windows placeholder IPv6 entries; virtual-adapter detection; backup file format (round trip, tampered files refused) and the file store in a temporary folder;
  the apply/undo workflow with fakes (backup of the exact previous list, rollback on failure, no backup when the previous state is unreadable, verification, flush failure);
  DNS query bytes and reply checks; sample data uses documentation addresses only.
- Live tests (read-only; only counts or yes/no are printed):
  - Connected adapters can be listed, each with a valid GUID and interface index; virtual ones are hidden by default. Observed.
  - The DNS settings of every connected adapter could be read from the registry. Observed.
  - An adapter can be re-read by its id; an unknown id gives nothing. Observed.
  - The speed test got an answer from all 5 built-in providers (needs an open network, so it can differ elsewhere). Observed.
  - The file store works in a temporary folder. Observed.

## Manual checks
- [x] The release exe (99328 bytes) starts with sample data and shows adapters, provider list, speeds and the custom entry fields in light and dark mode without clipped text.
- [x] Microsoft Defender found no threats in the release exe.

## Not tested
- [ ] **Applying DNS for real**: the netsh commands, the administrator restart, the confirmation dialog flow, the flush, rollback and Undo were never run on a real adapter. Only the command text is unit-tested. Whether `name=<interface index>` is accepted by netsh on every Windows version has not been observed.
- [ ] The confirmation dialogs and the UAC prompt in the real window.
- [ ] IPv6 changes on a real adapter, adapters without IPv6, and adapters with several static servers.
- [ ] Wi-Fi vs Ethernet on a real change, VPN adapters, adapters with DNS over HTTPS configured, company policy-managed DNS.
- [ ] The speed test on a network that blocks UDP port 53.
- [ ] Windows 10. High DPI (150 % and above). Keyboard-only use and screen readers.
