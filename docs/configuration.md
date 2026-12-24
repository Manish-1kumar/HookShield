# Configuration

HookShield has no options classes. You configure it through constructor arguments and DbRelay options. This page lists
every value, its rules and its defaults.

## Signing secret

Both `WebhookSigner` and `WebhookVerifier` take one secret:

- Format: `whsec_` followed by base64, as Standard Webhooks defines.
- An empty or invalid secret throws `ArgumentException` at construction time. The exception message does not contain
  the secret.
- Use the same secret for the sender and each receiver. Use a different secret for each receiver or environment.

## Signed headers

| Header | Constant | Value |
|---|---|---|
| `webhook-id` | `SignedWebhookHeaders.IdHeader` | The webhook message ID. `WebhookDeliveryHandler` uses `OutboxMessage.Id.ToString("D")`, the same on every retry. |
| `webhook-timestamp` | `SignedWebhookHeaders.TimestampHeader` | Unix time in seconds at signing. |
| `webhook-signature` | `SignedWebhookHeaders.SignatureHeader` | Signature value, for example `v1,...`. |

`SignedWebhookHeaders.ToDictionary()` returns the three headers with lowercase names and case-insensitive keys.

## Verification rules

`WebhookVerifier.Verify` accepts a payload only when all of these hold:

- All three headers exist. Header names compare without regard to case.
- The timestamp is within 5 minutes of the current UTC time. This window is fixed by Standard Webhooks.
- The signature matches the secret and the exact payload text.

Do not modify the body between reading it and verifying it: whitespace, encoding and line endings are part of the
signed text.

## Receiving endpoint

| Setting | Where | Default | Rule |
|---|---|---|---|
| Route | `pattern` argument | none | A POST endpoint. |
| Request body size | ASP.NET Core server limits | Server default | HookShield reads the whole body as UTF-8 text. Set the host's request body limit as needed. |
| `webhook-id` length | OnceGuard endpoint | none | 1 to 200 characters, no U+0000. Invalid IDs get `400`. |
| Scope | `scope` argument of `MapHookShieldOnceGuardWebhook` | none | 1 to 100 characters, no U+0000. A bad scope throws `ArgumentException` at startup. |
| Fingerprint | OnceGuard endpoint | SHA-256 of the payload text | At most 64 bytes. Stored by OnceGuard with the key. |
| Deduplication window | `OnceGuardOptions.DefaultRetention` | 7 days | The OnceGuard retention for the key. Make it longer than the sender's retry window. |

## Sending through DbRelay

The sender reads these values from each `OutboxMessage`:

| Value | Requirement | If it is wrong |
|---|---|---|
| `Destination` | Absolute `http` or `https` URL | `DeadLetter` |
| `ContentType` | A valid media type; for example `application/json` | `DeadLetter` |
| `Payload` | Valid UTF-8 text | `DeadLetter` |
| `Id` | Used as `webhook-id` | Not checked here; receivers reject a `webhook-id` longer than 200 characters |

Retries, backoff, `DeliveryTimeout`, `MaxAttempts` and dead-lettering are DbRelay settings. See the DbRelay
[configuration guide](https://github.com/Manish-1kumar/DbRelay/blob/main/docs/configuration.md) and set them with `relay.ConfigureRetry(...)` and
`relay.ConfigureDispatcher(...)`.

## Delivery outcomes

`WebhookDeliveryHandler` maps each result to a DbRelay `DeliveryResult`:

| Result | Delivery outcome |
|---|---|
| HTTP 2xx | `Delivered` |
| HTTP 408 or 429 | `Retry`, with the response's `Retry-After` delay when present (DbRelay caps it at `MaxDelay`) |
| HTTP 5xx | `Retry` |
| Request timeout | `Retry` |
| Network error (`HttpRequestException`) | `Retry` |
| Other HTTP 4xx | `DeadLetter` |
| Missing or invalid destination, invalid content type, payload not UTF-8 text | `DeadLetter` |
| Caller cancellation (`CancellationToken` cancelled) | The exception propagates; DbRelay handles shutdown |

Failure reasons never include the webhook secret. A receiver's 4xx response is dead-lettered because the same request
will not succeed later. Requeue a dead letter with DbRelay's `IOutboxAdmin.RequeueAsync` after you fix the cause.
