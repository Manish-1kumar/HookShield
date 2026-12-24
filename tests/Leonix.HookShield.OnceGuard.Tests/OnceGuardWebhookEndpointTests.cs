using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Text;
using Leonix.HookShield.AspNetCore;
using Leonix.OnceGuard;
using Leonix.OnceGuard.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Leonix.HookShield.OnceGuard.Tests;

public sealed class OnceGuardWebhookEndpointTests
{
    private const string Payload = "{\"event\":\"order.created\",\"id\":42}";

    private static readonly string Secret =
        "whsec_" + Convert.ToBase64String(Enumerable.Range(1, 24).Select(i => (byte)i).ToArray());

    private static readonly Lazy<NpgsqlDataSource?> SharedDataSource = new(() =>
    {
        var connectionString = Environment.GetEnvironmentVariable("HOOKSHIELD_TEST_POSTGRES");
        return string.IsNullOrWhiteSpace(connectionString) ? null : NpgsqlDataSource.Create(connectionString);
    });

    private static HttpRequestMessage CreateRequest(string url, string payload, string webhookId)
    {
        var signer = new WebhookSigner(Secret);
        var headers = signer.Sign(webhookId, payload, DateTimeOffset.UtcNow);
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.IdHeader, headers.WebhookId);
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.TimestampHeader, headers.Timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.SignatureHeader, headers.Signature);
        return request;
    }

    [Fact]
    public async Task Signed_webhook_runs_the_handler_once_and_a_duplicate_returns_204()
    {
        await using var app = await TestApp.StartAsync();
        using var client = new HttpClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        using var first = await client.SendAsync(CreateRequest(app.Url, Payload, "msg_1"), cancellationToken);
        using var duplicate = await client.SendAsync(CreateRequest(app.Url, Payload, "msg_1"), cancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, duplicate.StatusCode);
        Assert.Equal(1, app.HandlerCalls);
        Assert.Equal(1, await app.CountBusinessRowsAsync());
    }

    [Fact]
    public async Task Same_webhook_id_with_a_different_payload_returns_409()
    {
        await using var app = await TestApp.StartAsync();
        using var client = new HttpClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        using var first = await client.SendAsync(CreateRequest(app.Url, Payload, "msg_1"), cancellationToken);
        using var conflict = await client.SendAsync(
            CreateRequest(app.Url, "{\"event\":\"order.created\",\"id\":43}", "msg_1"),
            cancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(1, app.HandlerCalls);
        Assert.Equal(1, await app.CountBusinessRowsAsync());
    }

    [Fact]
    public async Task Handler_failure_rolls_back_the_claim_and_the_retry_is_processed()
    {
        await using var app = await TestApp.StartAsync();
        app.FailNextHandlerCalls(1);
        using var client = new HttpClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        using var failed = await client.SendAsync(CreateRequest(app.Url, Payload, "msg_1"), cancellationToken);
        using var retry = await client.SendAsync(CreateRequest(app.Url, Payload, "msg_1"), cancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        Assert.Equal(2, app.HandlerCalls);
        Assert.Equal(1, await app.CountBusinessRowsAsync());
    }

    [Fact]
    public async Task Missing_signature_returns_400_and_does_not_call_the_handler()
    {
        await using var app = await TestApp.StartAsync();
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, app.Url)
        {
            Content = new StringContent(Payload, Encoding.UTF8, "application/json"),
        };

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, app.HandlerCalls);
    }

    [Fact]
    public async Task Webhook_id_longer_than_onceguard_allows_returns_400()
    {
        await using var app = await TestApp.StartAsync();
        using var client = new HttpClient();
        var longId = new string('a', 201);

        using var response = await client.SendAsync(
            CreateRequest(app.Url, Payload, longId),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, app.HandlerCalls);
    }

    private sealed class TestApp : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ServiceProvider _provider;
        private readonly NpgsqlDataSource _dataSource;
        private readonly string _schema;
        private int _failuresRemaining;

        private TestApp(WebApplication app, ServiceProvider provider, NpgsqlDataSource dataSource, string schema)
        {
            _app = app;
            _provider = provider;
            _dataSource = dataSource;
            _schema = schema;
        }

        public string Url => _app.Urls.First() + "/hooks";

        public int HandlerCalls { get; private set; }

        public static async Task<TestApp> StartAsync()
        {
            var dataSource = SharedDataSource.Value;
            if (dataSource is null)
            {
                Assert.Skip("No PostgreSQL server available. Set HOOKSHIELD_TEST_POSTGRES to a connection string.");
            }

            var schema = "hs_" + Guid.NewGuid().ToString("N")[..12];
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddOnceGuard(guard => guard.UsePostgreSql(dataSource, pg => pg.Schema = schema));
            var provider = services.BuildServiceProvider();

            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            var testApp = new TestApp(app, provider, dataSource, schema);

            await provider.GetRequiredService<IOnceGuardSchemaManager>().EnsureCreatedAsync();
            await testApp.CreateBusinessTableAsync();

            app.MapHookShieldOnceGuardWebhook(
                "/hooks",
                new WebhookVerifier(Secret),
                provider.GetRequiredService<IOnceGuard>(),
                dataSource,
                "webhooks.orders",
                testApp.HandleAsync);

            await app.StartAsync();
            return testApp;
        }

        public void FailNextHandlerCalls(int count) => _failuresRemaining = count;

        public async Task<int> CountBusinessRowsAsync()
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM \"{_schema}\".\"business_rows\";";
            return Convert.ToInt32(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            await _provider.DisposeAsync();
            await using var connection = await _dataSource.OpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"DROP SCHEMA IF EXISTS \"{_schema}\" CASCADE;";
            await command.ExecuteNonQueryAsync();
        }

        private async Task HandleAsync(
            WebhookEvent webhook,
            DbConnection connection,
            DbTransaction transaction,
            CancellationToken cancellationToken)
        {
            HandlerCalls++;
            if (_failuresRemaining > 0)
            {
                _failuresRemaining--;
                throw new InvalidOperationException("Handler failed on purpose.");
            }

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"INSERT INTO \"{_schema}\".\"business_rows\" (webhook_id) VALUES (@webhookId);";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "webhookId";
            parameter.Value = webhook.WebhookId;
            command.Parameters.Add(parameter);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private async Task CreateBusinessTableAsync()
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE TABLE \"{_schema}\".\"business_rows\" (webhook_id text NOT NULL);";
            await command.ExecuteNonQueryAsync();
        }
    }
}
