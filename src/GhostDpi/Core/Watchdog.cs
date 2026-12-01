using System;

namespace GhostDpi
{
    internal sealed class WatchdogOptions
    {
        /// <summary>How often a running protection is checked.</summary>
        public TimeSpan CheckInterval = TimeSpan.FromMinutes(5);

        /// <summary>Re-check delay after a first failure (one failure may be a blip).</summary>
        public TimeSpan RecheckInterval = TimeSpan.FromSeconds(20);

        /// <summary>First check after protection starts.</summary>
        public TimeSpan AfterStartDelay = TimeSpan.FromSeconds(20);

        /// <summary>Wait for the new network to settle before checking.</summary>
        public TimeSpan NetworkSettleDelay = TimeSpan.FromSeconds(8);

        /// <summary>Minimum time between two automatic re-tunes on the same network.</summary>
        public TimeSpan RetuneCooldown = TimeSpan.FromMinutes(30);

        /// <summary>Even after a network change, never re-tune more often than this.</summary>
        public TimeSpan MinRetuneGap = TimeSpan.FromMinutes(2);

        /// <summary>A network change grants an early re-tune at most this often (flapping adapters).</summary>
        public TimeSpan NetworkGrantInterval = TimeSpan.FromMinutes(5);

        /// <summary>
        /// How often to check, while nothing at all is reachable, whether the service itself is the cause
        /// (its DNS redirect affects every lookup, not only Discord).
        /// </summary>
        public TimeSpan SelfCheckInterval = TimeSpan.FromMinutes(15);

        public int FailureThreshold = 2;
    }

    internal enum HealAction
    {
        /// <summary>Targets reachable.</summary>
        Healthy,

        /// <summary>Failed, but below the threshold: re-check soon.</summary>
        Recheck,

        /// <summary>No internet at all: not our problem, do nothing.</summary>
        NoInternet,

        /// <summary>Search for a working method now.</summary>
        Retune,

        /// <summary>Broken and not allowed to re-tune (disabled or cooling down).</summary>
        Degraded,
    }

    /// <summary>
    /// Self-heal decisions (pure state machine; the controller does the I/O).
    /// While protection runs it is checked periodically and after network changes;
    /// two failures in a row with working internet trigger one re-tune per network
    /// change, otherwise at most one per cooldown period.
    /// </summary>
    internal sealed class Watchdog
    {
        private readonly WatchdogOptions _options;
        private DateTime? _nextProbe;
        private DateTime? _lastRetune;
        private DateTime? _lastNetworkGrant;
        private DateTime? _lastSelfCheck;
        private bool _retuneAllowedByNetworkChange;
        private int _failures;

        public Watchdog(WatchdogOptions options = null)
        {
            _options = options ?? new WatchdogOptions();
        }

        /// <summary>True while protection runs but Discord is not reachable.</summary>
        public bool Degraded { get; private set; }

        public int Failures => _failures;

        /// <summary>Called every poll; true when a probe should run now.</summary>
        public bool ShouldProbe(DateTime now, bool protectionRunning)
        {
            if (!protectionRunning)
            {
                Reset();
                return false;
            }
            if (_nextProbe == null)
            {
                // protection found already running (e.g. started with Windows)
                _nextProbe = now + _options.AfterStartDelay;
                return false;
            }
            return now >= _nextProbe.Value;
        }

        /// <summary>The probe started; do not start another until it reports.</summary>
        public void ProbeStarted(DateTime now)
        {
            _nextProbe = now + _options.CheckInterval;
        }

        public void ProtectionStarted(DateTime now)
        {
            _failures = 0;
            Degraded = false;
            _nextProbe = now + _options.AfterStartDelay;
        }

        /// <summary>A method was just verified to work (after a successful tune).</summary>
        public void Verified(DateTime now)
        {
            _failures = 0;
            Degraded = false;
            _nextProbe = now + _options.CheckInterval;
        }

        public void NetworkChanged(DateTime now)
        {
            _failures = 0;
            _lastSelfCheck = null;
            if (_lastNetworkGrant == null || now - _lastNetworkGrant.Value >= _options.NetworkGrantInterval)
            {
                _retuneAllowedByNetworkChange = true;
                _lastNetworkGrant = now;
            }
            // bring the probe forward, never push it back (an adapter that keeps changing must not starve it)
            var due = now + _options.NetworkSettleDelay;
            if (_nextProbe == null || due < _nextProbe.Value)
            {
                _nextProbe = due;
            }
        }

        /// <summary>
        /// Nothing is reachable while protection runs: true when it is time to check whether
        /// the service itself is blocking the internet (rate-limited; reset by a network change).
        /// </summary>
        public bool ShouldSelfCheck(DateTime now)
        {
            if (_lastSelfCheck != null && now - _lastSelfCheck.Value < _options.SelfCheckInterval)
            {
                return false;
            }
            _lastSelfCheck = now;
            return true;
        }

        public HealAction ProbeCompleted(DateTime now, bool targetsOk, bool internetOk, bool healEnabled)
        {
            if (targetsOk)
            {
                _failures = 0;
                Degraded = false;
                _nextProbe = now + _options.CheckInterval;
                return HealAction.Healthy;
            }
            if (!internetOk)
            {
                _failures = 0;
                _nextProbe = now + _options.CheckInterval;
                return HealAction.NoInternet;
            }

            _failures++;
            if (_failures < _options.FailureThreshold)
            {
                _nextProbe = now + _options.RecheckInterval;
                return HealAction.Recheck;
            }

            _nextProbe = now + _options.CheckInterval;
            var sinceRetune = _lastRetune == null ? TimeSpan.MaxValue : now - _lastRetune.Value;
            var cooledDown = sinceRetune >= _options.RetuneCooldown;
            var networkGrant = _retuneAllowedByNetworkChange && sinceRetune >= _options.MinRetuneGap;
            if (healEnabled && (networkGrant || cooledDown))
            {
                _retuneAllowedByNetworkChange = false;
                _lastRetune = now;
                _failures = 0;
                return HealAction.Retune;
            }
            Degraded = true;
            return HealAction.Degraded;
        }

        public void RetuneCompleted(DateTime now, bool success)
        {
            if (success)
            {
                Verified(now);
            }
            else
            {
                Degraded = true;
                _nextProbe = now + _options.CheckInterval;
            }
        }

        public void Reset()
        {
            _failures = 0;
            Degraded = false;
            _nextProbe = null;
        }
    }

    internal enum WatchCommand
    {
        None,
        Start,
        Stop,
    }

    /// <summary>
    /// "Start with Discord" policy. Reacts to Discord opening/closing (edges), so the user
    /// can still stop protection while Discord is open, or start it while Discord is closed.
    /// </summary>
    internal sealed class DiscordWatcher
    {
        private bool? _lastOpen;

        public WatchCommand Update(bool discordOpen, SvcState state)
        {
            var previous = _lastOpen;
            _lastOpen = discordOpen;
            if (previous == discordOpen)
            {
                return WatchCommand.None;
            }
            if (discordOpen && (state == SvcState.Stopped || state == SvcState.NotInstalled))
            {
                return WatchCommand.Start;
            }
            if (!discordOpen && state == SvcState.Running)
            {
                return WatchCommand.Stop;
            }
            return WatchCommand.None;
        }

        public void Reset()
        {
            _lastOpen = null;
        }
    }
}
