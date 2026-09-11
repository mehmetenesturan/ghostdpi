using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GhostDpi
{
    /// <summary>
    /// Main screen: one big button. The bypass method is auto-detected on
    /// first start; everything advanced lives in the settings window.
    /// </summary>
    internal sealed class MainForm : Form
    {
        private const int PollIntervalMs = 2000;
        private const int WindowWidth = 400;
        private const int CircleSize = 200;

        private static readonly string[] DiscordProcesses = { "Discord", "DiscordPTB", "DiscordCanary" };

        private readonly Label _titleLabel = new Label();
        private readonly Label _badgeLabel = new Label();
        private readonly Label _statusLabel = new Label();
        private readonly Label _hintLabel = new Label();
        private readonly Label _footerLabel = new Label();
        private readonly Button _circleButton = new Button();
        private readonly Button _settingsButton = new Button();
        private readonly Button _themeButton = new Button();
        private readonly LinkLabel _updateLink = new LinkLabel();
        private readonly Timer _pollTimer = new Timer();
        private readonly NotifyIcon _trayIcon = new NotifyIcon();

        private readonly Settings _settings = Settings.Load();
        private readonly Icon _trayGreen = IconFactory.CreateTrayIcon(Theme.Green);
        private readonly Icon _trayRed = IconFactory.CreateTrayIcon(Theme.Red);
        private readonly Icon _trayGray = IconFactory.CreateTrayIcon(Theme.Gray);

        private readonly bool _startInTray;
        private Theme _theme;
        private Color _circleBaseColor;
        private string _updateUrl;
        private bool _working;
        private bool _reallyExit;
        private bool _balloonShown;

        public MainForm(bool startInTray)
        {
            _startInTray = startInTray;
            _theme = _settings.LightTheme ? Theme.Light : Theme.Dark;

            BuildWindow();
            BuildHeader();
            BuildCornerButtons();
            BuildCircleButton();
            BuildLabels();
            BuildUpdateLink();
            BuildTray();
            BuildTimer();

            ApplyTheme();
            RefreshUi();
            CheckForUpdates();
        }

        // ---------- UI construction ----------

        private void BuildWindow()
        {
            Text = AppInfo.Title;
            ClientSize = new Size(WindowWidth, 560);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10f);
            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (ArgumentException)
            {
                // keep the default icon if extraction fails
            }
        }

        private void BuildHeader()
        {
            _titleLabel.Text = AppInfo.Title;
            _titleLabel.Font = new Font("Segoe UI", 24f, FontStyle.Bold);
            SetupCenteredLabel(_titleLabel, 30, 46);

            _badgeLabel.Text = "D P I   B Y P A S S";
            _badgeLabel.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            SetupCenteredLabel(_badgeLabel, 76, 22);
        }

        private void BuildCornerButtons()
        {
            SetupCornerButton(_settingsButton, 12);
            _settingsButton.Paint += (s, e) => CornerIcons.DrawGear(e.Graphics, _settingsButton.ClientSize, _theme.TextDim);
            _settingsButton.Click += OnSettingsClick;

            SetupCornerButton(_themeButton, WindowWidth - 56);
            _themeButton.Paint += (s, e) => DrawThemeIcon(e.Graphics);
            _themeButton.Click += OnThemeClick;

            // keep buttons above the full-width header labels
            _settingsButton.BringToFront();
            _themeButton.BringToFront();
        }

        private void DrawThemeIcon(Graphics g)
        {
            if (_theme == Theme.Dark)
            {
                CornerIcons.DrawSun(g, _themeButton.ClientSize, _theme.TextDim);
            }
            else
            {
                CornerIcons.DrawMoon(g, _themeButton.ClientSize, _theme.TextDim);
            }
        }

        private void SetupCornerButton(Button button, int x)
        {
            button.Size = new Size(44, 44);
            button.Location = new Point(x, 12);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Cursor = Cursors.Hand;
            button.TabStop = false;
            Controls.Add(button);
        }

        private void BuildCircleButton()
        {
            _circleButton.Size = new Size(CircleSize, CircleSize);
            _circleButton.Location = new Point((WindowWidth - CircleSize) / 2, 152);
            _circleButton.FlatStyle = FlatStyle.Flat;
            _circleButton.FlatAppearance.BorderSize = 0;
            _circleButton.Font = new Font("Segoe UI", 28f, FontStyle.Bold);
            _circleButton.ForeColor = Color.White;
            _circleButton.Cursor = Cursors.Hand;
            _circleButton.TabStop = false;

            var path = new GraphicsPath();
            path.AddEllipse(0, 0, CircleSize, CircleSize);
            _circleButton.Region = new Region(path);

            _circleButton.Click += OnCircleClick;
            _circleButton.MouseEnter += (s, e) => SetCircleColor(Lighten(_circleBaseColor));
            _circleButton.MouseLeave += (s, e) => SetCircleColor(_circleBaseColor);
            Controls.Add(_circleButton);
        }

        private void BuildLabels()
        {
            _statusLabel.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            SetupCenteredLabel(_statusLabel, 112, 30);

            _hintLabel.Font = new Font("Segoe UI", 9.5f);
            SetupCenteredLabel(_hintLabel, 372, 24);

            _footerLabel.Text = AppInfo.Title + " v" + AppInfo.Version;
            _footerLabel.Font = new Font("Segoe UI", 8.5f);
            SetupCenteredLabel(_footerLabel, 524, 24);
        }

        private void BuildUpdateLink()
        {
            _updateLink.AutoSize = false;
            _updateLink.Size = new Size(WindowWidth, 26);
            _updateLink.Location = new Point(0, 420);
            _updateLink.TextAlign = ContentAlignment.MiddleCenter;
            _updateLink.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            _updateLink.Visible = false;
            _updateLink.LinkClicked += OnUpdateLinkClicked;
            Controls.Add(_updateLink);
        }

        private void SetupCenteredLabel(Label label, int y, int height)
        {
            label.AutoSize = false;
            label.Size = new Size(WindowWidth, height);
            label.Location = new Point(0, y);
            label.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(label);
        }

        private void BuildTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Paneli Aç", null, (s, e) => RestoreFromTray());
            menu.Items.Add("Başlat", null, async (s, e) => await StartFromTrayAsync());
            menu.Items.Add("Durdur", null, async (s, e) => await StopFromTrayAsync());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Çıkış", null, (s, e) => ExitApp());

            _trayIcon.Text = AppInfo.Title;
            _trayIcon.Icon = _trayGray;
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
        }

        private void BuildTimer()
        {
            _pollTimer.Interval = PollIntervalMs;
            _pollTimer.Tick += async (s, e) => await OnPollTickAsync();
            _pollTimer.Start();
        }

        // ---------- Window lifecycle (tray) ----------

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_startInTray)
            {
                BeginInvoke(new Action(Hide));
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                ShowTrayBalloonOnce();
                return;
            }
            _trayIcon.Visible = false;
            base.OnFormClosing(e);
        }

        private void ShowTrayBalloonOnce()
        {
            if (_balloonShown)
            {
                return;
            }
            _balloonShown = true;
            _trayIcon.BalloonTipTitle = AppInfo.Title;
            _trayIcon.BalloonTipText = "Arka planda çalışmaya devam ediyor. Çift tıklayınca panel açılır.";
            _trayIcon.ShowBalloonTip(3000);
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void ExitApp()
        {
            _reallyExit = true;
            Close();
        }

        // ---------- Theme ----------

        private void OnThemeClick(object sender, EventArgs e)
        {
            _theme = _theme == Theme.Dark ? Theme.Light : Theme.Dark;
            _settings.LightTheme = _theme == Theme.Light;
            _settings.Save();
            ApplyTheme();
            RefreshUi();
        }

        private void ApplyTheme()
        {
            BackColor = _theme.Bg;
            _titleLabel.ForeColor = _theme.Text;
            _badgeLabel.ForeColor = _theme.Accent;
            _footerLabel.ForeColor = _theme.TextDim;
            _hintLabel.ForeColor = _theme.TextDim;
            foreach (var label in new[] { _titleLabel, _badgeLabel, _statusLabel, _hintLabel, _footerLabel })
            {
                label.BackColor = _theme.Bg;
            }
            foreach (var button in new[] { _settingsButton, _themeButton })
            {
                button.BackColor = _theme.Bg;
                button.Invalidate();
            }
            _updateLink.BackColor = _theme.Bg;
            _updateLink.LinkColor = _theme.Accent;
            _updateLink.ActiveLinkColor = _theme.Text;
        }

        // ---------- Updates ----------

        private async void CheckForUpdates()
        {
            var update = await Task.Run(() => UpdateChecker.Check());
            if (update == null)
            {
                return;
            }
            _updateUrl = update.Url;
            _updateLink.Text = "Yeni sürüm " + update.Tag + " çıktı - indirmek için tıkla";
            _updateLink.Visible = true;
        }

        private void OnUpdateLinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            if (_updateUrl != null)
            {
                Process.Start(_updateUrl);
            }
        }

        // ---------- Actions ----------

        private void OnSettingsClick(object sender, EventArgs e)
        {
            if (_working)
            {
                return;
            }
            _pollTimer.Stop();
            using (var dialog = new SettingsForm(_settings, _theme))
            {
                dialog.ShowDialog(this);
            }
            RefreshUi();
            _pollTimer.Start();
        }

        private async void OnCircleClick(object sender, EventArgs e)
        {
            if (_working)
            {
                return;
            }
            var state = ServiceManager.QueryState();
            if (state == SvcState.Running)
            {
                await RunGuardedAsync(() => ServiceManager.Stop());
                return;
            }
            if (_settings.MethodVerified && state != SvcState.NotInstalled)
            {
                await RunGuardedAsync(() => ServiceManager.Start());
                return;
            }
            await AutoTuneAsync();
        }

        /// <summary>First start: tries each method and saves the working one.</summary>
        private async Task AutoTuneAsync()
        {
            _working = true;
            try
            {
                var found = await Tuner.TryEachMethodAsync(_settings.GeneralMode, ShowTuningProgress);
                if (found >= 0)
                {
                    _settings.MethodIndex = found;
                    _settings.MethodVerified = true;
                    _settings.Save();
                }
                else
                {
                    MessageBox.Show(this,
                        "Otomatik ayar başarısız oldu.\nİnternet bağlantını kontrol et; " +
                        "sorun sürerse ⚙ Ayarlar'dan yöntemleri elle deneyebilirsin.",
                        AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "İşlem başarısız: " + ex.Message,
                    AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _working = false;
                RefreshUi();
            }
        }

        private void ShowTuningProgress(int index, string name)
        {
            _statusLabel.Text = "Otomatik ayarlanıyor (" + (index + 1) + "/"
                + ServiceManager.MethodNames.Length + ")";
            _statusLabel.ForeColor = _theme.TextDim;
            _hintLabel.Text = name + " deneniyor...";
            SetCircle(Theme.Gray, "...");
        }

        private async Task StartFromTrayAsync()
        {
            if (_working)
            {
                return;
            }
            var state = ServiceManager.QueryState();
            if (state == SvcState.Running)
            {
                return;
            }
            if (_settings.MethodVerified && state != SvcState.NotInstalled)
            {
                await RunGuardedAsync(() => ServiceManager.Start());
            }
            else
            {
                await AutoTuneAsync();
            }
        }

        private async Task StopFromTrayAsync()
        {
            if (ServiceManager.QueryState() == SvcState.Running)
            {
                await RunGuardedAsync(() => ServiceManager.Stop());
            }
        }

        private async Task RunGuardedAsync(Action action)
        {
            if (_working)
            {
                return;
            }
            _working = true;
            ShowBusy();
            try
            {
                await Task.Run(action);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "İşlem başarısız: " + ex.Message,
                    AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _working = false;
                RefreshUi();
            }
        }

        // ---------- Watcher (auto mode) ----------

        private async Task OnPollTickAsync()
        {
            RefreshUi();
            if (!_settings.AutoMode || _working)
            {
                return;
            }
            await AutoWatchAsync();
        }

        private async Task AutoWatchAsync()
        {
            var discordOpen = DiscordProcesses
                .Any(name => Process.GetProcessesByName(name).Length > 0);
            var state = ServiceManager.QueryState();

            if (discordOpen && state == SvcState.Stopped)
            {
                await RunGuardedAsync(() => ServiceManager.Start());
            }
            else if (!discordOpen && state == SvcState.Running)
            {
                await RunGuardedAsync(() => ServiceManager.Stop());
            }
        }

        // ---------- UI state ----------

        private void ShowBusy()
        {
            _statusLabel.Text = "Bekleyin...";
            _statusLabel.ForeColor = _theme.TextDim;
            SetCircle(Theme.Gray, "...");
        }

        private void RefreshUi()
        {
            if (_working)
            {
                return;
            }

            switch (ServiceManager.QueryState())
            {
                case SvcState.Running:
                    ApplyUiState("●  KORUMA AKTİF", Theme.Green, Theme.Red, "STOP",
                        "Discord kullanılabilir - kapatmak için butona bas", _trayGreen);
                    break;
                case SvcState.Stopped:
                case SvcState.NotInstalled:
                    ApplyUiState("●  KAPALI", Theme.Red, Theme.Green, "START",
                        "Başlatmak için butona bas", _trayRed);
                    break;
                default:
                    ApplyUiState("●  MEŞGUL", Theme.Gray, Theme.Gray, "...",
                        "", _trayGray);
                    break;
            }
        }

        private void ApplyUiState(string status, Color statusColor, Color buttonColor,
            string buttonText, string hint, Icon trayIcon)
        {
            _statusLabel.Text = status;
            _statusLabel.ForeColor = statusColor;
            _hintLabel.Text = hint;
            SetCircle(buttonColor, buttonText);
            _trayIcon.Icon = trayIcon;
        }

        private void SetCircle(Color color, string text)
        {
            _circleBaseColor = color;
            SetCircleColor(color);
            _circleButton.Text = text;
        }

        private void SetCircleColor(Color color)
        {
            _circleButton.BackColor = color;
        }

        private static Color Lighten(Color color)
        {
            return Color.FromArgb(
                Math.Min(255, color.R + 22),
                Math.Min(255, color.G + 22),
                Math.Min(255, color.B + 22));
        }
    }
}
