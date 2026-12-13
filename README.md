# HeapTrail for .NET

**Follow the memory.** A free, open-source Windows desktop workbench for comparing .NET GC snapshots and investigating what keeps objects reachable.

**On this page:** [Start here](#get-started) · [Screenshots](#screenshots) · [Guide](#help-and-reference)

## Get started

[Download the Windows x64 preview](https://github.com/SeanShaffer88/HeapTrail/releases) · [How analysis works](docs/architecture.md) · [Validation and limits](docs/validation.md)

No account, subscription, cloud service, telemetry, or paid tier. MIT licensed.

## Screenshots

![HeapTrail memory snapshot comparison](docs/preview.png)

## Help and reference

<details>
<summary>Usage and troubleshooting</summary>

## Start here

Download the ZIP from Releases, extract the whole folder, and launch **HeapTrail.exe**. The portable Windows x64 package includes its .NET runtime. It does not need administrator privileges or installation. This early preview is unsigned.

Choose **Explore a demo** to learn the workflow without collecting a snapshot. The demo is explicitly labeled synthetic.

1. Open a baseline `.gcdump` and a current `.gcdump` collected after repeating a suspected action.
2. Search for a type, filter to growth, and sort count or byte deltas.
3. Select a type and a current instance. Follow a shortest observed path from GC roots, or inspect incoming and outgoing references. Double-click a reference to follow it; **Back** retraces your steps.
4. Record your hypothesis in Notes. Save an investigation to reopen the same pair, or export a local HTML report with the details you choose.
5. Apply a fix in your application and compare a fresh capture under similar conditions.

![HeapTrail's synthetic demonstration](docs/preview.png)

## What this preview does

- Compares object counts and **shallow bytes** by captured type name and module file name.
- Shows new, growing, decreasing, unchanged and absent types.
- Indexes reverse references and finds one shortest observed root path, including cycles and shared objects.
- Saves notes, selected type/module and SHA-256-verified references to the original snapshots in `.htsession` files. Keep the snapshots alongside your session; they are referenced, not embedded.
- Exports a standalone HTML report with separate choices for names, notes and the selected path. It adds no snapshot file paths, object addresses or field values. Included names and notes may still disclose private details.
- Reads snapshots in a separate, cancelable worker. Analysis and reports stay on your machine.

## Collecting snapshots

HeapTrail reads files; it does not attach to your process. Install [Microsoft's dotnet-gcdump tool](https://learn.microsoft.com/dotnet/core/diagnostics/dotnet-gcdump) using a supported .NET SDK:

```powershell
dotnet tool install --global dotnet-gcdump
dotnet-gcdump ps
dotnet-gcdump collect -p <process-id> -o baseline.gcdump
# Repeat the suspected action in your application.
dotnet-gcdump collect -p <process-id> -o current.gcdump
```

Collection triggers a full GC and can pause the target; use an appropriate development/test process. Warm up the application and keep workload and collection conditions comparable. An initialized cache, workload variation or GC timing can change the totals without a leak.

## Scope and limits

This is a **snapshot investigation preview**, not a complete profiler. Growth alone does not prove a leak. Root paths describe reachability in the captured graph, not exclusive retained size. Edge field names, reliable reference-strength classification, allocation call stacks, object field values and cross-snapshot object identity matching are not provided. Some upstream root labels contain static-field names; those are preserved as labels, not inferred edge metadata.

Only `.gcdump` input is supported; native heaps, crash dumps and Java/JavaScript snapshots are outside this release. The Windows x64 package was tested with .NET 10 and .NET 8 x64 captures. ARM64, x86, .NET 7 and earlier runtimes and multi-gigabyte heaps have not been validated. No compatibility claim is made for every file another tool calls `.gcdump`.

Preview bounds: 256 MiB input, 2 million graph nodes, 20 million edges; the desktop reader is stopped after 3 minutes or observed private memory above 2 GiB. These are rejection limits, not a promise that every graph within them will fit available memory. Measured import time and memory are recorded in [validation](docs/validation.md); no limit has been raised without them. The UI holds both indexed graphs. It shows the first 200 instances/references and up to 500 path nodes; reports show up to 5,000 type rows. Limits are disclosed in context. Sampled input is flagged and reported as raw graph observations, never silently extrapolated to a full heap.

## Open-source foundation

The reader uses [Microsoft.Diagnostics.Monitoring.EventPipe](https://github.com/dotnet/diagnostics), including its `GCHeapDump`/graph implementation, and transitively [TraceEvent/PerfView](https://github.com/microsoft/perfview). The desktop uses WPF and .NET. HeapTrail's comparison engine, reverse-reference index, UI and session/report workflow are original code.

[dotnet-dumpling](https://github.com/CoreyKaylor/dotnet-dumpling) and [dotnet-heapview](https://github.com/1hub/dotnet-heapview) informed the investigation of existing tools. Their source is not bundled or copied. See [third-party notices](THIRD-PARTY-NOTICES.md) for versions and provenance.

This project is unrelated to other software using the name HeapTrail, including the JVM/Android CLI. Use **HeapTrail for .NET** when referring to this project.

</details>

<details>
<summary>Build, tests and automation</summary>

## Build and test

Windows with the .NET 10 SDK (pinned in `global.json`); Python 3 is needed for the integration and packaging scripts. A .NET 8 runtime enables the older-runtime capture check.

```powershell
dotnet build HeapTrail.slnx -c Release -p:RestoreLockedMode=true
dotnet run --project tests/HeapTrail.Tests -c Release --no-build
dotnet run --project src/HeapTrail.App -c Release --no-build -- --demo

dotnet tool install dotnet-gcdump --tool-path artifacts/tools --version 10.0.750501
python scripts/integration.py --gcdump artifacts/tools/dotnet-gcdump.exe
python scripts/package.py
```

The integration script collects **only its own fixture process**. It verifies a static-event leak growing from 1 to 25 objects, returning to 1 after a fix, and a cache staying at 4 objects. It runs the same captures through the desktop importer and the command line, checks canceled and malformed imports, measures reader memory on a ~300 MB capture, and repeats the leak/fix check on a .NET 8 runtime (CI installs one; without it the script skips that check). It checks the reader against Microsoft's independent `dotnet-gcdump report` output. CI runs the same tests on Windows. See [validation](docs/validation.md) for the exact scope.

Packages are locked. `nuget.config` maps the Microsoft monitoring reader and diagnostics client to the official public `dotnet-tools` feed; other packages come from NuGet.org. First restore/publish requires network access. Running the app does not.

## Contributing

Bug reports with a minimal reproducer are welcome. Do not upload production heap snapshots or private reports to public issues. Prefer a small synthetic application that reproduces the graph. Keep parser changes covered by real captures and graph tests; preserve the distinction between observations and conclusions. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Command line for scripts and local AI (unreleased)

Build from source on Windows with the same .NET SDK and package sources as the
desktop:

```powershell
dotnet build src/HeapTrail.Cli -c Release -p:RestoreLockedMode=true
.\src\HeapTrail.Cli\bin\Release\net10.0\HeapTrail.Cli.exe demo --limit 5
.\src\HeapTrail.Cli\bin\Release\net10.0\HeapTrail.Cli.exe compare baseline.gcdump current.gcdump --limit 20 --filter ViewModel
```

The command uses the same separate snapshot reader and import limits as the
desktop. It prints one JSON object with capture totals, sampled-input warnings,
truncation markers, and type count and shallow-byte changes. Type and module names can reveal
application details; the result does not include snapshot paths, addresses,
or field values. Snapshot reader messages go to standard error. Exit codes:
0 success, 1 failed comparison, 2 invalid arguments, 130 canceled. The command
does not attach to any process or save/change files you provide.

Use `instances capture.gcdump --filter ViewModel --limit 20` to find object
IDs, then `references capture.gcdump --node 123 --limit 50` to see what points
to an object, what it points to, and one path from a root. IDs belong only to the
same capture. The totals indicate when a returned list or path is incomplete.
No object addresses or field values are included.

</details>
