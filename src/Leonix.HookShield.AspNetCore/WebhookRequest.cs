using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using StandardWebhooks.Exceptions;

namespace Leonix.HookShield.AspNetCore;

/// <summary>Reads and verifies an incoming webhook request. Shared by the endpoint helpers.</summary>
internal static class WebhookRequest
{
    /// <summary>Reads the body and verifies the signature. Returns <see langword="null"/> when verification fails.</summary>
    internal static async Task<WebhookEvent?> ReadVerifiedAsync(HttpContext context, WebhookVerifier verifier)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(verifier);

        string payload;
        using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8))
        {
            payload = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
        }

        try
        {
            verifier.Verify(payload.AsSpan(), name =>
                context.Request.Headers.TryGetValue(name, out var value) ? value.ToString() : null);
        }
        catch (WebhookVerificationException)
        {
            return null;
        }

        var webhookId = context.Request.Headers[SignedWebhookHeaders.IdHeader].ToString();
        if (string.IsNullOrWhiteSpace(webhookId))
        {
            return null;
        }

        var timestampText = context.Request.Headers[SignedWebhookHeaders.TimestampHeader].ToString();
        var timestamp = long.TryParse(timestampText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.UnixEpoch;
        return new WebhookEvent(webhookId, payload, timestamp);
    }
}
