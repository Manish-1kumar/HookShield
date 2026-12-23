namespace Leonix.HookShield.AspNetCore;

/// <summary>A verified incoming webhook request.</summary>
/// <remarks>
/// The signature is already checked. Use <see cref="WebhookId"/> to deduplicate: delivery can repeat with the same ID,
/// so claim it with OnceGuard in your handler's database transaction, or store it in another durable store.
/// </remarks>
public sealed class WebhookEvent
{
    /// <summary>Creates a verified webhook event.</summary>
    public WebhookEvent(string webhookId, string payload, DateTimeOffset timestamp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookId);
        ArgumentNullException.ThrowIfNull(payload);
        WebhookId = webhookId;
        Payload = payload;
        Timestamp = timestamp;
    }

    /// <summary>The <c>webhook-id</c> header. It is the same on every delivery attempt.</summary>
    public string WebhookId { get; }

    /// <summary>The exact request body text. The signature covers these characters.</summary>
    public string Payload { get; }

    /// <summary>The signing time from the <c>webhook-timestamp</c> header.</summary>
    public DateTimeOffset Timestamp { get; }
}
