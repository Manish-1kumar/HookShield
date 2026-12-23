# HookShield

**Status: prototype. No package is published.** HookShield signs and verifies webhooks in the
[Standard Webhooks](https://www.standardwebhooks.com/) format and sends them from a
[DbRelay](https://github.com/Manish-1kumar/DbRelay) transactional outbox.

| Package | Role |
|---|---|
| `Leonix.HookShield` | Signer and verifier. Wraps the official `StandardWebhooks.StandardWebhooks` library (1.4.2). |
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

On the receiving side, verify the payload, then claim the `webhook-id` header with
[OnceGuard](https://github.com/Manish-1kumar/OnceGuard) in the handler's own transaction. Verification and the
business write then commit together.

## Limits

- Delivery is at-least-once. The same `webhook-id` can arrive more than once. Receivers must deduplicate.
- Webhook payloads must be UTF-8 text.
- Provider presets (Stripe, GitHub) are not included. The format is Standard Webhooks only.
- `Leonix.HookShield.AspNetCore` (incoming endpoint helper) is not built yet.

Part of [Leonix](https://github.com/leonix-dev). MIT licensed.
