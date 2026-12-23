# Changelog

All notable changes to HookShield are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Prototype of `Leonix.HookShield`: `WebhookSigner` and `WebhookVerifier` over the official
  `StandardWebhooks.StandardWebhooks` 1.4.2 package, and `SignedWebhookHeaders`.
- Prototype of `Leonix.HookShield.DbRelay`: `WebhookDeliveryHandler` and `UseWebhookDelivery` to send signed webhooks
  from a DbRelay outbox. 2xx is `Delivered`; 408, 429, 5xx, timeouts and network errors are `Retry`; other 4xx are
  `DeadLetter`.
- Tests: the signer output is checked with the Standard Webhooks reference verifier, and the sender is checked against
  a local HTTP receiver.

### Known gaps

- No package is published to nuget.org yet.
- No `Leonix.HookShield.AspNetCore` endpoint helper yet.
