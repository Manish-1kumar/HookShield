using BenchmarkDotNet.Attributes;

namespace Leonix.HookShield.Benchmarks;

/// <summary>
/// Micro-benchmarks for the in-memory side: H1 signing and H2 verification. No database is used.
/// Results must publish with the machine, runtime and date.
/// </summary>
[MemoryDiagnoser]
[ShortRunJob]
public class SigningBenchmarks
{
    private static readonly string Secret =
        "whsec_" + Convert.ToBase64String(Enumerable.Range(1, 24).Select(i => (byte)i).ToArray());

    private readonly WebhookSigner _signer = new(Secret);
    private readonly WebhookVerifier _verifier = new(Secret);
    private string _payload = null!;
    private IReadOnlyDictionary<string, string> _headers = null!;
    private DateTimeOffset _timestamp;

    [Params(1024, 16384)]
    public int PayloadBytes { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _payload = new string('a', PayloadBytes);
        _timestamp = DateTimeOffset.UtcNow;
        _headers = _signer.Sign("bench-msg", _payload, _timestamp).ToDictionary();
    }

    [Benchmark(Description = "H1 sign")]
    public SignedWebhookHeaders Sign() => _signer.Sign("bench-msg", _payload, _timestamp);

    [Benchmark(Description = "H2 verify (valid signature)")]
    public void Verify() => _verifier.Verify(_payload, _headers);
}
