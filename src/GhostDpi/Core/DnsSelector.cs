using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GhostDpi
{
    internal interface IDnsSelector
    {
        /// <summary>Resolves a settings choice ("auto", "none" or a provider id) into the redirect to use.</summary>
        Task<DnsSelection> SelectAsync(string choice, CancellationToken ct);
    }

    /// <summary>
    /// Picks a resolver that actually answers on its alternate port. Queries go straight
    /// to the resolver (before the service starts), so this measures the provider, not GoodbyeDPI.
    /// </summary>
    internal sealed class DnsSelector : IDnsSelector
    {
        private const string ProbeName = "discord.com";

        private readonly IDnsQuery _query;
        private readonly Func<bool> _hasIPv6;
        private readonly TimeSpan _timeout;

        public DnsSelector(IDnsQuery query, Func<bool> hasIPv6, TimeSpan? timeout = null)
        {
            _query = query ?? throw new ArgumentNullException(nameof(query));
            _hasIPv6 = hasIPv6 ?? (() => false);
            _timeout = timeout ?? TimeSpan.FromSeconds(2.5);
        }

        public async Task<DnsSelection> SelectAsync(string choice, CancellationToken ct)
        {
            var normalized = DnsCatalog.NormalizeChoice(choice);
            if (normalized == DnsCatalog.Off)
            {
                return DnsSelection.None;
            }
            if (normalized != DnsCatalog.Auto)
            {
                // explicit choice: respected as is
                return DnsSelection.Of(DnsCatalog.Find(normalized));
            }

            var providers = DnsCatalog.Providers;
            var v4Answers = await Task.WhenAll(providers.Select(
                p => _query.AnswersAsync(p.V4Endpoint, ProbeName, _timeout, ct))).ConfigureAwait(false);
            var v4 = providers.Where((p, i) => v4Answers[i]).FirstOrDefault();

            DnsProvider v6;
            if (!_hasIPv6())
            {
                // no IPv6 here: nothing to verify, and the redirect is harmless; keep it for later networks
                v6 = v4;
            }
            else
            {
                var candidates = providers.Where(p => p.V6Address != null).ToList();
                var v6Answers = await Task.WhenAll(candidates.Select(
                    p => _query.AnswersAsync(p.V6Endpoint, ProbeName, _timeout, ct))).ConfigureAwait(false);
                var working = candidates.Where((p, i) => v6Answers[i]).ToList();
                v6 = v4 != null && working.Contains(v4) ? v4 : working.FirstOrDefault();
            }
            ct.ThrowIfCancellationRequested();
            return new DnsSelection(v4, v6);
        }
    }
}
