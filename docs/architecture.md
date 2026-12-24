# Architecture

HookShield is four small packages. Each one does one job, and none of them needs the others except through the bridge
packages that name both sides.

```text
Leonix.HookShield                  Standard Webhooks signer and verifier (wraps StandardWebhooks.StandardWebhooks)
  ├── Leonix.HookShield.AspNetCore   MapHookShieldWebhook (verify, then call the handler)
  │     └── Leonix.HookShield.OnceGuard   MapHookShieldOnceGuardWebhook (verify + OnceGuard claim in one transaction)
  └── Leonix.HookShield.DbRelay      WebhookDeliveryHandler (send signed outbox messages through DbRelay)
```

## Package rules

- `Leonix.HookShield` has no ASP.NET Core and no database dependency.
- `Leonix.HookShield.AspNetCore` adds ASP.NET Core only. It does not reference OnceGuard or DbRelay.
- `Leonix.HookShield.OnceGuard` is a bridge: it references `Leonix.HookShield.AspNetCore` and `Leonix.OnceGuard`.
- `Leonix.HookShield.DbRelay` is a bridge: it references `Leonix.HookShield` and `DbRelay`.
- The OnceGuard bridge depends on DbRelay's public API only (`IOutbox.EnqueueAsync`), and the DbRelay bridge depends
  on HookShield's signer only. There are no circular dependencies.

## Signing

`WebhookSigner.Sign(webhookId, payload, timestamp)` returns a `SignedWebhookHeaders` with three values: the webhook ID,
the Unix timestamp, and the signature. The signature covers the ID, the timestamp and the exact payload text. The
signing secret is `whsec_` followed by base64.

`WebhookVerifier.Verify(payload, headers)` checks the same three values. Header names compare without regard to case.
The verifier rejects a payload when a header is missing, the timestamp is more than 5 minutes from the current UTC
time, or the signature does not match. It throws `WebhookVerificationException` (from the Standard Webhooks library) for
an invalid payload and `ArgumentException` for an invalid secret at construction time.

## Sending through DbRelay

`WebhookDeliveryHandler` implements DbRelay's `IMessageDeliveryHandler`:

1. Check the destination: it must be an absolute `http` or `https` URL. Otherwise dead-letter.
2. Check the content type and decode the payload as strict UTF-8 text. Otherwise dead-letter.
3. Sign with `webhook-id = OutboxMessage.Id`, the current UTC time and the payload text.
4. POST the exact body with the three Standard Webhooks headers.
5. Map the response to a DbRelay delivery result (see [Configuration](configuration.md#delivery-outcomes)).

DbRelay owns retries, backoff, leases, dead-lettering and the database transaction of the enqueue. HookShield never
opens a database connection on the sending side.

## Receiving

`MapHookShieldWebhook` reads the request body, checks the size limit, verifies the signature with `WebhookVerifier`,
and calls the handler with a `WebhookEvent` (`WebhookId`, `Payload`, `Timestamp`). Invalid requests get `400`; handled
events get `204`; handler exceptions get `500`.

`MapHookShieldOnceGuardWebhook` does the same, then, for a valid webhook:

1. Check the `webhook-id` length (1 to 200 characters, no U+0000) and the scope (1 to 100 characters, no U+0000).
2. Open a connection from the caller's `DbDataSource` and begin a transaction.
3. Compute the SHA-256 hash of the payload text as the fingerprint.
4. Claim `(scope, webhook-id)` with `IOnceGuard.TryClaimAsync` in that transaction.
5. `Duplicate`: return `204` without calling the handler. `FingerprintMismatch`: return `409`. `Claimed`: call the
   handler, commit, and return `204`. Any exception rolls the transaction back and returns `500`.

The handler gets the open `DbConnection` and `DbTransaction`. It must use them and must not commit, roll back or
dispose them. The helper owns their lifetime.

## Dependencies while unpublished

`Leonix.OnceGuard` and `Leonix.HookShield` have no NuGet release yet, so both use a git submodule at a pinned commit
(`external/onceguard` for HookShield; `external/hookshield`, with its nested `external/onceguard`, for the samples
repository). After the first releases, both become package references; no public API changes.
