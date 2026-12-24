using System.Diagnostics;
using System.Globalization;
using System.Net;

namespace Leonix.HookShield.Benchmarks;

/// <summary>
/// Throughput harness for concurrent incoming requests against the local ASP.NET Core host and a real PostgreSQL
/// database (reported as H4):
///   --throughput &lt;plain|distinct|duplicate&gt; &lt;seconds&gt;
/// plain      no database (verify and handler only)
/// distinct   OnceGuard bridge, every request has a new webhook ID (first-delivery path, commit)
/// duplicate  OnceGuard bridge, every request sends the same webhook ID (duplicate path)
/// </summary>
internal static class ThroughputHarness
{
    private const int Workers = 16;

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 1 || args[0] is not ("plain" or "distinct" or "duplicate"))
        {
            Console.Error.WriteLine("Usage: --throughput <plain|distinct|duplicate> [seconds]");
            return 2;
        }

        var mode = args[0];
        var seconds = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 30;

        await using var host = await BenchmarkHost.StartAsync().ConfigureAwait(false);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        long completed = 0;
        long errors = 0;
        var stopwatch = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, Workers).Select(_ => Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var status = mode switch
                    {
                        "plain" => await host.SendPlainAsync().ConfigureAwait(false),
                        "distinct" => await host.SendGuardedAsync(host.NextWebhookId()).ConfigureAwait(false),
                        _ => await host.SendGuardedAsync("seed").ConfigureAwait(false),
                    };

                    if (status == HttpStatusCode.NoContent)
                    {
                        Interlocked.Increment(ref completed);
                    }
                    else
                    {
                        Interlocked.Increment(ref errors);
                    }
                }
                catch (HttpRequestException) when (cts.IsCancellationRequested)
                {
                    // The time box ended and the client stopped a request in flight.
                    break;
                }
                catch (TaskCanceledException) when (cts.IsCancellationRequested)
                {
                    // The time box ended.
                    break;
                }
            }
        })).ToArray();

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The time box ended.
        }

        stopwatch.Stop();
        Console.WriteLine(
            $"H4 endpoint throughput ({mode}) on PostgreSQL: {Workers} workers, {stopwatch.Elapsed.TotalSeconds:F1} s");
        Console.WriteLine(
            $"  requests/s: {completed / stopwatch.Elapsed.TotalSeconds:F0}, completed: {completed}, other status: {errors}");
        return errors == 0 ? 0 : 1;
    }
}
