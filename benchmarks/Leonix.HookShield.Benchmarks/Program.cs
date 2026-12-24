using BenchmarkDotNet.Running;
using Leonix.HookShield.Benchmarks;

// BenchmarkDotNet micro-benchmarks (H1 signing, H2 verification, H3 incoming endpoint), or the throughput
// harness (H4 concurrent endpoint requests):
//   dotnet run -c Release --project benchmarks/Leonix.HookShield.Benchmarks -- --filter '*'
//   dotnet run -c Release --project benchmarks/Leonix.HookShield.Benchmarks -- --throughput distinct 30
// The endpoint benchmarks need a PostgreSQL connection string in HOOKSHIELD_BENCH_POSTGRES.
if (args.Length > 0 && args[0] == "--throughput")
{
    return await ThroughputHarness.RunAsync(args[1..]);
}

BenchmarkSwitcher.FromAssembly(typeof(SigningBenchmarks).Assembly).Run(args);
return 0;
