# Troubleshooting

## Incoming webhook responses

| Response | Cause | What to do |
|---|---|---|
| `400 Bad Request` | The signature, timestamp or a header is missing or wrong; or the `webhook-id` is empty or longer than 200 characters | Check that the sender and receiver use the same secret. Check that the raw body is unchanged before verification. Check the clocks: the timestamp must be within 5 minutes. |
| `409 Conflict` | A live claim exists for this `webhook-id` with a different payload fingerprint | A sender reused a webhook ID for a different body, or a key was reused. The receiver refuses it on purpose. Investigate the sender. |
| `500` | The handler or the database failed. The claim and the business writes were rolled back | The sender retries with the same ID. Fix the error shown in the log and the retry succeeds. |
| `204 No Content` | The handler ran and committed, or the webhook was a duplicate | No action. |

## The sender dead-letters a webhook

The `last_error` of the message in DbRelay says why:

- **"Webhook destination is missing."** The `OutboxMessage.Destination` was not set. Set `EnqueueOptions.Destination` to
  the receiver URL when you enqueue.
- **"Webhook destination must be an absolute http or https URL."** Use a full URL, including `https://`.
- **"Webhook content type is not valid."** Enqueue text content, for example `application/json`.
- **"Webhook payload is not valid UTF-8 text."** The payload bytes are not text. HookShield sends text webhooks only.
- **"Webhook receiver returned 4xx."** The receiver rejected the request. Other 4xx responses do not retry. Fix the
  receiver or its configuration, then requeue the dead letter with `IOutboxAdmin.RequeueAsync(messageId, ct)`.

## The sender retries a webhook

408, 429, 5xx, timeouts and network errors return `Retry`. DbRelay retries with backoff, and honours a
`Retry-After` header up to `RetryOptions.MaxDelay`. If a receiver is down for a long time, check `MaxAttempts` and
`MaxDelay` on the sender's DbRelay registration.

## "The signing secret is not valid. Use whsec_ followed by base64."

The secret is empty or not in Standard Webhooks format. Generate one with the Standard Webhooks tools or from 32 random
bytes, base64-encoded and prefixed with `whsec_`. Do not log the secret.

## A duplicate webhook ran the handler twice

- With `MapHookShieldWebhook`: this endpoint does not deduplicate. Use `MapHookShieldOnceGuardWebhook`.
- With `MapHookShieldOnceGuardWebhook`: check that both deliveries used the same `webhook-id` within the OnceGuard
  retention, and that the handler writes to the same database as the OnceGuard key table. The bridge claims the key in
  the connection's transaction, so the table and the business data must live in that database.
- A duplicate that arrives after the OnceGuard retention expires is processed again. Increase
  `OnceGuardOptions.DefaultRetention` if the sender can still retry after it.

## A replay-protection endpoint throws at startup

`MapHookShieldOnceGuardWebhook` throws `ArgumentException` for a scope longer than 100 characters or one that contains
U+0000. Keep scopes short and stable, for example `webhooks.orders`.

## The OnceGuard bridge cannot find its schema

Run `IOnceGuardSchemaManager.EnsureCreatedAsync()` at startup. It creates the OnceGuard table and index. It is
idempotent. The OnceGuard guide covers its configuration and schema.

## Packages do not restore yet

HookShield is a prototype and not on nuget.org. Use project references or the pinned git submodules. After the first
release, replace them with package references.
