# Contributing

Build on Windows with the SDK in global.json. Run the solution build, executable test harness, real-capture integration and portable package smoke check before proposing changes to the reader, graph model or packaging. UI-only changes need the build and a visual/functional check of affected workflows.

Keep dependencies narrow and pinned. Record upstream licenses and provenance in THIRD-PARTY-NOTICES.md and update lock files. Do not copy code without its required attribution.

Never claim growth proves a leak or a shortest path computes retained size. Test cycles, shared references, unreachable nodes and cancellation whenever graph algorithms change. The worker transport is private; `.htsession` is versioned and must fail clearly on unsupported versions.

Use synthetic fixtures for reproducible reports. Snapshots, reports, credentials and local development paths must not be committed. A future dominator/retained-size workflow needs an explicit model for reference strengths and sampled captures before it is presented as reliable.
