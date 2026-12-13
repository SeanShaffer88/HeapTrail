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

The executable harness returns nonzero on failure; it is run directly rather than by `dotnet test`. CI collects only the fixture it creates. Sampled input flags are handled from upstream metadata; a real sampled capture remains unavailable for testing (see the roadmap validation below, which measures large-heap throughput).

The collector warned that .NET 10 uses its lossy buffering fallback, so graph completeness is not assumed. The controlled fixture's target counts and delegate path matched expectations. The portable package pins runtime 10.0.13; development/CI also exercise the SDK's .NET 10 runtime.

## Desktop and package checks

The Windows UI is checked with the synthetic demo and the real fixture pair: import, type search/selection, root/incoming traversal, save/reopen investigation and HTML export. The portable package is built separately from the development output and its worker imports a real capture. Release notes report the completed checks and any exceptions.

The initial preview has not been tested on Windows ARM64/x86, .NET 7 or earlier, hostile-input corpora, multi-gigabyte heaps or a clean Windows VM. Input-size/node/edge bounds are safety rails, not performance guarantees. It is unsigned. There is no live process attachment, automated leak diagnosis, retained-size/dominator analysis or allocation profiling.

NuGet vulnerability metadata is checked for the restored dependency graph. A clean advisory check means no matching advisory was reported by those sources at that time; it does not prove the app or dependencies are vulnerability-free.

## Roadmap validation (2026-12-13)

Re-ran the coverage above for the three roadmap items on Windows x64, .NET SDK 10.0.302, dotnet-gcdump 10.0.750501 and an installed .NET 8 runtime. Every check below runs in CI on each change; the numbers are from those runs.

- **Same captures through both front ends.** The desktop importer and the command line read the same real baseline, growth and fixed captures: LeakedWindow **1 → 25 → 1**, CachedEntry **4 → 4 → 4** through both paths. Command-line comparisons assert growth → fixed = **−24** objects, baseline → fixed = **0**, cache count and byte deltas **0**, and the synthetic demo reports `synthetic` with its warning text.
- **Canceled imports produce clear results.** An injected cancellation and a live console signal (Ctrl+C with Ctrl+Break fallback) both end a comparison with exit code **130**, `Comparison canceled.` on standard error and **no JSON** on standard output. A reader interrupted by console cancellation (exit `0xC000013A`) is reported as cancellation rather than as a malformed file. Desktop cancellation still throws before any state changes and removes its temporary directory.
- **Malformed and invalid input produce clear results.** Garbage input fails `compare`, `instances` and `references` with exit **1**, `Could not import snapshot` on standard error and empty standard output. Invalid arguments exit **2** with usage guidance. The desktop importer surfaces the same reader-failure message.
- **Large real capture (fixture `large` mode).** The report shows **303,714 objects / 318,963,498 GC heap bytes**, including **300,005** `System.Byte[]` rows; the file stays below the 256 MiB input limit. Direct worker import: **0.4–0.5 s**, peak private memory **62.5 MiB**, normalized graph **8,855,185 bytes**. The command-line growth → large comparison takes **0.8–1.0 s** and asserts the `truncated` marker plus `sampled`/`warnings` (a sampled result must carry its warning). Normal fixture captures import in **~0.2 s** at **6–12 MiB** peak private memory with graphs of 155–168 KiB.
- **Graph-scale measurement.** A 200,000-node synthetic chain indexes in **under 0.2 s** at **19 MiB** managed memory (assert bound 512 MiB), covering path lookup and the incoming index at scale.
- **Older runtime captures.** A .NET 8 fixture process produces the same leak/fix pair; Microsoft's report agrees with the expected counts and the command-line comparison returns the +24 delta in **0.4 s**. CI installs the .NET 8 runtime and runs this with `--require-legacy`, so a missing runtime fails the build rather than skipping silently.
- **Sampled input.** No real sampled capture was available in this environment. Warning surfacing is covered by graph transport/report tests and by a conditional assertion: if the large capture reports sampling, its JSON must carry the warning. The live-signal check also runs as a best-effort step; on runners that cannot deliver console signals it reports an explicit skip while the deterministic cancellation check keeps gating.

**Limits were not changed**: 256 MiB input, 2 million nodes, 20 million references, 2 GiB / 3 minutes per import. The measurements above sit far below every bound (peak 62.5 MiB against the 2 GiB worker limit). Any future limit increase requires measurements on multi-gigabyte heaps first, per the roadmap.
