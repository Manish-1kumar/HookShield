# Changelog

All notable changes to HookShield are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Changed

- Docs links, package metadata, the security policy and the submodule URL now use the `leonix-dev` organization
  at https://github.com/leonix-dev/hookshield.

### Added

- Prototype of `Leonix.HookShield`: `WebhookSigner` and `WebhookVerifier` over the official
  `StandardWebhooks.StandardWebhooks` 1.4.2 package, and `SignedWebhookHeaders`.
- Prototype of `Leonix.HookShield.DbRelay`: `WebhookDeliveryHandler` and `UseWebhookDelivery` to send signed webhooks
  from a DbRelay outbox. 2xx is `Delivered`; 408, 429, 5xx, timeouts and network errors are `Retry`; other 4xx are
  `DeadLetter`.
- Prototype of `Leonix.HookShield.AspNetCore`: `MapHookShieldWebhook` verifies the signature, returns 400 on a bad
  request without calling the handler, and passes a `WebhookEvent` with `WebhookId`, `Payload` and `Timestamp`.
- Prototype of `Leonix.HookShield.OnceGuard`: `MapHookShieldOnceGuardWebhook` verifies the signature, claims
  `webhook-id` with OnceGuard in a transaction it opens, and runs the handler inside that transaction. A duplicate
  returns 204 without the handler; the same ID with a different payload returns 409; a handler error rolls back the
  claim and returns 500. The key fingerprint is the SHA-256 hash of the payload. Until OnceGuard is published, the
  bridge builds against the pinned `external/onceguard` git submodule.
- Benchmarks project `benchmarks/Leonix.HookShield.Benchmarks` and a manual `Benchmarks` workflow: signing, verification
  and the incoming endpoint against a real PostgreSQL database (first delivery, duplicate, and no database).
- Tests: the signer output is checked with the Standard Webhooks reference verifier, the sender is checked against
  a local HTTP receiver, and the endpoint helpers are checked with real HTTP requests against a local ASP.NET Core
  host. The OnceGuard bridge tests run against real PostgreSQL (CI service container).

### Known gaps

- No package is published to nuget.org yet.
- No provider presets (Stripe, GitHub).
