using StandardWebhooks;

namespace Leonix.HookShield;

/// <summary>Verifies incoming webhook payloads in the Standard Webhooks format.</summary>
/// <remarks>
/// A payload passes only when all three headers exist, the timestamp is within 5 minutes of the current UTC time,
/// and the signature matches the secret. Otherwise the method throws
/// <see cref="StandardWebhooks.Exceptions.WebhookVerificationException"/>. Header names are case-insensitive.
/// </remarks>
public sealed class WebhookVerifier
{
    private readonly Webhook _webhook;

    /// <summary>Creates a verifier from a Standard Webhooks signing secret.</summary>
    /// <param name="secret">The secret: <c>whsec_</c> followed by base64.</param>
    /// <exception cref="ArgumentException">The secret is empty or not valid.</exception>
    public WebhookVerifier(string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        try
        {
            _webhook = new Webhook(secret);
        }
        catch (Exception ex) when (ex is FormatException or StandardWebhooks.Exceptions.EmptyWebhookSecretException)
        {
            throw new ArgumentException("The signing secret is not valid. Use whsec_ followed by base64.", nameof(secret), ex);
        }
    }

    /// <summary>Verifies a payload and its headers.</summary>
    /// <param name="payload">The exact request body text.</param>
    /// <param name="headers">The request headers.</param>
    /// <exception cref="StandardWebhooks.Exceptions.WebhookVerificationException">The payload is not authentic.</exception>
    public void Verify(ReadOnlySpan<char> payload, Func<string, string?> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        _webhook.Verify(payload, name => name is null ? string.Empty : headers(name) ?? string.Empty);
    }

    /// <summary>Verifies a payload and its headers.</summary>
    /// <param name="payload">The exact request body text.</param>
    /// <param name="headers">The request headers. Header names are case-insensitive.</param>
    /// <exception cref="StandardWebhooks.Exceptions.WebhookVerificationException">The payload is not authentic.</exception>
    public void Verify(string payload, IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(headers);
        _webhook.Verify(payload.AsSpan(), name => name is null ? string.Empty : FindHeader(headers, name));
    }

    private static string FindHeader(IReadOnlyDictionary<string, string> headers, string name)
    {
        if (headers.TryGetValue(name, out var value))
        {
            return value;
        }

        foreach (var pair in headers)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return string.Empty;
    }
}
