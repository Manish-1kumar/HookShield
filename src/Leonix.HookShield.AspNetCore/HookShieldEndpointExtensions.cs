using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using StandardWebhooks.Exceptions;

namespace Leonix.HookShield.AspNetCore;

/// <summary>ASP.NET Core endpoint helpers for incoming webhooks.</summary>
public static class HookShieldEndpointExtensions
{
    /// <summary>Maps a POST endpoint that verifies a Standard Webhooks signature, then calls the handler.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="pattern">The route pattern, for example <c>/hooks</c>.</param>
    /// <param name="verifier">The verifier for the webhook secret. It rejects a payload when a header is missing, the timestamp is more than 5 minutes from now, or the signature does not match.</param>
    /// <param name="handler">Handles the verified event. Use <see cref="WebhookEvent.WebhookId"/> to deduplicate.</param>
    /// <returns>The endpoint convention builder.</returns>
    /// <remarks>
    /// A missing or wrong signature, or a stale timestamp, returns <c>400 Bad Request</c> and does not call the handler.
    /// A handled event returns <c>204 No Content</c>. An unhandled exception in the handler returns <c>500</c>, so the
    /// sender retries the webhook with the same ID.
    /// </remarks>
    /// <example>
    /// <code>
    /// app.MapHookShieldWebhook("/hooks/orders", new WebhookVerifier(secret), async (webhook, ct) =&gt;
    /// {
    ///     // Claim webhook.WebhookId with OnceGuard in the same transaction as your business write.
    ///     await OrderWebhooks.HandleAsync(webhook.WebhookId, webhook.Payload, ct);
    /// });
    /// </code>
    /// </example>
    public static IEndpointConventionBuilder MapHookShieldWebhook(
        this IEndpointRouteBuilder endpoints,
        string pattern,
        WebhookVerifier verifier,
        Func<WebhookEvent, CancellationToken, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(handler);

        return endpoints.MapPost(pattern, async (HttpContext context) =>
        {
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
                return Results.BadRequest();
            }

            var timestampText = context.Request.Headers[SignedWebhookHeaders.TimestampHeader].ToString();
            var timestamp = long.TryParse(timestampText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : DateTimeOffset.UnixEpoch;
            var webhookId = context.Request.Headers[SignedWebhookHeaders.IdHeader].ToString();

            await handler(new WebhookEvent(webhookId, payload, timestamp), context.RequestAborted).ConfigureAwait(false);
            return Results.NoContent();
        });
    }
}
