using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GhostDpi;
using Xunit;

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    internal sealed class ModuleInitializerAttribute : Attribute
    {
    }
}

namespace GhostDpi.Tests
{
    internal static class TestSetup
    {
        public static readonly string Root = Path.Combine(Path.GetTempPath(), "ghostdpi-tests-" + Guid.NewGuid().ToString("N"));

        [System.Runtime.CompilerServices.ModuleInitializer]
        internal static void Initialize()
        {
            Directory.CreateDirectory(Root);
            // never touch the real %APPDATA%\GhostDPI from tests
            Logger.Configure(Path.Combine(Root, "test.log"));
            Application.EnableVisualStyles();
            try
            {
                Application.SetCompatibleTextRenderingDefault(false);
            }
            catch (InvalidOperationException)
            {
                // a window was already created in this AppDomain
            }
        }
    }

    /// <summary>Tests that change process-wide state (the logger path) run one at a time.</summary>
    [CollectionDefinition("serial", DisableParallelization = true)]
    public sealed class SerialCollection
    {
    }

    internal sealed class TempDir : IDisposable
    {
        public TempDir()
        {
            Path = System.IO.Path.Combine(TestSetup.Root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string File(string name)
        {
            return System.IO.Path.Combine(Path, name);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    internal static class Sta
    {
        /// <summary>Runs WinForms code on an STA thread (some controls and the clipboard need it).</summary>
        public static void Run(Action action)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            }
        }

        /// <summary>Runs async WinForms code on an STA thread with a WinForms synchronization context.</summary>
        public static void RunAsync(Func<Task> action)
        {
            Run(() =>
            {
                var context = new WindowsFormsSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(context);
                Exception error = null;
                var done = false;
                context.Post(async _ =>
                {
                    try
                    {
                        await action();
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                    finally
                    {
                        done = true;
                    }
                }, null);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (!done)
                {
                    Application.DoEvents();
                    Thread.Sleep(1);
                    if (watch.Elapsed > TimeSpan.FromSeconds(60))
                    {
                        throw new System.TimeoutException("UI test did not finish");
                    }
                }
                if (error != null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
                }
            });
        }
    }

    internal static class Paths
    {
        public const string InstallDir = @"C:\Program Files\GhostDPI";

        /// <summary>The exact service command line written by v3.0 (read from a real installation).</summary>
        public const string V30BinaryPath =
            "\"C:\\Program Files\\GhostDPI\\x86_64\\goodbyedpi.exe\" -5 --set-ttl 5 --blacklist "
            + "\"C:\\Program Files\\GhostDPI\\discord-blacklist.txt\" --dns-addr 77.88.8.8 --dns-port 1253 "
            + "--dnsv6-addr 2a02:6b8::feed:0ff --dnsv6-port 1253";

        public static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !System.IO.File.Exists(Path.Combine(dir.FullName, "GhostDPI.sln")))
            {
                dir = dir.Parent;
            }
            if (dir == null)
            {
                throw new InvalidOperationException("repo root not found");
            }
            return dir.FullName;
        }
    }

    // ---------- fakes ----------

    internal sealed class FakeServiceControl : IServiceControl
    {
        private bool _dieOnNextQuery;

        public bool Installed;
        public string BinaryPath;
        public ServiceStartMode StartMode = ServiceStartMode.Manual;
        public SvcState RunState = SvcState.Stopped;
        public readonly List<string> Calls = new List<string>();

        /// <summary>Returns an exception to throw from Start for the current command line, or null.</summary>
        public Func<string, Exception> StartFailure = _ => null;

        /// <summary>Simulates goodbyedpi exiting right after the service reports Running.</summary>
        public Func<string, bool> ExitsAfterStart = _ => false;

        public Exception QueryFailure;

        public static FakeServiceControl InstalledWith(string binaryPath, bool running = false,
            ServiceStartMode mode = ServiceStartMode.Manual)
        {
            return new FakeServiceControl
            {
                Installed = true,
                BinaryPath = binaryPath,
                StartMode = mode,
                RunState = running ? SvcState.Running : SvcState.Stopped,
            };
        }

        public bool Running => Installed && RunState == SvcState.Running;

        /// <summary>The method arguments of the current command line ("-5 --set-ttl 5").</summary>
        public string Args
        {
            get
            {
                if (BinaryPath == null)
                {
                    return null;
                }
                var start = BinaryPath.IndexOf(".exe\" ", StringComparison.Ordinal) + 6;
                var rest = BinaryPath.Substring(start);
                foreach (var marker in new[] { " --blacklist", " --dns-addr", " --dnsv6-addr" })
                {
                    var index = rest.IndexOf(marker, StringComparison.Ordinal);
                    if (index >= 0)
                    {
                        rest = rest.Substring(0, index);
                    }
                }
                return rest.Trim();
            }
        }

        public bool RunningWith(string methodId)
        {
            return Running && Args == MethodCatalog.Find(methodId).Args;
        }

        public bool HasDns => BinaryPath != null && BinaryPath.Contains("--dns-addr");

        public SvcState QueryState()
        {
            if (QueryFailure != null)
            {
                throw QueryFailure;
            }
            if (!Installed)
            {
                return SvcState.NotInstalled;
            }
            if (_dieOnNextQuery)
            {
                _dieOnNextQuery = false;
                RunState = SvcState.Stopped;
            }
            return RunState;
        }

        public ServiceConfigInfo QueryConfig()
        {
            return Installed ? new ServiceConfigInfo(BinaryPath, StartMode) : null;
        }

        public void Create(string binaryPath, ServiceStartMode startMode)
        {
            Calls.Add("create");
            if (Installed)
            {
                throw ProtectionException.FromWin32(1073, "create");
            }
            Installed = true;
            BinaryPath = binaryPath;
            StartMode = startMode;
            RunState = SvcState.Stopped;
        }

        public void ChangeBinaryPath(string binaryPath)
        {
            Calls.Add("config");
            RequireInstalled();
            BinaryPath = binaryPath;
        }

        public void ChangeStartMode(ServiceStartMode startMode)
        {
            Calls.Add("mode:" + startMode);
            RequireInstalled();
            StartMode = startMode;
        }

        public void Start(TimeSpan timeout)
        {
            Calls.Add("start");
            RequireInstalled();
            var failure = StartFailure(BinaryPath);
            if (failure != null)
            {
                throw failure;
            }
            RunState = SvcState.Running;
            _dieOnNextQuery = ExitsAfterStart(BinaryPath);
        }

        public void Stop(TimeSpan timeout)
        {
            Calls.Add("stop");
            RequireInstalled();
            RunState = SvcState.Stopped;
            _dieOnNextQuery = false;
        }

        public void Delete()
        {
            Calls.Add("delete");
            Installed = false;
            BinaryPath = null;
            RunState = SvcState.Stopped;
        }

        private void RequireInstalled()
        {
            if (!Installed)
            {
                throw ProtectionException.FromWin32(1060, "fake");
            }
        }
    }

    internal sealed class FakeConnectivity : IConnectivity
    {
        public Func<bool> Baseline = () => true;
        public Func<bool> Targets = () => false;
        public int BaselineCalls;
        public int TargetCalls;
        public Action OnTargets = () => { };

        public Task<ProbeSet> CheckBaselineAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            BaselineCalls++;
            return Task.FromResult(Baseline()
                ? ProbeSet.Passed(false, "www.google.com")
                : ProbeSet.Failed(false, ProbeOutcome.Timeout, "www.google.com"));
        }

        public Task<ProbeSet> CheckTargetsAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            TargetCalls++;
            OnTargets();
            return Task.FromResult(Targets()
                ? ProbeSet.Passed(true, "discord.com", "gateway.discord.gg")
                : ProbeSet.Failed(true, ProbeOutcome.Reset, "discord.com", "gateway.discord.gg"));
        }
    }

    internal sealed class FakeDnsSelector : IDnsSelector
    {
        public DnsSelection Result = DnsSelection.Of(DnsCatalog.Find("yandex"));
        public readonly List<string> Choices = new List<string>();

        public Task<DnsSelection> SelectAsync(string choice, CancellationToken ct)
        {
            Choices.Add(choice);
            var normalized = DnsCatalog.NormalizeChoice(choice);
            if (normalized == DnsCatalog.Off)
            {
                return Task.FromResult(DnsSelection.None);
            }
            if (normalized != DnsCatalog.Auto)
            {
                return Task.FromResult(DnsSelection.Of(DnsCatalog.Find(normalized)));
            }
            return Task.FromResult(Result);
        }
    }

    internal sealed class FakeDnsQuery : IDnsQuery
    {
        public readonly HashSet<string> Answering = new HashSet<string>();
        public readonly List<string> Asked = new List<string>();

        public FakeDnsQuery(params string[] answering)
        {
            foreach (var endpoint in answering)
            {
                Answering.Add(endpoint);
            }
        }

        public Task<bool> AnswersAsync(IPEndPoint server, string name, TimeSpan timeout, CancellationToken ct)
        {
            lock (Asked)
            {
                Asked.Add(server.ToString());
            }
            return Task.FromResult(Answering.Contains(server.ToString()));
        }
    }

    internal sealed class FakeHostProbe : IHostProbe
    {
        private readonly Dictionary<string, Queue<ProbeOutcome>> _outcomes = new Dictionary<string, Queue<ProbeOutcome>>();
        public readonly List<string> Probed = new List<string>();
        public ProbeOutcome Default = ProbeOutcome.Ok;

        public FakeHostProbe Script(string host, params ProbeOutcome[] outcomes)
        {
            _outcomes[host] = new Queue<ProbeOutcome>(outcomes);
            return this;
        }

        public Task<ProbeResult> ProbeAsync(string host, CancellationToken ct)
        {
            lock (Probed)
            {
                Probed.Add(host);
                var outcome = _outcomes.TryGetValue(host, out var queue) && queue.Count > 0 ? queue.Dequeue() : Default;
                return Task.FromResult(new ProbeResult(host, outcome, 1));
            }
        }
    }

    internal sealed class FakeDiscord : IDiscordDetector
    {
        public bool Open;
        public Exception Failure;

        public bool IsRunning()
        {
            if (Failure != null)
            {
                throw Failure;
            }
            return Open;
        }
    }

    internal sealed class FakeConflicts : IConflictService
    {
        public List<ConflictInfo> Current = new List<ConflictInfo>();
        public int Resolved;

        public IReadOnlyList<ConflictInfo> Find()
        {
            return Current.ToList();
        }

        public void Resolve(IEnumerable<ConflictInfo> conflicts)
        {
            Resolved++;
            Current.Clear();
        }
    }

    internal sealed class FakeStartup : IStartupManager
    {
        public bool Enabled;
        public bool Outdated;
        public Exception Failure;
        public int Repairs;

        public bool IsEnabled()
        {
            return Enabled;
        }

        public void Enable()
        {
            if (Failure != null)
            {
                throw Failure;
            }
            Enabled = true;
        }

        public void Disable()
        {
            Enabled = false;
        }

        public bool RepairIfNeeded()
        {
            if (Enabled && Outdated)
            {
                Outdated = false;
                Repairs++;
                return true;
            }
            return false;
        }
    }

    internal sealed class FakeTaskScheduler : ITaskScheduler
    {
        public readonly Dictionary<string, string> Tasks = new Dictionary<string, string>();
        public int Registrations;

        public string GetXml(string name)
        {
            return Tasks.TryGetValue(name, out var xml) ? xml : null;
        }

        public void Register(string name, string xml)
        {
            Registrations++;
            Tasks[name] = xml;
        }

        public void Delete(string name)
        {
            Tasks.Remove(name);
        }
    }

    /// <summary>A controller wired to fakes, with a real ServiceManager on top of a fake SCM.</summary>
    internal sealed class Harness : IDisposable
    {
        private readonly TempDir _dir = new TempDir();

        public Harness(FakeServiceControl control = null, Settings settings = null)
        {
            Control = control ?? new FakeServiceControl();
            Protection = new ServiceManager(Control, Paths.InstallDir, _ => true, null, TimeSpan.Zero);
            Services = new AppServices
            {
                SettingsPath = _dir.File("settings.txt"),
                Settings = settings ?? new Settings(),
                Protection = Protection,
                Connectivity = Net,
                Dns = Dns,
                Discord = Discord,
                Conflicts = Conflicts,
                Startup = Startup,
                Clock = () => Now,
                Delay = (t, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.CompletedTask;
                },
                TuneSettle = TimeSpan.Zero,
                CheckUpdate = () => UpdateCheckResult.UpToDate("v3.1"),
                CollectDiagnostics = ct => Task.FromResult(new DiagnosticsData { AppVersion = "3.1", Profile = "test" }),
                NetworkFingerprint = () => Fingerprint,
            };
            Controller = new AppController(Services);
        }

        public DateTime Now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        public FakeServiceControl Control { get; }
        public ServiceManager Protection { get; }
        public FakeConnectivity Net { get; } = new FakeConnectivity();
        public FakeDnsSelector Dns { get; } = new FakeDnsSelector();
        public FakeDiscord Discord { get; } = new FakeDiscord();
        public FakeConflicts Conflicts { get; } = new FakeConflicts();
        public FakeStartup Startup { get; } = new FakeStartup();
        public string Fingerprint = "net1";
        public AppServices Services { get; }
        public AppController Controller { get; }
        public Settings Settings => Services.Settings;

        public Settings Reload()
        {
            return Settings.Load(Services.SettingsPath);
        }

        /// <summary>Discord is reachable only while the service runs one of these methods.</summary>
        public void WorksWith(params string[] methodIds)
        {
            Net.Targets = () => methodIds.Any(Control.RunningWith);
        }

        public void Advance(TimeSpan by)
        {
            Now += by;
        }

        public void Dispose()
        {
            _dir.Dispose();
        }
    }
}
