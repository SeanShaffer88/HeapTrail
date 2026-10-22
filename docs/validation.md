# Preview validation

Validation date: 2026-10-22. Target: Windows x64, .NET SDK 10.0.302, .NET 10 x64 fixture, dotnet-gcdump 10.0.750501. This is a scoped engineering check, not a security audit or a broad performance benchmark.

## Automated coverage

- Growth/fix deltas and an unchanged synthetic cache.
- Cycles, shortest paths, root back-edges, unreachable cycles, long paths and shared references.
- Same-name types in separate modules, added/removed types and synthetic grouping nodes.
- Invalid references and sizes, cancellation, binary round-trip and truncated input.
- HTML escaping and independent export choices; investigation version/reference validation.
- Real baseline/growth/fixed snapshots: retained LeakedWindow count **1 → 25 → 1**, stable CachedEntry count **4 → 4 → 4**, delegate on a root path and incoming references present.
- Independent Microsoft `dotnet-gcdump report` counts agree with the fixture assertions.
- Malformed `.gcdump` reader fails without producing a usable graph.
- Desktop importer subprocess success/failure, cancellation and temporary-directory cleanup: four additional checks.

The executable harness returns nonzero on failure; it is run directly rather than by `dotnet test`. CI collects only the fixture it creates. Sampled input flags are handled from upstream metadata; a real sampled capture and large-heap throughput remain unvalidated.

The collector warned that .NET 10 uses its lossy buffering fallback, so graph completeness is not assumed. The controlled fixture's target counts and delegate path matched expectations. The portable package pins runtime 10.0.13; development/CI also exercise the SDK's .NET 10 runtime.

## Desktop and package checks

The Windows UI is checked with the synthetic demo and the real fixture pair: import, type search/selection, root/incoming traversal, save/reopen investigation and HTML export. The portable package is built separately from the development output and its worker imports a real capture. Release notes report the completed checks and any exceptions.

The initial preview has not been tested on Windows ARM64/x86, other .NET major runtimes, hostile-input corpora, multi-gigabyte heaps or a clean Windows VM. Input-size/node/edge bounds are safety rails, not performance guarantees. It is unsigned. There is no live process attachment, automated leak diagnosis, retained-size/dominator analysis or allocation profiling.

NuGet vulnerability metadata is checked for the restored dependency graph. A clean advisory check means no matching advisory was reported by those sources at that time; it does not prove the app or dependencies are vulnerability-free.
