using System.Globalization;

namespace Leonix.HookShield;

/// <summary>The Standard Webhooks headers for one signed delivery.</summary>
public sealed class SignedWebhookHeaders
{
    /// <summary>The header that carries the webhook message ID.</summary>
    public const string IdHeader = "webhook-id";

    /// <summary>The header that carries the Unix timestamp in seconds.</summary>
    public const string TimestampHeader = "webhook-timestamp";

    /// <summary>The header that carries the signature.</summary>
    public const string SignatureHeader = "webhook-signature";

    /// <summary>Creates the header set.</summary>
    public SignedWebhookHeaders(string webhookId, long timestamp, string signature)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookId);
        ArgumentException.ThrowIfNullOrWhiteSpace(signature);
        WebhookId = webhookId;
        Timestamp = timestamp;
        Signature = signature;
    }

    /// <summary>The webhook message ID.</summary>
    public string WebhookId { get; }

    /// <summary>The signing time as a Unix timestamp in seconds.</summary>
    public long Timestamp { get; }

    /// <summary>The signature value, for example <c>v1,...</c>.</summary>
    public string Signature { get; }

    /// <summary>Returns the headers as a dictionary. Header names are lowercase, as the Standard Webhooks spec requires.</summary>
    public IReadOnlyDictionary<string, string> ToDictionary() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [IdHeader] = WebhookId,
        [TimestampHeader] = Timestamp.ToString(CultureInfo.InvariantCulture),
        [SignatureHeader] = Signature,
    };
}
