# HookShield

**Status: prototype. No package is published.** HookShield signs and verifies webhooks in the
[Standard Webhooks](https://www.standardwebhooks.com/) format, sends them from a
[DbRelay](https://github.com/Manish-1kumar/DbRelay) transactional outbox, receives them in ASP.NET Core, and protects
receivers from replay with [OnceGuard](https://github.com/Manish-1kumar/OnceGuard).

| Package | Role |
|---|---|
| `Leonix.HookShield` | Signer and verifier. Wraps the official `StandardWebhooks.StandardWebhooks` library (1.4.2). |
| `Leonix.HookShield.AspNetCore` | Incoming endpoint helper. Verifies the signature and calls your handler. |
| `Leonix.HookShield.OnceGuard` | Replay-protection bridge. Claims `webhook-id` with OnceGuard in the same transaction as your handler's writes. |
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
    // Claim webhook.WebhookId yourself here if you do not use the OnceGuard bridge below.
    await OrderWebhooks.HandleAsync(webhook.WebhookId, webhook.Payload, ct);
});
```

That helper does not deduplicate. For durable replay protection, map the OnceGuard endpoint. It opens a connection and
a transaction, claims the `webhook-id` in your OnceGuard scope with a SHA-256 payload fingerprint, and runs your handler
inside the same transaction. The claim and your business writes commit or roll back together.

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
        // Do not commit, roll back or dispose the connection or transaction.
        await Orders.UpsertAsync(connection, transaction, webhook.Payload, ct);
    });
```

| Outcome | Response | Handler runs? |
|---|---|---|
| First delivery, handler succeeds | 204 No Content | Yes |
| Duplicate `webhook-id` | 204 No Content | No |
| Same `webhook-id`, different payload | 409 Conflict | No |
| Bad signature, stale timestamp or unusable `webhook-id` | 400 Bad Request | No |
| Handler or database error | 500 | Yes, rolled back, so the sender retries |

OnceGuard is not on nuget.org yet. While it is unpublished, `external/onceguard` is a git submodule at a pinned commit
and the bridge builds against it. After the first OnceGuard release, it becomes a normal package reference.

## Documents

| Document | What it covers |
|---|---|
| [Getting started](docs/getting-started.md) | Install, sign and send, receive, replay protection |
| [Configuration](docs/configuration.md) | Secret, headers, verification rules, delivery outcomes |
| [Architecture](docs/architecture.md) | Packages, flows and dependency rules |
| [Reliability](docs/reliability.md) | Each guarantee and the test that proves it |
| [Troubleshooting](docs/troubleshooting.md) | Response codes, dead letters and common errors |
| [Performance](docs/performance.md) | Measured signing, verification and endpoint results |

## Limits

- Delivery is at-least-once. The same `webhook-id` can arrive more than once. `MapHookShieldWebhook` does not
deduplicate; `MapHookShieldOnceGuardWebhook` does.
- The replay-protection window is the OnceGuard retention. It must be longer than the sender's retry window.
- Webhook payloads must be UTF-8 text.
- Provider presets (Stripe, GitHub) are not included. The format is Standard Webhooks only.

Part of [Leonix](https://github.com/leonix-dev). MIT licensed.
