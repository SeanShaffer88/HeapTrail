# Technical post mortem & architectural decision record

**Subject:** Completing `ROADMAP.md` — parity, cancellation, large-heap and older-runtime validation
**Date:** 2026-12-13 · **Shipped in:** PR #2, squash-merged to `main` as `ca24b547` (2026-12-13T23:17:57Z)
**Blast radius:** test/integration/CI/docs plus three small product changes (importer cancellation mapping, CLI JSON markers, desktop sampled note). No changes to the graph model, worker transport, session format or packaging layout.

---

## 0. Outcome summary

| Roadmap item | Shipped evidence (all green in CI) |
|---|---|
| 1. CLI + desktop on the same leak/fixed captures; canceled & malformed imports clear | Desktop importer and CLI both read baseline/growth/fixed (LeakedWindow **1 → 25 → 1**, cache **4 → 4 → 4**); growth→fixed **−24**, baseline→fixed **0**; malformed fails all three CLI subcommands (exit 1, clear stderr, no JSON); invalid args exit 2; cancellation verified deterministically **and** via live console signal (exit 130, `Comparison canceled.`, no JSON); desktop cancel + temp cleanup verified |
| 2. Large heaps, partial-heap surfacing, measure before raising limits | Real capture **303,714 objects / 318,963,498 heap bytes** (300,005 `System.Byte[]`), worker import **62.5 MiB peak / 0.4–0.5 s**, CLI compare **0.8–1.0 s**; 200k-node synthetic graph **19 MiB managed / <0.2 s**; `sampled`/`warnings`/`truncated` surfaced in CLI JSON, desktop note and HTML reports; **all limits unchanged** with measurements recorded as the gate |
| 3. Older runtime captures before supported-list addition | .NET 8 fixture reproduces the leak/fix pair, verified against Microsoft's report, compared through the CLI (**0.4–0.6 s**); CI installs .NET 8 and runs with `--require-legacy`; README now lists .NET 10 **and .NET 8** |

**Process metrics:** 13 CI runs tracked to completion — 7 red, 6 green (final `main` run 2m25s green). Median green cycle ≈ 2m20s; red-to-red iteration ≈ 3–5 min end to end.

---

# Part A — Architectural decision records

### ADR-001 — Validate through the hosted Windows CI loop instead of a local toolchain

*Status: Accepted*

**Context.** The sandbox is Linux with no .NET SDK, and the outbound allowlist (`github.com`, `api.github.com`, `codeload.github.com`, npm, PyPI) blocks every .NET distribution channel. The product surfaces at issue (WPF importer, `dotnet-gcdump` collection, worker `.exe`, Windows console signals) are Windows-only anyway.

**Decision.** Every change is validated by pushing the session branch and driving the `windows-latest` workflow through PR #2, iterating on failure evidence until green.

**Alternatives considered.** (a) Install the SDK locally — impossible under the allowlist; (b) port tests to Linux-runnable equivalents — abandons exactly the surfaces the roadmap asks to validate; (c) ship without CI — unacceptable for claims about captures and limits.

**Consequences.** Feedback is 2–5 min per cycle, which forced an in-CI evidence channel (ADR-007) and evidence-gated documentation (ADR-008). C# changes could not be compiled locally, so each edit was reviewed line-by-line before push; the first compile of every C# change happened in CI (it passed on the first run in all cases — the failures were all in Python test oracles).

### ADR-002 — Two-layer cancellation testing: deterministic seam + best-effort live signal

*Status: Accepted*

**Context.** The roadmap requires canceled imports to "produce clear results". A live `Ctrl+C` from Python depends on Windows console-group semantics that vary by runner, and a race between signal delivery and worker exit could make a live-only test flaky in either direction.

**Decision.**
1. **Gating, deterministic layer:** the CLI honors `HEAPTRAIL_TEST_CANCEL=1` (cancels the token before the first import). `integration.py` asserts exit **130**, `Comparison canceled.` on stderr, empty stdout. Cross-machine, race-free, always runs.
2. **Best-effort live layer:** spawn `compare baseline large` with `CREATE_NEW_PROCESS_GROUP`, wait for the first reader progress line, send `Ctrl+C`, follow with `Ctrl+Break` 200 ms later, **drain stdout and stderr on dedicated threads**, then tri-state the outcome: exit 130 with no JSON → **PASS**; normal completion with JSON → explicit **SKIP** (runner did not honor the signal); still running after 90 s → `RuntimeError` carrying stderr/stdout excerpts.

**Alternatives considered.** Live-only (unreliable delivery, discovered empirically — see incidents 6–7); seam-only (leaves the `Console.CancelKeyPress` wiring untested); a hidden CLI flag (more visible argv surface than an env var).

**Consequences.** The cancel contract is gated deterministically; live delivery is verified on this runner (PASS once `Ctrl+B`reak was added — `Ctrl+C` alone was not honored); the SKIP path self-reports instead of silently passing. The seam is one line in production code with no effect unless the variable is set.

### ADR-003 — Treat `STATUS_CONTROL_C_EXIT` reader death as cancellation (product fix)

*Status: Accepted — shipped*

**Context.** The worker shares the supervisor's console. On `Ctrl+C` both processes receive the event; if the worker's exit is observed before the supervisor's cancel token flips, the importer reported *"The snapshot may be malformed or too large"* for what was actually a user cancellation — misleading on both CLI (exit 1) and desktop (error dialog).

**Decision.** `Importer` maps worker exit code `0xC000013A` (`-1073741510`, `STATUS_CONTROL_C_EXIT`) — and a canceled token at exit — to `OperationCanceledException`, which the CLI turns into exit 130 / `Comparison canceled.` and the desktop into "Canceled. Previously loaded snapshots are unchanged."

**Alternatives considered.** Keep `InvalidDataException` (wrong message for a common action); check only the token (still racy against the worker's own death).

**Consequences.** Cancellation reads as cancellation regardless of interleaving. The malformed path is untouched (the worker's own failures exit with code 1, not `0xC000013A`). This bug was found by *designing* the cancellation test, not by a failure report — the test's value preceded its first run.

### ADR-004 — Separate `HeapTrail.Fixtures.Net8` project instead of multi-targeting

*Status: Accepted*

**Context.** `Directory.Build.props` sets `<TargetFramework>net10.0</TargetFramework>` for every project. Multi-targeting the existing fixture would require clearing that property inside the project body (cross-targeting dispatch only engages when `TargetFramework` is empty) and hand-editing its lock file, which the solution build validates under `RestoreLockedMode=true` — the single riskiest place to be wrong, because a bad lock file fails CI at step 1 before any test runs.

**Decision.** A standalone `tests/HeapTrail.Fixtures.Net8` project: `TargetFramework=net8.0` in the body (overrides the props file), links the same `Program.cs`, carries a hand-written minimal `packages.lock.json` (`net8.0` + `net8.0/win-x64`, both empty — framework packs do not appear in lock files, consistent with every existing lock file). It is **excluded from `HeapTrail.slnx`**, so the locked-mode solution build never sees it; the integration script builds it in normal (non-locked) restore mode, and CI installs a .NET 8 runtime plus passes `--require-legacy` so the check cannot silently skip in CI.

**Alternatives considered.** Multi-target the existing fixture (puts the only green fixture path at risk); include the new project in the solution (same lock-file risk at step 1).

**Consequences.** Zero risk to the locked build; local runs without a .NET 8 runtime skip the legacy check with an explicit `SKIP` line while CI hard-fails without it. The trade-off: the legacy fixture is owned by the integration script rather than the solution — documented in the README prerequisites.

### ADR-005 — Large-heap fixture shape and tolerance strategy

*Status: Accepted*

**Context.** "Test real sampled captures and large heaps" — but upstream sampling triggers are undocumented, .NET 10 lossy buffering means exact totals cannot be assumed at scale, and CI has a RAM/time budget plus a 3-minute/2-GiB importer cap.

**Decision.** The fixture gains a `large` command: 300,000 × `byte[1024]` held in a static list (~304 MiB, ~300k nodes ≈ 15% of the 2M-node cap, well under the 256 MiB file limit). Assertions are **tolerant where upstream is lossy** (report regex requires ≥100k `System.Byte[]` rows; JSON requires ≥250k objects) and **exact where Microsoft's own report already demonstrated exactness** (the small captures' counts). The sampled outcome is conditional: *if* the capture reports sampling, its JSON must carry the warning — so either upstream behavior passes while the surfacing contract is enforced. Preview limits are explicitly unchanged.

**Alternatives considered.** Multi-gigabyte heap (RAM, importer caps, CI flake — belongs to the roadmap's *Next*); synthetic-only graphs (the roadmap says *real* capture); hard exact counts at 300k (invites red builds from lossy buffering).

**Consequences.** A real ~304 MiB capture exists as the measurement baseline for any future limit change. The lossy tolerance was not needed: Microsoft's report showed **exactly 300,005** `System.Byte[]` rows — lossy buffering did not materialize at this scale (one data point, not a guarantee at multi-GB).

### ADR-006 — Measurement protocol

*Status: Accepted*

**Decision.**
1. `run_measured()` wraps direct worker invocations: polls `GetProcessMemoryInfo` → `PeakPagefileUsage` (high-water private commit, the same quantity the 2 GiB importer cap uses) every 100 ms and prints `MEASURE worker <label>: elapsed_s / peak_private_mib / graph_bytes`. Sampling is wrapped in `try/except` — a measurement failure can never fail an import.
2. The test harness emits `MEASURE large-graph nodes=… elapsed_s=… managed_MiB=…` from `GC.GetTotalMemory(true)` **with `GC.KeepAlive(graph)` after the measurement** so the subject is still reachable during the forced collection.
3. CLI elapsed timings for the large and .NET 8 comparisons.

**Alternatives considered.** `psutil` (new dependency and lock-file churn for one counter — rejected); in-worker self-reporting (adds telemetry to the product for test purposes — rejected); ETW/perf counters (overkill).

**Consequences.** All numbers feed `docs/validation.md` and the annotations. Known precision limits: sub-second processes get ~4 spot samples (the high-water mark makes the *last* sample before exit ≈ true peak; one run reported `unknown` when the process exited between samples), and peak values vary run to run (6.1–13.4 MiB for the same baseline capture).

### ADR-007 — CI observability through annotations

*Status: Accepted*

**Context.** `gh run view --log` downloads from `results-receiver.actions.githubusercontent.com`, which is outside the sandbox allowlist — the first CI failure was completely opaque (`Process completed with exit code 1`).

**Decision.**
1. `sys.excepthook` in `integration.py`: full traceback + stdout/stderr tails go to the log (for humans with log access), and a `::error` annotation is emitted **leading with the exception and the failing line**, with the message bounded (~500 chars) and per-stream tails bounded (~400 chars) — large assert payloads must not bury the cause.
2. `note()` emits `::notice` lines for measurements and final outcomes; child-process `MEASURE` lines are re-emitted from `run()`.
3. The notice set is deliberately trimmed to ≤10 per step after observing GitHub's cap (one run produced exactly 10 notices + the runner's own deprecation warning and nothing after).

**Alternatives considered.** Workflow uploading log artifacts (artifact download host is also blocked); posting failures to the PR from the workflow (needs `pull-requests: write` plus plumbing); retrying blind (burns cycles).

**Consequences.** Every failure after ADR-007's first iteration was diagnosed from a single annotation without log access, and PASS/MEASURE evidence is machine-readable via `check-runs/{id}/annotations` — the numbers in this document came from there.

### ADR-008 — Evidence-gated documentation and unchanged limits

*Status: Accepted*

**Decision.** `ROADMAP.md`, `docs/validation.md` and README claims were written only after green runs carrying the corresponding notices. `.NET 8` joined the supported-input list only after its comparison passed with `--require-legacy` enforcing it in CI. Preview limits (256 MiB / 2M nodes / 20M edges / 2 GiB / 3 min) were left untouched, with the measurement table recorded as the explicit precondition for any future increase. Remaining gaps (real sampled capture, multi-gigabyte heaps, ARM64/x86, .NET ≤7, clean VM, hostile corpora) are listed under `Next` rather than glossed over.

**Consequences.** Every sentence in the docs is auditable against a CI run; no limit was raised, so no limit-raise justification is needed yet.

### ADR-009 — Additive CLI JSON evolution

*Status: Accepted*

**Decision.** `sampled` + `warnings` (compare) and `warning` (instances/references) were added without bumping `schema_version` — additive fields on an unreleased command whose consumers parse fields, not strict schemas. README's CLI section documents the markers.

**Alternatives considered.** Version bump (signals an incompatible change that did not occur); a separate `--json-v2` surface (premature).

**Consequences.** Existing assertions remained valid; partial-heap information is now uniform across all three subcommands.

---

# Part B — Post mortem

## 1. Incident timeline (7 red runs)

| # | Run | First observed failure | Root cause | Fix |
|---|-----|------------------------|-----------|-----|
| 1 | `49171072929` | Step exit 1, **no diagnostics** (annotation code not yet written) | Not directly observed; the two most plausible brittle oracles (unbounded type-row assumptions, brittle malformed-message check) were hardened in the same follow-up that added diagnostics | `sys.excepthook` → `::error` annotations (ADR-007) + hardened checks |
| 2 | `49171829432` | `len(rows) == 1` failed: `--filter CachedEntry` returned `CachedEntry` **and** `CachedEntry[]` | CLI `--filter` is a case-insensitive **substring** match over type + module; the oracle assumed the filter implies a unique type | Assert the exact type row instead of row count |
| 3 | `49172195367` | Exact-row lookup returned `None` | **Regression introduced by my own fix for #2**: compared the bare filter token `'LeakedWindow'` against the full name `'HeapTrail.Fixtures.LeakedWindow'` | Compare full type names; keep filters for selection only |
| 4 | `49172519465` | Large-report regex demanded six consecutive digits | Counts are **comma-grouped** (`300,005`); the format was inferred from small counts (25, 4) where separators never appear | Added a diagnostic excerpt of `Byte` rows to the assertion |
| 5 | `49172839063` | Same assert, now with the excerpt | Excerpt confirmed the real format: `Object Bytes | Count | Type` columns, comma grouping, and **size-bucket qualifiers** after type names (`System.Byte[] (Bytes > 1K)`) — the qualifier behavior `docs/architecture.md` already warns about | Regex `[\d,]+` + `\d{1,3}(?:,\d{3})+`, prefix match on the type |
| 6 | `49173187906` | `live.wait(timeout=180)` → `TimeoutExpired` | **Subprocess pipe deadlock**: the live test drained only stderr; the compare actually *completed* and blocked writing its ~30 KB JSON into an undrained pipe. Compounded by timing assumptions wrong by ~2 orders of magnitude (assumed imports take tens of seconds; measured total ≈ 1 s), so the signal raced completion | Drain **both** pipes on threads; tri-state outcomes; timeout path captures state before killing |
| 7 | `49174347349` | Annotation flooded by a JSON payload; failing line invisible | `assert rest == '', rest` put the full JSON in the message; annotation truncation kept only the **tail**, burying the traceback | Annotations now lead with exception + failing line, message bounded (ADR-007) |

Runs 8–12 (branch) and 13 (`main`) were green. Incidents 6–7 shared one root cause; incident 7's evidence (JSON sitting in stdout) is what proved it.

## 2. Grouped root causes

1. **Test oracles assumed formats/semantics instead of observing them** (runs 2–5): substring filters vs type identity, unqualified type names, comma-grouped counts, bucket-qualified display names. *Rule adopted:* assert on exact identities, and put the observed payload into failure messages so the first red run is also the diagnosis.
2. **Subprocess I/O discipline** (runs 6–7): one of two pipes left undrained. *Rule adopted:* every `Popen` with pipes gets a reader thread per stream before any `wait()`.
3. **Windows console-signal semantics** (ADR-002): `Ctrl+C` alone was not honored on the runner; `Ctrl+B`reak delivered; Python's `send_signal` reports success even when the signal is ignored. *Rule adopted:* outcome-based tri-state tests (PASS / explicit SKIP / diagnosed timeout) instead of assuming delivery.
4. **Measurement methodology:** `GC.GetTotalMemory(true)` after the subject's last use reported `0 MiB` (JIT liveness let the graph be collected). Fixed with `GC.KeepAlive` after the measurement. *Rule adopted:* measure while the subject is reachable; prefer high-water counters for short-lived processes.
5. **Observability constraints** (runs 1, 7, notice cap): blocked log host, ~10-annotation-per-step cap, truncation direction. *Rule adopted:* location-first bounded annotations; keep the notice set small and prioritized.
6. **Repo hygiene:** `py_compile` left `scripts/__pycache__/`, swept in by `git add -A` (removed + gitignored in the next commit).

## 3. What went well

- **Fast, honest CI loop.** 2–5 min cycles; after ADR-007 every red run was self-diagnosing from one annotation — no blind retries.
- **Test design found a real product bug** (ADR-003) before any run failed.
- **Isolation decisions paid off:** the .NET 8 project never touched the locked solution build; packaging smoke (`package.py`) stayed green through every cycle; no lock-file churn.
- **Tolerances held without being needed:** lossy buffering did not bite at 300k objects (report counts exact), and the conditional sampled assertion is ready for when sampling does appear.
- **Blast radius stayed small:** no graph-model, transport, session-format or packaging changes; the product deltas are three small, individually reviewable edits.

## 4. What didn't

- **First failure shipped blind** — instrumentation arrived only after the first red run; that cost one cycle and should be default practice for any script whose logs may be unreadable.
- **Two consecutive oracle bugs in one block** (runs 2→3): the fix for #2 introduced #3. Writing the oracle against the full observed row once would have collapsed both into one cycle.
- **Measured too late, not too little:** had the timing measurements (ADR-006) preceded the live-signal design (ADR-002), the signal race margin and the `Ctrl+C`-vs-`Ctrl+B`reak question would have been anticipated instead of discovered.
- **Annotation budget discovered by data loss:** evidence for one green run was silently truncated at the 10-notice cap.
- **Minor doc drift:** `docs/validation.md` records normal-capture peak as "6–12 MiB"; one run observed 13.4 MiB for baseline (sampling variance on a 0.3 s process). The range should read 6–13 MiB.

## 5. Measurements of record (final green run `49177519616`)

| Subject | Elapsed | Peak private / managed | Output graph |
|---|---|---|---|
| Worker import — baseline capture | 0.3 s | 13.4 MiB private (6.1–13.4 across runs) | 167,807 B |
| Worker import — growth capture | 0.2 s | 6.9 MiB private | 157,280 B |
| Worker import — fixed capture | 0.2 s | 6.9 MiB private (6.9–12.0 across runs) | 155,129 B |
| Worker import — **large** capture (303,714 objs / 318,963,498 B) | 0.5 s | **62.5 MiB private** | 8,855,185 B |
| Synthetic graph, 200,000 nodes | 0.1 s | 19 MiB managed (assert bound 512 MiB) | — |
| CLI `compare growth large` | 1.0 s | — | — |
| CLI `compare` on .NET 8 captures | 0.6 s | — | — |

Importer caps for reference: 2 GiB / 3 minutes — the largest observed peak is **3%** of the memory cap.

## 6. Action items

1. **Docs:** widen the normal-capture peak range in `docs/validation.md` to 6–13 MiB (or re-measure with a fixed sampling interval) — small.
2. **Roadmap `Next` (unchanged):** real sampled capture when field use provides one; multi-gigabyte heap measurement *before* any limit change; ARM64/x86/.NET ≤7 under the same checks; clean-VM and hostile-input corpus passes.
3. **Hygiene (optional):** record the two rules that paid for themselves — exact-identity assertions with observed payloads in messages, and one reader thread per subprocess pipe — in `CONTRIBUTING.md`.
4. **Observability (optional):** surface the live-signal SKIP state in the PR checks summary so an environment regression is visible without opening annotations.

---

*Generated after the merge of PR #2. Evidence for every claim is in CI run `49177519616` (branch) and `49177840671` (`main`) annotations, and in `docs/validation.md`.*
