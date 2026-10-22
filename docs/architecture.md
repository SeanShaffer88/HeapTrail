# Architecture and interpretation

The WPF process starts `HeapTrail.Worker.exe` with an input path and a unique temporary output path. The worker reads the immutable source with Microsoft's GCHeapDump reader, checks node/edge limits, normalizes type labels and module file names, and verifies that the source SHA-256 did not change during import. It writes a versioned binary graph. The UI validates that graph and builds its own indexes off the UI thread. On failure or cancellation, previously loaded snapshots remain available.

The worker boundary supports cancellation and limits the effect of parser crashes. It is **not an OS sandbox**: both processes run as the current user. Treat snapshots as sensitive, untrusted input. No application network, telemetry or crash-upload code is present. Temporary graphs are removed after import; abnormal machine/process termination can leave a directory under the user's temporary HeapTrail folder. `.htsession` files contain snapshot paths, hashes and notes, so they are not anonymized artifacts. Opening a session reads its referenced paths, including accessible network paths if the session names them. Review sessions from others before opening them.

## Graph model

Nodes have a local integer ID, observed shallow size, captured type, address and outgoing node IDs. The UI uses local IDs; it does not infer an object's identity in another capture from its address. The designated graph root and zero-address/zero-size grouping nodes are excluded from object statistics but retained in paths. Unknown or incomplete capture metadata is not repaired by inventing edges.

Type comparison uses exact, case-sensitive captured name plus module **file name**. This keeps same-name types from different modules separate, but does not distinguish every assembly version, load context or same-file-name assembly collision. Upstream may encode size buckets or other display qualifiers in type names; HeapTrail preserves those names. Differences after a rebuild can reflect naming changes rather than allocations.

An incoming-edge index uses compressed offset/source arrays. Breadth-first traversal from the root records one predecessor per reachable node. Path lookup follows these predecessors, so it terminates even when the source graph contains cycles. Shared children can have many incoming references; the chosen shortest path is one explanation of reachability, not an ownership tree. Traversal/indexing is O(nodes + edges); type comparison is based on aggregated type statistics. The UI scans for up to 200 instances in snapshot order.

We do not compute dominators or retained bytes. Captured edges do not supply the full reliable strong/weak/ephemeron semantics needed to interpret all retention cases. No root path is not proof that an object is collectible. Graph sampling metadata is preserved as a warning: counts and sizes are raw observations, not scaled estimates.

## Persistence and reports

Investigation JSON stores version, relative paths where possible, source hashes, notes, selected type/module and whether the session is a synthetic demo. A file-based session loads both captures and checks both hashes before replacing current state. Snapshots are never overwritten. Atomic session/report writes use a unique adjacent temporary file and rename.

HTML output escapes names and notes, uses no JavaScript or external resources, and includes only the selected report sections. Snapshot paths, object addresses and field values are not automatically included. Type/module names, root labels or manually written notes can themselves contain private information. The export dialog offers explicit choices rather than claiming complete anonymization.

## Components

- `HeapTrail.Core`: graph invariants, statistics, shortest paths, session and HTML serialization.
- `HeapTrail.Worker`: official reader adapter, bounds and source fingerprint.
- `HeapTrail.App`: WPF workflow and supervised subprocess import.
- `HeapTrail.Tests`: deterministic graph/persistence/report tests and real-capture assertions.
- `HeapTrail.Fixtures`: controlled event leak and fixed-size cache for collection tests.

The direct reader dependency is pinned to Microsoft.Diagnostics.Monitoring.EventPipe 10.0.746706 from Microsoft's public diagnostics feed. Its public graph-reader surface is useful here but is not a HeapTrail-controlled format contract. Updating it requires real-capture and malformed-input regression checks.
