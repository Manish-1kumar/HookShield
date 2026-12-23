# Leonix.HookShield

Sign and verify webhooks in the [Standard Webhooks](https://www.standardwebhooks.com/) format.

This package wraps the official `StandardWebhooks.StandardWebhooks` library. It does not re-implement the format.

```csharp
using Leonix.HookShield;

var signer = new WebhookSigner(secret); // secret: "whsec_" + base64
var headers = signer.Sign(webhookId, payload, DateTimeOffset.UtcNow);

var verifier = new WebhookVerifier(secret);
verifier.Verify(payload, requestHeaders);
```

`Verify` throws `WebhookVerificationException` when a header is missing, the timestamp is older than 5 minutes, or
the signature does not match.

Part of Leonix. MIT licensed.
