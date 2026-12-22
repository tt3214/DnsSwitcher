using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using DnsSwitcher.Core;
using DnsSwitcher.Sys;
using WUH.Shared;

namespace DnsSwitcher.UI
{
    public sealed class MainForm : UtilityForm
    {
        private const string AppName = "DNS Switcher";
        private readonly string _sample;
        private readonly ElevatedAction _startAction;
        private readonly string _startError;
        private readonly IBackupStore _store = new FileBackupStore();

        private readonly StatusPanel _status;
        private readonly ComboBox _adapters;
        private readonly CheckBox _showVirtual;
        private readonly Label _current;
        private readonly ThemedListView _list;
        private readonly TableLayoutPanel _customPanel;
        private readonly TextBox _v4a, _v4b, _v6a, _v6b;
        private readonly CheckBox _useV6;
        private readonly Button _apply, _undo, _speed;
        private readonly Dictionary<string, string> _speeds = new Dictionary<string, string>();
        private bool _testing;
        private bool _loading;

        public MainForm(string[] args) : base(AppName, "Switch between DNS providers, and go back with one click.", 620)
        {
            var sampleValue = Environment.GetEnvironmentVariable("WUH_SAMPLE");
            _sample = string.IsNullOrEmpty(sampleValue) ? null : sampleValue;
            var parsed = ElevatedArgs.Parse(args);
            _startAction = parsed.Item1;
            _startError = parsed.Item2;

            _status = NewStatusPanel();
            _status.Visible = false;
            Root.Controls.Add(_status);

            Root.Controls.Add(FieldLabel("Network adapter"));
            _adapters = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Width = ContentWidth,
                BackColor = Theme.InputBackground,
                ForeColor = Theme.Text,
                DisplayMember = "Display",
                Margin = new Padding(0, 0, 0, S(2)),
                AccessibleName = "Network adapter",
            };
            Root.Controls.Add(_adapters);
            _showVirtual = Option("Also show virtual adapters (VPN, virtual machines)");
            Root.Controls.Add(_showVirtual);

            _current = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(ContentWidth, 0),
                Margin = new Padding(0, S(8), 0, S(2)),
                ForeColor = Theme.Text,
                UseMnemonic = false,
                AccessibleName = "Current DNS",
            };
            Root.Controls.Add(_current);

            Root.Controls.Add(FieldLabel("Choose a DNS provider"));
            _list = new ThemedListView(Theme)
            {
                Size = new Size(ContentWidth, S(196)),
                Margin = new Padding(0, S(2), 0, S(6)),
                AccessibleName = "DNS providers",
                ShowItemToolTips = true,
            };
            _list.Columns.Add("Provider", S(260));
            _list.Columns.Add("IPv4 servers", S(200));
            _list.Columns.Add("Speed", S(100));
            Root.Controls.Add(_list);

            _customPanel = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Visible = false, Margin = new Padding(0, 0, 0, S(4)) };
            _v4a = CustomBox("Custom IPv4 primary"); _v4b = CustomBox("Custom IPv4 secondary");
            _v6a = CustomBox("Custom IPv6 primary"); _v6b = CustomBox("Custom IPv6 secondary");
            _customPanel.Controls.Add(Cell("IPv4 primary"), 0, 0); _customPanel.Controls.Add(_v4a, 1, 0);
            _customPanel.Controls.Add(Cell("secondary"), 2, 0); _customPanel.Controls.Add(_v4b, 3, 0);
            _customPanel.Controls.Add(Cell("IPv6 primary"), 0, 1); _customPanel.Controls.Add(_v6a, 1, 1);
            _customPanel.Controls.Add(Cell("secondary"), 2, 1); _customPanel.Controls.Add(_v6b, 3, 1);
            Root.Controls.Add(_customPanel);

            _useV6 = Option("Also set the IPv6 servers of this provider");
            _useV6.Checked = true;
            Root.Controls.Add(_useV6);
            Root.Controls.Add(HintLabel("Changing DNS needs administrator permission. Windows asks when you apply. The connection may drop for a moment."));

            _apply = PrimaryButton("Apply…", 100);
            _undo = SecondaryButton("Undo", 80);
            _speed = SecondaryButton("Test speed", 110);
            var close = SecondaryButton("Close", 80);
            Root.Controls.Add(ButtonRow(close, _apply, _undo, _speed));
            Root.Controls.Add(FooterLabel("Version " + Version + "  ·  Speed test sends a lookup for example.com to each listed provider, nothing else is sent. Your previous settings are kept on this PC only."));

            _adapters.SelectedIndexChanged += (s, e) => { if (!_loading) OnAdapterChanged(); };
            _showVirtual.CheckedChanged += (s, e) => LoadAdapters(null);
            _list.SelectedIndexChanged += (s, e) => OnProviderChanged();
            _apply.Click += (s, e) => ApplyClicked();
            _undo.Click += (s, e) => UndoClicked();
            _speed.Click += (s, e) => TestSpeed();
            close.Click += (s, e) => Close();
            CancelButton = close;
            BuildProviderRows();
        }

        private TextBox CustomBox(string name) => new TextBox
        {
            Width = S(150), MaxLength = 45, BackColor = Theme.InputBackground, ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, S(3), S(8), S(3)), AccessibleName = name,
        };

        private Label Cell(string text) => new Label
        {
            Text = text, AutoSize = true, ForeColor = Theme.MutedText, Margin = new Padding(0, S(6), S(8), 0), UseMnemonic = false,
        };

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            LoadAdapters(_startAction?.AdapterId);
            ActiveControl = _list; // keep focus off the adapter box so it doesn't open highlighted
            if (_startError != null) ShowStatus(StatusKind.Warning, "Start-up options ignored.", _startError);
            else if (_startAction != null)
            {
                if (_sample == null && Elevation.IsElevated) RunAction(_startAction);
                else if (_sample == null) ShowStatus(StatusKind.Warning, "Nothing was changed.", "Use the Apply button. It asks for administrator permission when needed.");
            }
            if (_sample == "custom")
            {
                _list.Items[_list.Items.Count - 1].Selected = true;
                _v4a.Text = "198.51.100.53"; _v4b.Text = "203.0.113.53"; _v6a.Text = "2001:db8::53";
            }
            if (_sample != null) foreach (var kv in SampleData.Speeds()) _speeds[kv.Key] = kv.Value + " ms";
            if (_sample == "speed" || _sample == "custom") BuildProviderRows();
            if (_sample == "speed") _list.Items[3].Selected = true;
        }

        private AdapterInfo Adapter => _adapters.SelectedItem as AdapterInfo;
        private object SelectedRow => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag : null;

        private void ShowStatus(StatusKind kind, string message, string detail = null)
        {
            _status.Show(kind, message, detail);
            _status.Visible = true;
        }

        // ── adapters ──

        private void LoadAdapters(string selectId)
        {
            List<AdapterInfo> list;
            try
            {
                list = _sample != null ? SampleData.Adapters(_sample) : AdapterReader.Read(_showVirtual.Checked);
            }
            catch (System.Net.NetworkInformation.NetworkInformationException)
            {
                ShowStatus(StatusKind.Error, "Windows would not list the network adapters.", "Try again in a moment.");
                return;
            }
            var keep = selectId ?? Adapter?.Id;
            _loading = true;
            _adapters.BeginUpdate();
            _adapters.Items.Clear();
            foreach (var a in list) _adapters.Items.Add(a);
            _adapters.EndUpdate();
            var pick = list.FirstOrDefault(a => string.Equals(a.Id, keep, StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault();
            if (pick != null) _adapters.SelectedItem = pick;
            _loading = false;
            if (list.Count == 0)
                ShowStatus(StatusKind.Warning, "No connected network adapter was found.", "Connect to Wi-Fi or plug in a cable, then reopen DNS Switcher.");
            OnAdapterChanged();
        }

        private void OnAdapterChanged()
        {
            var a = Adapter;
            _current.Text = a == null ? "" :
                "Using now\nIPv4:  " + a.V4.Describe() + (a.V6 != null ? "\nIPv6:  " + a.V6.Describe() : "")
                + (a.Known ? "" : "\nThe current settings could not be read completely.");
            _useV6.Enabled = a != null && a.HasIPv6;
            BuildProviderRows();
            UpdateButtons();
        }

        private void OnProviderChanged()
        {
            var custom = SelectedRow as string == ProviderCatalog.CustomId;
            _customPanel.Visible = custom;
            _useV6.Visible = !custom;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            var a = Adapter;
            _apply.Enabled = a != null && SelectedRow != null && !_testing;
            _undo.Enabled = a != null && _sample == null && !_testing && ElevatedArgs.IsValidAdapterId(a.Id) && _store.Exists(a.Id);
            _speed.Enabled = !_testing;
        }

        // ── provider list ──

        private void BuildProviderRows()
        {
            var selected = SelectedRow;
            var inUse = ProviderCatalog.Match(Adapter?.V4);
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var p in ProviderCatalog.All)
            {
                var item = new ListViewItem(p.Name + (inUse == p ? "   (in use)" : "")) { Tag = p, ToolTipText = p.Note };
                item.SubItems.Add(p.IsAutomatic ? "From your router" : string.Join(", ", p.V4));
                item.SubItems.Add(_speeds.TryGetValue(p.Id, out var s) ? s : "");
                _list.Items.Add(item);
                if (selected == (object)p) item.Selected = true;
            }
            var custom = new ListViewItem("Custom…" + (inUse == null && Adapter != null && Adapter.V4.Mode == DnsMode.Static ? "   (in use)" : "")) { Tag = ProviderCatalog.CustomId, ToolTipText = "Type your own DNS server addresses." };
            custom.SubItems.Add("Type your own below");
            custom.SubItems.Add("");
            _list.Items.Add(custom);
            if (selected as string == ProviderCatalog.CustomId) custom.Selected = true;
            _list.EndUpdate();
            _list.FillLastColumn();
            OnProviderChanged();
        }

        // ── speed test ──

        private void TestSpeed()
        {
            if (_testing) return;
            if (_sample != null) { foreach (var kv in SampleData.Speeds()) _speeds[kv.Key] = kv.Value + " ms"; BuildProviderRows(); return; }
            _testing = true;
            UpdateButtons();
            _speeds.Clear();
            BuildProviderRows();
            ShowStatus(StatusKind.Progress, "Testing the speed of each provider…", "Sends one small lookup for " + DnsProbe.TestHost + " to each listed provider. This takes a few seconds.");
            var providers = ProviderCatalog.All.Where(p => !p.IsAutomatic).ToList();
            Task.Run(() =>
            {
                foreach (var p in providers)
                {
                    int? ms;
                    try { ms = DnsProbe.Measure(p.V4Addresses.First()); }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.Net.Sockets.SocketException) { ms = null; }
                    var text = ms.HasValue ? ms.Value + " ms" : "No answer";
                    var id = p.Id;
                    try { BeginInvoke((Action)(() => { _speeds[id] = text; BuildProviderRows(); })); }
                    catch (InvalidOperationException) { return; }
                }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _testing = false;
                        UpdateButtons();
                        var best = _speeds.Where(kv => kv.Value.EndsWith(" ms")).OrderBy(kv => int.Parse(kv.Value.Split(' ')[0])).FirstOrDefault();
                        if (best.Key == null) ShowStatus(StatusKind.Warning, "No provider answered.", "Your network may block direct DNS lookups, or you are offline. The result says nothing about the providers themselves.");
                        else ShowStatus(StatusKind.Success, "Speed test finished. Fastest from this PC right now: " + ProviderCatalog.Find(best.Key).Name + ".",
                            "Times vary from moment to moment and with where you are. Pick for privacy and features too.");
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        // ── apply / undo ──

        private ElevatedAction BuildAction()
        {
            var a = Adapter;
            var row = SelectedRow;
            var action = new ElevatedAction { Kind = ActionKind.Apply, AdapterId = a.Id };
            if (row is Provider p)
            {
                action.ProviderId = p.Id;
                action.IncludeV6 = _useV6.Enabled && _useV6.Checked;
                return action;
            }
            action.ProviderId = ProviderCatalog.CustomId;
            if (!ReadCustom(_v4a, _v4b, true, "IPv4", action.CustomV4) || !ReadCustom(_v6a, _v6b, false, "IPv6", action.CustomV6)) return null;
            if (action.CustomV4.Count + action.CustomV6.Count == 0)
            {
                ShowStatus(StatusKind.Warning, "Type at least one DNS server address.", "For example 1.1.1.1 for IPv4.");
                return null;
            }
            if (action.CustomV4.Count == 0 && action.CustomV6.Count > 0 && !a.HasIPv6)
            {
                ShowStatus(StatusKind.Warning, "This adapter has no IPv6.", "Type an IPv4 address instead.");
                return null;
            }
            return action;
        }

        private bool ReadCustom(TextBox first, TextBox second, bool v4, string family, List<IPAddress> into)
        {
            var a = first.Text.Trim(); var b = second.Text.Trim();
            if (a.Length == 0 && b.Length == 0) return true;
            if (a.Length == 0)
            {
                ShowStatus(StatusKind.Warning, "Fill in the primary " + family + " address first.", "The secondary one is only a backup for it.");
                first.Focus(); return false;
            }
            foreach (var pair in new[] { Tuple.Create(first, a, "primary"), Tuple.Create(second, b, "secondary") })
            {
                if (pair.Item2.Length == 0) continue;
                IPAddress ip; string err;
                var ok = v4 ? IpInput.TryParseV4(pair.Item2, out ip, out err) : IpInput.TryParseV6(pair.Item2, out ip, out err);
                if (!ok)
                {
                    ShowStatus(StatusKind.Warning, "The " + pair.Item3 + " " + family + " address " + err, "Check it for typos. Nothing was changed.");
                    pair.Item1.Focus(); return false;
                }
                if (into.Contains(ip))
                {
                    ShowStatus(StatusKind.Warning, "The two " + family + " addresses are the same.", "Use a different secondary address, or leave it empty.");
                    return false;
                }
                into.Add(ip);
            }
            return true;
        }

        private static string Describe(ElevatedAction a)
        {
            if (a.ProviderId == ProviderCatalog.CustomId)
                return "your custom servers" + (a.CustomV4.Count > 0 ? "\nIPv4: " + string.Join(", ", a.CustomV4) : "") + (a.CustomV6.Count > 0 ? "\nIPv6: " + string.Join(", ", a.CustomV6) : "");
            var p = ProviderCatalog.Find(a.ProviderId);
            if (p.IsAutomatic) return "Automatic (DHCP), the servers your router provides" + (a.IncludeV6 ? "\nfor IPv4 and IPv6" : "\nfor IPv4");
            return p.Name + "\nIPv4: " + string.Join(", ", p.V4) + (a.IncludeV6 ? "\nIPv6: " + string.Join(", ", p.V6) : "");
        }

        private void ApplyClicked()
        {
            var adapter = Adapter;
            if (adapter == null || SelectedRow == null) return;
            var action = BuildAction();
            if (action == null) return;
            var request = action.ToRequest(adapter.HasIPv6);
            if (request == null || (request.V4 == null && request.V6 == null)) { ShowStatus(StatusKind.Warning, "Nothing to change."); return; }
            if (request.IsAlreadyApplied(adapter))
            {
                ShowStatus(StatusKind.Info, "\"" + adapter.Name + "\" already uses these DNS servers.", "Nothing was changed.");
                return;
            }
            var text = "Change DNS for \"" + adapter.Name + "\" to:\n" + Describe(action) +
                       "\n\nYour internet connection may drop for a moment while this is applied." +
                       (Elevation.IsElevated ? "" : "\nWindows will ask for administrator permission, and DNS Switcher will restart to make the change.") +
                       (adapter.Known ? "\nYou can go back afterwards with Undo." : "\nUndo will not be available because the current settings could not be read.") +
                       "\n\nContinue?";
            if (MessageBox.Show(this, text, "Change DNS", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            StartAction(action);
        }

        private void UndoClicked()
        {
            var adapter = Adapter;
            if (adapter == null) return;
            var backup = _store.Load(adapter.Id);
            if (backup == null) { ShowStatus(StatusKind.Info, "There are no saved previous settings for this adapter."); UpdateButtons(); return; }
            var text = "Put the previous DNS settings of \"" + adapter.Name + "\" back?\n\nIPv4: " + backup.V4.Describe() +
                       (backup.V6 != null ? "\nIPv6: " + backup.V6.Describe() : "") +
                       "\n\nYour internet connection may drop for a moment." +
                       (Elevation.IsElevated ? "" : "\nWindows will ask for administrator permission, and DNS Switcher will restart to make the change.") + "\n\nContinue?";
            if (MessageBox.Show(this, text, "Undo", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            StartAction(new ElevatedAction { Kind = ActionKind.Undo, AdapterId = adapter.Id });
        }

        private void StartAction(ElevatedAction action)
        {
            if (_sample != null) { ShowStatus(StatusKind.Info, "Sample data: nothing was changed."); return; }
            if (Elevation.IsElevated) { RunAction(action); return; }
            if (Elevation.RestartElevated(ElevatedArgs.Build(action))) Close();
            else ShowStatus(StatusKind.Info, "Permission was not given.", "Nothing was changed.");
        }

        /// <summary>Runs in an elevated process only: changes DNS, clears the cache, checks the result.</summary>
        private void RunAction(ElevatedAction action)
        {
            ShowStatus(StatusKind.Progress, "Changing DNS settings…");
            Refresh();
            UseWaitCursor = true;
            ServiceOutcome outcome;
            string adapterName;
            try
            {
                var before = AdapterReader.ReadOne(action.AdapterId);
                if (before == null)
                {
                    ShowStatus(StatusKind.Error, "That network adapter is not connected any more.", "Nothing was changed.");
                    return;
                }
                adapterName = before.Name;
                var service = new DnsService(new NetshDnsApplier(new ProcessCommandRunner()), _store, AdapterReader.ReadOne);
                if (action.Kind == ActionKind.Undo) outcome = service.Undo(before);
                else
                {
                    var request = action.ToRequest(before.HasIPv6);
                    if (request == null || (request.V4 == null && request.V6 == null)) { ShowStatus(StatusKind.Warning, "Nothing to change."); return; }
                    outcome = service.Apply(before, request);
                }
            }
            finally { UseWaitCursor = false; }

            LoadAdapters(action.AdapterId);
            switch (outcome.Status)
            {
                case ServiceStatus.NoBackup:
                    ShowStatus(StatusKind.Warning, "No saved previous settings were found for \"" + adapterName + "\".", "Choose Automatic (DHCP) to return to the default.");
                    break;
                case ServiceStatus.Failed:
                    ShowStatus(StatusKind.Error, "DNS was not changed for \"" + adapterName + "\".",
                        "Windows reported an error (code " + outcome.ExitCode + ") during: " + outcome.FailedStep + "." +
                        (outcome.RolledBack ? " The previous settings were put back." : " Check the adapter's DNS in Windows Settings."));
                    break;
                default:
                    if (!outcome.Verified)
                        ShowStatus(StatusKind.Warning, "The change was sent, but DNS Switcher could not confirm it.", "Look at \"Using now\" above, or check the adapter in Windows Settings.");
                    else
                        ShowStatus(StatusKind.Success, action.Kind == ActionKind.Undo ? "Previous DNS settings restored for \"" + adapterName + "\"." : "DNS changed for \"" + adapterName + "\".",
                            outcome.CacheCleared ? "Checked and applied. The DNS cache was cleared." : "Checked and applied. The DNS cache could not be cleared; it refreshes by itself soon.");
                    break;
            }
        }
    }
}
