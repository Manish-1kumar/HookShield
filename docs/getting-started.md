# Getting started

HookShield signs, sends, verifies and deduplicates webhooks in the [Standard Webhooks](https://www.standardwebhooks.com/)
format. It has four packages:

| Package | Role |
|---|---|
| `Leonix.HookShield` | `WebhookSigner` and `WebhookVerifier`. Wraps the official `StandardWebhooks.StandardWebhooks` 1.4.2 library. |
| `Leonix.HookShield.AspNetCore` | `MapHookShieldWebhook`: verifies the signature, then calls your handler. No deduplication. |
| `Leonix.HookShield.OnceGuard` | `MapHookShieldOnceGuardWebhook`: verifies, then claims `webhook-id` with OnceGuard in the same transaction as your handler's writes. |
| `Leonix.HookShield.DbRelay` | `WebhookDeliveryHandler`: sends DbRelay outbox messages as signed webhooks and maps the HTTP result to a delivery result. |

**Status:** prototype. No package is on nuget.org yet. Use project references or the pinned git submodule
(`external/onceguard`) until the first release.

All packages target `net10.0`.

## Install (until the first release)

Add the packages from a local clone or as git submodules, then reference the projects:

```xml
<ProjectReference Include="..\..\hookshield\src\Leonix.HookShield\Leonix.HookShield.csproj" />
<ProjectReference Include="..\..\hookshield\src\Leonix.HookShield.DbRelay\Leonix.HookShield.DbRelay.csproj" />
```

After the first release, each package becomes a normal `PackageReference`. The OnceGuard bridge will depend on the
`Leonix.OnceGuard` package instead of the submodule.

## 1. Sign and send with DbRelay

Create one `WebhookSigner` for your secret. The secret is `whsec_` followed by base64:

```csharp
using DbRelay;
using DbRelay.PostgreSql;
using Leonix.HookShield;
using Leonix.HookShield.DbRelay;

var signer = new WebhookSigner(secret);

builder.Services.AddDbRelay(relay =>
{
    relay.UsePostgreSql(connectionString);
    relay.UseWebhookDelivery(signer, httpClient);
});
```

Enqueue a webhook in the same transaction as your business write. Use a text content type (for example
`application/json`) and the receiver URL as the destination:

```csharp
await using var transaction = await connection.BeginTransactionAsync(ct);

await connection.ExecuteAsync(
    "INSERT INTO orders (id, customer) VALUES (@Id, @Customer)", order, transaction);

await outbox.EnqueueAsync(
    transaction,
    new OrderPlaced(order.Id, order.Customer),
    new EnqueueOptions { Destination = "https://receiver.example.com/hooks/orders" },
    ct);

await transaction.CommitAsync(ct);
```

`WebhookDeliveryHandler` sends each message with these headers:

| Header | Value |
|---|---|
| `webhook-id` | `OutboxMessage.Id`. It stays the same on every retry. |
| `webhook-timestamp` | The signing time as Unix seconds. |
| `webhook-signature` | The Standard Webhooks signature of `webhook-id`, `webhook-timestamp` and the exact body. |

The body is the stored payload text, unchanged.

## 2. Receive webhooks

### Verify only

```csharp
using Leonix.HookShield;
using Leonix.HookShield.AspNetCore;

app.MapHookShieldWebhook("/hooks/orders", new WebhookVerifier(secret), async (webhook, ct) =>
{
    // webhook.WebhookId, webhook.Payload, webhook.Timestamp
    await OrderWebhooks.HandleAsync(webhook.WebhookId, webhook.Payload, ct);
});
```

The endpoint accepts POST requests only. A missing or wrong signature, or a timestamp more than 5 minutes from now,
returns `400 Bad Request` and does not call your handler. A handled event returns `204 No Content`. An exception in the
handler returns `500`, so the sender retries.

This helper does **not** deduplicate. Delivery is at-least-once, so the same `webhook-id` can arrive again.

### Verify and protect from replay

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
        // Write through this connection and transaction. Do not commit, roll back or dispose them.
        await Orders.UpsertAsync(connection, transaction, webhook.Payload, ct);
    });
```

The helper opens a connection and a transaction, claims `(scope, webhook-id)` with OnceGuard and the SHA-256 hash of
the payload as the fingerprint, and runs your handler inside that transaction. It commits after the handler returns, and
rolls back when the handler throws.

| Outcome | Response | Handler runs? |
|---|---|---|
| First delivery, handler succeeds | `204 No Content` | Yes |
| Duplicate `webhook-id` | `204 No Content` | No |
| Same `webhook-id`, different payload | `409 Conflict` | No |
| Bad signature, stale timestamp, invalid headers or a `webhook-id` longer than 200 characters | `400 Bad Request` | No |
| Handler or database error | `500` | Yes, rolled back, so the sender retries |

## Next steps

- [Configuration](configuration.md): every setting, header and outcome.
- [Architecture](architecture.md): packages, flows and dependency rules.
- [Reliability](reliability.md): guarantees and the tests that prove them.
- [Troubleshooting](troubleshooting.md): response codes, dead letters and common errors.
