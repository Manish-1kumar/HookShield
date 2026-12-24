# Performance

These are measured results, not estimates. Publish the environment with every result, and do not compare numbers
across machines.

## Environment (measured 2026-12-24)

- **Workflow:** [`.github/workflows/benchmarks.yml`](https://github.com/Manish-1kumar/HookShield/blob/main/.github/workflows/benchmarks.yml),
  run `51654011634` on GitHub Actions.
- **Machine:** GitHub-hosted Linux runner, Intel Xeon 6975P-C 3.84 GHz, 4 logical / 2 physical cores, 15 GiB RAM,
  Ubuntu 26.04.
- **Runtime:** .NET SDK 10.0.405, .NET 10.0.16, RyuJIT x64, Release.
- **PostgreSQL:** 17.12 (Debian package, Linux), local service container on the same runner.
- **Driver version:** Npgsql 11.0.0.

The runner is shared and virtualized. Error columns are wide because the micro-benchmarks use `ShortRun` (1 launch,
3 warmups, 3 iterations) to keep the manual workflow short. Use the numbers for shape, not for precise capacity
planning.

## H1 and H2: Signing and verification (BenchmarkDotNet, ShortRun)

In memory, no database. The payload is repeated `a` characters. Verification runs on a valid signature.

| Benchmark | Payload | Mean | StdDev | Allocated |
|---|---:|---:|---:|---:|
| H1 sign | 1 KiB | 2.626 μs | 0.0019 μs | 2.07 KB |
| H2 verify (valid signature) | 1 KiB | 2.863 μs | 0.0071 μs | 2.05 KB |
| H1 sign | 16 KiB | 17.402 μs | 0.0865 μs | 2.07 KB |
| H2 verify (valid signature) | 16 KiB | 17.685 μs | 0.1431 μs | 2.05 KB |

Signing and verification cost about the same. The cost grows with the payload size because both hash the full text.
Allocations stay flat at about 2 KB per call.

## H3: Incoming endpoint (BenchmarkDotNet, ShortRun)

A real HTTP POST to a local ASP.NET Core host. The client, the server and PostgreSQL run on the same machine, so the
numbers include loopback HTTP, Kestrel, request parsing, signing in the client, signature verification and the
response. The handler is empty for the plain endpoint and inserts one business row for the guarded endpoint, in the
same transaction as the OnceGuard claim.

| Benchmark | Mean | StdDev | Allocated |
|---|---:|---:|---:|
| H3 endpoint without database (verify + handler) | 69.48 μs | 13.45 μs | 11.31 KB |
| H3 endpoint with OnceGuard and database (first delivery) | 807.05 μs | 39.30 μs | 19.07 KB |
| H3 endpoint with OnceGuard and database (duplicate) | 522.01 μs | 18.38 μs | 18.15 KB |

Most of the guarded path is the database round trips: connection open, transaction, the OnceGuard claim, the business
insert and the commit. A duplicate skips the business insert and the commit, so it is about 285 μs faster here. The
plain path shows the cost of signature verification and the endpoint itself without a database.

## H4: Endpoint throughput (16 workers, 30 s per run)

Concurrent HTTP POSTs from 16 client workers to the same local host and database.

| Workload | Requests/s | Completed | Other status |
|---|---:|---:|---:|
| Plain (no database) | 101,436 | 3,043,088 | 0 |
| OnceGuard, distinct webhook IDs (first deliveries) | 6,922 | 207,656 | 0 |
| OnceGuard, same webhook ID (duplicates) | 3,145 | 94,367 | 0 |

The distinct run commits one OnceGuard claim and one business row per request. The duplicate run serializes on the
same key row, so its throughput is lower. The plain run does not touch the database and shows the limit of the HTTP
client and host on this runner.

## Reproduce

Run the **Benchmarks** workflow manually in GitHub Actions
([`.github/workflows/benchmarks.yml`](https://github.com/Manish-1kumar/HookShield/blob/main/.github/workflows/benchmarks.yml)),
or run locally against a real PostgreSQL database:

```bash
export HOOKSHIELD_BENCH_POSTGRES="Host=localhost;Port=5432;Username=postgres;Password=postgres;Database=hookshield_bench"

dotnet run -c Release --project benchmarks/Leonix.HookShield.Benchmarks -- --filter '*' --exporters json markdown
dotnet run -c Release --project benchmarks/Leonix.HookShield.Benchmarks -- --throughput plain 30
dotnet run -c Release --project benchmarks/Leonix.HookShield.Benchmarks -- --throughput distinct 30
dotnet run -c Release --project benchmarks/Leonix.HookShield.Benchmarks -- --throughput duplicate 30
```

H1 and H2 do not need a database. H3 and H4 create a temporary schema and drop it when they finish. The benchmark
runs fail if a request does not return `204`, so a broken endpoint cannot produce a number.
