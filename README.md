# HookShield

**Status: prototype. No package is published.** HookShield signs and verifies webhooks in the
[Standard Webhooks](https://www.standardwebhooks.com/) format, sends them from a
[DbRelay](https://github.com/Manish-1kumar/DbRelay) transactional outbox, and receives them in ASP.NET Core.

| Package | Role |
|---|---|
| `Leonix.HookShield` | Signer and verifier. Wraps the official `StandardWebhooks.StandardWebhooks` library (1.4.2). |
| `Leonix.HookShield.AspNetCore` | Incoming endpoint helper. Verifies the signature and calls your handler. |
| `Leonix.HookShield.DbRelay` | Sender bridge. Maps a DbRelay delivery result from the HTTP response. |

## Use

```csharp
using DbRelay;
using DbRelay.PostgreSql;
using Leonix.HookShield;
using Leonix.HookShield.DbRelay;

var signer = new WebhookSigner(secret); // secret: "whsec_" + base64
services.AddDbRelay(relay =>
{
    relay.UsePostgreSql(connectionString);
    relay.UseWebhookDelivery(signer, httpClient);
});

// Enqueue the webhook in the same transaction as your business write.
await outbox.EnqueueAsync(
    webhook,
    new EnqueueOptions { Destination = "https://receiver.example.com/hooks/orders" },
    transaction);
```

On the receiving side, map the endpoint. It returns `400 Bad Request` and does not call your handler when the signature,
timestamp or headers are wrong. It returns `204 No Content` when your handler finishes.

```csharp
using Leonix.HookShield;
using Leonix.HookShield.AspNetCore;

app.MapHookShieldWebhook("/hooks/orders", new WebhookVerifier(secret), async (webhook, ct) =>
{
    // Claim webhook.WebhookId with OnceGuard in the same transaction as your business write.
    await OrderWebhooks.HandleAsync(webhook.WebhookId, webhook.Payload, ct);
});
```

## Limits

- Delivery is at-least-once. The same `webhook-id` can arrive more than once. Receivers must deduplicate.
- Webhook payloads must be UTF-8 text.
- Provider presets (Stripe, GitHub) are not included. The format is Standard Webhooks only.

Part of [Leonix](https://github.com/leonix-dev). MIT licensed.
