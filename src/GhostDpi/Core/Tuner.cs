using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GhostDpi
{
    internal enum TuneOutcome
    {
        /// <summary>A working method was found; the service runs with it.</summary>
        Found,

        /// <summary>No internet at all: nothing was changed.</summary>
        NoInternet,

        /// <summary>Every method failed; the previous service state was restored.</summary>
        NoneWorked,

        /// <summary>The user cancelled; the previous service state was restored.</summary>
        Cancelled,

        /// <summary>A problem that no method can solve (missing files, access denied...).</summary>
        Error,
    }

    internal sealed class TuneAttempt
    {
        public TuneAttempt(BypassMethod method, DnsSelection dns, bool success, string detail)
        {
            Method = method;
            Dns = dns;
            Success = success;
            Detail = detail;
        }

        public BypassMethod Method { get; }
        public DnsSelection Dns { get; }
        public bool Success { get; }
        public string Detail { get; }

        public override string ToString()
        {
            return Method.Name + " / DNS " + Dns.Describe() + ": " + (Success ? "OK" : "başarısız") +
                (string.IsNullOrEmpty(Detail) ? "" : " - " + Detail);
        }
    }

    internal sealed class TuneResult
    {
        public TuneResult(TuneOutcome outcome, ServiceProfile profile, string message, IReadOnlyList<TuneAttempt> attempts)
        {
            Outcome = outcome;
            Profile = profile;
            Message = message;
            Attempts = attempts ?? new TuneAttempt[0];
        }

        public TuneOutcome Outcome { get; }

        /// <summary>The working profile when <see cref="Outcome"/> is Found.</summary>
        public ServiceProfile Profile { get; }

        public string Message { get; }
        public IReadOnlyList<TuneAttempt> Attempts { get; }
        public bool Success => Outcome == TuneOutcome.Found;
    }

    internal sealed class TuneProgress
    {
        public TuneProgress(int step, int total, string text)
        {
            Step = step;
            Total = total;
            Text = text;
        }

        public int Step { get; }
        public int Total { get; }
        public string Text { get; }
    }

    internal sealed class TuneRequest
    {
        public ProtectionScope Scope;
        public string PreferredMethodId;
        public string DnsChoice = DnsCatalog.Auto;
        public bool StartWithWindows;
    }

    /// <summary>
    /// Finds a bypass method that makes every Discord endpoint reachable on this network.
    /// Order: internet check, DNS provider selection, saved method first, then the rest;
    /// a second round without DNS redirection; on failure the service goes back to how it was.
    /// </summary>
    internal sealed class Tuner
    {
        private readonly IProtection _protection;
        private readonly IConnectivity _net;
        private readonly IDnsSelector _dns;
        private readonly TimeSpan _settle;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;

        public Tuner(IProtection protection, IConnectivity net, IDnsSelector dns, TimeSpan? settle = null,
            Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            _protection = protection ?? throw new ArgumentNullException(nameof(protection));
            _net = net ?? throw new ArgumentNullException(nameof(net));
            _dns = dns ?? throw new ArgumentNullException(nameof(dns));
            _settle = settle ?? TimeSpan.FromMilliseconds(1000);
            _delay = delay ?? Task.Delay;
        }

        public async Task<TuneResult> RunAsync(TuneRequest request, IProgress<TuneProgress> progress, CancellationToken ct)
        {
            var attempts = new List<TuneAttempt>();
            ProtectionSnapshot snapshot = null;
            try
            {
                Report(progress, 0, 0, "İnternet bağlantısı kontrol ediliyor...");
                snapshot = await Task.Run(() => _protection.Snapshot());
                if (!(await _net.CheckBaselineAsync(ct)).Ok)
                {
                    // a running service with a bad method could be the cause; check once without it
                    if (!snapshot.Running)
                    {
                        return NoInternet(attempts);
                    }
                    await Task.Run(() => _protection.Stop());
                    if (!(await _net.CheckBaselineAsync(ct)).Ok)
                    {
                        await RestoreAsync(snapshot);
                        return NoInternet(attempts);
                    }
                }

                Report(progress, 0, 0, "DNS sunucusu seçiliyor...");
                var dns = await _dns.SelectAsync(request.DnsChoice, ct);
                var rounds = new List<DnsSelection> { dns };
                if (!dns.IsNone)
                {
                    rounds.Add(DnsSelection.None);
                }

                var methods = MethodCatalog.OrderForTuning(request.PreferredMethodId);
                var total = methods.Count * rounds.Count;
                var step = 0;
                Exception firstError = null;
                foreach (var round in rounds)
                {
                    foreach (var method in methods)
                    {
                        ct.ThrowIfCancellationRequested();
                        step++;
                        var profile = new ServiceProfile(method, request.Scope, round);
                        Report(progress, step, total, method.Name + (round.IsNone ? " (DNS'siz)" : "") + " deneniyor...");
                        var attempt = await TryProfileAsync(profile, request.StartWithWindows, ct);
                        attempts.Add(attempt.Item1);
                        Logger.Append("auto-tune: " + attempt.Item1);
                        if (attempt.Item1.Success)
                        {
                            return new TuneResult(TuneOutcome.Found, profile, "Çalışan yöntem: " + profile.Describe(), attempts);
                        }
                        if (attempt.Item2 is ProtectionException fatal && IsFatal(fatal))
                        {
                            await RestoreAsync(snapshot);
                            return new TuneResult(TuneOutcome.Error, null, fatal.Message, attempts);
                        }
                        firstError = firstError ?? attempt.Item2;
                    }
                }

                await RestoreAsync(snapshot);
                if (firstError != null && attempts.All(a => a.Detail != null && a.Detail.StartsWith("hata", StringComparison.Ordinal)))
                {
                    return new TuneResult(TuneOutcome.Error, null, ErrorText.ForException(firstError), attempts);
                }
                return new TuneResult(TuneOutcome.NoneWorked, null,
                    "Hiçbir yöntem Discord'u açamadı. Bu ağda engel IP düzeyinde olabilir; "
                    + "başka bir ağda tekrar dene ya da Ayarlar'dan Tanılama Raporu al.", attempts);
            }
            catch (OperationCanceledException)
            {
                await RestoreAsync(snapshot);
                return new TuneResult(TuneOutcome.Cancelled, null, "Otomatik ayar iptal edildi.", attempts);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                Logger.Error("auto-tune", ex);
                await RestoreAsync(snapshot);
                return new TuneResult(TuneOutcome.Error, null, ErrorText.ForException(ex), attempts);
            }
        }

        private async Task<Tuple<TuneAttempt, Exception>> TryProfileAsync(ServiceProfile profile,
            bool startWithWindows, CancellationToken ct)
        {
            try
            {
                await Task.Run(() => _protection.Restart(profile, startWithWindows));
            }
            catch (ProtectionException ex)
            {
                return Tuple.Create(new TuneAttempt(profile.Method, profile.Dns, false, "hata: " + ex.Message), (Exception)ex);
            }

            await _delay(_settle, ct);
            var targets = await _net.CheckTargetsAsync(ct);
            if (!targets.Ok)
            {
                return Tuple.Create(new TuneAttempt(profile.Method, profile.Dns, false, targets.Summary), (Exception)null);
            }
            if (profile.Scope != ProtectionScope.Discord)
            {
                // a method that also changes other sites must not break them
                // (GhostDPI.exe is in browser-list.txt, so in the browser scope this sees what a browser sees)
                var baseline = await _net.CheckBaselineAsync(ct);
                if (!baseline.Ok)
                {
                    return Tuple.Create(new TuneAttempt(profile.Method, profile.Dns, false,
                        "diğer siteler bozuldu: " + baseline.Summary), (Exception)null);
                }
            }
            return Tuple.Create(new TuneAttempt(profile.Method, profile.Dns, true, targets.Summary), (Exception)null);
        }

        private static bool IsFatal(ProtectionException ex)
        {
            return ex.Kind == ProtectionErrorKind.MissingFiles || ex.Kind == ProtectionErrorKind.AccessDenied;
        }

        private static TuneResult NoInternet(IReadOnlyList<TuneAttempt> attempts)
        {
            return new TuneResult(TuneOutcome.NoInternet, null,
                "İnternet bağlantısı yok. Bağlantını kontrol edip tekrar dene.", attempts);
        }

        private async Task RestoreAsync(ProtectionSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }
            try
            {
                await Task.Run(() => _protection.Restore(snapshot));
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                Logger.Error("restore after auto-tune", ex);
            }
        }

        private static void Report(IProgress<TuneProgress> progress, int step, int total, string text)
        {
            progress?.Report(new TuneProgress(step, total, text));
        }
    }
}
