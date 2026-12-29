using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using NSubstitute;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using TheGateKeeper.Server;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Logging;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// The logger of the app with a dummy secret. Collects what reaches the console and takes the place of Grafana Cloud.
/// </summary>
internal sealed class GrafanaLog : HttpMessageHandler, ILogEventSink
{
    public const string Token = "glc_ZHVtbXktdG9rZW4+Pz8/";
    public const string Decoded = $"1234567:{Token}";
    /// <summary>
    /// <see cref="Decoded"/> in base64.
    /// </summary>
    public const string Secret = "MTIzNDU2NzpnbGNfWkhWdGJYa3RkRzlyWlc0K1B6OC8=";
    public const string Endpoint = "https://grafana.invalid/otlp";

    private readonly Func<CancellationToken, Task<HttpStatusCode>> _answer;
    private readonly ConcurrentQueue<LogEvent> _console = new();
    private readonly ConcurrentQueue<string> _requests = new();

    public Logger Logger { get; }

    public GrafanaLog(Func<CancellationToken, Task<HttpStatusCode>>? answer = null, string? secret = Secret, string? endpoint = Endpoint)
    {
        _answer = answer ?? (_ => Task.FromResult(HttpStatusCode.OK));
        Logger = LogSetup.CreateLogger(Configuration(secret, endpoint), "Production", sinks => sinks.Sink(this), grafanaHandler: this);
    }

    public IReadOnlyCollection<LogEvent> Events => _console;

    public string Console => string.Join('\n', _console.Select(e => $"[{e.Level}] {e.RenderMessage().Replace("\"", "", StringComparison.Ordinal)} {e.Exception}"));

    /// <summary>
    /// The body of every answer.
    /// </summary>
    public byte[] Answer { get; init; } = [];

    /// <summary>
    /// The texts in the binary requests are readable.
    /// </summary>
    public string Sent => string.Join('\n', _requests);

    public int RequestCount => _requests.Count;

    public static IConfiguration Configuration(string? secret, string? endpoint) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Grafana:OtlpAuth"] = secret, ["Grafana:OtlpEndpoint"] = endpoint, ["Serilog:MinimumLevel:Default"] = "Verbose" })
        .Build();

    public void Emit(LogEvent logEvent) => _console.Enqueue(logEvent);

    public async Task WaitForConsoleAsync(string text)
    {
        for (var i = 0; !Console.Contains(text, StringComparison.Ordinal); i++)
        {
            Assert.IsLessThan(400, i, $"'{text}' was not logged:\n{Console}");
            await Task.Delay(50);
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.AreEqual($"{Endpoint}/v1/logs", request.RequestUri?.AbsoluteUri);
        Assert.AreEqual($"Basic {Secret}", request.Headers.Authorization?.ToString());
        _requests.Enqueue(Encoding.UTF8.GetString(await request.Content!.ReadAsByteArrayAsync(cancellationToken)));
        return new HttpResponseMessage(await _answer(cancellationToken)) { Content = new ByteArrayContent(Answer) };
    }
}

[TestClass]
public sealed class GrafanaConfigTests
{
    [TestMethod]
    [DataRow("{0}")]
    [DataRow("{0}\r\n")]
    [DataRow("\uFEFF{0}\n")]
    [DataRow("Basic {0}")]
    [DataRow("\uFEFFBasic {0}\r\n")]
    [DataRow("Authorization=Basic {0}")]
    [DataRow("OTEL_EXPORTER_OTLP_HEADERS=\"Authorization=Basic%20{0}\"\n")]
    public void Secret_IsReadHoweverItWasCopied(string file)
    {
        var config = new GrafanaConfig(GrafanaLog.Configuration(string.Format(null, file, GrafanaLog.Secret), GrafanaLog.Endpoint));

        Assert.IsNull(config.Problem);
        Assert.AreEqual($"Basic {GrafanaLog.Secret}", config.Authorization);
    }

    [TestMethod]
    [DataRow("https://grafana.invalid/otlp")]
    [DataRow("https://grafana.invalid/otlp/")]
    [DataRow("https://grafana.invalid/otlp/v1/logs")]
    [DataRow("https://grafana.invalid/otlp/v1/logs/")]
    public void Endpoint_GetsTheLogsPathOnce(string endpoint)
    {
        var config = new GrafanaConfig(GrafanaLog.Configuration(GrafanaLog.Secret, endpoint));

        Assert.AreEqual("https://grafana.invalid/otlp/v1/logs", config.LogsEndpoint?.AbsoluteUri);
    }

    [TestMethod]
    [DataRow(null, GrafanaLog.Endpoint, false)]
    [DataRow("", GrafanaLog.Endpoint, false)]
    [DataRow("\uFEFF\r\n", GrafanaLog.Endpoint, false)]
    [DataRow("Basic ", GrafanaLog.Endpoint, false)]
    [DataRow("glc_dummyTokenOnly", GrafanaLog.Endpoint, true)]
    [DataRow("dummyBrokenVälue", GrafanaLog.Endpoint, true)]
    [DataRow("%", GrafanaLog.Endpoint, true)]
    [DataRow("Zm9vYmFyZm9vYmFy", GrafanaLog.Endpoint, true)]
    [DataRow(GrafanaLog.Secret, null, false)]
    [DataRow(GrafanaLog.Secret, "not an address", true)]
    [DataRow(GrafanaLog.Secret, "http://grafana.invalid/otlp", true)]
    public void UnusableValue_SwitchesSendingOffAndSaysSoOnce(string? secret, string? endpoint, bool isMistake)
    {
        var log = new GrafanaLog(secret: secret, endpoint: endpoint);
        log.Logger.Error("still logged");
        log.Logger.Dispose();

        Assert.AreEqual(0, log.RequestCount);
        Assert.HasCount(2, log.Events);
        var line = log.Events.First();
        Assert.AreEqual(isMistake ? LogEventLevel.Warning : LogEventLevel.Information, line.Level);
        var text = line.RenderMessage();
        StringAssert.StartsWith(text, "Logs are not sent to Grafana Cloud: ");
        foreach (var value in new[] { secret, endpoint }.Where(value => value?.Trim().Length > 1 && value != "Basic "))
        {
            Assert.IsFalse(text.Contains(value!, StringComparison.Ordinal), text);
        }
    }
}

[TestClass]
public sealed class GrafanaSinkTests
{
    [TestMethod]
    public void Lines_ArriveWithServiceEnvironmentAndLevel()
    {
        var log = new GrafanaLog();
        log.Logger.ForContext("SourceContext", "dummySource").Information("Stored match {MatchId}", "EUW1_4711");
        log.Logger.Debug("dummy detail");
        log.Logger.Dispose();

        foreach (var text in new[] { "service.name", "the-gate-keeper", "deployment.environment.name", "Production", "dummySource", "Stored match EUW1_4711", "Information" })
        {
            StringAssert.Contains(log.Sent, text);
        }
        Assert.IsFalse(log.Sent.Contains("dummy detail", StringComparison.Ordinal));
        Assert.IsFalse(log.Sent.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase), "the host name is sent");
    }

    [TestMethod]
    public void AddressesOfRequests_StayAtHome()
    {
        var log = new GrafanaLog();
        log.Logger.ForContext("RequestPath", "/api/dummyUsername").Error("Reading failed");
        log.Logger.ForContext("SourceContext", "Microsoft.AspNetCore.Hosting.Diagnostics").Information("Request starting {Path}", "/api/dummyUsername");
        log.Logger.ForContext("SourceContext", "System.Net.Http.HttpClient.riot.LogicalHandler").Information("Start {Path}", "/api/dummyUsername");
        log.Logger.Dispose();

        StringAssert.Contains(log.Sent, "Reading failed");
        Assert.IsFalse(log.Sent.Contains("dummyUsername", StringComparison.Ordinal), log.Sent);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Exception_ArrivesWithTypeMessageAndStackTrace(bool isMasked)
    {
        var log = new GrafanaLog();
        try
        {
            throw new InvalidOperationException(isMasked ? $"dummy message {GrafanaLog.Token}" : "dummy message");
        }
        catch (InvalidOperationException ex)
        {
            log.Logger.Error(ex, "It failed");
        }
        log.Logger.Dispose();

        foreach (var text in new[] { "exception.type", "exception.message", "exception.stacktrace", "System.InvalidOperationException", isMasked ? "dummy message ***" : "dummy message", $"at {typeof(GrafanaSinkTests).FullName}" })
        {
            StringAssert.Contains(log.Sent, text);
        }
        Assert.IsFalse(log.Sent.Contains("MaskedException", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task FailingFeedbackRequestAndPush_ArriveOnceWithIdsOnly()
    {
        var log = new GrafanaLog();
        using var factory = new GateKeeperApiFactory();
        factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns([new("id-alice", "dummyUsername", true)]);
        var subscriptions = new InMemoryCollection<PushSubscriptionDaoV1>(factory.Groups.Client.GetDatabase("gateKeeper"), "pushSubscriptions");
        subscriptions.Add(new PushSubscriptionDaoV1 { UserId = "id-alice", Endpoint = "https://push.invalid/send/dummyDevice", P256DH = CapturedLog.Vapid.PublicKey, Auth = "ZHVtbXlQdXNoQXV0aA" });
        factory.Groups.Feedback.Failure = new MongoException("write failed { Title: \"dummyTitle\", Description: \"dummyText\" }");
        using (var app = factory.WithWebHostBuilder(builder => builder
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Vapid:PublicKey"] = CapturedLog.Vapid.PublicKey,
                ["Vapid:PrivateKey"] = CapturedLog.Vapid.PrivateKey,
                ["Vapid:Subject"] = "mailto:dummy@example.net",
            }))
            .ConfigureTestServices(services =>
            {
                services.AddSerilog(log.Logger);
                services.AddSingleton<IWebPushNotificationService, WebPushNotificationService>();
            })))
        {
            using var client = app.CreateClient();
            await PostAsync(TestTokens.User("alice"), "feedback", new { type = "issue", title = "dummyTitle", description = "dummyText", page = "/", browser = "" }, HttpStatusCode.InternalServerError);
            await PostAsync(TestTokens.Admin(), "notifications/broadcast", new { title = "dummyTitle", body = "dummyText" }, HttpStatusCode.OK);

            async Task PostAsync(string token, string path, object body, HttpStatusCode expected)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/{path}") { Content = JsonContent.Create(body) };
                request.Headers.Authorization = new("Bearer", token);
                using var response = await client.SendAsync(request);
                Assert.AreEqual(expected, response.StatusCode);
            }
        }
        log.Logger.Dispose();

        const string feedbackLine = "A feedback request of user id-alice for report  failed";
        const string pushLine = "Sending a push notification to user id-alice failed";
        foreach (var text in new[] { log.Console, log.Sent })
        {
            Assert.AreEqual(1, text.Split(feedbackLine).Length - 1, text);
            Assert.AreEqual(1, text.Split(pushLine).Length - 1, text);
            foreach (var privateText in new[] { "dummyTitle", "dummyText", "dummyUsername", "dummyDevice", "ZHVtbXlQdXNoQXV0aA", CapturedLog.Vapid.PublicKey, CapturedLog.Vapid.PrivateKey })
            {
                Assert.IsFalse(text.Contains(privateText, StringComparison.Ordinal), $"{privateText} in:\n{text}");
            }
        }
        StringAssert.Contains(log.Sent, "System.Net.Http.HttpRequestException");
        StringAssert.Contains(log.Sent, "(push.invalid:443)");
        // One broken device must not cause an e-mail.
        StringAssert.Contains(log.Console, $"[Error] {feedbackLine}");
        StringAssert.Contains(log.Console, $"[Warning] {pushLine}");
    }

    [TestMethod]
    public void Secret_IsMaskedInEveryForm()
    {
        var log = new GrafanaLog(secret: $"Basic {GrafanaLog.Secret}\n");
        string[] forms = [GrafanaLog.Secret, GrafanaLog.Decoded, GrafanaLog.Token, Uri.EscapeDataString(GrafanaLog.Secret), Uri.EscapeDataString(GrafanaLog.Token)];
        foreach (var form in forms)
        {
            log.Logger.Error(new InvalidOperationException($"header {form}"), $"text {form} {{Value}}", form);
        }
        log.Logger.Dispose();

        foreach (var form in forms)
        {
            Assert.IsFalse(log.Console.Contains(form, StringComparison.Ordinal), log.Console);
            Assert.IsFalse(log.Sent.Contains(form, StringComparison.Ordinal), log.Sent);
        }
        StringAssert.Contains(log.Sent, "text *** ***");
    }

    [TestMethod]
    public void VeryLongTexts_AreCut()
    {
        var log = new GrafanaLog();
        log.Logger.Error(new InvalidOperationException(new string('x', 100_000)), "Failed with {Text}", new string('y', 100_000));
        log.Logger.Dispose();

        Assert.IsLessThan(GrafanaSink.MaxTextLength * 5, log.Sent.Length);
    }

    [TestMethod]
    public async Task FailedSending_IsReportedOnceOnTheConsoleOnly()
    {
        var status = HttpStatusCode.Unauthorized;
        var log = new GrafanaLog(_ => status == 0 ? throw new HttpRequestException(HttpRequestError.NameResolutionError, GrafanaLog.Secret) : Task.FromResult(status));
        await log.WaitForConsoleAsync("Logs do not reach Grafana Cloud: status 401");
        status = 0;
        log.Logger.Information("during the outage");
        for (var i = 0; log.RequestCount < 2; i++)
        {
            Assert.IsLessThan(600, i);
            await Task.Delay(50);
        }
        status = HttpStatusCode.OK;
        await log.WaitForConsoleAsync("Logs reach Grafana Cloud again");
        log.Logger.Dispose();

        Assert.AreEqual(1, log.Console.Split("do not reach").Length - 1, log.Console);
        StringAssert.Contains(log.Sent, "during the outage");
        Assert.IsFalse(log.Sent.Contains("reach Grafana Cloud", StringComparison.Ordinal), log.Sent);
    }

    [TestMethod]
    [DataRow(new byte[] { 0x0A, 0x05, 0x08, 0x03, 0x12, 0x01, 0x78 }, true, DisplayName = "3 lines refused")]
    [DataRow(new byte[] { 0x0A, 0x03, 0x12, 0x01, 0x78 }, false, DisplayName = "only a hint")]
    [DataRow(new byte[] { 0x0A, 0x00 }, false, DisplayName = "empty")]
    [DataRow(new byte[] { 0x7B, 0x7D }, false, DisplayName = "not protobuf")]
    public void RefusedLines_AreReportedOnce(byte[] answer, bool isReported)
    {
        var log = new GrafanaLog { Answer = answer };
        for (var i = 0; i < 1000; i++)
        {
            log.Logger.Information("line");
        }
        log.Logger.Dispose();

        Assert.IsGreaterThan(1, log.RequestCount);
        Assert.AreEqual(isReported ? 1 : 0, log.Console.Split("refused 3 lines").Length - 1, "reports");
        Assert.IsFalse(log.Console.Contains("do not reach", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SilentServer_BlocksNeitherTheAppNorItsEnd()
    {
        var log = new GrafanaLog(async cancellationToken =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return HttpStatusCode.OK;
        });

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 5 * GrafanaSink.QueueLimit; i++)
        {
            log.Logger.Information("line {Number}", i);
        }
        Assert.IsLessThan(GrafanaDelivery.RequestTimeout, watch.Elapsed);

        watch.Restart();
        log.Logger.Dispose();
        Assert.IsLessThan(GrafanaDelivery.ShutdownTimeout + TimeSpan.FromSeconds(3), watch.Elapsed);
        Assert.IsTrue(log.Console.Contains($"line {(5 * GrafanaSink.QueueLimit) - 1} ", StringComparison.Ordinal), "a line is missing on the console");
        Assert.IsTrue(log.Console.Contains("Logs do not reach Grafana Cloud: no answer in time", StringComparison.Ordinal), "the problem is not reported");
    }

    [TestMethod]
    public void LongOutage_KeepsALimitedNumberOfLines()
    {
        using var isOpen = new ManualResetEventSlim();
        var log = new GrafanaLog(async cancellationToken =>
        {
            await Task.Run(() => isOpen.Wait(cancellationToken), cancellationToken);
            return HttpStatusCode.OK;
        });
        for (var i = 0; i < 5 * GrafanaSink.QueueLimit; i++)
        {
            log.Logger.Information("line {Number}", i);
        }
        isOpen.Set();
        log.Logger.Dispose();

        Assert.IsLessThan(2 * GrafanaSink.QueueLimit, log.Sent.Split("Number").Length);
    }
}

[TestClass]
public sealed class MongoErrorTests
{
    private static readonly ConnectionId s_connection = new(new ServerId(new ClusterId(), new DnsEndPoint("localhost", 1)));

    [TestMethod]
    public void StoredValues_AreHiddenAndTheCodeStays()
    {
        const string message = "Cannot apply $inc to a value of non-numeric type. {_id: ObjectId('65') } has the field 'count' {Username: \"dummyName\"}";
        var details = new BsonDocument("Username", "dummyName");
        var writeError = (WriteError)typeof(WriteError).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)[0]
            .Invoke([ServerErrorCategory.Uncategorized, 14, message, details]);
        var log = new GrafanaLog();
        log.Logger.Error(new MongoWriteException(s_connection, writeError, null, null), "write");
        log.Logger.Error(new InvalidOperationException("outer", new MongoCommandException(s_connection, $"Command update failed: {message}\ndummyName.", [], new BsonDocument("code", 15))), "command");
        log.Logger.Error(new AggregateException(Thrown(() => BsonSerializer.Deserialize<Document>("{ _id: 'dummyName' }"))), "read");
        log.Logger.Dispose();

        foreach (var text in new[] { log.Console, log.Sent })
        {
            Assert.IsFalse(text.Contains("dummyName", StringComparison.Ordinal), text);
            foreach (var part in new[] { "Code : 14", "(code 15)", "Cannot apply $inc to a value of non-numeric type. ***", "MongoWriteException", "MongoCommandException", "deserializing the Id property", "   at MongoDB.Bson.ObjectId.Parse" })
            {
                StringAssert.Contains(text, part);
            }
        }
    }

    [TestMethod]
    [DataRow("{ Number: 'dummyText' }")]
    [DataRow("{ Kind: 'dummyText' }")]
    [DataRow("{ Date: 'dummyText' }")]
    public void StoredTextOfTheWrongType_IsHiddenInTheInnerExceptionToo(string document)
    {
        var error = Thrown(() => BsonSerializer.Deserialize<Document>(document));
        StringAssert.Contains(error.InnerException?.ToString(), "dummyText");
        var log = new GrafanaLog();
        log.Logger.Error(error, "read");
        log.Logger.Dispose();

        foreach (var text in new[] { log.Console, log.Sent })
        {
            Assert.IsFalse(text.Contains("dummyText", StringComparison.Ordinal), text);
            StringAssert.Contains(text, "An error occurred while deserializing the");
        }
    }

    [TestMethod]
    public void OtherErrors_KeepTheirQuotedText()
    {
        var log = new GrafanaLog();
        log.Logger.Error(new TimeoutException("selecting a server. { State : \"Disconnected\" }"), "time");
        log.Logger.Error(new InvalidOperationException("the option 'BaseUrl' is missing"), "option");
        log.Logger.Dispose();

        StringAssert.Contains(log.Sent, "{ State : \"Disconnected\" }");
        StringAssert.Contains(log.Sent, "the option 'BaseUrl' is missing");
    }

    private static Exception Thrown(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            return ex;
        }
        throw new InvalidOperationException("nothing was thrown");
    }

    private sealed class Document
    {
        public ObjectId Id { get; set; }
        public int Number { get; set; }
        public DayOfWeek Kind { get; set; }
        public DateTime Date { get; set; }
    }
}
