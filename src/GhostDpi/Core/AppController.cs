using System;
using System.Collections.Generic;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace GhostDpi
{
    /// <summary>Everything the controller needs from the outside world (replaced by fakes in tests).</summary>
    internal sealed class AppServices
    {
        public string SettingsPath = GhostDpi.Settings.DefaultPath;
        public Settings Settings = new Settings();
        public IProtection Protection;
        public IConnectivity Connectivity;
        public IDnsSelector Dns;
        public IDiscordDetector Discord;
        public IConflictService Conflicts;
        public IStartupManager Startup;
        public Func<DateTime> Clock = () => DateTime.UtcNow;
        public Func<TimeSpan, CancellationToken, Task> Delay = Task.Delay;
        public TimeSpan TuneSettle = TimeSpan.FromSeconds(1);
        public WatchdogOptions Watchdog = new WatchdogOptions();
        public Func<UpdateCheckResult> CheckUpdate = UpdateChecker.Check;
        public Func<CancellationToken, Task<DiagnosticsData>> CollectDiagnostics;
        public Func<string, string> SanitizeReport = text => text;

        /// <summary>Identifies the current network; null when unknown (every change then counts).</summary>
        public Func<string> NetworkFingerprint = () => null;
    }

    internal enum ConflictChoice
    {
        StopThem,
        Continue,
        Cancel,
    }

    internal enum TuneTrigger
    {
        User,
        Automatic,
        Watchdog,
    }

    internal sealed class OperationResult
    {
        public static readonly OperationResult Done = new OperationResult(true, null);
        public static readonly OperationResult Cancelled = new OperationResult(false, null);
        public static readonly OperationResult Busy = new OperationResult(false, "Başka bir işlem sürüyor.");

        private OperationResult(bool ok, string message)
        {
            Ok = ok;
            Message = message;
        }

        public bool Ok { get; }

        /// <summary>Text to show the user; null when there is nothing to say (e.g. cancelled).</summary>
        public string Message { get; }

        public static OperationResult Fail(string message)
        {
            return new OperationResult(false, message);
        }

        public static OperationResult From(TuneResult result)
        {
            if (result == null)
            {
                return Done;
            }
            return result.Success ? Done
                : result.Outcome == TuneOutcome.Cancelled ? Cancelled
                : Fail(result.Message);
        }
    }

    internal sealed class NotificationEventArgs : EventArgs
    {
        public NotificationEventArgs(string title, string text, bool isError)
        {
            Title = title;
            Text = text;
            IsError = isError;
        }

        public string Title { get; }
        public string Text { get; }
        public bool IsError { get; }
    }

    /// <summary>
    /// Application logic behind both windows and the tray. Runs on the UI thread;
    /// blocking work goes to the thread pool. At most one operation runs at a time:
    /// an operation holds <see cref="IsBusy"/> from its first step (conflict check,
    /// dialogs included) to its last, so timers and other buttons cannot interleave.
    /// </summary>
    internal sealed class AppController
    {
        private readonly AppServices _s;
        private readonly Watchdog _watchdog;
        private readonly DiscordWatcher _discordWatcher = new DiscordWatcher();
        private CancellationTokenSource _tuneCts;
        private bool _polling;
        private int _operation;
        private string _networkFingerprint;

        public AppController(AppServices services)
        {
            _s = services ?? throw new ArgumentNullException(nameof(services));
            _watchdog = new Watchdog(services.Watchdog);
        }

        public event EventHandler StateChanged;
        public event EventHandler<NotificationEventArgs> Notification;

        public Settings Settings => _s.Settings;
        public SvcState ServiceState { get; private set; } = SvcState.Stopped;
        public bool IsBusy { get; private set; }
        public bool IsTuning => _tuneCts != null;
        public string BusyText { get; private set; }
        public string BusyDetail { get; private set; }
        public bool Degraded => _watchdog.Degraded;
        internal Watchdog Watchdog => _watchdog;

        /// <summary>Asked when another DPI tool is running. Default: continue.</summary>
        public Func<IReadOnlyList<ConflictInfo>, ConflictChoice> ConflictPrompt { get; set; }

        private DateTime Now => _s.Clock();

        public UiState GetUiState()
        {
            return UiStateMapper.Map(new UiInputs
            {
                State = ServiceState,
                Busy = IsBusy,
                Tuning = IsTuning,
                BusyText = BusyText,
                BusyDetail = BusyDetail,
                Degraded = Degraded,
                GeneralMode = Settings.GeneralMode,
                Verified = Settings.MethodVerified,
                ProfileText = Settings.Profile.Describe(),
            });
        }

        // ---------- lifecycle ----------

        public async Task InitializeAsync()
        {
            _networkFingerprint = ReadFingerprint();
            await RefreshStateAsync();
            ServiceConfigInfo config = null;
            try
            {
                config = await Task.Run(() => _s.Protection.ReadConfig());
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error("read service config", ex);
            }

            if (!Settings.PolicyStored && config != null && config.StartMode == ServiceStartMode.Automatic)
            {
                // no stored choice: a service that already starts with Windows means "Boot"
                Settings.Policy = StartPolicy.Boot;
            }

            // A tune interrupted by a crash, power loss or an upgrade can leave a trial method in the
            // service. The settings are the truth; bring the service back in line with them.
            if (config != null && Settings.MethodVerified
                && !BinPathBuilder.Equivalent(config.BinaryPath, _s.Protection.ExpectedBinaryPath(Settings.Profile)))
            {
                Logger.Append("service command line differs from settings; re-applying");
                var profile = Settings.Profile;
                await RunOperationAsync("Ayarlar uygulanıyor...",
                    () => ExecuteAsync(() => _s.Protection.Reconfigure(profile)));
            }

            try
            {
                await Task.Run(() => _s.Startup?.RepairIfNeeded());
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error("repair startup task", ex);
            }
            Raise();
        }

        public async Task RefreshStateAsync()
        {
            if (IsBusy)
            {
                return;
            }
            var operation = _operation;
            var state = await Task.Run(() => _s.Protection.State);
            if (IsBusy || operation != _operation)
            {
                return; // an operation started meanwhile; its result wins
            }
            if (state != ServiceState)
            {
                ServiceState = state;
                Raise();
            }
        }

        /// <summary>Called every couple of seconds by the UI timer. Never throws.</summary>
        public async Task PollAsync()
        {
            if (IsBusy || _polling)
            {
                return;
            }
            _polling = true;
            try
            {
                await RefreshStateAsync();
                if (IsBusy)
                {
                    return;
                }
                if (Settings.Policy == StartPolicy.Discord && _s.Discord != null)
                {
                    var open = await Task.Run(() => _s.Discord.IsRunning());
                    if (IsBusy)
                    {
                        return;
                    }
                    var command = _discordWatcher.Update(open, ServiceState);
                    if (command == WatchCommand.Start)
                    {
                        Logger.Append("discord opened: starting protection");
                        var result = await StartAsync(false);
                        if (!result.Ok && result.Message != null)
                        {
                            Notify("Koruma başlatılamadı", result.Message, true);
                        }
                        return;
                    }
                    if (command == WatchCommand.Stop)
                    {
                        Logger.Append("discord closed: stopping protection");
                        await StopAsync();
                        return;
                    }
                }
                if (_watchdog.ShouldProbe(Now, ServiceState == SvcState.Running))
                {
                    await ProbeAsync();
                }
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                // a timer must not turn one failure into a message box every two seconds
                Logger.Error("poll", ex);
            }
            finally
            {
                _polling = false;
            }
        }

        /// <summary>Windows reported an address change; only a different network counts.</summary>
        public void OnNetworkChanged()
        {
            var fingerprint = ReadFingerprint();
            if (fingerprint != null && fingerprint == _networkFingerprint)
            {
                return; // IPv6 address rotation, DHCP renewal, virtual adapters...
            }
            _networkFingerprint = fingerprint;
            if (ServiceState == SvcState.Running)
            {
                Logger.Append("network changed");
                _watchdog.NetworkChanged(Now);
            }
        }

        // ---------- main actions ----------

        public Task<OperationResult> ToggleAsync()
        {
            if (IsTuning)
            {
                CancelTuning();
                return Task.FromResult(OperationResult.Done);
            }
            if (IsBusy)
            {
                return Task.FromResult(OperationResult.Done);
            }
            return ServiceState == SvcState.Running ? StopAsync() : StartAsync(true);
        }

        public async Task<OperationResult> StartAsync(bool interactive)
        {
            var result = await RunOperationAsync("Hazırlanıyor...", async () =>
            {
                if (!await ResolveConflictsAsync(interactive))
                {
                    return OperationResult.Cancelled;
                }
                if (!Settings.MethodVerified)
                {
                    return OperationResult.From(await TuneAsync(interactive ? TuneTrigger.User : TuneTrigger.Automatic));
                }
                var profile = Settings.Profile;
                var bootStart = Settings.Policy == StartPolicy.Boot;
                BusyText = "Başlatılıyor...";
                Raise();
                var started = await ExecuteAsync(() => _s.Protection.Start(profile, bootStart));
                if (started.Ok)
                {
                    _watchdog.ProtectionStarted(Now);
                }
                return started;
            });
            return result ?? OperationResult.Busy;
        }

        public async Task<OperationResult> StopAsync()
        {
            var result = await RunOperationAsync("Durduruluyor...", () => ExecuteAsync(() => _s.Protection.Stop()));
            if (result != null && result.Ok)
            {
                _watchdog.Reset();
            }
            return result ?? OperationResult.Busy;
        }

        /// <summary>User-requested auto-tune (settings button).</summary>
        public async Task<TuneResult> AutoTuneAsync()
        {
            var result = await RunOperationAsync("Hazırlanıyor...", async () =>
            {
                if (!await ResolveConflictsAsync(true))
                {
                    return new TuneResult(TuneOutcome.Cancelled, null, "İptal edildi.", null);
                }
                return await TuneAsync(TuneTrigger.User);
            });
            return result ?? new TuneResult(TuneOutcome.Error, null, OperationResult.Busy.Message, null);
        }

        public void CancelTuning()
        {
            _tuneCts?.Cancel();
        }

        // ---------- settings ----------

        public Task<OperationResult> SetScopeAsync(bool generalMode)
        {
            if (Settings.GeneralMode == generalMode)
            {
                return Task.FromResult(OperationResult.Done);
            }
            return ChangeSettingsAsync("Kapsam uygulanıyor...", s =>
            {
                s.GeneralMode = generalMode;
                return Task.CompletedTask;
            });
        }

        public async Task<OperationResult> SetMethodAsync(string methodId)
        {
            var method = MethodCatalog.Find(methodId);
            if (method == null || (method.Id == Settings.MethodId && Settings.MethodVerified))
            {
                return OperationResult.Done;
            }
            var result = await ChangeSettingsAsync("Yöntem uygulanıyor...", s =>
            {
                s.MethodId = method.Id;
                s.MethodVerified = true;
                return Task.CompletedTask;
            });
            if (result.Ok && ServiceState == SvcState.Running)
            {
                _watchdog.ProtectionStarted(Now); // check the new method soon
            }
            return result;
        }

        public Task<OperationResult> SetDnsAsync(string choice)
        {
            var normalized = DnsCatalog.NormalizeChoice(choice);
            if (normalized == DnsCatalog.NormalizeChoice(Settings.DnsChoice))
            {
                return Task.FromResult(OperationResult.Done);
            }
            return ChangeSettingsAsync("DNS ayarlanıyor...", async s =>
            {
                s.DnsChoice = normalized;
                if (normalized == DnsCatalog.Auto)
                {
                    var selection = await _s.Dns.SelectAsync(DnsCatalog.Auto, CancellationToken.None);
                    s.DnsV4 = selection.V4?.Id ?? DnsCatalog.Off;
                    s.DnsV6 = selection.V6?.Id ?? DnsCatalog.Off;
                }
            });
        }

        public async Task<OperationResult> SetPolicyAsync(StartPolicy policy)
        {
            if (policy == Settings.Policy && Settings.PolicyStored)
            {
                return OperationResult.Done;
            }
            var result = await ChangeSettingsAsync("Ayarlanıyor...", s =>
            {
                s.Policy = policy;
                s.PolicyStored = true;
                return Task.CompletedTask;
            }, () => Task.Run(() => _s.Protection.SetStartWithWindows(policy == StartPolicy.Boot)));
            _discordWatcher.Reset();
            return result;
        }

        public void SetSelfHeal(bool enabled)
        {
            if (Settings.SelfHeal != enabled)
            {
                Settings.SelfHeal = enabled;
                Save();
            }
        }

        public void SetTheme(bool light)
        {
            Settings.LightTheme = light;
            Save();
        }

        public bool IsStartupEnabled()
        {
            try
            {
                return _s.Startup != null && _s.Startup.IsEnabled();
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error("query startup task", ex);
                return false;
            }
        }

        public OperationResult SetStartupEnabled(bool enabled)
        {
            try
            {
                if (enabled)
                {
                    _s.Startup.Enable();
                }
                else
                {
                    _s.Startup.Disable();
                }
                return OperationResult.Done;
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error("startup task", ex);
                return OperationResult.Fail("Başlangıç görevi ayarlanamadı: " + ErrorText.ForException(ex));
            }
        }

        public async Task<OperationResult> RemoveServiceAsync()
        {
            var result = await RunOperationAsync("Servis kaldırılıyor...", () => ExecuteAsync(() => _s.Protection.Remove()));
            if (result != null && result.Ok)
            {
                _watchdog.Reset();
            }
            return result ?? OperationResult.Busy;
        }

        // ---------- tools ----------

        public Task<ProbeSet> TestConnectionAsync()
        {
            return _s.Connectivity.CheckTargetsAsync(CancellationToken.None);
        }

        public Task<UpdateCheckResult> CheckUpdateAsync()
        {
            return Task.Run(_s.CheckUpdate);
        }

        public async Task<string> BuildDiagnosticsAsync(CancellationToken ct)
        {
            if (_s.CollectDiagnostics == null)
            {
                return "";
            }
            var data = await _s.CollectDiagnostics(ct);
            return _s.SanitizeReport(DiagnosticsReport.Render(data));
        }

        // ---------- watchdog ----------

        private async Task ProbeAsync()
        {
            _watchdog.ProbeStarted(Now);
            var operation = _operation;
            ProbeSet targets;
            var internetOk = true;
            try
            {
                targets = await _s.Connectivity.CheckTargetsAsync(CancellationToken.None);
                if (!targets.Ok)
                {
                    internetOk = (await _s.Connectivity.CheckBaselineAsync(CancellationToken.None)).Ok;
                }
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error("watchdog probe", ex);
                return;
            }
            if (IsBusy || operation != _operation || ServiceState != SvcState.Running)
            {
                return; // the user did something meanwhile; this result is stale
            }

            if (!targets.Ok && !internetOk && _watchdog.ShouldSelfCheck(Now) && await StopIfBreakingInternetAsync())
            {
                return;
            }

            var wasDegraded = Degraded;
            var action = _watchdog.ProbeCompleted(Now, targets.Ok, internetOk, Settings.SelfHeal);
            if (action != HealAction.Healthy)
            {
                Logger.Append("watchdog: " + action + " - " + targets.Summary);
            }
            if (action == HealAction.Retune)
            {
                Notify("Bağlantı koptu", "Discord'a ulaşılamıyor; yeni yöntem aranıyor...", false);
                var result = await RunOperationAsync("Otomatik ayarlanıyor...", () => TuneAsync(TuneTrigger.Watchdog));
                if (result == null)
                {
                    return;
                }
                _watchdog.RetuneCompleted(Now, result.Success);
                if (result.Success)
                {
                    Notify("Yöntem değiştirildi", result.Profile.Method.Name + " ile devam ediliyor.", false);
                }
                else if (result.Outcome != TuneOutcome.Cancelled)
                {
                    Notify("Discord'a ulaşılamıyor", result.Message, true);
                }
                Raise();
                return;
            }
            if (action == HealAction.Degraded && !wasDegraded)
            {
                Notify("Discord'a ulaşılamıyor",
                    "Koruma açık ama Discord'a ulaşılamıyor. Ayarlar'dan Otomatik Ayarla'yı dene.", true);
            }
            if (wasDegraded != Degraded)
            {
                Raise();
            }
        }

        /// <summary>
        /// goodbyedpi redirects every DNS query, not only Discord's. On a network that blocks the
        /// resolver's port (hotels, offices, some mobile operators) protection takes the whole
        /// internet down. Check without the service; if that fixes it, keep it off or re-tune.
        /// </summary>
        /// <returns>True when the service was the cause and has been dealt with.</returns>
        private async Task<bool> StopIfBreakingInternetAsync()
        {
            var guilty = await RunOperationAsync("Bağlantı denetleniyor...", async () =>
            {
                var snapshot = await Task.Run(() => _s.Protection.Snapshot());
                await Task.Run(() => _s.Protection.Stop());
                var bare = await _s.Connectivity.CheckBaselineAsync(CancellationToken.None);
                if (!bare.Ok)
                {
                    await Task.Run(() => _s.Protection.Restore(snapshot)); // really offline: put it back
                    return false;
                }
                return true;
            }, false);
            if (!guilty)
            {
                return false;
            }

            Logger.Append("protection was blocking the internet on this network; stopped");
            _watchdog.Reset();
            if (!Settings.SelfHeal)
            {
                Notify("Koruma durduruldu",
                    "GhostDPI bu ağda internet bağlantısını engelliyordu. Ayarlar'dan Otomatik Ayarla'yı dene.", true);
                return true;
            }

            Notify("Koruma bu ağda interneti engelliyordu", "Bu ağa uygun yöntem aranıyor...", true);
            var result = await RunOperationAsync("Otomatik ayarlanıyor...", () => TuneAsync(TuneTrigger.Watchdog));
            if (result != null && result.Success)
            {
                Notify("Yöntem değiştirildi", result.Profile.Describe(), false);
            }
            else if (result != null && result.Outcome != TuneOutcome.Cancelled)
            {
                Notify("Koruma kapalı",
                    "Bu ağda çalışan bir yöntem bulunamadı; internetin çalışsın diye koruma kapalı bırakıldı.", true);
            }
            return true;
        }

        // ---------- operation plumbing ----------

        /// <summary>Runs <paramref name="body"/> as the one current operation; default(T) if another one runs.</summary>
        private async Task<T> RunOperationAsync<T>(string text, Func<Task<T>> body, T busyResult = default(T))
        {
            if (IsBusy)
            {
                return busyResult;
            }
            IsBusy = true;
            var operation = ++_operation;
            BusyText = text;
            BusyDetail = null;
            Raise();
            try
            {
                return await body();
            }
            finally
            {
                IsBusy = false;
                BusyText = null;
                BusyDetail = null;
                await RefreshAfterAsync(operation);
            }
        }

        /// <summary>Blocking service work on the thread pool; failures become a readable result.</summary>
        private async Task<OperationResult> ExecuteAsync(Action work)
        {
            try
            {
                await Task.Run(work);
                return OperationResult.Done;
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error(BusyText ?? "operation", ex);
                return OperationResult.Fail(ErrorText.ForException(ex));
            }
        }

        /// <summary>
        /// Changes settings and applies them to the service. On failure both the settings and the
        /// service go back to how they were, so a broken choice is never remembered as working.
        /// </summary>
        private async Task<OperationResult> ChangeSettingsAsync(string text, Func<Settings, Task> change, Func<Task> apply = null)
        {
            var result = await RunOperationAsync(text, async () =>
            {
                var previous = Settings.Clone();
                ProtectionSnapshot snapshot = null;
                try
                {
                    snapshot = await Task.Run(() => _s.Protection.Snapshot());
                    await change(Settings);
                    var profile = Settings.Profile;
                    if (apply != null)
                    {
                        await apply();
                    }
                    else
                    {
                        await Task.Run(() => _s.Protection.Reconfigure(profile));
                    }
                    Save();
                    return OperationResult.Done;
                }
                catch (Exception ex) when (IsRecoverable(ex))
                {
                    Logger.Error(text, ex);
                    Settings.Assign(previous);
                    if (snapshot != null)
                    {
                        try
                        {
                            await Task.Run(() => _s.Protection.Restore(snapshot));
                        }
                        catch (Exception restoreError) when (IsRecoverable(restoreError))
                        {
                            Logger.Error("restore after failed change", restoreError);
                        }
                    }
                    return OperationResult.Fail(ErrorText.ForException(ex));
                }
            });
            return result ?? OperationResult.Busy;
        }

        /// <summary>Must run inside an operation.</summary>
        private async Task<TuneResult> TuneAsync(TuneTrigger trigger)
        {
            _tuneCts = new CancellationTokenSource();
            BusyText = "Otomatik ayarlanıyor...";
            BusyDetail = trigger == TuneTrigger.Watchdog ? "Bağlantı koptu, yeni yöntem aranıyor" : "";
            Raise();
            Logger.Append("auto-tune started (" + trigger.ToString().ToLowerInvariant() + ")");

            TuneResult result;
            try
            {
                var tuner = new Tuner(_s.Protection, _s.Connectivity, _s.Dns, _s.TuneSettle, _s.Delay);
                var progress = new InlineProgress<TuneProgress>(p =>
                {
                    BusyText = p.Total > 0 ? "Otomatik ayarlanıyor (" + p.Step + "/" + p.Total + ")" : "Otomatik ayarlanıyor...";
                    BusyDetail = p.Text;
                    Raise();
                });
                result = await tuner.RunAsync(new TuneRequest
                {
                    GeneralMode = Settings.GeneralMode,
                    PreferredMethodId = Settings.MethodId,
                    DnsChoice = Settings.DnsChoice,
                    StartWithWindows = Settings.Policy == StartPolicy.Boot,
                }, progress, _tuneCts.Token);
            }
            finally
            {
                _tuneCts.Dispose();
                _tuneCts = null;
            }

            Logger.Append("auto-tune finished: " + result.Outcome + (result.Profile == null ? "" : " - " + result.Profile.Describe()));
            if (result.Success)
            {
                ApplyTunedProfile(result.Profile);
                _watchdog.Verified(Now);
            }
            return result;
        }

        private void ApplyTunedProfile(ServiceProfile profile)
        {
            Settings.MethodId = profile.Method.Id;
            Settings.MethodVerified = true;
            var choice = DnsCatalog.NormalizeChoice(Settings.DnsChoice);
            if (choice == DnsCatalog.Auto)
            {
                Settings.DnsV4 = profile.Dns.V4?.Id ?? DnsCatalog.Off;
                Settings.DnsV6 = profile.Dns.V6?.Id ?? DnsCatalog.Off;
            }
            else if (choice != DnsCatalog.Off && profile.Dns.IsNone)
            {
                // the chosen resolver was the problem; keep settings in line with what actually runs
                Settings.DnsChoice = DnsCatalog.Off;
            }
            Save();
        }

        /// <summary>Must run inside an operation. False when the user cancelled.</summary>
        private async Task<bool> ResolveConflictsAsync(bool interactive)
        {
            if (_s.Conflicts == null)
            {
                return true;
            }
            IReadOnlyList<ConflictInfo> conflicts;
            try
            {
                conflicts = await Task.Run(() => _s.Conflicts.Find());
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error("conflict scan", ex);
                return true;
            }
            if (conflicts.Count == 0)
            {
                return true;
            }
            Logger.Append("conflicts: " + string.Join(", ", conflicts));
            // the operation stays busy while the dialog is open, so the timer cannot start anything meanwhile
            var choice = interactive && ConflictPrompt != null ? ConflictPrompt(conflicts) : ConflictChoice.Continue;
            if (choice == ConflictChoice.Cancel)
            {
                return false;
            }
            if (choice == ConflictChoice.StopThem)
            {
                BusyText = "Diğer araçlar durduruluyor...";
                Raise();
                try
                {
                    await Task.Run(() => _s.Conflicts.Resolve(conflicts));
                    var remaining = await Task.Run(() => _s.Conflicts.Find());
                    if (remaining.Count > 0)
                    {
                        Logger.Append("conflicts still running: " + string.Join(", ", remaining));
                    }
                }
                catch (Exception ex) when (IsRecoverable(ex))
                {
                    Logger.Error("conflict stop", ex);
                }
            }
            return true;
        }

        private async Task RefreshAfterAsync(int operation)
        {
            try
            {
                var state = await Task.Run(() => _s.Protection.State);
                if (operation == _operation && !IsBusy)
                {
                    ServiceState = state; // a newer operation's own refresh wins otherwise
                }
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error("refresh state", ex);
            }
            Raise();
        }

        private string ReadFingerprint()
        {
            try
            {
                return _s.NetworkFingerprint?.Invoke();
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                Logger.Error("network fingerprint", ex);
                return null;
            }
        }

        private void Save()
        {
            Settings.Save(_s.SettingsPath);
        }

        private void Raise()
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void Notify(string title, string text, bool isError)
        {
            Notification?.Invoke(this, new NotificationEventArgs(title, text, isError));
        }

        internal static bool IsRecoverable(Exception ex)
        {
            return !(ex is OutOfMemoryException || ex is StackOverflowException || ex is AccessViolationException);
        }
    }

    /// <summary>Reports synchronously on the caller's thread (unlike Progress&lt;T&gt;, which posts).</summary>
    internal sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public InlineProgress(Action<T> handler)
        {
            _handler = handler;
        }

        public void Report(T value)
        {
            _handler(value);
        }
    }
}
