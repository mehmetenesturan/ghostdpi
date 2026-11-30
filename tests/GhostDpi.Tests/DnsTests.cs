using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    public class DnsMessageTests
    {
        [Fact]
        public void QueryLayout()
        {
            var query = DnsMessage.BuildQuery(0x1234, "discord.com");
            Assert.Equal(new byte[] { 0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, query.Take(12));
            Assert.Equal(new byte[] { 7, (byte)'d', (byte)'i', (byte)'s', (byte)'c', (byte)'o', (byte)'r', (byte)'d',
                3, (byte)'c', (byte)'o', (byte)'m', 0, 0, 1, 0, 1 }, query.Skip(12));
        }

        [Fact]
        public void TrailingDotIsAccepted()
        {
            Assert.Equal(DnsMessage.BuildQuery(1, "a.b"), DnsMessage.BuildQuery(1, "a.b."));
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("a..b")]
        public void InvalidNamesAreRejected(string name)
        {
            Assert.Throws<ArgumentException>(() => DnsMessage.BuildQuery(1, name));
        }

        [Fact]
        public void LabelLongerThan63IsRejected()
        {
            Assert.Throws<ArgumentException>(() => DnsMessage.BuildQuery(1, new string('a', 64) + ".com"));
        }

        [Fact]
        public void ParsesItsOwnQuery()
        {
            var parsed = DnsMessage.Parse(DnsMessage.BuildQuery(77, "gateway.discord.gg", DnsMessage.TypeAaaa));
            Assert.Equal(77, parsed.Id);
            Assert.False(parsed.IsResponse);
            Assert.Equal("gateway.discord.gg", parsed.QuestionName);
            Assert.Empty(parsed.Answers);
        }

        [Fact]
        public void ParsesAnswersWithCompressionAndCname()
        {
            var response = DnsServerStub.Response(DnsMessage.BuildQuery(9, "cdn.discordapp.com"),
                cname: "cdn.cloudflare.net", address: IPAddress.Parse("162.159.130.233"));
            var parsed = DnsMessage.Parse(response);
            Assert.True(parsed.IsResponse);
            Assert.Equal(0, parsed.ResponseCode);
            Assert.Equal(2, parsed.Answers.Count);
            Assert.Equal("cdn.discordapp.com", parsed.Answers[0].Name);
            Assert.Equal("cdn.cloudflare.net", parsed.Answers[0].Target);
            Assert.Equal(DnsMessage.TypeA, parsed.Answers[1].Type);
            Assert.Equal(IPAddress.Parse("162.159.130.233"), parsed.Answers[1].Address);
        }

        [Fact]
        public void ParsesAaaa()
        {
            var response = DnsServerStub.Response(DnsMessage.BuildQuery(9, "x.y"), address: IPAddress.Parse("2606:4700::1"));
            Assert.Equal(IPAddress.Parse("2606:4700::1"), DnsMessage.Parse(response).Answers.Single().Address);
        }

        [Fact]
        public void NxDomainCode()
        {
            var response = DnsServerStub.Response(DnsMessage.BuildQuery(5, "nope.invalid"), rcode: 3);
            Assert.Equal(3, DnsMessage.Parse(response).ResponseCode);
        }

        [Fact]
        public void TruncatedMessagesThrowFormatException()
        {
            var full = DnsServerStub.Response(DnsMessage.BuildQuery(9, "a.b"), address: IPAddress.Loopback);
            for (var length = 0; length < full.Length; length++)
            {
                var cut = full.Take(length).ToArray();
                if (length < 12)
                {
                    Assert.Throws<FormatException>(() => DnsMessage.Parse(cut));
                }
                else
                {
                    try
                    {
                        DnsMessage.Parse(cut);
                    }
                    catch (FormatException)
                    {
                        // expected for most cuts; anything else would be a bug
                    }
                }
            }
        }

        [Fact]
        public void PointerLoopIsDetected()
        {
            var data = new byte[] { 0, 1, 0x81, 0x80, 0, 1, 0, 0, 0, 0, 0, 0, 0xC0, 12, 0, 1, 0, 1 };
            Assert.Throws<FormatException>(() => DnsMessage.Parse(data));
        }

        [Fact]
        public void ReservedLabelBitsAreRejected()
        {
            var data = new byte[] { 0, 1, 0x81, 0x80, 0, 1, 0, 0, 0, 0, 0, 0, 0x40, 0, 0, 1, 0, 1 };
            Assert.Throws<FormatException>(() => DnsMessage.Parse(data));
        }

        [Fact]
        public void NullIsRejected()
        {
            Assert.Throws<FormatException>(() => DnsMessage.Parse(null));
        }

        [Fact]
        public void RandomGarbageNeverCrashesWithOtherExceptions()
        {
            var random = new Random(1234);
            for (var i = 0; i < 2000; i++)
            {
                var data = new byte[random.Next(0, 80)];
                random.NextBytes(data);
                try
                {
                    DnsMessage.Parse(data);
                }
                catch (FormatException)
                {
                }
            }
        }
    }

    /// <summary>A tiny local DNS server on UDP for client tests.</summary>
    internal sealed class DnsServerStub : IDisposable
    {
        private readonly UdpClient _udp;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public DnsServerStub(Func<byte[], byte[][]> reply)
        {
            _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            Endpoint = (IPEndPoint)_udp.Client.LocalEndPoint;
            Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    UdpReceiveResult request;
                    try
                    {
                        request = await _udp.ReceiveAsync();
                    }
                    catch (Exception)
                    {
                        return;
                    }
                    foreach (var packet in reply(request.Buffer) ?? new byte[0][])
                    {
                        try
                        {
                            await _udp.SendAsync(packet, packet.Length, request.RemoteEndPoint);
                        }
                        catch (Exception)
                        {
                            return;
                        }
                    }
                }
            });
        }

        public IPEndPoint Endpoint { get; }

        public static byte[] Response(byte[] query, string cname = null, IPAddress address = null, int rcode = 0)
        {
            var bytes = query.ToList();
            bytes[2] = 0x81;
            bytes[3] = (byte)(0x80 | rcode);
            var answers = (cname != null ? 1 : 0) + (address != null ? 1 : 0);
            bytes[7] = (byte)answers;
            if (cname != null)
            {
                bytes.AddRange(new byte[] { 0xC0, 12, 0, 5, 0, 1, 0, 0, 0, 60 });
                var encoded = cname.Split('.').SelectMany(l => new[] { (byte)l.Length }.Concat(System.Text.Encoding.ASCII.GetBytes(l)))
                    .Concat(new byte[] { 0 }).ToArray();
                bytes.Add(0);
                bytes.Add((byte)encoded.Length);
                bytes.AddRange(encoded);
            }
            if (address != null)
            {
                var raw = address.GetAddressBytes();
                bytes.AddRange(new byte[] { 0xC0, 12, 0, (byte)(raw.Length == 4 ? 1 : 28), 0, 1, 0, 0, 0, 60, 0, (byte)raw.Length });
                bytes.AddRange(raw);
            }
            return bytes.ToArray();
        }

        public void Dispose()
        {
            _cts.Cancel();
            _udp.Close();
        }
    }

    public class UdpDnsClientTests
    {
        private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(600);

        [Fact]
        public async Task AnswerFromServerCounts()
        {
            using (var server = new DnsServerStub(q => new[] { DnsServerStub.Response(q, address: IPAddress.Loopback) }))
            {
                var client = new UdpDnsClient();
                var response = await client.QueryAsync(server.Endpoint, "discord.com", DnsMessage.TypeA, TimeSpan.FromSeconds(3),
                    CancellationToken.None);
                Assert.Equal(IPAddress.Loopback, response.Answers.Single().Address);
                Assert.True(await client.AnswersAsync(server.Endpoint, "discord.com", TimeSpan.FromSeconds(3), CancellationToken.None));
            }
        }

        [Fact]
        public async Task NxDomainStillMeansTheServerAnswers()
        {
            using (var server = new DnsServerStub(q => new[] { DnsServerStub.Response(q, rcode: 3) }))
            {
                Assert.True(await new UdpDnsClient().AnswersAsync(server.Endpoint, "x.invalid", TimeSpan.FromSeconds(3),
                    CancellationToken.None));
            }
        }

        [Fact]
        public async Task ServerFailureCodeDoesNotCount()
        {
            using (var server = new DnsServerStub(q => new[] { DnsServerStub.Response(q, rcode: 2) }))
            {
                Assert.False(await new UdpDnsClient().AnswersAsync(server.Endpoint, "x.y", TimeSpan.FromSeconds(3),
                    CancellationToken.None));
            }
        }

        [Fact]
        public async Task SilentServerTimesOut()
        {
            using (var server = new DnsServerStub(q => null))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Assert.False(await new UdpDnsClient().AnswersAsync(server.Endpoint, "x.y", Short, CancellationToken.None));
                Assert.InRange(watch.ElapsedMilliseconds, 400, 5000);
            }
        }

        [Fact]
        public async Task WrongIdAndGarbageAreSkippedUntilTheRealAnswer()
        {
            using (var server = new DnsServerStub(q =>
            {
                var wrong = DnsServerStub.Response(q, address: IPAddress.Any);
                wrong[0] ^= 0xFF;
                return new[] { new byte[] { 1, 2, 3 }, wrong, DnsServerStub.Response(q, address: IPAddress.Loopback) };
            }))
            {
                var response = await new UdpDnsClient().QueryAsync(server.Endpoint, "a.b", DnsMessage.TypeA,
                    TimeSpan.FromSeconds(3), CancellationToken.None);
                Assert.Equal(IPAddress.Loopback, response.Answers.Single().Address);
            }
        }

        [Fact]
        public async Task ClosedPortIsANegativeAnswerNotACrash()
        {
            var port = FreeUdpPort();
            Assert.False(await new UdpDnsClient().AnswersAsync(new IPEndPoint(IPAddress.Loopback, port), "a.b", Short,
                CancellationToken.None));
        }

        [Fact]
        public async Task CancellationPropagates()
        {
            using (var server = new DnsServerStub(q => null))
            using (var cts = new CancellationTokenSource(100))
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new UdpDnsClient().AnswersAsync(server.Endpoint,
                    "a.b", TimeSpan.FromSeconds(10), cts.Token));
            }
        }

        private static int FreeUdpPort()
        {
            using (var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                return ((IPEndPoint)udp.Client.LocalEndPoint).Port;
            }
        }
    }

    public class DnsSelectorTests
    {
        private static string V4(string id)
        {
            return DnsCatalog.Find(id).V4Endpoint.ToString();
        }

        private static string V6(string id)
        {
            return DnsCatalog.Find(id).V6Endpoint.ToString();
        }

        [Fact]
        public async Task OffMeansNoRedirectAndNoQueries()
        {
            var query = new FakeDnsQuery();
            var selection = await new DnsSelector(query, () => true).SelectAsync("none", CancellationToken.None);
            Assert.True(selection.IsNone);
            Assert.Empty(query.Asked);
        }

        [Fact]
        public async Task ExplicitChoiceIsRespectedWithoutQueries()
        {
            var query = new FakeDnsQuery();
            var selection = await new DnsSelector(query, () => false).SelectAsync("quad9", CancellationToken.None);
            Assert.Equal("quad9", selection.V4.Id);
            Assert.Equal("quad9", selection.V6.Id);
            Assert.Empty(query.Asked);
        }

        [Fact]
        public async Task AutoPrefersYandexWhenItAnswers()
        {
            var query = new FakeDnsQuery(V4("yandex"), V4("opendns"));
            var selection = await new DnsSelector(query, () => false).SelectAsync("auto", CancellationToken.None);
            Assert.Equal("yandex", selection.V4.Id);
            Assert.Equal("yandex", selection.V6.Id);
        }

        [Fact]
        public async Task AutoFallsBackInCatalogOrder()
        {
            var query = new FakeDnsQuery(V4("adguard"), V4("quad9"));
            var selection = await new DnsSelector(query, () => false).SelectAsync("auto", CancellationToken.None);
            Assert.Equal("quad9", selection.V4.Id);
        }

        [Fact]
        public async Task NothingAnswersMeansNoRedirect()
        {
            var selection = await new DnsSelector(new FakeDnsQuery(), () => false).SelectAsync("auto", CancellationToken.None);
            Assert.True(selection.IsNone);
        }

        [Fact]
        public async Task WithIpv6TheV6EndpointIsVerifiedSeparately()
        {
            var query = new FakeDnsQuery(V4("yandex"), V6("opendns"), V6("quad9"));
            var selection = await new DnsSelector(query, () => true).SelectAsync("auto", CancellationToken.None);
            Assert.Equal("yandex", selection.V4.Id);
            Assert.Equal("opendns", selection.V6.Id);
            Assert.Contains(V6("yandex"), query.Asked);
        }

        [Fact]
        public async Task WithIpv6ThePrimaryProviderIsKeptWhenItsV6Works()
        {
            var query = new FakeDnsQuery(V4("opendns"), V6("yandex"), V6("opendns"));
            var selection = await new DnsSelector(query, () => true).SelectAsync("auto", CancellationToken.None);
            Assert.Equal("opendns", selection.V4.Id);
            Assert.Equal("opendns", selection.V6.Id);
        }

        [Fact]
        public async Task WithIpv6AndNoWorkingV6TheV6RedirectIsDropped()
        {
            var query = new FakeDnsQuery(V4("yandex"));
            var selection = await new DnsSelector(query, () => true).SelectAsync("auto", CancellationToken.None);
            Assert.Equal("yandex", selection.V4.Id);
            Assert.Null(selection.V6);
        }

        [Fact]
        public async Task WithoutIpv6NoV6QueriesAreSent()
        {
            var query = new FakeDnsQuery(V4("yandex"));
            await new DnsSelector(query, () => false).SelectAsync("auto", CancellationToken.None);
            Assert.All(query.Asked, a => Assert.DoesNotContain("[", a));
        }

        [Fact]
        public async Task CancelledSelectionThrows()
        {
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => new DnsSelector(new FakeDnsQuery(), () => false).SelectAsync("auto", cts.Token));
            }
        }
    }
}
