using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Leonix.HookShield.AspNetCore.Tests;

public sealed class HookShieldEndpointTests
{
    private const string Payload = "{\"event\":\"order.created\",\"id\":42}";

    private static readonly string Secret =
        "whsec_" + Convert.ToBase64String(Enumerable.Range(1, 24).Select(i => (byte)i).ToArray());

    private sealed class TestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private TestHost(WebApplication app, string url, List<WebhookEvent> events)
        {
            _app = app;
            Url = url;
            Events = events;
        }

        public string Url { get; }

        public List<WebhookEvent> Events { get; }

        public static async Task<TestHost> StartAsync()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            var events = new List<WebhookEvent>();
            app.MapHookShieldWebhook(
                "/hooks",
                new WebhookVerifier(Secret),
                (webhook, _) =>
                {
                    events.Add(webhook);
                    return Task.CompletedTask;
                });
            await app.StartAsync();
            return new TestHost(app, app.Urls.First() + "/hooks", events);
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static HttpRequestMessage CreateRequest(string url, string payload, WebhookSigner signer, string webhookId, DateTimeOffset timestamp)
    {
        var headers = signer.Sign(webhookId, payload, timestamp);
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.IdHeader, headers.WebhookId);
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.TimestampHeader, headers.Timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.SignatureHeader, headers.Signature);
        return request;
    }

    [Fact]
    public async Task Signed_request_calls_the_handler_and_returns_204()
    {
        await using var host = await TestHost.StartAsync();
        using var client = new HttpClient();
        var signer = new WebhookSigner(Secret);
        using var request = CreateRequest(host.Url, Payload, signer, "msg_1", DateTimeOffset.UtcNow);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var webhook = Assert.Single(host.Events);
        Assert.Equal("msg_1", webhook.WebhookId);
        Assert.Equal(Payload, webhook.Payload);
    }

    [Fact]
    public async Task Tampered_payload_returns_400_and_does_not_call_the_handler()
    {
        await using var host = await TestHost.StartAsync();
        using var client = new HttpClient();
        var signer = new WebhookSigner(Secret);
        using var request = new HttpRequestMessage(HttpMethod.Post, host.Url)
        {
            Content = new StringContent("{\"event\":\"order.created\",\"id\":43}", Encoding.UTF8, "application/json"),
        };
        var headers = signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow);
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.IdHeader, headers.WebhookId);
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.TimestampHeader, headers.Timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.SignatureHeader, headers.Signature);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Events);
    }

    [Fact]
    public async Task Missing_headers_return_400_and_do_not_call_the_handler()
    {
        await using var host = await TestHost.StartAsync();
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, host.Url)
        {
            Content = new StringContent(Payload, Encoding.UTF8, "application/json"),
        };

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Events);
    }

    [Fact]
    public async Task Stale_timestamp_returns_400_and_does_not_call_the_handler()
    {
        await using var host = await TestHost.StartAsync();
        using var client = new HttpClient();
        var signer = new WebhookSigner(Secret);
        using var request = CreateRequest(host.Url, Payload, signer, "msg_1", DateTimeOffset.UtcNow.AddMinutes(-10));

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Events);
    }
}
