using StandardWebhooks;
using StandardWebhooks.Exceptions;

namespace Leonix.HookShield;

/// <summary>Signs outgoing webhook payloads in the Standard Webhooks format.</summary>
/// <remarks>
/// The signing secret uses the Standard Webhooks format: <c>whsec_</c> followed by base64.
/// The signature covers the webhook ID, the Unix timestamp and the exact payload text.
/// </remarks>
public sealed class WebhookSigner
{
    private readonly Webhook _webhook;

    /// <summary>Creates a signer from a Standard Webhooks signing secret.</summary>
    /// <param name="secret">The secret: <c>whsec_</c> followed by base64.</param>
    /// <exception cref="ArgumentException">The secret is empty or not valid.</exception>
    public WebhookSigner(string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        try
        {
            _webhook = new Webhook(secret);
        }
        catch (Exception ex) when (ex is FormatException or EmptyWebhookSecretException)
        {
            throw new ArgumentException("The signing secret is not valid. Use whsec_ followed by base64.", nameof(secret), ex);
        }
    }

    /// <summary>Signs a payload and returns the three Standard Webhooks headers.</summary>
    /// <param name="webhookId">The unique ID of this webhook message. Send the same ID on every retry.</param>
    /// <param name="payload">The exact request body text.</param>
    /// <param name="timestamp">The signing time, in UTC. Receivers reject a timestamp older than 5 minutes.</param>
    /// <returns>The headers to add to the request.</returns>
    public SignedWebhookHeaders Sign(string webhookId, ReadOnlySpan<char> payload, DateTimeOffset timestamp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookId);
        var signature = _webhook.Sign(webhookId.AsSpan(), timestamp, payload);
        return new SignedWebhookHeaders(webhookId, timestamp.ToUnixTimeSeconds(), signature);
    }

    /// <summary>Signs a payload and returns the three Standard Webhooks headers.</summary>
    /// <param name="webhookId">The unique ID of this webhook message. Send the same ID on every retry.</param>
    /// <param name="payload">The exact request body text.</param>
    /// <param name="timestamp">The signing time, in UTC. Receivers reject a timestamp older than 5 minutes.</param>
    /// <returns>The headers to add to the request.</returns>
    public SignedWebhookHeaders Sign(string webhookId, string payload, DateTimeOffset timestamp)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Sign(webhookId, payload.AsSpan(), timestamp);
    }
}
