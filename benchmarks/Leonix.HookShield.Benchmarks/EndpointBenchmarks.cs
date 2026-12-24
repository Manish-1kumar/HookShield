using System.Net;
using BenchmarkDotNet.Attributes;

namespace Leonix.HookShield.Benchmarks;

/// <summary>
/// Micro-benchmarks for the incoming endpoint over real HTTP against a real PostgreSQL database:
/// H3 without a database (verify and handler only), H3 first delivery and H3 duplicate delivery with the
/// OnceGuard bridge. The client, server and database all run on the same machine.
/// Results must publish with the machine, database version and date.
/// </summary>
[MemoryDiagnoser]
[ShortRunJob]
public class EndpointBenchmarks : IAsyncDisposable
{
    private BenchmarkHost _host = null!;

    [GlobalSetup]
    public async Task SetupAsync() => _host = await BenchmarkHost.StartAsync().ConfigureAwait(false);

    [Benchmark(Description = "H3 endpoint without database (verify + handler)")]
    public async Task PlainEndpointAsync()
    {
        var status = await _host.SendPlainAsync().ConfigureAwait(false);
        ExpectNoContent(status);
    }

    [Benchmark(Description = "H3 endpoint with OnceGuard and database (first delivery)")]
    public async Task FirstDeliveryAsync()
    {
        var status = await _host.SendGuardedAsync(_host.NextWebhookId()).ConfigureAwait(false);
        ExpectNoContent(status);
    }

    [Benchmark(Description = "H3 endpoint with OnceGuard and database (duplicate)")]
    public async Task DuplicateDeliveryAsync()
    {
        var status = await _host.SendGuardedAsync("seed").ConfigureAwait(false);
        ExpectNoContent(status);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private static void ExpectNoContent(HttpStatusCode status)
    {
        if (status != HttpStatusCode.NoContent)
        {
            throw new InvalidOperationException($"Expected 204, got {(int)status}.");
        }
    }
}
