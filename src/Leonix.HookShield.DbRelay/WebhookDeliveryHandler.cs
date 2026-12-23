using System.Net.Http.Headers;
using System.Text;
using DbRelay;

namespace Leonix.HookShield.DbRelay;

/// <summary>Sends outbox messages as signed HTTP webhooks and maps each outcome to a DbRelay delivery result.</summary>
/// <remarks>
/// <list type="bullet">
/// <item>The destination is <see cref="OutboxMessage.Destination"/> and must be an absolute http or https URL.</item>
/// <item>The payload must be UTF-8 text. It is sent as the exact request body.</item>
/// <item>The webhook ID is <see cref="OutboxMessage.Id"/>, so it is the same on every retry. Receivers should
/// deduplicate on it.</item>
/// <item>2xx returns <c>Delivered</c>; 408, 429, 5xx, timeouts and network errors return <c>Retry</c>;
/// other 4xx return <c>DeadLetter</c>. A missing or invalid destination, or a payload that is not UTF-8 text,
/// returns <c>DeadLetter</c>.</item>
/// </list>
/// Delivery is at-least-once: a receiver can get the same webhook ID more than once, for example when the
/// acknowledgement is lost after the receiver handled the request.
/// </remarks>
public sealed class WebhookDeliveryHandler
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly HttpClient _httpClient;
    private readonly WebhookSigner _signer;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the handler.</summary>
    /// <param name="httpClient">The HTTP client that sends the webhook requests.</param>
    /// <param name="signer">The signer for the webhook secret.</param>
    /// <param name="timeProvider">The time source for the signing timestamp. Defaults to the system clock.</param>
    public WebhookDeliveryHandler(HttpClient httpClient, WebhookSigner signer, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(signer);
        _httpClient = httpClient;
        _signer = signer;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Delivers one outbox message as a signed webhook.</summary>
    /// <param name="message">The outbox message to deliver.</param>
    /// <param name="cancellationToken">Cancels the HTTP request when the dispatcher stops.</param>
    /// <returns>The delivery result for DbRelay.</returns>
    public async Task<DeliveryResult> DeliverAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(message.Destination))
        {
            return DeliveryResult.DeadLetter("Webhook destination is missing.");
        }

        if (!Uri.TryCreate(message.Destination, UriKind.Absolute, out var destination) ||
            (destination.Scheme != Uri.UriSchemeHttp && destination.Scheme != Uri.UriSchemeHttps))
        {
            return DeliveryResult.DeadLetter("Webhook destination must be an absolute http or https URL.");
        }

        if (!MediaTypeHeaderValue.TryParse(message.ContentType, out var contentType))
        {
            return DeliveryResult.DeadLetter("Webhook content type is not valid.");
        }

        string payload;
        try
        {
            payload = StrictUtf8.GetString(message.Payload.Span);
        }
        catch (DecoderFallbackException)
        {
            return DeliveryResult.DeadLetter("Webhook payload is not valid UTF-8 text.");
        }

        var now = _timeProvider.GetUtcNow();
        var webhookId = message.Id.ToString("D");
        var headers = _signer.Sign(webhookId, payload, now);

        using var request = new HttpRequestMessage(HttpMethod.Post, destination);
        request.Content = new StringContent(payload, StrictUtf8, contentType.MediaType);
        request.Content.Headers.ContentType = contentType;
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.IdHeader, headers.WebhookId);
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.TimestampHeader, headers.Timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation(SignedWebhookHeaders.SignatureHeader, headers.Signature);

        try
        {
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            var status = (int)response.StatusCode;
            if (status is >= 200 and <= 299)
            {
                return DeliveryResult.Delivered();
            }

            if (status is 408 or 429)
            {
                return DeliveryResult.Retry($"Webhook receiver returned {status}.", RetryAfter(response, now));
            }

            if (status is >= 400 and <= 499)
            {
                return DeliveryResult.DeadLetter($"Webhook receiver returned {status}.");
            }

            return DeliveryResult.Retry($"Webhook receiver returned {status}.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return DeliveryResult.Retry("Webhook request timed out.");
        }
        catch (HttpRequestException ex)
        {
            return DeliveryResult.Retry("Webhook request failed: " + ex.Message);
        }
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response, DateTimeOffset now)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter is null)
        {
            return null;
        }

        if (retryAfter.Delta is { } delta)
        {
            return delta >= TimeSpan.Zero ? delta : null;
        }

        if (retryAfter.Date is { } date)
        {
            var wait = date - now;
            return wait > TimeSpan.Zero ? wait : null;
        }

        return null;
    }
}
