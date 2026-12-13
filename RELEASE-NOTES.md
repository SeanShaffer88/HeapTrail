HeapTrail for .NET is a free, MIT-licensed Windows desktop workbench for .NET memory investigations.

Download the Windows x64 ZIP, extract the entire folder and launch **HeapTrail.exe**. The package includes .NET 10.0.13 and its third-party notices; no SDK or administrator installation is needed. Choose **Explore a demo** for a synthetic walkthrough. The preview is unsigned.

### What's new since preview 1
- **Cancellation always reads as cancellation.** Interrupting a snapshot import (Cancel button or Ctrl+C) now reports "Canceled. Previously loaded snapshots are unchanged." in the desktop app, and the command line exits with code 130 and `Comparison canceled.` on standard error — never a malformed-file error, even when the reader is killed by the console signal before the cancel flag flips. Previously loaded snapshots stay unchanged.
- **Partial-heap results are labeled on every surface.** When a capture is sampled, the reader's own warning now appears verbatim in the desktop capture note and in exported HTML reports; command-line JSON carries `sampled`, `warnings`/`warning` and truncated-result markers.
- **Validated end to end on real captures.** The desktop importer and the command line run the same known leak and fixed captures (retained objects 1 → 25 → 1, cache staying 4 → 4 → 4), covering growth → fixed and baseline → fixed comparisons, malformed input failing every command with a clear message, and invalid arguments exiting with usage guidance. A real 303,714-object / 318,963,498-byte capture imports in 0.4–0.5 s at 62.5 MiB peak reader memory; the growth comparison completes in about a second. Preview limits are unchanged: 256 MiB input, 2 million nodes, 20 million references, 2 GiB / 3 minutes per import.
- **.NET 8 captures are now supported.** The same leak/fix captures were collected from a .NET 8 process, verified against Microsoft's independent report and compared through the command line in CI; the supported-input list now covers .NET 10 and .NET 8 x64 captures.
- **New from source: a command line** with `compare`, `instances` and `references` subcommands emitting JSON, for scripts and AI agents. It is available from the repository and is not part of this download.

### Included
- Compare two .gcdump snapshots by type/module, object count and shallow bytes.
- Search and sort growth; inspect current instances, one shortest observed root path, and incoming/outgoing references.
- Save notes and SHA-256-verified snapshot references in an investigation file.
- Export standalone HTML with explicit choices for type names, notes and the selected path.
- Cancel isolated reader imports; no account, telemetry or cloud upload.

### Validation
- 17 graph/persistence/report checks, including a real event leak growing **1 → 25 → 1** after the fix and a cache staying **4 → 4 → 4**.
- 6 supervised desktop-importer checks: success on three captures, clear reader failure on malformed input, cancellation and temporary-file cleanup.
- The command-line integration suite on the same real captures: comparison and inspection, malformed and invalid inputs, deterministic and live console cancellation, large-capture import with partial-result markers, and the .NET 8 comparison — all enforced by [exact-source Windows CI](https://github.com/SeanShaffer88/HeapTrail/actions/workflows/ci.yml), which also re-runs the whole suite on the tagged commit before this release is published.
- Independent Microsoft dotnet-gcdump report counts agree with the imported graphs.
- Extracted self-contained GUI launched; its packaged worker imported a real capture and passed the graph assertions.

### Preview boundaries
Tested with .NET 10 and .NET 8 x64 captures on Windows. Growth is not proof of a leak; shallow bytes and graph paths are not retained-size/dominator calculations. No live attachment, allocation stacks, object-value inspection or native-heap analysis. Sampled or incomplete captures cannot establish full-heap truth. The collector warns of lossy buffering on .NET 10. ARM64, x86, .NET 7 and earlier runtimes and multi-gigabyte heaps have not been validated.

Limits: 256 MiB source file, 2 million nodes, 20 million edges, 3-minute/2-GiB reader supervision. These are rejection bounds, not large-heap performance guarantees. See the [README](https://github.com/SeanShaffer88/HeapTrail#readme) and [validation scope](https://github.com/SeanShaffer88/HeapTrail/blob/main/docs/validation.md).

SHA-256 checksums are provided beside the ZIP. The source is unrelated to the JVM/Android CLI with the same name.
