# HeapTrail roadmap

[Preview download](https://github.com/SeanShaffer88/HeapTrail/releases/tag/v0.1.0-preview.1) · [Validation and limits](docs/validation.md)

The Windows x64 preview compares .NET heap snapshots and shows one path that keeps a selected object in memory. Growth alone does not prove a leak. The command line is available from source but is not in the preview download.

## Next

1. Check the command line and desktop app against the same known leak and fixed captures. Verify that canceled and malformed imports produce clear results.
2. Test real sampled captures and large heaps. Show when results describe only part of a heap, and measure memory use before increasing any limit.
3. Test older runtime captures before adding them to the list of supported inputs.
