using System.Globalization;
using System.Net;
using System.Text;
using Leonix.HookShield.AspNetCore;
using Leonix.HookShield.OnceGuard;
using Leonix.OnceGuard;
using Leonix.OnceGuard.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Leonix.HookShield.Benchmarks;

/// <summary>
/// A local ASP.NET Core host with two incoming endpoints, backed by a real PostgreSQL database:
///   /plain    MapHookShieldWebhook (verify, then handler; no database)
///   /guarded  MapHookShieldOnceGuardWebhook (verify, OnceGuard claim in a transaction, handler insert, commit)
/// The OnceGuard keys and the business rows live in a temporary schema that is dropped at dispose.
/// </summary>
internal sealed class BenchmarkHost : IAsyncDisposable
{
    internal const string Payload = "{\"event\":\"order.created\",\"id\":42}";

    internal static readonly string Secret =
        "whsec_" + Convert.ToBase64String(Enumerable.Range(1, 24).Select(i => (byte)i).ToArray());

    private readonly string _schema;
    private readonly NpgsqlDataSource _dataSource;
    private readonly ServiceProvider _provider;
    private readonly WebApplication _app;
    private readonly HttpClient _client;
    private readonly WebhookSigner _signer;
    private long _counter;

    private BenchmarkHost(
        string schema,
        NpgsqlDataSource dataSource,
        ServiceProvider provider,
        WebApplication app,
        HttpClient client,
        WebhookSigner signer,
        string plainUrl,
        string guardedUrl)
    {
        _schema = schema;
        _dataSource = dataSource;
        _provider = provider;
        _app = app;
        _client = client;
        _signer = signer;
        PlainUrl = plainUrl;
        GuardedUrl = guardedUrl;
    }

    internal string PlainUrl { get; }

    internal string GuardedUrl { get; }

    internal static async Task<BenchmarkHost> StartAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HOOKSHIELD_BENCH_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Set HOOKSHIELD_BENCH_POSTGRES to a test database connection string.");
        }

        var schema = "hs_bench_" + Guid.NewGuid().ToString("N")[..8];
        var dataSource = NpgsqlDataSource.Create(connectionString);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOnceGuard(guard => guard.UsePostgreSql(dataSource, pg => pg.Schema = schema));
        var provider = services.BuildServiceProvider();

        await provider.GetRequiredService<IOnceGuardSchemaManager>().EnsureCreatedAsync().ConfigureAwait(false);
        await using (var connection = await dataSource.OpenConnectionAsync().ConfigureAwait(false))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"CREATE TABLE \"{schema}\".\"bench_business\" (webhook_id text NOT NULL);";
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();

        var signer = new WebhookSigner(Secret);
        app.MapHookShieldWebhook("/plain", new WebhookVerifier(Secret), (_, _) => Task.CompletedTask);
        app.MapHookShieldOnceGuardWebhook(
            "/guarded",
            new WebhookVerifier(Secret),
            provider.GetRequiredService<IOnceGuard>(),
            dataSource,
            "webhooks.bench",
            async (webhook, connection, transaction, cancellationToken) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"INSERT INTO \"{schema}\".\"bench_business\" (webhook_id) VALUES (@webhookId);";
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@webhookId";
                parameter.Value = webhook.WebhookId;
                command.Parameters.Add(parameter);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            });

        await app.StartAsync().ConfigureAwait(false);
        var baseUrl = app.Urls.First();
        var client = new HttpClient();
        var host = new BenchmarkHost(
            schema,
            dataSource,
            provider,
            app,
            client,
            signer,
            baseUrl + "/plain",
            baseUrl + "/guarded");

        // Commit one delivery so the duplicate benchmark reads an existing key.
        var seedStatus = await host.SendGuardedAsync("seed").ConfigureAwait(false);
        if (seedStatus != HttpStatusCode.NoContent)
        {
            await host.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException($"The seed delivery returned {(int)seedStatus}.");
        }

        return host;
    }

    internal string NextWebhookId()
        => "msg-" + Interlocked.Increment(ref _counter).ToString(CultureInfo.InvariantCulture);

    internal async Task<HttpStatusCode> SendPlainAsync()
    {
        using var request = CreateRequest(PlainUrl, "plain");
        using var response = await _client.SendAsync(request).ConfigureAwait(false);
        return response.StatusCode;
    }

    internal async Task<HttpStatusCode> SendGuardedAsync(string webhookId)
    {
        using var request = CreateRequest(GuardedUrl, webhookId);
        using var response = await _client.SendAsync(request).ConfigureAwait(false);
        return response.StatusCode;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
        await _provider.DisposeAsync().ConfigureAwait(false);
        await using (var connection = await _dataSource.OpenConnectionAsync().ConfigureAwait(false))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"DROP SCHEMA IF EXISTS \"{_schema}\" CASCADE;";
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await _dataSource.DisposeAsync().ConfigureAwait(false);
    }

    private HttpRequestMessage CreateRequest(string url, string webhookId)
    {
        var headers = _signer.Sign(webhookId, Payload, DateTimeOffset.UtcNow);
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(Payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.IdHeader, headers.WebhookId);
        request.Headers.TryAddWithoutValidation(
            SignedWebhookHeaders.TimestampHeader,
            headers.Timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.SignatureHeader, headers.Signature);
        return request;
    }
}
