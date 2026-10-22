# Third-party notices and provenance

HeapTrail's own code is MIT licensed; see LICENSE. Upstream projects retain their own copyrights and licenses. The release ZIP includes `licenses/`, upstream license/notice files, restored package nuspec metadata and `dependency-inventory.json` with the actual shipped package versions. Runtime license files and third-party notices are preserved as well.

| Component | Source/version | Use and license |
|---|---|---|
| Microsoft.Diagnostics.Monitoring.EventPipe | [dotnet/diagnostics](https://github.com/dotnet/diagnostics), 10.0.746706 | Direct GCHeapDump/graph reader; MIT |
| Microsoft.Diagnostics.Monitoring | Same repository/version | Transitive dependency; MIT |
| Microsoft.Diagnostics.NETCore.Client | Same repository, 0.2.746706 | Transitive diagnostics client; MIT; HeapTrail does not attach to a process |
| Microsoft.Diagnostics.Tracing.TraceEvent | [microsoft/perfview](https://github.com/microsoft/perfview), 3.1.23 | Transitive graph/serialization support and native helpers; MIT, with packaged third-party notices where supplied |
| Microsoft.Extensions.*, Microsoft.Bcl.AsyncInterfaces, System.* | [.NET libraries](https://github.com/dotnet/runtime); exact versions in lock files/inventory | Transitive framework support; MIT and upstream notices |
| .NET runtime and Windows Desktop/WPF | [dotnet/runtime](https://github.com/dotnet/runtime), [dotnet/wpf](https://github.com/dotnet/wpf) | Self-contained Windows x64 runtime; upstream licenses and third-party notices included in the package |

On 2026-10-22, the direct reader's NuGet metadata reported repository commit `a8e8b10f5f05acc3acad76a4fa5db0e1ebbb341c`, Microsoft authorship and MIT licensing. The package is restored from Microsoft's public `dotnet-tools` Azure DevOps feed. Package content hashes are locked. This check establishes package provenance and the tested integration scope; it does not constitute a security or license audit of every upstream file.

The common Microsoft/.NET MIT license is included in `licenses/dotnet-MIT.txt`. NuGet package metadata also identifies Microsoft Corporation copyright notices; these are retained with the release. Runtime components may carry additional third-party attribution in their own notices.

Existing alternatives evaluated as references, with **no source copied or bundled**:

- [CoreyKaylor/dotnet-dumpling](https://github.com/CoreyKaylor/dotnet-dumpling), inspected commit `e9ad7598879d9f80f2f7a4fc887fc0753b9806f4`, Apache-2.0.
- [1hub/dotnet-heapview](https://github.com/1hub/dotnet-heapview), inspected commit `06d803c2472e8285a50da4701ca9a6681e59852c`, MIT.

The test-only `dotnet-gcdump` tool (10.0.750501, Microsoft/.NET MIT) is installed separately for development and CI; it is not bundled with the desktop release.
