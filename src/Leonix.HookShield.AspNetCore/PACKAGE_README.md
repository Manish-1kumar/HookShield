# Leonix.HookShield.AspNetCore

Receive signed webhooks in ASP.NET Core. Verifies Standard Webhooks signatures and hands the verified payload to your
handler.

```csharp
using Leonix.HookShield;
using Leonix.HookShield.AspNetCore;

app.MapHookShieldWebhook("/hooks/orders", new WebhookVerifier(secret), async (webhook, ct) =>
{
    // Claim webhook.WebhookId with OnceGuard in the same transaction as your business write.
    await OrderWebhooks.HandleAsync(webhook.WebhookId, webhook.Payload, ct);
});
```

| Outcome | Response |
|---|---|
| Signature and timestamp are valid, handler finishes | 204 No Content |
| Missing header, wrong signature, or timestamp older than 5 minutes | 400 Bad Request (handler not called) |
| Handler throws | 500 (the sender retries with the same `webhook-id`) |

Delivery is at-least-once. Deduplicate on `WebhookEvent.WebhookId`.

Part of Leonix. MIT licensed.
