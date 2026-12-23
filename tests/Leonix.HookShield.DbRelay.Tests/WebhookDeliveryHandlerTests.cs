using System.Net;
using System.Net.Sockets;
using System.Text;
using DbRelay;
using Microsoft.AspNetCore.Http;
using StandardWebhooks;

namespace Leonix.HookShield.DbRelay.Tests;

public sealed class WebhookDeliveryHandlerTests
{
    private const string Payload = "{\"event\":\"order.created\",\"id\":42}";

    private static readonly string Secret =
        "whsec_" + Convert.ToBase64String(Enumerable.Range(1, 24).Select(i => (byte)i).ToArray());

    private static WebhookDeliveryHandler CreateHandler(HttpClient? client = null)
        => new(client ?? new HttpClient(), new WebhookSigner(Secret), TimeProvider.System);

    private static OutboxMessage CreateMessage(string? destination)
    {
        var now = DateTimeOffset.UtcNow;
        return new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = "order.created",
            Destination = destination,
            Payload = Encoding.UTF8.GetBytes(Payload),
            ContentType = "application/json",
            CreatedAt = now,
            ScheduledAt = now,
            Attempt = 1,
        };
    }

    [Fact]
    public async Task Delivered_2xx_signs_the_exact_body_with_the_message_id()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var client = new HttpClient();
        var handler = CreateHandler(client);
        var message = CreateMessage(receiver.Url);

        var result = await handler.DeliverAsync(message, CancellationToken.None);

        Assert.Equal(DeliveryOutcome.Delivered, result.Outcome);
        var request = Assert.IsType<WebhookReceiver.CapturedRequest>(receiver.LastRequest);
        Assert.Equal(Payload, request.Body);
        Assert.Equal("application/json", request.Headers["Content-Type"]);

        var collection = new WebHeaderCollection
        {
            { SignedWebhookHeaders.IdHeader, request.Headers[SignedWebhookHeaders.IdHeader] },
            { SignedWebhookHeaders.TimestampHeader, request.Headers[SignedWebhookHeaders.TimestampHeader] },
            { SignedWebhookHeaders.SignatureHeader, request.Headers[SignedWebhookHeaders.SignatureHeader] },
        };
        new Webhook(Secret).Verify(request.Body, collection);
        Assert.Equal(message.Id.ToString("D"), request.Headers[SignedWebhookHeaders.IdHeader]);
    }

    [Theory]
    [InlineData(400, DeliveryOutcome.DeadLetter)]
    [InlineData(404, DeliveryOutcome.DeadLetter)]
    [InlineData(422, DeliveryOutcome.DeadLetter)]
    [InlineData(408, DeliveryOutcome.Retry)]
    [InlineData(429, DeliveryOutcome.Retry)]
    [InlineData(500, DeliveryOutcome.Retry)]
    [InlineData(503, DeliveryOutcome.Retry)]
    public async Task Status_code_maps_to_the_documented_outcome(int status, DeliveryOutcome expected)
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Respond = context =>
        {
            context.Response.StatusCode = status;
            return Task.CompletedTask;
        };
        using var client = new HttpClient();
        var handler = CreateHandler(client);

        var result = await handler.DeliverAsync(CreateMessage(receiver.Url), CancellationToken.None);

        Assert.Equal(expected, result.Outcome);
    }

    [Fact]
    public async Task Too_many_requests_returns_the_retry_after_delay()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Respond = context =>
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = "30";
            return Task.CompletedTask;
        };
        using var client = new HttpClient();
        var handler = CreateHandler(client);

        var result = await handler.DeliverAsync(CreateMessage(receiver.Url), CancellationToken.None);

        Assert.Equal(DeliveryOutcome.Retry, result.Outcome);
        Assert.Equal(TimeSpan.FromSeconds(30), result.RetryAfter);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ftp://receiver.example.com/hook")]
    [InlineData("/relative/hook")]
    [InlineData("not a url")]
    public async Task Missing_or_invalid_destination_returns_dead_letter(string? destination)
    {
        using var client = new HttpClient();
        var handler = CreateHandler(client);

        var result = await handler.DeliverAsync(CreateMessage(destination), CancellationToken.None);

        Assert.Equal(DeliveryOutcome.DeadLetter, result.Outcome);
    }

    [Fact]
    public async Task Payload_that_is_not_utf8_text_returns_dead_letter()
    {
        using var client = new HttpClient();
        var handler = CreateHandler(client);
        var now = DateTimeOffset.UtcNow;
        var message = new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = "order.created",
            Destination = "http://127.0.0.1:9/hook",
            Payload = new byte[] { 0xFF, 0xFE },
            ContentType = "application/json",
            CreatedAt = now,
            ScheduledAt = now,
            Attempt = 1,
        };

        var result = await handler.DeliverAsync(message, CancellationToken.None);

        Assert.Equal(DeliveryOutcome.DeadLetter, result.Outcome);
    }

    [Fact]
    public async Task Connection_failure_returns_retry()
    {
        using var client = new HttpClient();
        var handler = CreateHandler(client);
        var message = CreateMessage($"http://127.0.0.1:{GetUnusedPort()}/hook");

        var result = await handler.DeliverAsync(message, CancellationToken.None);

        Assert.Equal(DeliveryOutcome.Retry, result.Outcome);
    }

    [Fact]
    public async Task Request_timeout_returns_retry()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Respond = async context =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), context.RequestAborted);
            context.Response.StatusCode = StatusCodes.Status200OK;
        };
        using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(150) };
        var handler = CreateHandler(client);

        var result = await handler.DeliverAsync(CreateMessage(receiver.Url), CancellationToken.None);

        Assert.Equal(DeliveryOutcome.Retry, result.Outcome);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Respond = async context =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), context.RequestAborted);
        };
        using var client = new HttpClient();
        var handler = CreateHandler(client);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handler.DeliverAsync(CreateMessage(receiver.Url), cts.Token));
    }

    [Fact]
    public async Task Failure_reason_does_not_contain_the_secret()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Respond = context =>
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        };
        using var client = new HttpClient();
        var handler = CreateHandler(client);

        var result = await handler.DeliverAsync(CreateMessage(receiver.Url), CancellationToken.None);

        Assert.Equal(DeliveryOutcome.DeadLetter, result.Outcome);
        Assert.NotNull(result.Reason);
        Assert.DoesNotContain(Secret, result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("whsec_", result.Reason, StringComparison.Ordinal);
    }

    private static int GetUnusedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
