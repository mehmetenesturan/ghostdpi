using System;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    internal enum ServerBehaviour
    {
        Tls,
        Reset,
        Silent,
        CloseAfterHello,
    }

    /// <summary>Local TCP server that either completes TLS or misbehaves like a DPI box.</summary>
    internal sealed class LocalServer : IDisposable
    {
        private static readonly Lazy<X509Certificate2> SharedCertificate = new Lazy<X509Certificate2>(CreateCertificate);
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public LocalServer(ServerBehaviour behaviour)
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Task.Run(() => AcceptLoop(behaviour));
        }

        public int Port { get; }
        public static X509Certificate2 Certificate => SharedCertificate.Value;

        private async Task AcceptLoop(ServerBehaviour behaviour)
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync();
                }
                catch (Exception)
                {
                    return;
                }
                var ignored = Task.Run(() => Handle(client, behaviour));
            }
        }

        private async Task Handle(TcpClient client, ServerBehaviour behaviour)
        {
            try
            {
                switch (behaviour)
                {
                    case ServerBehaviour.Reset:
                        client.Client.LingerState = new LingerOption(true, 0);
                        client.Close();
                        return;
                    case ServerBehaviour.Silent:
                        await Task.Delay(Timeout.Infinite, _cts.Token);
                        return;
                    case ServerBehaviour.CloseAfterHello:
                        var buffer = new byte[512];
                        await client.GetStream().ReadAsync(buffer, 0, buffer.Length);
                        client.Client.LingerState = new LingerOption(true, 0);
                        client.Close();
                        return;
                    default:
                        using (var ssl = new SslStream(client.GetStream(), false))
                        {
                            await ssl.AuthenticateAsServerAsync(Certificate, false, SslProtocols.Tls12, false);
                            await Task.Delay(500);
                        }
                        return;
                }
            }
            catch (Exception)
            {
                // the probe side decides the outcome
            }
            finally
            {
                client.Close();
            }
        }

        private static X509Certificate2 CreateCertificate()
        {
            using (var rsa = RSA.Create(2048))
            {
                var request = new CertificateRequest("CN=ghostdpi.test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var san = new SubjectAlternativeNameBuilder();
                san.AddDnsName("ghostdpi.test");
                request.CertificateExtensions.Add(san.Build());
                using (var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1)))
                {
                    // SChannel needs a key that is not ephemeral
                    return new X509Certificate2(certificate.Export(X509ContentType.Pfx), (string)null,
                        X509KeyStorageFlags.Exportable);
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
        }
    }

    public class TlsProbeTests
    {
        private static Task<IPAddress[]> Loopback(string host)
        {
            return Task.FromResult(new[] { IPAddress.Loopback });
        }

        private static bool TrustTestCertificate(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors errors)
        {
            return certificate != null && certificate.GetCertHashString() == LocalServer.Certificate.Thumbprint
                && (errors & SslPolicyErrors.RemoteCertificateNameMismatch) == 0;
        }

        private static TlsProbe Probe(int port, double seconds = 3, Func<string, Task<IPAddress[]>> resolve = null,
            RemoteCertificateValidationCallback validate = null)
        {
            return new TlsProbe(TimeSpan.FromSeconds(seconds), port, resolve ?? Loopback, validate);
        }

        [Fact]
        public async Task CompletedHandshakeWithTrustedCertificateIsOk()
        {
            using (var server = new LocalServer(ServerBehaviour.Tls))
            {
                var result = await Probe(server.Port, validate: TrustTestCertificate).ProbeAsync("ghostdpi.test", CancellationToken.None);
                Assert.Equal(ProbeOutcome.Ok, result.Outcome);
                Assert.True(result.Success);
                Assert.Equal("127.0.0.1", result.Detail);
            }
        }

        [Fact]
        public async Task UntrustedCertificateLooksLikeRedirection()
        {
            using (var server = new LocalServer(ServerBehaviour.Tls))
            {
                var result = await Probe(server.Port).ProbeAsync("ghostdpi.test", CancellationToken.None);
                Assert.Equal(ProbeOutcome.CertificateInvalid, result.Outcome);
            }
        }

        [Fact]
        public async Task WrongHostNameIsRejected()
        {
            using (var server = new LocalServer(ServerBehaviour.Tls))
            {
                var result = await Probe(server.Port, validate: TrustTestCertificate).ProbeAsync("discord.com", CancellationToken.None);
                Assert.Equal(ProbeOutcome.CertificateInvalid, result.Outcome);
            }
        }

        [Fact]
        public async Task ResetOnConnectIsReported()
        {
            using (var server = new LocalServer(ServerBehaviour.Reset))
            {
                var result = await Probe(server.Port).ProbeAsync("discord.com", CancellationToken.None);
                Assert.Contains(result.Outcome, new[] { ProbeOutcome.Reset, ProbeOutcome.HandshakeFailed });
                Assert.False(result.Success);
            }
        }

        [Fact]
        public async Task ResetAfterClientHelloIsReportedLikeDpi()
        {
            using (var server = new LocalServer(ServerBehaviour.CloseAfterHello))
            {
                var result = await Probe(server.Port).ProbeAsync("discord.com", CancellationToken.None);
                Assert.Contains(result.Outcome, new[] { ProbeOutcome.Reset, ProbeOutcome.HandshakeFailed });
            }
        }

        [Fact]
        public async Task SilentServerTimesOut()
        {
            using (var server = new LocalServer(ServerBehaviour.Silent))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var result = await Probe(server.Port, 0.8).ProbeAsync("discord.com", CancellationToken.None);
                Assert.Equal(ProbeOutcome.Timeout, result.Outcome);
                Assert.Equal("TLS", result.Detail);
                Assert.InRange(watch.ElapsedMilliseconds, 600, 5000);
            }
        }

        [Fact]
        public async Task ClosedPortCannotConnect()
        {
            int port;
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var result = await Probe(port, 8).ProbeAsync("discord.com", CancellationToken.None);
            Assert.Equal(ProbeOutcome.ConnectFailed, result.Outcome);
        }

        [Fact]
        public async Task DnsErrorIsReported()
        {
            var result = await Probe(443, resolve: h => throw new SocketException((int)SocketError.HostNotFound))
                .ProbeAsync("discord.com", CancellationToken.None);
            Assert.Equal(ProbeOutcome.DnsFailed, result.Outcome);
        }

        [Fact]
        public async Task EmptyDnsAnswerIsReported()
        {
            var result = await Probe(443, resolve: h => Task.FromResult(new IPAddress[0])).ProbeAsync("discord.com", CancellationToken.None);
            Assert.Equal(ProbeOutcome.DnsFailed, result.Outcome);
        }

        [Fact]
        public async Task SlowDnsCountsAsTimeout()
        {
            var never = new TaskCompletionSource<IPAddress[]>();
            var result = await Probe(443, 0.4, h => never.Task).ProbeAsync("discord.com", CancellationToken.None);
            Assert.Equal(ProbeOutcome.Timeout, result.Outcome);
            Assert.Equal("DNS", result.Detail);
        }

        [Fact]
        public async Task CancellationIsReportedAsCancelled()
        {
            using (var server = new LocalServer(ServerBehaviour.Silent))
            using (var cts = new CancellationTokenSource(200))
            {
                var result = await Probe(server.Port, 10).ProbeAsync("discord.com", cts.Token);
                Assert.Equal(ProbeOutcome.Cancelled, result.Outcome);
            }
        }

        [Fact]
        public async Task Ipv4IsTriedBeforeIpv6()
        {
            using (var server = new LocalServer(ServerBehaviour.Tls))
            {
                var result = await Probe(server.Port, resolve: h => Task.FromResult(new[] { IPAddress.IPv6Loopback, IPAddress.Loopback }),
                    validate: TrustTestCertificate).ProbeAsync("ghostdpi.test", CancellationToken.None);
                Assert.Equal(ProbeOutcome.Ok, result.Outcome);
                Assert.Equal("127.0.0.1", result.Detail);
            }
        }

        [Fact]
        public async Task SecondAddressIsTriedWhenTheFirstFails()
        {
            using (var server = new LocalServer(ServerBehaviour.Tls))
            {
                var dead = IPAddress.Parse("127.0.0.2"); // nothing listens there on this port
                var result = await Probe(server.Port, 8, h => Task.FromResult(new[] { dead, IPAddress.Loopback }),
                    validate: TrustTestCertificate).ProbeAsync("ghostdpi.test", CancellationToken.None);
                Assert.Equal(ProbeOutcome.Ok, result.Outcome);
            }
        }

        [Theory]
        [InlineData(SocketError.ConnectionReset, true, ProbeOutcome.Reset)]
        [InlineData(SocketError.ConnectionAborted, true, ProbeOutcome.Reset)]
        [InlineData(SocketError.TimedOut, false, ProbeOutcome.Timeout)]
        [InlineData(SocketError.ConnectionRefused, false, ProbeOutcome.ConnectFailed)]
        [InlineData(SocketError.NetworkUnreachable, false, ProbeOutcome.ConnectFailed)]
        [InlineData(SocketError.NetworkUnreachable, true, ProbeOutcome.Reset)]
        public void SocketErrorClassification(SocketError error, bool connected, object expected)
        {
            Assert.Equal((ProbeOutcome)expected, TlsProbe.Classify(error, connected));
        }

        [Fact]
        public void EveryOutcomeHasTurkishText()
        {
            foreach (ProbeOutcome outcome in Enum.GetValues(typeof(ProbeOutcome)))
            {
                Assert.False(string.IsNullOrWhiteSpace(ProbeResult.Describe(outcome)));
            }
            Assert.Equal("discord.com: erişilebilir (5 ms)", new ProbeResult("discord.com", ProbeOutcome.Ok, 5).ToString());
        }
    }

    public class ConnectivityProberTests
    {
        private static ConnectivityProber Prober(FakeHostProbe probe, Action flush = null, int attempts = 2)
        {
            return new ConnectivityProber(probe, new[] { "b1", "b2" }, new[] { "t1", "t2", "t3" }, flush, attempts,
                TimeSpan.Zero);
        }

        [Fact]
        public async Task TargetsRequireEveryHost()
        {
            var probe = new FakeHostProbe().Script("t2", ProbeOutcome.Reset, ProbeOutcome.Reset);
            var result = await Prober(probe).CheckTargetsAsync(CancellationToken.None);
            Assert.False(result.Ok);
            Assert.True(result.RequireAll);
            Assert.Equal(3, result.Results.Count);
        }

        [Fact]
        public async Task BaselineNeedsOnlyOne()
        {
            var probe = new FakeHostProbe().Script("b1", ProbeOutcome.Timeout, ProbeOutcome.Timeout);
            var result = await Prober(probe).CheckBaselineAsync(CancellationToken.None);
            Assert.True(result.Ok);
            Assert.False(result.RequireAll);
        }

        [Fact]
        public async Task OnlyFailedHostsAreRetried()
        {
            var probe = new FakeHostProbe().Script("t3", ProbeOutcome.Reset, ProbeOutcome.Ok);
            var result = await Prober(probe).CheckTargetsAsync(CancellationToken.None);
            Assert.True(result.Ok);
            Assert.Equal(new[] { "t1", "t2", "t3", "t3" }, probe.Probed.OrderBy(x => x).ToArray());
        }

        [Fact]
        public async Task NoRetryWithSingleAttempt()
        {
            var probe = new FakeHostProbe().Script("t1", ProbeOutcome.Reset, ProbeOutcome.Ok);
            var result = await Prober(probe, attempts: 1).CheckTargetsAsync(CancellationToken.None);
            Assert.False(result.Ok);
            Assert.Equal(3, probe.Probed.Count);
        }

        [Fact]
        public async Task DnsCacheIsFlushedBeforeEveryGroup()
        {
            var flushes = 0;
            var prober = Prober(new FakeHostProbe(), () => flushes++);
            await prober.CheckTargetsAsync(CancellationToken.None);
            await prober.CheckBaselineAsync(CancellationToken.None);
            Assert.Equal(2, flushes);
        }

        [Fact]
        public async Task CancellationThrows()
        {
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => Prober(new FakeHostProbe { Default = ProbeOutcome.Cancelled }).CheckTargetsAsync(cts.Token));
            }
        }

        [Fact]
        public void EmptySetIsNeverOk()
        {
            Assert.False(new ProbeSet(new ProbeResult[0], false).Ok);
            Assert.False(new ProbeSet(null, true).Ok);
        }

        [Fact]
        public void SummaryListsEveryHost()
        {
            var set = ProbeSet.Failed(true, ProbeOutcome.Reset, "discord.com", "gateway.discord.gg");
            Assert.Contains("discord.com: bağlantı kesildi (DPI)", set.Summary);
            Assert.Contains("gateway.discord.gg", set.Summary);
        }

        [Fact]
        public void DefaultsAreSensible()
        {
            Assert.Contains("discord.com", ConnectivityProber.DefaultTargets);
            Assert.Contains("gateway.discord.gg", ConnectivityProber.DefaultTargets);
            Assert.True(ConnectivityProber.DefaultBaseline.Count >= 2);
            Assert.Empty(ConnectivityProber.DefaultBaseline.Intersect(ConnectivityProber.DefaultTargets));
            Assert.Throws<ArgumentNullException>(() => new ConnectivityProber(null));
        }
    }
}
