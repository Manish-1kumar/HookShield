# Reliability

This page lists what HookShield guarantees and which test proves each one. HookShield CI runs 42 tests on Linux:
unit tests, a local HTTP receiver, and PostgreSQL 17 replay-protection tests. Every test passes on `main`.

| Area | Test project |
|---|---|
| Signing and verification | `tests/Leonix.HookShield.Tests` |
| Incoming endpoint (ASP.NET Core, in-process) | `tests/Leonix.HookShield.AspNetCore.Tests` |
| Sending through DbRelay (local HTTP receiver) | `tests/Leonix.HookShield.DbRelay.Tests` |
| Replay protection (real PostgreSQL) | `tests/Leonix.HookShield.OnceGuard.Tests` |

## Signing and verification

| Guarantee | Test |
|---|---|
| The signer produces headers that the Standard Webhooks reference verifier accepts | `Sign_returns_headers_the_reference_verifier_accepts` |
| The same input gives the same signature | `Sign_is_deterministic_for_the_same_input` |
| An empty webhook ID is rejected | `Sign_rejects_an_empty_webhook_id` |
| An invalid secret is rejected at construction, without echoing it | `Constructor_rejects_an_invalid_secret` |
| A signed payload verifies, through both overloads and with header names in any case | `Verify_accepts_a_signed_payload`, `Verify_accepts_a_payload_through_the_delegate_overload`, `Verify_accepts_header_names_in_other_case_sources` |
| A tampered payload, wrong secret, stale timestamp (more than 5 minutes) or missing header is rejected | `Verify_rejects_a_tampered_payload`, `Verify_rejects_a_wrong_secret`, `Verify_rejects_a_stale_timestamp`, `Verify_rejects_a_missing_header` |
| `ToDictionary` returns the three Standard Webhooks headers | `ToDictionary_returns_the_three_standard_headers` |

## Incoming endpoint

| Guarantee | Test |
|---|---|
| A signed request calls the handler and returns `204` | `Signed_request_calls_the_handler_and_returns_204` |
| A tampered payload, missing headers or a stale timestamp returns `400` and does not call the handler | `Tampered_payload_returns_400_and_does_not_call_the_handler`, `Missing_headers_return_400_and_do_not_call_the_handler`, `Stale_timestamp_returns_400_and_does_not_call_the_handler` |

## Sending through DbRelay

| Guarantee | Test |
|---|---|
| A 2xx result signs the exact body with the message ID as `webhook-id` | `Delivered_2xx_signs_the_exact_body_with_the_message_id` |
| Each HTTP status maps to the documented outcome | `Status_code_maps_to_the_documented_outcome` |
| A 429 response returns its `Retry-After` delay | `Too_many_requests_returns_the_retry_after_delay` |
| A missing or invalid destination dead-letters the message | `Missing_or_invalid_destination_returns_dead_letter` |
| A payload that is not UTF-8 text dead-letters the message | `Payload_that_is_not_utf8_text_returns_dead_letter` |
| A connection failure or a timeout retries | `Connection_failure_returns_retry`, `Request_timeout_returns_retry` |
| Caller cancellation propagates | `Caller_cancellation_propagates` |
| A failure reason never contains the secret | `Failure_reason_does_not_contain_the_secret` |

## Replay protection

| Guarantee | Test |
|---|---|
| The first delivery runs the handler once; a duplicate returns `204` and does not run it | `Signed_webhook_runs_the_handler_once_and_a_duplicate_returns_204` |
| The same `webhook-id` with a different payload returns `409` and does not run the handler | `Same_webhook_id_with_a_different_payload_returns_409` |
| A handler failure rolls back the claim and the business writes, and a retry is processed normally | `Handler_failure_rolls_back_the_claim_and_the_retry_is_processed` |
| A request without a valid signature returns `400` and does not call the handler | `Missing_signature_returns_400_and_does_not_call_the_handler` |
| A `webhook-id` longer than OnceGuard allows returns `400` | `Webhook_id_longer_than_onceguard_allows_returns_400` |

## Guarantees that come from the libraries underneath

- **At-least-once delivery.** DbRelay delivers each committed outbox message until the handler reports Delivered or the
  message is dead-lettered. A receiver can see the same webhook more than once, for example when the acknowledgement is
  lost after it handled the request. Deduplicate on `webhook-id`.
- **Exactly-once effects inside the receiver's database.** With `MapHookShieldOnceGuardWebhook`, the claim, the
  business writes and the commit share one transaction. A crash rolls back all of them; a duplicate sees the key. This
  is OnceGuard's guarantee; see its reliability page (`onceguard/reliability.html`).
- **The webhook ID stays the same on every retry.** It is `OutboxMessage.Id`.
- **The replay-protection window is the OnceGuard retention.** It defaults to 7 days. A duplicate after the retention
  expires is processed again, so set the retention longer than the sender's retry window.
