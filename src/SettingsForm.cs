using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GhostDpi
{
    /// <summary>Advanced settings window. Everything lives here so the main screen stays minimal.</summary>
    internal sealed class SettingsForm : Form
    {
        private const int WindowWidth = 420;

        private readonly Settings _settings;
        private readonly Theme _theme;

        private readonly Label _modeTitle = new Label();
        private readonly Button _discordModeButton = new Button();
        private readonly Button _generalModeButton = new Button();
        private readonly Label _methodTitle = new Label();
        private readonly ComboBox _methodCombo = new ComboBox();
        private readonly Button _autoFindButton = new Button();
        private readonly Label _progressLabel = new Label();
        private readonly CheckBox _autoCheck = new CheckBox();
        private readonly CheckBox _startupCheck = new CheckBox();
        private readonly Button _testButton = new Button();
        private readonly Button _logButton = new Button();
        private readonly Button _updateButton = new Button();
        private readonly Button _removeButton = new Button();
        private readonly Label _resultLabel = new Label();

        private bool _working;

        public SettingsForm(Settings settings, Theme theme)
        {
            _settings = settings;
            _theme = theme;
            BuildWindow();
            BuildModeRow();
            BuildMethodRow();
            BuildCheckboxes();
            BuildActionButtons();
            ApplyTheme();
        }

        // ---------- UI construction ----------

        private void BuildWindow()
        {
            Text = "Ayarlar - " + AppInfo.Title;
            ClientSize = new Size(WindowWidth, 470);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 10f);
        }

        private void BuildModeRow()
        {
            SetupSectionTitle(_modeTitle, "Koruma kapsamı", 20);
            SetupSegment(_discordModeButton, "Sadece Discord", 40, 48, 160);
            SetupSegment(_generalModeButton, "Tüm internet", 210, 48, 160);
            _discordModeButton.Click += (s, e) => OnModeClick(false);
            _generalModeButton.Click += (s, e) => OnModeClick(true);
        }

        private void BuildMethodRow()
        {
            SetupSectionTitle(_methodTitle, "DPI yöntemi (İSS'e göre değişir)", 106);
            _methodCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _methodCombo.FlatStyle = FlatStyle.Flat;
            _methodCombo.Size = new Size(210, 30);
            _methodCombo.Location = new Point(40, 134);
            _methodCombo.Items.AddRange(ServiceManager.MethodNames);
            var index = _settings.MethodIndex;
            _methodCombo.SelectedIndex =
                index >= 0 && index < ServiceManager.MethodNames.Length ? index : 0;
            _methodCombo.SelectedIndexChanged += OnMethodChanged;
            Controls.Add(_methodCombo);

            _autoFindButton.Text = "Otomatik Ayarla";
            _autoFindButton.Size = new Size(120, 30);
            _autoFindButton.Location = new Point(260, 133);
            _autoFindButton.FlatStyle = FlatStyle.Flat;
            _autoFindButton.Cursor = Cursors.Hand;
            _autoFindButton.Click += OnAutoFindClick;
            Controls.Add(_autoFindButton);

            _progressLabel.AutoSize = false;
            _progressLabel.Size = new Size(WindowWidth - 80, 22);
            _progressLabel.Location = new Point(40, 170);
            _progressLabel.Font = new Font("Segoe UI", 9f);
            Controls.Add(_progressLabel);
        }

        private void BuildCheckboxes()
        {
            SetupCheckbox(_autoCheck, "Discord açılınca otomatik başlat, kapanınca durdur", 206);
            _autoCheck.Checked = _settings.AutoMode;
            _autoCheck.CheckedChanged += OnAutoChanged;

            SetupCheckbox(_startupCheck, "Bilgisayar açılınca arka planda başlat", 238);
            _startupCheck.Checked = StartupManager.IsEnabled();
            _startupCheck.CheckedChanged += OnStartupChanged;
        }

        private void BuildActionButtons()
        {
            SetupActionButton(_testButton, "Bağlantı Testi", 40, 292);
            _testButton.Click += OnTestClick;
            SetupActionButton(_logButton, "Günlüğü Aç", 220, 292);
            _logButton.Click += OnLogClick;
            SetupActionButton(_updateButton, "Güncelleme Denetle", 40, 340);
            _updateButton.Click += OnUpdateClick;
            SetupActionButton(_removeButton, "Servisi Kaldır", 220, 340);
            _removeButton.Click += OnRemoveClick;

            _resultLabel.AutoSize = false;
            _resultLabel.Size = new Size(WindowWidth, 26);
            _resultLabel.Location = new Point(0, 396);
            _resultLabel.TextAlign = ContentAlignment.MiddleCenter;
            _resultLabel.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            Controls.Add(_resultLabel);
        }

        private void SetupSectionTitle(Label label, string text, int y)
        {
            label.Text = text;
            label.AutoSize = false;
            label.Size = new Size(WindowWidth - 80, 22);
            label.Location = new Point(40, y);
            label.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            Controls.Add(label);
        }

        private void SetupSegment(Button button, string text, int x, int y, int width)
        {
            button.Text = text;
            button.Size = new Size(width, 36);
            button.Location = new Point(x, y);
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.TabStop = false;
            Controls.Add(button);
        }

        private void SetupCheckbox(CheckBox check, string text, int y)
        {
            check.Text = text;
            check.AutoSize = false;
            check.Size = new Size(WindowWidth - 80, 26);
            check.Location = new Point(40, y);
            check.Cursor = Cursors.Hand;
            Controls.Add(check);
        }

        private void SetupActionButton(Button button, string text, int x, int y)
        {
            button.Text = text;
            button.Size = new Size(160, 38);
            button.Location = new Point(x, y);
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            Controls.Add(button);
        }

        // ---------- Theme ----------

        private void ApplyTheme()
        {
            BackColor = _theme.Bg;
            foreach (var label in new[] { _modeTitle, _methodTitle })
            {
                label.ForeColor = _theme.TextDim;
                label.BackColor = _theme.Bg;
            }
            _progressLabel.ForeColor = _theme.TextDim;
            _progressLabel.BackColor = _theme.Bg;
            _resultLabel.BackColor = _theme.Bg;
            foreach (var check in new[] { _autoCheck, _startupCheck })
            {
                check.ForeColor = _theme.Text;
                check.BackColor = _theme.Bg;
            }
            foreach (var button in new[] { _autoFindButton, _testButton, _logButton, _updateButton })
            {
                button.ForeColor = _theme.TextDim;
                button.BackColor = _theme.Bg;
                button.FlatAppearance.BorderColor = _theme.SurfaceBorder;
            }
            _removeButton.ForeColor = Theme.Red;
            _removeButton.BackColor = _theme.Bg;
            _removeButton.FlatAppearance.BorderColor = _theme.SurfaceBorder;
            _methodCombo.ForeColor = _theme.Text;
            _methodCombo.BackColor = _theme.Bg;
            ApplySegments();
        }

        private void ApplySegments()
        {
            ApplySegment(_discordModeButton, !_settings.GeneralMode);
            ApplySegment(_generalModeButton, _settings.GeneralMode);
        }

        private void ApplySegment(Button button, bool selected)
        {
            button.BackColor = selected ? _theme.Accent : _theme.Bg;
            button.ForeColor = selected ? Color.White : _theme.TextDim;
            button.FlatAppearance.BorderColor = selected ? _theme.Accent : _theme.SurfaceBorder;
        }

        // ---------- Actions ----------

        private async void OnModeClick(bool generalMode)
        {
            if (_working || _settings.GeneralMode == generalMode)
            {
                return;
            }
            _settings.GeneralMode = generalMode;
            _settings.Save();
            ApplySegments();
            await RunGuardedAsync(
                () => Tuner.Reapply(generalMode, _settings.MethodIndex), "Mod uygulandı");
        }

        private async void OnMethodChanged(object sender, EventArgs e)
        {
            var index = _methodCombo.SelectedIndex;
            if (index < 0 || index == _settings.MethodIndex)
            {
                return;
            }
            _settings.MethodIndex = index;
            _settings.MethodVerified = true;
            _settings.Save();
            await RunGuardedAsync(
                () => Tuner.Reapply(_settings.GeneralMode, index), "Yöntem uygulandı");
        }

        private async void OnAutoFindClick(object sender, EventArgs e)
        {
            if (_working)
            {
                return;
            }
            _working = true;
            _autoFindButton.Enabled = false;
            try
            {
                var found = await Tuner.TryEachMethodAsync(_settings.GeneralMode, ShowProgress);
                ReportAutoFindResult(found);
            }
            catch (Exception ex)
            {
                ShowResult("Hata: " + ex.Message, Theme.Red);
            }
            finally
            {
                _working = false;
                _autoFindButton.Enabled = true;
                _progressLabel.Text = "";
            }
        }

        private void ShowProgress(int index, string name)
        {
            _progressLabel.Text = "Deneniyor: " + name + "...";
        }

        private void ReportAutoFindResult(int found)
        {
            if (found >= 0)
            {
                _settings.MethodIndex = found;
                _settings.MethodVerified = true;
                _settings.Save();
                _methodCombo.SelectedIndex = found;
                ShowResult("Çalışan yöntem: " + ServiceManager.MethodNames[found], Theme.Green);
            }
            else
            {
                ShowResult("Hiçbir yöntem işe yaramadı - internet bağlantısını kontrol et", Theme.Red);
            }
        }

        private void OnAutoChanged(object sender, EventArgs e)
        {
            _settings.AutoMode = _autoCheck.Checked;
            _settings.Save();
        }

        private void OnStartupChanged(object sender, EventArgs e)
        {
            if (_startupCheck.Checked)
            {
                StartupManager.Enable();
            }
            else
            {
                StartupManager.Disable();
            }
        }

        private async void OnTestClick(object sender, EventArgs e)
        {
            _testButton.Enabled = false;
            ShowResult("Test ediliyor...", _theme.TextDim);
            var reachable = await Task.Run(() => NetCheck.DiscordReachable());
            ShowResult(
                reachable ? "discord.com erişilebilir ✓" : "discord.com erişilemiyor ✗",
                reachable ? Theme.Green : Theme.Red);
            _testButton.Enabled = true;
        }

        private void OnLogClick(object sender, EventArgs e)
        {
            Logger.Append("log opened");
            Process.Start("notepad.exe", "\"" + Logger.LogPath + "\"");
        }

        private async void OnUpdateClick(object sender, EventArgs e)
        {
            _updateButton.Enabled = false;
            ShowResult("Denetleniyor...", _theme.TextDim);
            var update = await Task.Run(() => UpdateChecker.Check());
            if (update != null)
            {
                ShowResult("Yeni sürüm var: " + update.Tag, Theme.Green);
                Process.Start(update.Url);
            }
            else
            {
                ShowResult("Güncelsin (v" + AppInfo.Version + ")", _theme.TextDim);
            }
            _updateButton.Enabled = true;
        }

        private async void OnRemoveClick(object sender, EventArgs e)
        {
            var answer = MessageBox.Show(
                this,
                "GhostDPI servisi kaldırılacak. Emin misin?\n\n" +
                "(Ana ekrandaki START'a basınca tekrar kurulur.)",
                AppInfo.Title,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                return;
            }
            await RunGuardedAsync(() => ServiceManager.Remove(), "Servis kaldırıldı");
        }

        private async Task RunGuardedAsync(Action action, string successText)
        {
            if (_working)
            {
                return;
            }
            _working = true;
            try
            {
                await Task.Run(action);
                ShowResult(successText, Theme.Green);
            }
            catch (Exception ex)
            {
                ShowResult("Hata: " + ex.Message, Theme.Red);
            }
            finally
            {
                _working = false;
            }
        }

        private void ShowResult(string text, Color color)
        {
            _resultLabel.Text = text;
            _resultLabel.ForeColor = color;
        }
    }
}
