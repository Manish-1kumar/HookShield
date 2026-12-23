# Leonix.HookShield.DbRelay

Send signed webhooks from a DbRelay transactional outbox.

```csharp
using DbRelay;
using DbRelay.PostgreSql;
using Leonix.HookShield;
using Leonix.HookShield.DbRelay;

services.AddDbRelay(relay =>
{
    relay.UsePostgreSql(connectionString);
    relay.UseWebhookDelivery(new WebhookSigner(secret), httpClient);
});

// Enqueue in your own transaction. Destination is the receiver URL.
await outbox.EnqueueAsync(
    webhook,
    new EnqueueOptions { Destination = "https://receiver.example.com/hooks/orders" },
    transaction);
```

The message ID is the `webhook-id` header, so it stays the same on every retry. A receiver should deduplicate on it,
or verify and claim it with OnceGuard.

| Receiver response | DbRelay result |
|---|---|
| 2xx | Delivered |
| 408, 429, 5xx | Retry |
| Other 4xx | DeadLetter |
| Timeout, network error | Retry |

A missing or invalid destination, an invalid content type, or a payload that is not UTF-8 text gives `DeadLetter`.

Part of Leonix. MIT licensed.
