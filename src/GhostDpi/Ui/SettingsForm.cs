using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GhostDpi
{
    /// <summary>Advanced settings. Everything lives here so the main screen stays minimal.</summary>
    internal sealed class SettingsForm : Form
    {
        internal const int LogicalWidth = 440;
        internal const int LogicalHeight = 528;

        private static readonly StartPolicy[] Policies = { StartPolicy.Manual, StartPolicy.Boot, StartPolicy.Discord };

        private readonly AppController _controller;
        private readonly Theme _theme;
        private readonly UiScale _ui;
        private readonly bool _live;

        private readonly Label _scopeTitle = new Label { Name = "scopeTitle" };
        private readonly Button _discordScope = new Button { Name = "discordScope" };
        private readonly Button _browserScope = new Button { Name = "browserScope" };
        private readonly Button _generalScope = new Button { Name = "generalScope" };
        private readonly Label _methodTitle = new Label { Name = "methodTitle" };
        private readonly ThemedComboBox _methodCombo = new ThemedComboBox { Name = "methodCombo" };
        private readonly Button _autoFind = new Button { Name = "autoFind" };
        private readonly Label _progress = new Label { Name = "progress" };
        private readonly Label _dnsTitle = new Label { Name = "dnsTitle" };
        private readonly ThemedComboBox _dnsCombo = new ThemedComboBox { Name = "dnsCombo" };
        private readonly Label _policyTitle = new Label { Name = "policyTitle" };
        private readonly ThemedComboBox _policyCombo = new ThemedComboBox { Name = "policyCombo" };
        private readonly CheckBox _trayStart = new CheckBox { Name = "trayStart" };
        private readonly CheckBox _selfHeal = new CheckBox { Name = "selfHeal" };
        private readonly Button _test = new Button { Name = "test" };
        private readonly Button _diag = new Button { Name = "diag" };
        private readonly Button _log = new Button { Name = "log" };
        private readonly Button _update = new Button { Name = "update" };
        private readonly Button _remove = new Button { Name = "remove" };
        private readonly Button _close = new Button { Name = "close" };
        private readonly Label _result = new Label { Name = "result" };

        private bool _loading;
        private bool _toolRunning;

        public SettingsForm(AppController controller, Theme theme, float scale, bool live = true)
        {
            _controller = controller ?? throw new ArgumentNullException(nameof(controller));
            _theme = theme ?? Theme.Dark;
            _ui = new UiScale(UiScale.FitToScreen(scale, LogicalWidth, LogicalHeight));
            _live = live;

            BuildWindow();
            BuildScope();
            BuildMethod();
            BuildDnsAndPolicy();
            BuildCheckboxes();
            BuildTools();
            ApplyTheme();
            LoadFromSettings();
            UpdateEnabled();

            _controller.StateChanged += OnControllerStateChanged;
        }

        internal string ResultText => _result.Text;

        internal float ScaleFactor => _ui.Factor;

        // ---------- UI construction ----------

        private void BuildWindow()
        {
            Text = "Ayarlar - " + AppInfo.Title;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = _ui.Size(LogicalWidth, LogicalHeight);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = _ui.Font(9.5f);
            CancelButton = _close;
        }

        private void BuildScope()
        {
            Title(_scopeTitle, "Koruma kapsamı", 32, 14, 376);
            Segment(_discordScope, ProtectionScope.Discord, 32, 120);
            Segment(_browserScope, ProtectionScope.Browser, 160, 136);
            Segment(_generalScope, ProtectionScope.General, 304, 104);
        }

        private void BuildMethod()
        {
            Title(_methodTitle, "DPI yöntemi (internet sağlayıcısına göre değişir)", 32, 88, 376);
            Combo(_methodCombo, 32, 112, 252);
            _methodCombo.Items.AddRange(MethodCatalog.All.Cast<object>().ToArray());
            _methodCombo.SelectedIndexChanged += (s, e) =>
            {
                if (!_loading)
                {
                    RunUi(() => ChooseMethodAsync(_methodCombo.SelectedIndex));
                }
            };

            _autoFind.Text = "Otomatik Ayarla";
            ActionButton(_autoFind, 292, 110, 116, 30);
            _autoFind.Click += (s, e) => RunUi(AutoFindAsync);

            _progress.AutoSize = false;
            _progress.Bounds = _ui.Rect(32, 146, 376, 36);
            _progress.Font = _ui.Font(8.5f);
            _progress.UseMnemonic = false;
            Controls.Add(_progress);
        }

        private void BuildDnsAndPolicy()
        {
            Title(_dnsTitle, "DNS sunucusu", 32, 188, 184);
            Combo(_dnsCombo, 32, 212, 184);
            foreach (var choice in DnsCatalog.Choices)
            {
                _dnsCombo.Items.Add(new ChoiceItem<string>(choice, DnsCatalog.ChoiceLabel(choice)));
            }
            _dnsCombo.SelectedIndexChanged += (s, e) =>
            {
                if (!_loading)
                {
                    RunUi(() => ChooseDnsAsync(_dnsCombo.SelectedIndex));
                }
            };

            Title(_policyTitle, "Korumayı başlat", 224, 188, 184);
            Combo(_policyCombo, 224, 212, 184);
            _policyCombo.Items.Add(new ChoiceItem<StartPolicy>(StartPolicy.Manual, "Elle (START ile)"));
            _policyCombo.Items.Add(new ChoiceItem<StartPolicy>(StartPolicy.Boot, "Windows açılınca"));
            _policyCombo.Items.Add(new ChoiceItem<StartPolicy>(StartPolicy.Discord, "Discord açılınca"));
            _policyCombo.SelectedIndexChanged += (s, e) =>
            {
                if (!_loading)
                {
                    RunUi(() => ChoosePolicyAsync(_policyCombo.SelectedIndex));
                }
            };
        }

        private void BuildCheckboxes()
        {
            Check(_trayStart, "Paneli oturum açılınca tepside başlat", 256);
            _trayStart.CheckedChanged += (s, e) =>
            {
                if (!_loading)
                {
                    ToggleTrayStart();
                }
            };
            Check(_selfHeal, "Bağlantı koparsa yöntemi otomatik değiştir", 286);
            _selfHeal.CheckedChanged += (s, e) =>
            {
                if (!_loading)
                {
                    _controller.SetSelfHeal(_selfHeal.Checked);
                }
            };
        }

        private void BuildTools()
        {
            Tool(_test, "Bağlantı Testi", 32, 328, TestAsync);
            Tool(_diag, "Tanılama Raporu", 224, 328, DiagnosticsAsync);
            Tool(_log, "Günlüğü Aç", 32, 372, () =>
            {
                Logger.Append("log opened");
                if (_live)
                {
                    Shell.OpenInNotepad(Logger.LogPath);
                }
                return Task.CompletedTask;
            });
            Tool(_update, "Güncelleme Denetle", 224, 372, CheckUpdateAsync);
            Tool(_remove, "Servisi Kaldır", 32, 416, RemoveAsync);
            _close.Text = "Kapat";
            ActionButton(_close, 224, 416, 184, 36);
            _close.DialogResult = DialogResult.Cancel;

            _result.AutoSize = false;
            _result.Bounds = _ui.Rect(16, 462, 408, 52);
            _result.TextAlign = ContentAlignment.MiddleCenter;
            _result.Font = _ui.Font(9f, FontStyle.Bold);
            _result.UseMnemonic = false;
            Controls.Add(_result);
        }

        private void Title(Label label, string text, int x, int y, int width)
        {
            label.Text = text;
            label.AutoSize = false;
            label.Bounds = _ui.Rect(x, y, width, 22);
            label.Font = _ui.Font(9f, FontStyle.Bold);
            label.UseMnemonic = false;
            Controls.Add(label);
        }

        private void Segment(Button button, ProtectionScope scope, int x, int width)
        {
            button.Text = ScopeCatalog.Name(scope);
            button.Click += (s, e) => RunUi(() => ChooseScopeAsync(scope));
            button.Bounds = _ui.Rect(x, 38, width, 36);
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.UseMnemonic = false;
            Controls.Add(button);
        }

        private void Combo(ThemedComboBox combo, int x, int y, int width)
        {
            combo.Font = _ui.Font(9.5f);
            combo.ItemHeight = _ui.S(22);
            combo.HighlightColor = _theme.Accent;
            combo.Location = _ui.Point(x, y);
            combo.Width = _ui.S(width);
            combo.MaxDropDownItems = 10;
            Controls.Add(combo);
        }

        private void Check(CheckBox check, string text, int y)
        {
            check.Text = text;
            check.AutoSize = false;
            check.Bounds = _ui.Rect(32, y, 376, 26);
            check.Cursor = Cursors.Hand;
            check.UseMnemonic = false;
            Controls.Add(check);
        }

        private void ActionButton(Button button, int x, int y, int width, int height)
        {
            button.Bounds = _ui.Rect(x, y, width, height);
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.UseMnemonic = false;
            Controls.Add(button);
        }

        private void Tool(Button button, string text, int x, int y, Func<Task> action)
        {
            button.Text = text;
            ActionButton(button, x, y, 184, 36);
            button.Click += (s, e) => RunUi(action);
        }

        // ---------- theme / state ----------

        private void ApplyTheme()
        {
            BackColor = _theme.Bg;
            ForeColor = _theme.Text;
            foreach (var label in new[] { _scopeTitle, _methodTitle, _dnsTitle, _policyTitle })
            {
                label.ForeColor = _theme.TextDim;
                label.BackColor = _theme.Bg;
            }
            _progress.ForeColor = _theme.TextDim;
            _progress.BackColor = _theme.Bg;
            _result.BackColor = _theme.Bg;
            foreach (var check in new[] { _trayStart, _selfHeal })
            {
                check.ForeColor = _theme.Text;
                check.BackColor = _theme.Bg;
            }
            foreach (var button in new[] { _autoFind, _test, _diag, _log, _update, _close })
            {
                button.ForeColor = _theme.Text;
                button.BackColor = _theme.Surface;
                button.FlatAppearance.BorderColor = _theme.SurfaceBorder;
            }
            _remove.ForeColor = Theme.Red;
            _remove.BackColor = _theme.Surface;
            _remove.FlatAppearance.BorderColor = _theme.SurfaceBorder;
            foreach (var combo in new[] { _methodCombo, _dnsCombo, _policyCombo })
            {
                combo.ForeColor = _theme.Text;
                combo.BackColor = _theme.Surface;
            }
            ApplySegments();
        }

        private void ApplySegments()
        {
            var scope = _controller.Settings.Scope;
            ApplySegment(_discordScope, scope == ProtectionScope.Discord);
            ApplySegment(_browserScope, scope == ProtectionScope.Browser);
            ApplySegment(_generalScope, scope == ProtectionScope.General);
        }

        private void ApplySegment(Button button, bool selected)
        {
            button.BackColor = selected ? _theme.Accent : _theme.Surface;
            button.ForeColor = selected ? Color.White : _theme.TextDim;
            button.FlatAppearance.BorderColor = selected ? _theme.Accent : _theme.SurfaceBorder;
            button.AccessibleDescription = selected ? "seçili" : "";
        }

        /// <summary>Puts every control back in line with the settings (also after a failed change).</summary>
        internal void LoadFromSettings()
        {
            _loading = true;
            try
            {
                var settings = _controller.Settings;
                _methodCombo.SelectedIndex = Math.Max(0, MethodCatalog.IndexOf(settings.Method));
                var dnsIndex = DnsCatalog.Choices.ToList().IndexOf(DnsCatalog.NormalizeChoice(settings.DnsChoice));
                _dnsCombo.SelectedIndex = Math.Max(0, dnsIndex);
                _policyCombo.SelectedIndex = Math.Max(0, Array.IndexOf(Policies, settings.Policy));
                _selfHeal.Checked = settings.SelfHeal;
                _trayStart.Checked = _live && _controller.IsStartupEnabled();
                ApplySegments();
                ShowMethodHint();
            }
            finally
            {
                _loading = false;
            }
        }

        private void ShowMethodHint()
        {
            if (_controller.IsTuning)
            {
                return;
            }
            var settings = _controller.Settings;
            _progress.Text = settings.Method.Hint + (settings.MethodVerified ? "" : " · henüz doğrulanmadı");
        }

        private void OnControllerStateChanged(object sender, EventArgs e)
        {
            if (IsDisposed)
            {
                return;
            }
            if (InvokeRequired)
            {
                BeginInvoke(new Action(UpdateEnabled));
            }
            else
            {
                UpdateEnabled();
            }
        }

        internal void UpdateEnabled()
        {
            var busy = _controller.IsBusy || _toolRunning;
            foreach (Control control in new Control[]
            {
                _discordScope, _browserScope, _generalScope, _methodCombo, _dnsCombo, _policyCombo,
                _trayStart, _selfHeal, _test, _diag, _update, _remove,
            })
            {
                control.Enabled = !busy;
            }
            _autoFind.Enabled = !busy || _controller.IsTuning;
            _autoFind.Text = _controller.IsTuning ? "Durdur" : "Otomatik Ayarla";
            if (_controller.IsTuning)
            {
                _progress.Text = (_controller.BusyText ?? "") + " · " + (_controller.BusyDetail ?? "");
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle, _theme.IsDark);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _controller.StateChanged -= OnControllerStateChanged;
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _controller.StateChanged -= OnControllerStateChanged;
                _ui.Dispose();
            }
            base.Dispose(disposing);
        }

        // ---------- actions (internal so tests can drive them) ----------

        internal async Task ChooseScopeAsync(ProtectionScope scope)
        {
            var result = await _controller.SetScopeAsync(scope);
            if (IsDisposed)
            {
                return;
            }
            ApplySegments();
            Report(result, ScopeCatalog.Name(scope) + " için uygulandı");
        }

        internal async Task ChooseMethodAsync(int index)
        {
            if (index < 0 || index >= MethodCatalog.All.Count)
            {
                return;
            }
            var result = await _controller.SetMethodAsync(MethodCatalog.All[index].Id);
            if (IsDisposed)
            {
                return;
            }
            Report(result, "Yöntem uygulandı: " + MethodCatalog.All[index].Name);
        }

        internal async Task ChooseDnsAsync(int index)
        {
            if (index < 0 || index >= DnsCatalog.Choices.Count)
            {
                return;
            }
            var result = await _controller.SetDnsAsync(DnsCatalog.Choices[index]);
            if (IsDisposed)
            {
                return;
            }
            Report(result, "DNS: " + _controller.Settings.Dns.Describe());
        }

        internal async Task ChoosePolicyAsync(int index)
        {
            if (index < 0 || index >= Policies.Length)
            {
                return;
            }
            var result = await _controller.SetPolicyAsync(Policies[index]);
            if (IsDisposed)
            {
                return;
            }
            Report(result, "Başlatma ayarı kaydedildi");
        }

        internal async Task AutoFindAsync()
        {
            if (_controller.IsTuning)
            {
                _controller.CancelTuning();
                return;
            }
            ShowResult("", _theme.TextDim);
            var result = await _controller.AutoTuneAsync();
            if (IsDisposed)
            {
                return;
            }
            LoadFromSettings();
            if (result.Success)
            {
                ShowResult("Çalışan yöntem: " + result.Profile.Method.Name + " · DNS: " + result.Profile.Dns.Describe(),
                    Theme.Green);
            }
            else
            {
                ShowResult(result.Message, result.Outcome == TuneOutcome.Cancelled ? _theme.TextDim : Theme.Red);
            }
        }

        private void ToggleTrayStart()
        {
            var result = _controller.SetStartupEnabled(_trayStart.Checked);
            if (!result.Ok)
            {
                LoadFromSettings();
                ShowResult(result.Message, Theme.Red);
            }
        }

        internal async Task TestAsync()
        {
            await RunToolAsync("Test ediliyor...", async () =>
            {
                var targets = await _controller.TestConnectionAsync();
                if (targets.Ok)
                {
                    ShowResult("Discord erişilebilir ✓", Theme.Green);
                }
                else
                {
                    var failed = targets.Results.Where(r => !r.Success)
                        .Select(r => r.Host + ": " + ProbeResult.Describe(r.Outcome));
                    ShowResult("Discord'a ulaşılamıyor ✗  " + string.Join(", ", failed), Theme.Red);
                }
            });
        }

        internal async Task DiagnosticsAsync()
        {
            await RunToolAsync("Tanılama raporu hazırlanıyor...", async () =>
            {
                var report = await _controller.BuildDiagnosticsAsync(CancellationToken.None);
                var path = Path.Combine(Path.GetDirectoryName(Logger.LogPath) ?? Path.GetTempPath(), "tanilama.txt");
                File.WriteAllText(path, report, System.Text.Encoding.UTF8);
                var copied = TrySetClipboard(report);
                ShowResult((copied ? "Rapor panoya kopyalandı ve kaydedildi" : "Rapor kaydedildi") + ": tanilama.txt",
                    Theme.Green);
                if (_live)
                {
                    Shell.OpenInNotepad(path);
                }
            });
        }

        internal async Task CheckUpdateAsync()
        {
            await RunToolAsync("Denetleniyor...", async () =>
            {
                var update = await _controller.CheckUpdateAsync();
                switch (update.Status)
                {
                    case UpdateStatus.Available:
                        ShowResult("Yeni sürüm var: " + update.Tag + " · indirme sayfası açılıyor", Theme.Green);
                        if (_live)
                        {
                            Shell.OpenTrustedUrl(update.Url);
                        }
                        break;
                    case UpdateStatus.UpToDate:
                        ShowResult("Güncelsin (v" + AppInfo.Version + ")", _theme.TextDim);
                        break;
                    default:
                        ShowResult("Denetlenemedi: " + update.Error, Theme.Red);
                        break;
                }
            });
        }

        internal async Task RemoveAsync()
        {
            if (_live)
            {
                var answer = MessageBox.Show(this,
                    "GhostDPI servisi kaldırılacak. Emin misin?\n\n(Ana ekrandaki START'a basınca tekrar kurulur.)",
                    AppInfo.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    return;
                }
            }
            var result = await _controller.RemoveServiceAsync();
            if (!IsDisposed)
            {
                Report(result, "Servis kaldırıldı");
            }
        }

        private async Task RunToolAsync(string text, Func<Task> work)
        {
            if (_toolRunning || _controller.IsBusy)
            {
                return;
            }
            _toolRunning = true;
            UpdateEnabled();
            ShowResult(text, _theme.TextDim);
            try
            {
                await work();
            }
            catch (Exception ex) when (AppController.IsRecoverable(ex))
            {
                Logger.Error(text, ex);
                if (!IsDisposed)
                {
                    ShowResult("Hata: " + ErrorText.ForException(ex), Theme.Red);
                }
            }
            finally
            {
                _toolRunning = false;
                if (!IsDisposed)
                {
                    UpdateEnabled();
                }
            }
        }

        private void Report(OperationResult result, string successText)
        {
            if (result.Ok)
            {
                ShowResult(successText, Theme.Green);
            }
            else
            {
                LoadFromSettings();
                if (result.Message != null)
                {
                    ShowResult(result.Message, Theme.Red);
                }
            }
            ShowMethodHint();
        }

        private void ShowResult(string text, Color color)
        {
            _result.Text = text;
            _result.ForeColor = color;
        }

        private static bool TrySetClipboard(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception ex) when (ex is ExternalException || ex is ThreadStateException)
            {
                return false;
            }
        }

        private async void RunUi(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex) when (AppController.IsRecoverable(ex))
            {
                Logger.Error("settings action", ex);
                if (!IsDisposed)
                {
                    ShowResult("Hata: " + ErrorText.ForException(ex), Theme.Red);
                }
            }
        }

        private sealed class ChoiceItem<T>
        {
            public ChoiceItem(T value, string label)
            {
                Value = value;
                Label = label;
            }

            public T Value { get; }
            public string Label { get; }

            public override string ToString()
            {
                return Label;
            }
        }
    }
}
