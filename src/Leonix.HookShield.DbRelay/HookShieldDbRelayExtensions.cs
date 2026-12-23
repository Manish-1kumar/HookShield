using DbRelay;

namespace Leonix.HookShield.DbRelay;

/// <summary>DbRelay registration helpers for signed webhooks.</summary>
public static class HookShieldDbRelayExtensions
{
    /// <summary>Registers the signed webhook sender as the DbRelay delivery handler.</summary>
    /// <param name="builder">The DbRelay builder.</param>
    /// <param name="signer">The signer for the webhook secret.</param>
    /// <param name="httpClient">The HTTP client that sends the webhook requests. The caller owns it.</param>
    /// <param name="timeProvider">The time source for the signing timestamp. Defaults to the system clock.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <example>
    /// <code>
    /// services.AddDbRelay(relay =&gt;
    /// {
    ///     relay.UsePostgreSql(connectionString);
    ///     relay.UseWebhookDelivery(new WebhookSigner(secret), httpClient);
    /// });
    /// </code>
    /// </example>
    public static DbRelayBuilder UseWebhookDelivery(
        this DbRelayBuilder builder,
        WebhookSigner signer,
        HttpClient httpClient,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(httpClient);
        var handler = new WebhookDeliveryHandler(httpClient, signer, timeProvider);
        return builder.UseDeliveryHandler(handler.DeliverAsync);
    }
}
