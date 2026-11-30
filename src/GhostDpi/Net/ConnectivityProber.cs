using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GhostDpi
{
    /// <summary>Results of probing a group of hosts.</summary>
    internal sealed class ProbeSet
    {
        public ProbeSet(IReadOnlyList<ProbeResult> results, bool requireAll)
        {
            Results = results ?? new ProbeResult[0];
            RequireAll = requireAll;
        }

        public IReadOnlyList<ProbeResult> Results { get; }

        /// <summary>True: every host must be reachable; false: one is enough.</summary>
        public bool RequireAll { get; }

        public bool Ok => Results.Count > 0 && (RequireAll ? Results.All(r => r.Success) : Results.Any(r => r.Success));

        public string Summary => string.Join(", ", Results.Select(r => r.ToString()));

        public static ProbeSet Passed(bool requireAll, params string[] hosts)
        {
            return new ProbeSet(hosts.Select(h => new ProbeResult(h, ProbeOutcome.Ok, 0)).ToList(), requireAll);
        }

        public static ProbeSet Failed(bool requireAll, ProbeOutcome outcome, params string[] hosts)
        {
            return new ProbeSet(hosts.Select(h => new ProbeResult(h, outcome, 0)).ToList(), requireAll);
        }
    }

    internal interface IConnectivity
    {
        /// <summary>Is the internet reachable at all (sites that are never blocked)?</summary>
        Task<ProbeSet> CheckBaselineAsync(CancellationToken ct);

        /// <summary>Are all Discord endpoints reachable?</summary>
        Task<ProbeSet> CheckTargetsAsync(CancellationToken ct);
    }

    internal sealed class ConnectivityProber : IConnectivity
    {
        /// <summary>Web app, realtime gateway and CDN; each must be covered by discord-blacklist.txt.</summary>
        public static readonly IReadOnlyList<string> DefaultTargets = new[]
        {
            "discord.com", "gateway.discord.gg", "cdn.discordapp.com",
        };

        public static readonly IReadOnlyList<string> DefaultBaseline = new[]
        {
            "www.google.com", "www.cloudflare.com", "www.microsoft.com",
        };

        private readonly IHostProbe _probe;
        private readonly IReadOnlyList<string> _baseline;
        private readonly IReadOnlyList<string> _targets;
        private readonly Action _flushDns;
        private readonly int _attempts;
        private readonly TimeSpan _retryDelay;

        public ConnectivityProber(IHostProbe probe, IEnumerable<string> baseline = null, IEnumerable<string> targets = null,
            Action flushDns = null, int attempts = 2, TimeSpan? retryDelay = null)
        {
            _probe = probe ?? throw new ArgumentNullException(nameof(probe));
            _baseline = (baseline ?? DefaultBaseline).ToList();
            _targets = (targets ?? DefaultTargets).ToList();
            _flushDns = flushDns ?? (() => { });
            _attempts = Math.Max(1, attempts);
            _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(800);
        }

        public static ConnectivityProber CreateDefault(Action flushDns)
        {
            return new ConnectivityProber(new TlsProbe(TimeSpan.FromSeconds(5)), flushDns: flushDns);
        }

        public Task<ProbeSet> CheckBaselineAsync(CancellationToken ct)
        {
            return ProbeGroupAsync(_baseline, false, ct);
        }

        public Task<ProbeSet> CheckTargetsAsync(CancellationToken ct)
        {
            return ProbeGroupAsync(_targets, true, ct);
        }

        private async Task<ProbeSet> ProbeGroupAsync(IReadOnlyList<string> hosts, bool requireAll, CancellationToken ct)
        {
            _flushDns();
            var results = await Task.WhenAll(hosts.Select(h => _probe.ProbeAsync(h, ct))).ConfigureAwait(false);
            for (var attempt = 1; attempt < _attempts; attempt++)
            {
                var set = new ProbeSet(results, requireAll);
                if (set.Ok || ct.IsCancellationRequested)
                {
                    break;
                }
                await Task.Delay(_retryDelay, ct).ConfigureAwait(false);
                // retry only what failed; a transient drop must not disqualify a working method
                for (var i = 0; i < results.Length; i++)
                {
                    if (!results[i].Success)
                    {
                        results[i] = await _probe.ProbeAsync(hosts[i], ct).ConfigureAwait(false);
                    }
                }
            }
            ct.ThrowIfCancellationRequested();
            return new ProbeSet(results, requireAll);
        }
    }
}
