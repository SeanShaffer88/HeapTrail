# HeapTrail roadmap

[Preview download](https://github.com/SeanShaffer88/HeapTrail/releases/tag/v0.1.0-preview.1) · [Validation and limits](docs/validation.md)

The Windows x64 preview compares .NET heap snapshots and shows one path that keeps a selected object in memory. Growth alone does not prove a leak. The command line is available from source but is not in the preview download.

## Completed 2026-12-13

1. **The command line and desktop app run against the same known leak and fixed captures.** The integration run drives the desktop importer and the command line over the same real captures (LeakedWindow 1 → 25 → 1, CachedEntry 4 → 4 → 4), including growth → fixed and baseline → fixed comparisons and the synthetic demo. Canceled comparisons are verified both deterministically and with a live console signal (exit 130, `Comparison canceled.` on standard error, no partial JSON). Malformed input fails every command-line subcommand with a clear message and empty output, invalid arguments exit 2 with usage guidance, and the desktop importer reports a clear reader failure and removes its temporary files. A reader interrupted by console cancellation now reports cancellation instead of a malformed-file error.
2. **Large captures are measured and partial results are shown in every surface.** A real fixture capture of 303,714 objects / 318,963,498 heap bytes is collected, verified against Microsoft's independent report, imported (peak private memory 62.5 MiB, 0.4 s) and compared through the command line. A 200,000-node synthetic graph indexes in under 0.2 s at 19 MiB managed memory. Sampled input, its warning text and truncated result lists are surfaced in the command-line JSON, the desktop note and HTML reports. All preview limits (256 MiB input, 2 million nodes, 20 million references, 2 GiB / 3 minutes per import) are unchanged; the recorded measurements sit far below every bound, so no limit has been raised. Measurements: [validation](docs/validation.md).
3. **Older runtime captures are tested before joining the supported list.** The same leak and fixed captures are collected from a .NET 8 fixture process, checked against Microsoft's report and compared through the command line in CI, so .NET 8 x64 captures are now part of the supported input list in the README. .NET 7 and earlier are not yet validated.

## Next

1. Validate a real sampled capture when field use provides one; until then, sampled and truncated results must keep their warnings in every surface, and the harness must assert them on any sampled capture it receives.
2. Measure multi-gigabyte heaps and .NET 10 lossy-buffering effects before changing any import limit; add ARM64, x86 and .NET 7-or-older captures to the supported list only after the same checks pass.
3. Test on a clean Windows VM and against hostile-input corpora; keep sessions and reports free of snapshot paths, object addresses and field values.
