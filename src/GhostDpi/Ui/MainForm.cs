using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GhostDpi
{
    /// <summary>
    /// Main screen: one big button. The bypass method is auto-detected on first start;
    /// everything advanced lives in the settings window. All logic is in <see cref="AppController"/>.
    /// </summary>
    internal sealed class MainForm : Form
    {
        internal const int LogicalWidth = 400;
        internal const int LogicalHeight = 576;
        private const int CircleSize = 200;
        private const int PollIntervalMs = 2000;

        private readonly AppController _controller;
        private readonly UiScale _ui;
        private readonly bool _live;
        private bool _startInTray;

        private readonly Label _title = new Label { Name = "title" };
        private readonly Label _badge = new Label { Name = "badge" };
        private readonly Label _status = new Label { Name = "status" };
        private readonly Label _detail = new Label { Name = "detail" };
        private readonly Label _hint = new Label { Name = "hint" };
        private readonly Label _footer = new Label { Name = "footer" };
        private readonly CircleButton _circle = new CircleButton { Name = "circle" };
        private readonly Button _settingsButton = new Button { Name = "settings" };
        private readonly Button _themeButton = new Button { Name = "theme" };
        private readonly LinkLabel _updateLink = new LinkLabel { Name = "update" };
        private readonly NotifyIcon _tray = new NotifyIcon();
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem _menuShow = new ToolStripMenuItem("Paneli Aç");
        private readonly ToolStripMenuItem _menuStart = new ToolStripMenuItem("Başlat");
        private readonly ToolStripMenuItem _menuStop = new ToolStripMenuItem("Durdur");
        private readonly ToolStripMenuItem _menuExit = new ToolStripMenuItem("Çıkış");
        private readonly Timer _pollTimer = new Timer();
        private readonly Dictionary<Tone, Icon> _trayIcons = new Dictionary<Tone, Icon>();
        private readonly ToolTip _tips = new ToolTip();

        private Theme _theme;
        private string _updateUrl;
        private bool _reallyExit;
        private bool _balloonShown;
        private bool _liveStarted;

        public MainForm(AppController controller, bool startInTray, bool live = true, float? scale = null)
        {
            _controller = controller ?? throw new ArgumentNullException(nameof(controller));
            _startInTray = startInTray;
            _live = live;
            _ui = new UiScale(UiScale.FitToScreen(scale ?? UiScale.SystemFactor(), LogicalWidth, LogicalHeight));
            _theme = controller.Settings.LightTheme ? Theme.Light : Theme.Dark;

            BuildWindow();
            BuildHeader();
            BuildCornerButtons();
            BuildCircle();
            BuildLabels();
            BuildUpdateLink();
            BuildTray();

            ApplyTheme();
            Render();

            _controller.StateChanged += OnControllerStateChanged;
            _controller.Notification += OnControllerNotification;
            _controller.ConflictPrompt = AskConflict;
        }

        internal Theme CurrentTheme => _theme;
        internal float ScaleFactor => _ui.Factor;

        // ---------- UI construction ----------

        private void BuildWindow()
        {
            Text = AppInfo.Title;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = _ui.Size(LogicalWidth, LogicalHeight);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = _ui.Font(10f);
            KeyPreview = true;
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
            _title.Text = AppInfo.Title;
            _title.Font = _ui.Font(24f, FontStyle.Bold);
            Place(_title, 60, 22, 280, 50);

            _badge.Text = "D P I   B Y P A S S";
            _badge.Font = _ui.Font(10f, FontStyle.Bold);
            Place(_badge, 60, 72, 280, 22);
        }

        private void BuildCornerButtons()
        {
            SetupCornerButton(_settingsButton, 12, "Ayarlar");
            _settingsButton.Paint += (s, e) => CornerIcons.DrawGear(e.Graphics, _settingsButton.ClientSize, _theme.TextDim);
            _settingsButton.Click += (s, e) => OpenSettings();

            SetupCornerButton(_themeButton, LogicalWidth - 56, "Temayı değiştir");
            _themeButton.Paint += (s, e) =>
            {
                if (_theme.IsDark)
                {
                    CornerIcons.DrawSun(e.Graphics, _themeButton.ClientSize, _theme.TextDim);
                }
                else
                {
                    CornerIcons.DrawMoon(e.Graphics, _themeButton.ClientSize, _theme.TextDim);
                }
            };
            _themeButton.Click += (s, e) => ToggleTheme();
        }

        private void SetupCornerButton(Button button, int x, string name)
        {
            button.Bounds = _ui.Rect(x, 12, 44, 44);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Cursor = Cursors.Hand;
            button.TabStop = true;
            button.AccessibleName = name;
            _tips.SetToolTip(button, name);
            Controls.Add(button);
        }

        private void BuildCircle()
        {
            _circle.Bounds = _ui.Rect((LogicalWidth - CircleSize) / 2, 182, CircleSize, CircleSize);
            _circle.Font = _ui.Font(26f, FontStyle.Bold);
            _circle.TabIndex = 0;
            _circle.Click += (s, e) => RunUi(OnCircleClickAsync);
            Controls.Add(_circle);
        }

        private void BuildLabels()
        {
            _status.Font = _ui.Font(13f, FontStyle.Bold);
            Place(_status, 16, 106, 368, 32);

            _detail.Font = _ui.Font(9f);
            Place(_detail, 16, 138, 368, 40);

            _hint.Font = _ui.Font(9.5f);
            Place(_hint, 16, 394, 368, 44);

            _footer.Text = AppInfo.Title + " v" + AppInfo.Version;
            _footer.Font = _ui.Font(8.5f);
            Place(_footer, 16, 540, 368, 24);
        }

        private void BuildUpdateLink()
        {
            _updateLink.AutoSize = false;
            _updateLink.Bounds = _ui.Rect(16, 446, 368, 28);
            _updateLink.TextAlign = ContentAlignment.MiddleCenter;
            _updateLink.Font = _ui.Font(10f, FontStyle.Bold);
            _updateLink.Visible = false;
            _updateLink.LinkClicked += (s, e) => Shell.OpenTrustedUrl(_updateUrl);
            Controls.Add(_updateLink);
        }

        private void Place(Label label, int x, int y, int width, int height)
        {
            label.AutoSize = false;
            label.Bounds = _ui.Rect(x, y, width, height);
            label.TextAlign = ContentAlignment.MiddleCenter;
            label.UseMnemonic = false;
            Controls.Add(label);
        }

        private void BuildTray()
        {
            var size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            _trayIcons[Tone.Positive] = IconFactory.CreateTrayIcon(Theme.Green, size);
            _trayIcons[Tone.Negative] = IconFactory.CreateTrayIcon(Theme.Red, size);
            _trayIcons[Tone.Neutral] = IconFactory.CreateTrayIcon(Theme.Gray, size);
            _trayIcons[Tone.Warning] = IconFactory.CreateTrayIcon(Theme.Orange, size);

            _menuShow.Click += (s, e) => ToggleWindow();
            _menuStart.Click += (s, e) => RunUi(() => RunTrayActionAsync(true));
            _menuStop.Click += (s, e) => RunUi(() => RunTrayActionAsync(false));
            _menuExit.Click += (s, e) => ExitApp();
            _menu.Items.AddRange(new ToolStripItem[] { _menuShow, _menuStart, _menuStop, new ToolStripSeparator(), _menuExit });
            _menu.Opening += (s, e) =>
            {
                _menuShow.Text = Visible ? "Paneli Gizle" : "Paneli Aç";
                var state = _controller.GetUiState();
                _menuStart.Enabled = state.CanStart;
                _menuStop.Enabled = state.CanStop;
            };

            _tray.Icon = _trayIcons[Tone.Neutral];
            _tray.Text = AppInfo.Title;
            _tray.ContextMenuStrip = _menu;
            _tray.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    ToggleWindow();
                }
            };
            _tray.Visible = _live;
        }

        // ---------- lifecycle ----------

        protected override void SetVisibleCore(bool value)
        {
            // start hidden in the tray without flashing the window
            if (_startInTray)
            {
                if (!IsHandleCreated)
                {
                    CreateHandle();
                }
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle, _theme.IsDark);
            if (_live && !_liveStarted)
            {
                _liveStarted = true;
                BeginInvoke(new Action(StartLive));
            }
        }

        private void StartLive()
        {
            _pollTimer.Interval = PollIntervalMs;
            // PollAsync never throws; it must not show dialogs from a timer either
            _pollTimer.Tick += async (s, e) => await _controller.PollAsync();
            _pollTimer.Start();
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
            RunUi(async () =>
            {
                await _controller.InitializeAsync();
                var update = await _controller.CheckUpdateAsync();
                if (!IsDisposed && update.Status == UpdateStatus.Available)
                {
                    ShowUpdate(update.Tag, update.Url);
                }
            });
        }

        internal void ShowUpdate(string tag, string url)
        {
            _updateUrl = url;
            _updateLink.Text = "Yeni sürüm " + tag + " çıktı · indirmek için tıkla";
            _updateLink.Visible = true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_live && !_reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                ShowTrayBalloonOnce();
                return;
            }
            Shutdown();
            base.OnFormClosing(e);
        }

        private void Shutdown()
        {
            _pollTimer.Stop();
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
            _controller.StateChanged -= OnControllerStateChanged;
            _controller.Notification -= OnControllerNotification;
            _tray.Visible = false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Shutdown();
                _pollTimer.Dispose();
                _tray.Dispose();
                _menu.Dispose();
                _tips.Dispose();
                foreach (var icon in _trayIcons.Values)
                {
                    icon.Dispose();
                }
                _ui.Dispose();
            }
            base.Dispose(disposing);
        }

        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            // raised on a thread-pool thread
            PostToUi(_controller.OnNetworkChanged);
        }

        /// <summary>
        /// Queues work on the UI thread from any thread. The window can be destroyed between the
        /// check and the call (exit, shutdown); that must not crash the process.
        /// </summary>
        internal bool PostToUi(Action action)
        {
            if (!IsHandleCreated || IsDisposed)
            {
                return false;
            }
            try
            {
                BeginInvoke(action);
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                return false;
            }
        }

        private void ShowTrayBalloonOnce()
        {
            if (_balloonShown)
            {
                return;
            }
            _balloonShown = true;
            ShowBalloon(AppInfo.Title, "Arka planda çalışmaya devam ediyor. Tepsi simgesine tıklayınca panel açılır.", false);
        }

        private void ShowBalloon(string title, string text, bool error)
        {
            if (!_tray.Visible)
            {
                return;
            }
            _tray.BalloonTipTitle = title;
            _tray.BalloonTipText = string.IsNullOrEmpty(text) ? " " : text;
            _tray.BalloonTipIcon = error ? ToolTipIcon.Warning : ToolTipIcon.Info;
            _tray.ShowBalloonTip(4000);
        }

        /// <summary>Shows the window (from the tray or a second launch).</summary>
        public void RestoreFromTray()
        {
            _startInTray = false;
            Show();
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }
            Activate();
        }

        private void ToggleWindow()
        {
            if (Visible && WindowState != FormWindowState.Minimized)
            {
                Hide();
            }
            else
            {
                RestoreFromTray();
            }
        }

        private void ExitApp()
        {
            _reallyExit = true;
            Close();
        }

        // ---------- theme ----------

        private void ToggleTheme()
        {
            _theme = _theme.IsDark ? Theme.Light : Theme.Dark;
            _controller.SetTheme(!_theme.IsDark);
            ApplyTheme();
            Render();
            if (IsHandleCreated)
            {
                Theme.ApplyTitleBar(Handle, _theme.IsDark);
            }
        }

        internal void ApplyTheme()
        {
            BackColor = _theme.Bg;
            _title.ForeColor = _theme.Text;
            _badge.ForeColor = _theme.Accent;
            _detail.ForeColor = _theme.TextDim;
            _hint.ForeColor = _theme.TextDim;
            _footer.ForeColor = _theme.TextDim;
            foreach (var label in new[] { _title, _badge, _status, _detail, _hint, _footer })
            {
                label.BackColor = _theme.Bg;
            }
            foreach (var button in new[] { _settingsButton, _themeButton })
            {
                button.BackColor = _theme.Bg;
                button.FlatAppearance.MouseOverBackColor = _theme.Surface;
                button.FlatAppearance.MouseDownBackColor = _theme.SurfaceBorder;
                button.Invalidate();
            }
            _circle.BackColor = _theme.Bg;
            _circle.FocusRing = Color.White;
            _updateLink.BackColor = _theme.Bg;
            _updateLink.LinkColor = _theme.Accent;
            _updateLink.ActiveLinkColor = _theme.Text;
        }

        // ---------- state ----------

        private void OnControllerStateChanged(object sender, EventArgs e)
        {
            if (IsDisposed)
            {
                return;
            }
            if (InvokeRequired)
            {
                PostToUi(Render);
            }
            else
            {
                Render();
            }
        }

        private void OnControllerNotification(object sender, NotificationEventArgs e)
        {
            if (IsDisposed)
            {
                return;
            }
            if (InvokeRequired)
            {
                PostToUi(() => ShowBalloon(e.Title, e.Text, e.IsError));
            }
            else
            {
                ShowBalloon(e.Title, e.Text, e.IsError);
            }
        }

        internal void Render()
        {
            RenderState(_controller.GetUiState());
        }

        internal void RenderState(UiState state)
        {
            _status.Text = state.Status;
            _status.ForeColor = _theme.ForTone(state.StatusTone);
            _detail.Text = state.Detail;
            _hint.Text = state.Hint;
            _circle.Text = state.ButtonText;
            _circle.Fill = Theme.ButtonFill(state.ButtonTone);
            _circle.Enabled = state.ButtonEnabled;
            _circle.AccessibleDescription = state.Status;
            _tray.Icon = _trayIcons[state.TrayTone];
            _tray.Text = state.TrayText;
            _menuStart.Enabled = state.CanStart;
            _menuStop.Enabled = state.CanStop;
        }

        // ---------- actions ----------

        internal async Task OnCircleClickAsync()
        {
            var state = _controller.GetUiState();
            if (state.ButtonCancels)
            {
                _controller.CancelTuning();
                return;
            }
            if (!state.ButtonEnabled)
            {
                return;
            }
            ShowResult(await _controller.ToggleAsync());
        }

        private async Task RunTrayActionAsync(bool start)
        {
            var state = _controller.GetUiState();
            if (start && state.CanStart)
            {
                ShowResult(await _controller.StartAsync(true));
            }
            else if (!start && state.CanStop)
            {
                ShowResult(await _controller.StopAsync());
            }
        }

        private void ShowResult(OperationResult result)
        {
            if (result == null || result.Ok || string.IsNullOrEmpty(result.Message) || IsDisposed)
            {
                return;
            }
            if (Visible)
            {
                MessageBox.Show(this, result.Message, AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                ShowBalloon(AppInfo.Title, result.Message, true);
            }
        }

        private void OpenSettings()
        {
            using (var dialog = new SettingsForm(_controller, _theme, _ui.Factor, _live))
            {
                dialog.ShowDialog(this);
            }
            Render();
        }

        private ConflictChoice AskConflict(IReadOnlyList<ConflictInfo> conflicts)
        {
            var text = "Başka bir DPI aracı çalışıyor:\n\n  • " + string.Join("\n  • ", conflicts)
                + "\n\nİkisi aynı anda çalışırsa birbirini bozar.\n\n"
                + "Evet: onları durdur ve devam et\nHayır: yine de devam et\nİptal: vazgeç";
            switch (MessageBox.Show(Visible ? this : null, text, AppInfo.Title,
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning))
            {
                case DialogResult.Yes:
                    return ConflictChoice.StopThem;
                case DialogResult.No:
                    return ConflictChoice.Continue;
                default:
                    return ConflictChoice.Cancel;
            }
        }

        /// <summary>Runs an async UI action; errors are logged and shown instead of crashing the app.</summary>
        private async void RunUi(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex) when (AppController.IsRecoverable(ex))
            {
                Logger.Error("ui action", ex);
                if (!IsDisposed)
                {
                    ShowResult(OperationResult.Fail("İşlem başarısız: " + ErrorText.ForException(ex)));
                }
            }
        }
    }
}
