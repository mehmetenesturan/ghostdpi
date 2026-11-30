using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace GhostDpi
{
    internal enum ProbeOutcome
    {
        Ok,
        DnsFailed,
        ConnectFailed,
        Reset,
        Timeout,
        CertificateInvalid,
        HandshakeFailed,
        Cancelled,
    }

    internal sealed class ProbeResult
    {
        public ProbeResult(string host, ProbeOutcome outcome, long elapsedMs, string detail = null)
        {
            Host = host;
            Outcome = outcome;
            ElapsedMs = elapsedMs;
            Detail = detail;
        }

        public string Host { get; }
        public ProbeOutcome Outcome { get; }
        public long ElapsedMs { get; }
        public string Detail { get; }
        public bool Success => Outcome == ProbeOutcome.Ok;

        public static string Describe(ProbeOutcome outcome)
        {
            switch (outcome)
            {
                case ProbeOutcome.Ok:
                    return "erişilebilir";
                case ProbeOutcome.DnsFailed:
                    return "DNS çözülemedi";
                case ProbeOutcome.ConnectFailed:
                    return "bağlantı kurulamadı";
                case ProbeOutcome.Reset:
                    return "bağlantı kesildi (DPI)";
                case ProbeOutcome.Timeout:
                    return "zaman aşımı";
                case ProbeOutcome.CertificateInvalid:
                    return "sertifika geçersiz (yönlendirilmiş)";
                case ProbeOutcome.HandshakeFailed:
                    return "TLS başarısız";
                default:
                    return "iptal";
            }
        }

        public override string ToString()
        {
            return Host + ": " + Describe(Outcome) + " (" + ElapsedMs + " ms)";
        }
    }

    internal interface IHostProbe
    {
        Task<ProbeResult> ProbeAsync(string host, CancellationToken ct);
    }

    /// <summary>
    /// Checks that a TLS handshake with SNI = host completes and the certificate is
    /// valid for that host. No HTTP stack: no keep-alive reuse, no proxy, no HTTP cache,
    /// so every probe really goes through the network (and through GoodbyeDPI).
    /// SNI-based DPI shows up as reset/timeout; DNS hijacking as an invalid certificate.
    /// </summary>
    internal sealed class TlsProbe : IHostProbe
    {
        private readonly TimeSpan _timeout;
        private readonly int _port;
        private readonly Func<string, Task<IPAddress[]>> _resolve;
        private readonly RemoteCertificateValidationCallback _validate;

        public TlsProbe(TimeSpan timeout, int port = 443, Func<string, Task<IPAddress[]>> resolve = null,
            RemoteCertificateValidationCallback validate = null)
        {
            _timeout = timeout;
            _port = port;
            _resolve = resolve ?? Dns.GetHostAddressesAsync;
            _validate = validate ?? ((sender, certificate, chain, errors) => errors == SslPolicyErrors.None);
        }

        public async Task<ProbeResult> ProbeAsync(string host, CancellationToken ct)
        {
            var watch = Stopwatch.StartNew();
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                deadline.CancelAfter(_timeout);

                IPAddress[] addresses;
                try
                {
                    var resolve = _resolve(host);
                    var expired = Task.Delay(Timeout.Infinite, deadline.Token);
                    if (await Task.WhenAny(resolve, expired).ConfigureAwait(false) != resolve)
                    {
                        Observe(resolve);
                        return new ProbeResult(host, ct.IsCancellationRequested ? ProbeOutcome.Cancelled : ProbeOutcome.Timeout,
                            watch.ElapsedMilliseconds, "DNS");
                    }
                    addresses = await resolve.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is SocketException || ex is ArgumentException)
                {
                    return new ProbeResult(host, ProbeOutcome.DnsFailed, watch.ElapsedMilliseconds, ex.Message);
                }
                if (addresses == null || addresses.Length == 0)
                {
                    return new ProbeResult(host, ProbeOutcome.DnsFailed, watch.ElapsedMilliseconds, "adres yok");
                }

                ProbeResult last = null;
                var ordered = addresses
                    .Where(a => a.AddressFamily == AddressFamily.InterNetwork || a.AddressFamily == AddressFamily.InterNetworkV6)
                    .OrderBy(a => a.AddressFamily == AddressFamily.InterNetworkV6 ? 1 : 0)
                    .Take(2)
                    .ToList();
                foreach (var address in ordered)
                {
                    try
                    {
                        last = await TryAddressAsync(host, address, watch, deadline.Token, ct).ConfigureAwait(false);
                    }
                    catch (SocketException ex)
                    {
                        // e.g. the address family is not available on this machine
                        last = new ProbeResult(host, ProbeOutcome.ConnectFailed, watch.ElapsedMilliseconds, ex.Message);
                        continue;
                    }
                    if (last.Success || last.Outcome == ProbeOutcome.Cancelled || last.Outcome == ProbeOutcome.Timeout)
                    {
                        return last;
                    }
                }
                return last ?? new ProbeResult(host, ProbeOutcome.DnsFailed, watch.ElapsedMilliseconds, "adres yok");
            }
        }

        private async Task<ProbeResult> TryAddressAsync(string host, IPAddress address, Stopwatch watch,
            CancellationToken deadline, CancellationToken userToken)
        {
            var certificateRejected = false;
            var connected = false;
            using (var client = new TcpClient(address.AddressFamily))
            using (deadline.Register(() => client.Close()))
            {
                try
                {
                    client.NoDelay = true;
                    await client.ConnectAsync(address, _port).ConfigureAwait(false);
                    connected = true;
                    RemoteCertificateValidationCallback validate = (sender, certificate, chain, errors) =>
                    {
                        var ok = _validate(sender, certificate, chain, errors);
                        certificateRejected = !ok;
                        return ok;
                    };
                    using (var ssl = new SslStream(client.GetStream(), false, validate))
                    {
                        await ssl.AuthenticateAsClientAsync(host, null, SslProtocols.None, false).ConfigureAwait(false);
                        return new ProbeResult(host, ProbeOutcome.Ok, watch.ElapsedMilliseconds, address.ToString());
                    }
                }
                catch (Exception) when (deadline.IsCancellationRequested)
                {
                    return new ProbeResult(host,
                        userToken.IsCancellationRequested ? ProbeOutcome.Cancelled : ProbeOutcome.Timeout,
                        watch.ElapsedMilliseconds, connected ? "TLS" : "TCP");
                }
                catch (AuthenticationException ex)
                {
                    return new ProbeResult(host,
                        certificateRejected ? ProbeOutcome.CertificateInvalid : ProbeOutcome.HandshakeFailed,
                        watch.ElapsedMilliseconds, ex.Message);
                }
                catch (SocketException ex)
                {
                    return new ProbeResult(host, Classify(ex.SocketErrorCode, connected), watch.ElapsedMilliseconds, ex.Message);
                }
                catch (IOException ex)
                {
                    var socketError = ex.InnerException as SocketException;
                    var outcome = socketError != null
                        ? Classify(socketError.SocketErrorCode, connected)
                        : connected ? ProbeOutcome.Reset : ProbeOutcome.ConnectFailed;
                    return new ProbeResult(host, outcome, watch.ElapsedMilliseconds, ex.Message);
                }
                catch (ObjectDisposedException ex)
                {
                    return new ProbeResult(host, ProbeOutcome.Reset, watch.ElapsedMilliseconds, ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    return new ProbeResult(host, ProbeOutcome.HandshakeFailed, watch.ElapsedMilliseconds, ex.Message);
                }
            }
        }

        internal static ProbeOutcome Classify(SocketError error, bool connected)
        {
            switch (error)
            {
                case SocketError.ConnectionReset:
                case SocketError.ConnectionAborted:
                case SocketError.Shutdown:
                    return ProbeOutcome.Reset;
                case SocketError.TimedOut:
                    return ProbeOutcome.Timeout;
                default:
                    return connected ? ProbeOutcome.Reset : ProbeOutcome.ConnectFailed;
            }
        }

        private static void Observe(Task task)
        {
            task.ContinueWith(t => { var ignored = t.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }
}
