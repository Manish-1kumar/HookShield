# Leonix.HookShield.OnceGuard

Replay protection for incoming HookShield webhooks. Claims each `webhook-id` with OnceGuard in the same database
transaction as your handler's writes, so the claim and the business data commit or roll back together.

```csharp
using Leonix.HookShield;
using Leonix.HookShield.OnceGuard;
using Leonix.OnceGuard;

app.MapHookShieldOnceGuardWebhook(
    "/hooks/orders",
    new WebhookVerifier(secret),
    app.Services.GetRequiredService<IOnceGuard>(),
    app.Services.GetRequiredService<NpgsqlDataSource>(),
    "webhooks.orders",
    async (webhook, connection, transaction, ct) =>
    {
        // Write through this connection and transaction. Do not commit or roll back.
        await Orders.UpsertAsync(connection, transaction, webhook.Payload, ct);
    });
```

| Outcome | Response | Handler runs? |
|---|---|---|
| First delivery, handler succeeds | 204 No Content | Yes |
| Duplicate `webhook-id` | 204 No Content | No |
| Same `webhook-id`, different payload | 409 Conflict | No |
| Missing or wrong signature, stale timestamp, or unusable `webhook-id` | 400 Bad Request | No |
| Handler or database error | 500 | Yes, rolled back; the sender retries |

The key is `(scope, webhook-id)`. The fingerprint is the SHA-256 hash of the payload. Retention is the OnceGuard
default (7 days unless configured), and it must be longer than the sender's retry window.

The handler receives the connection and transaction that the helper opened. The helper commits after the handler
returns and rolls back when it throws.

Part of Leonix. MIT licensed.
