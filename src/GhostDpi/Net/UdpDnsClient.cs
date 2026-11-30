using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace GhostDpi
{
    internal interface IDnsQuery
    {
        /// <summary>True when the server returns a well-formed answer (even NXDOMAIN) in time.</summary>
        Task<bool> AnswersAsync(IPEndPoint server, string name, TimeSpan timeout, CancellationToken ct);
    }

    /// <summary>Plain DNS over UDP, used to check which resolvers answer on their alternate ports.</summary>
    internal sealed class UdpDnsClient : IDnsQuery
    {
        private static int _nextId = Environment.TickCount;

        public async Task<DnsResponse> QueryAsync(IPEndPoint server, string name, ushort type, TimeSpan timeout,
            CancellationToken ct)
        {
            var id = (ushort)Interlocked.Increment(ref _nextId);
            var query = DnsMessage.BuildQuery(id, name, type);
            using (var udp = new UdpClient(server.AddressFamily))
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeoutCts.CancelAfter(timeout);
                var expired = Task.Delay(Timeout.Infinite, timeoutCts.Token);
                await udp.SendAsync(query, query.Length, server).ConfigureAwait(false);
                while (true)
                {
                    var receive = udp.ReceiveAsync();
                    Observe(receive);
                    var finished = await Task.WhenAny(receive, expired).ConfigureAwait(false);
                    if (finished != receive)
                    {
                        ct.ThrowIfCancellationRequested();
                        throw new TimeoutException("DNS sunucusu yanıt vermedi: " + server);
                    }
                    var result = await receive.ConfigureAwait(false);
                    if (!result.RemoteEndPoint.Address.Equals(server.Address) || result.RemoteEndPoint.Port != server.Port)
                    {
                        continue;
                    }
                    DnsResponse response;
                    try
                    {
                        response = DnsMessage.Parse(result.Buffer);
                    }
                    catch (FormatException)
                    {
                        continue;
                    }
                    if (response.Id == id && response.IsResponse)
                    {
                        return response;
                    }
                }
            }
        }

        public async Task<bool> AnswersAsync(IPEndPoint server, string name, TimeSpan timeout, CancellationToken ct)
        {
            try
            {
                var response = await QueryAsync(server, name, DnsMessage.TypeA, timeout, ct).ConfigureAwait(false);
                return response.ResponseCode == 0 || response.ResponseCode == 3;
            }
            catch (Exception ex) when (ex is SocketException || ex is TimeoutException || ex is ObjectDisposedException)
            {
                return false;
            }
        }

        /// <summary>A receive still pending when the socket closes must not surface as an unobserved exception.</summary>
        private static void Observe(Task task)
        {
            task.ContinueWith(t => { var ignored = t.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }
}
