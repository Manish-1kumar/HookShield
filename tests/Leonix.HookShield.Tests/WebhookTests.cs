using System.Globalization;
using System.Net;
using StandardWebhooks;
using StandardWebhooks.Exceptions;

namespace Leonix.HookShield.Tests;

public sealed class WebhookTests
{
    private const string Payload = "{\"event\":\"order.created\",\"id\":42}";

    private static readonly string Secret =
        "whsec_" + Convert.ToBase64String(Enumerable.Range(1, 24).Select(i => (byte)i).ToArray());

    private static readonly string OtherSecret =
        "whsec_" + Convert.ToBase64String(Enumerable.Range(2, 24).Select(i => (byte)i).ToArray());

    [Fact]
    public void Sign_returns_headers_the_reference_verifier_accepts()
    {
        var signer = new WebhookSigner(Secret);
        var headers = signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow);

        var collection = new WebHeaderCollection
        {
            { SignedWebhookHeaders.IdHeader, headers.WebhookId },
            { SignedWebhookHeaders.TimestampHeader, headers.Timestamp.ToString(CultureInfo.InvariantCulture) },
            { SignedWebhookHeaders.SignatureHeader, headers.Signature },
        };

        new Webhook(Secret).Verify(Payload, collection);
    }

    [Fact]
    public void Sign_is_deterministic_for_the_same_input()
    {
        var signer = new WebhookSigner(Secret);
        var timestamp = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        var first = signer.Sign("msg_1", Payload, timestamp);
        var second = signer.Sign("msg_1", Payload, timestamp);

        Assert.Equal(first.Signature, second.Signature);
        Assert.Equal(first.Timestamp, second.Timestamp);
        Assert.Equal(1_800_000_000, first.Timestamp);
    }

    [Fact]
    public void Sign_rejects_an_empty_webhook_id()
    {
        var signer = new WebhookSigner(Secret);

        Assert.Throws<ArgumentException>(() => signer.Sign(" ", Payload, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Constructor_rejects_an_invalid_secret()
    {
        Assert.Throws<ArgumentException>(() => new WebhookSigner("not-a-secret"));
        Assert.Throws<ArgumentException>(() => new WebhookVerifier("not-a-secret"));
        Assert.Throws<ArgumentException>(() => new WebhookSigner(""));
    }

    [Fact]
    public void Verify_accepts_a_signed_payload()
    {
        var signer = new WebhookSigner(Secret);
        var verifier = new WebhookVerifier(Secret);
        var headers = signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow);

        verifier.Verify(Payload, headers.ToDictionary());
    }

    [Fact]
    public void Verify_accepts_a_payload_through_the_delegate_overload()
    {
        var signer = new WebhookSigner(Secret);
        var verifier = new WebhookVerifier(Secret);
        var headers = signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow).ToDictionary();

        verifier.Verify(Payload.AsSpan(), name => headers.GetValueOrDefault(name));
    }

    [Fact]
    public void Verify_accepts_header_names_in_other_case_sources()
    {
        var signer = new WebhookSigner(Secret);
        var verifier = new WebhookVerifier(Secret);
        var signed = signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow);
        var headers = new Dictionary<string, string>
        {
            ["WEBHOOK-ID"] = signed.WebhookId,
            ["WEBHOOK-TIMESTAMP"] = signed.Timestamp.ToString(CultureInfo.InvariantCulture),
            ["WEBHOOK-SIGNATURE"] = signed.Signature,
        };

        verifier.Verify(Payload, headers);
    }

    [Fact]
    public void Verify_rejects_a_tampered_payload()
    {
        var signer = new WebhookSigner(Secret);
        var verifier = new WebhookVerifier(Secret);
        var headers = signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow).ToDictionary();

        Assert.Throws<WebhookVerificationException>(
            () => verifier.Verify("{\"event\":\"order.created\",\"id\":43}", headers));
    }

    [Fact]
    public void Verify_rejects_a_wrong_secret()
    {
        var signer = new WebhookSigner(Secret);
        var verifier = new WebhookVerifier(OtherSecret);
        var headers = signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow).ToDictionary();

        Assert.Throws<WebhookVerificationException>(() => verifier.Verify(Payload, headers));
    }

    [Fact]
    public void Verify_rejects_a_stale_timestamp()
    {
        var signer = new WebhookSigner(Secret);
        var verifier = new WebhookVerifier(Secret);
        var headers = signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow.AddMinutes(-10)).ToDictionary();

        Assert.Throws<WebhookVerificationException>(() => verifier.Verify(Payload, headers));
    }

    [Theory]
    [InlineData(SignedWebhookHeaders.IdHeader)]
    [InlineData(SignedWebhookHeaders.TimestampHeader)]
    [InlineData(SignedWebhookHeaders.SignatureHeader)]
    public void Verify_rejects_a_missing_header(string missing)
    {
        var signer = new WebhookSigner(Secret);
        var verifier = new WebhookVerifier(Secret);
        var headers = new Dictionary<string, string>(signer.Sign("msg_1", Payload, DateTimeOffset.UtcNow).ToDictionary());
        headers.Remove(missing);

        Assert.Throws<WebhookVerificationException>(() => verifier.Verify(Payload, headers));
    }

    [Fact]
    public void ToDictionary_returns_the_three_standard_headers()
    {
        var headers = new WebhookSigner(Secret).Sign("msg_1", Payload, DateTimeOffset.UtcNow).ToDictionary();

        Assert.Equal(
            [SignedWebhookHeaders.IdHeader, SignedWebhookHeaders.TimestampHeader, SignedWebhookHeaders.SignatureHeader],
            headers.Keys);
    }
}
