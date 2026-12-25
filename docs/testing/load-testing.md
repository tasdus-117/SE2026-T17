# Small Arena reproducible local load suite

The directory workload and a short four-process Unity `SprintEnvironment` trial
have measured passing baselines below. The historic Go race check remains blocked;
full staged combat/soak and VPS/WAN acceptance remain open.

## Run from the repository root

Requires Windows, Go 1.23 or newer, and Windows PowerShell 5.1 or PowerShell 7.
There are no new dependencies. The load module is separate from
`services/room-directory`, so service tests never invoke a load test.

```powershell
# Unity-free self-tests: metrics, failure gates, reports, paths, telemetry parsing.
powershell -NoProfile -ExecutionPolicy Bypass -File tools/load/Test-LoadSuite.ps1

# Live directory: fresh local process, random management secret, temporary SQLite.
powershell -NoProfile -ExecutionPolicy Bypass -File tools/load/Invoke-DirectoryLoad.ps1 -Concurrency 48 -DurationSeconds 18

# Build the existing instrumented four-player binary (prerequisite).
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-FourPlayerHarness.ps1 -Commit HEAD

# Current staged LAN resource smoke, including sprint stamina and teardown.
powershell -NoProfile -ExecutionPolicy Bypass -File tools/load/Invoke-UnityLoad.ps1 -Rounds 1 -Scenario SprintEnvironment -TimeoutSeconds 180
```

Use `pwsh` in place of `powershell` for PowerShell 7. The runner uses the same engine
as its caller for the child harness. PowerShell 7 was not installed on the measured
machine; its runtime compatibility remains unverified. All scripts parse and run
their applicable checks in Windows PowerShell 5.1.

The direct Go entry point is:

```powershell
Push-Location tools/load
go test -count=1 ./...
go run . -root ../.. -concurrency 48 -duration 18s
Pop-Location
```

`-duration` must be at least 17 seconds, so the workload can check actual 15-second
room TTL expiry. Concurrency is bounded to 40..128. Longer duration extends the mixed
phase; it does not repeat the initial allocation/auth bursts. The workload is paced
at 100 ms per mixed worker and measures this profile, rather than maximum capacity.
Use a fresh run for each independent trial. An optional Go `-out` path must remain
beneath this checkout's `TestResults/Load/`.

## Workload and gates

The Go driver builds the unmodified directory executable and starts it on an ephemeral
`127.0.0.1` TCP port. It overrides inherited `AUTH_*` and `ROOM_DIRECTORY_*` variables,
uses the service's default hash budgets, and generates a fresh management secret and
account password in memory. SQLite lives in an owned temporary directory, removed
after the service exits. No response bodies, bearer credentials, tickets, or owner
keys are written to reports. HTTP proxy use is disabled for these loopback requests.

The driver creates exactly three real users through public auth routes. Production
throttling allows three registrations/IP/hour and five logins/IP/minute. It neither
changes those limits nor spoofs forwarded IPs. Two users are room owners and the
third exercises join-ticket issuance and consumption.

The phases are:

1. Register two empty pool rooms, a visible room, and a room that will become stale.
2. Launch 48 allocation requests across the two owners, sharing an idempotency key
   per owner. One management goroutine serializes heartbeat assignment discovery
   and ACKs. Each empty pool room sends `ownerPending=false` until its heartbeat
   observes `allocated=true`; subsequent polls retain `ownerPending=true` through
   ACK until owner ticket consumption. All responses must preserve each owner's
   room and generation, and no room may be assigned to two owners. The 48 responses represent **two unique
   allocations**, rather than 48 independent players/rooms.
3. Consume both owner tickets, publish ready occupancy, issue/consume a join ticket,
   and reject three ticket replays. Reject 48 invalid/stale allocation ACKs.
4. Observe 20 healthy code resolutions alongside listing, then send a 48-request
   code flood. The production bucket has 30 requests/IP/minute, so flood 429s are
   expected. Healthy success latency and all-status flood latency are kept separate.
5. Burst 48 auth logins and 48 over-budget registrations. Require observed auth
   throttling, rather than counting a missing limiter as success.
6. Run 48 mixed workers across room registration, heartbeat, listing, authenticated
   `/me`, and missing-room heartbeat traffic. Registrations use bounded, fixed IDs.
   Check that the untouched room's heartbeat returns 404 after real TTL expiry.
   The `/me` user retains its refresh credential in memory. One mutex serializes
   the expiry check, `POST /v1/auth/refresh`, and replacement of both credentials.
   With the service's 900-second access TTL, rotation happens on the first read
   at/after 600 seconds; shorter server TTLs refresh after two-thirds of their TTL.
   A failed or ambiguous refresh is never replayed and fails the trial, preventing
   accidental one-use refresh-token reuse and session revocation. Tokens and
   response bodies are excluded from errors, metrics, and reports.
7. Send a process-group-scoped CTRL_BREAK, wait for exit 0, rebind the TCP port, close
   local HTTP connections and remove the temporary DB directory. Forced termination
   or failed resource cleanup fails the run. Interrupts cancel requests and execute
   cleanup; an interrupted trial is a failed benchmark.

Each endpoint/phase reports nearest-rank p50/p95/p99/max in milliseconds, whole-run
requests/second, and disjoint 2xx, other 4xx, 429, 5xx and transport-error counts.
The JSON retains success-only distributions as well. Gates require:

- Healthy `GET /v1/rooms` and `GET /v1/rooms/code/{roomCode}` success p95 <= 500 ms,
  with nonempty success samples and the expected visible room identity.
- Every healthy allocation plus serialized ACK completes within 10,000 ms.
- Zero double allocations, unexpected statuses, 5xx and transport errors; at least
  40 overlapping HTTP operations; observed resolve and auth rate limiting.
- At least two process samples, clean exit, reusable port, and removed temporary DB.

Route labels `register`, `heartbeat`, `list`, `resolve`, `allocate`, `allocation-ack`,
`issue-ticket` and `consume` correspond to the existing `/v1/rooms/register`,
`/v1/rooms/{roomId}/heartbeat`, `/v1/rooms`, `/v1/rooms/code/{roomCode}`,
`/v1/rooms/allocate`, `/v1/rooms/{roomId}/allocation-ack`,
`/v1/rooms/{roomId}/tickets`, and `/v1/internal/tickets/consume` routes.
`auth-register`, `auth-login`, `auth-refresh` (when rotation is due) and `auth-me`
use the existing `/v1/auth/*` routes. Refresh requests use the same latency/status
report schema and gates; short runs normally perform no refresh.
Suffixes such as `-flood`, `-burst`, `stale-ack`, `stale-heartbeat` and
`expired-heartbeat` distinguish deliberate negative scenarios.

The targets come from [the load test plan](test-plan.md) and the directory/tick
measurement table in [M5 architecture](../architecture/m5-dedicated-server-cd.md).
There is no invented CPU/RAM limit: resource statistics are descriptive until a
candidate deployment budget and a longer soak have been measured.

The PR #150 P2 regression tests exercise unassigned/assigned heartbeats through an
HTTP fixture, including isolation between pool rooms. A fake clock drives three
refresh deadlines with 48 concurrent readers per batch, verifying single-use
credential rotation and successful `/me` requests. Additional cases check shorter
TTLs, suppression of refresh retries after uncertain failures, and absence of
credentials from raw request metrics and JSON/Markdown reports. These fast tests
do not claim a wall-clock 3,600-second soak.

After these P2 fixes, the 18-second, 48-worker live trial
`directory-20261225T195410.156271000` passed all ten gates at **491.00 req/s**
(18.137 seconds; peak 49 in flight). List p95 was **0.502 ms**, resolve p95
**0.499 ms**, and allocation + ACK max **21.107 ms**. Unexpected responses and
double allocations were both zero; service exit, port reuse and temporary DB
removal all passed. The scaffold check, all 87 harness regressions and the load
suite (31 PowerShell checks and nine top-level Go tests, including four new P2
tests) passed. This follow-up measurement used the modified working tree at
parent commit `278f53c`; its report includes the updated tooling fingerprints.

## Evidence and Unity measurements

Every load run writes under gitignored `TestResults/Load/`:

- `directory-<UTC timestamp>/directory.json`, `directory.md`, `requests.json`,
  `server.log`, and the exact `room-directory.exe`. JSON includes source fingerprints,
  the server binary hash, commit, Go version, all raw process samples, and gates.
- `unity-<GUID>/unity.json`, `unity.md`, `process-samples.json`, child-engine logs,
  and `harness/<run GUID>/` containing the existing harness's build identity, source
  archive, player logs, JSONL observations/commands and teardown summary.

The only existing-tool change is optional `-LoadEvidenceRoot` on
`tools/Invoke-FourPlayerHarness.ps1`. With no argument its output path and all default
behavior are preserved. When supplied, the path is restricted to a child of
`TestResults/Load/`. Existing harness regression checks and load-suite tests cover
the original default, relative/absolute opt-in paths and traversal rejection.
The existing build prerequisite still writes its validation copy and build log under
`TestResults/FourPlayerHarness/`; those are build artifacts, not load-run evidence.

The Unity wrapper launches the existing harness in a child PowerShell engine because
the harness calls `exit`. It samples only direct children of that PID with the exact
player executable and a role argument 0..3. PID/start-time identity fences CPU deltas.
Default sampling is 500 ms; WMI polling overhead is included. It records CPU model,
logical processors, physical RAM, OS, shell version, commit and binary SHA256.

CPU = delta process CPU seconds / delta wall seconds * 100: **100% means one logical
core**, so multi-threaded samples may exceed 100%. RAM uses WorkingSet and private
bytes, reported in **MiB** (1,048,576 bytes), with p50/p95/p99/max. The directory
uses Windows process counters every 200 ms; growth is final minus first WorkingSet,
including cold startup/auth hashing. Short-run growth alone is not a leak diagnosis.

Observer clock spread comes from the existing harness's same-session, same-phase
four-observer convergence checkpoints. Host `observed-0.jsonl` network-time deltas
within `InProgress` produce `HostSnapshotIntervalMS`: this is telemetry cadence and
can include skipped observations. It is **not** fixed-step simulation work duration.
The existing instrumentation emits 0.1-second snapshots and does not measure fixed-step
CPU work. Accordingly `TickWorkMS` is explicitly null, with a measurement explanation.
The architecture target p99 simulation work <80% of the fixed-step budget remains
unverified. No gameplay source or tick rate is changed to obtain a number.

Runtime error counts are matching exception/fatal/failure-marker **log lines**, not
exception instances. Cleanup requires the original harness's clean-shutdown/UDP
port oracle plus an independent check for surviving player PIDs. Missing build,
missing samples, failed harness, errors or failed cleanup cannot pass. Missing
measurements have Count=0 (null percentiles in Unity); they do not prove zero cost.

## Measured directory baseline — 26 December 2026, ICT

Feature branch `feat/load-tests` started clean at
`origin/main@78163625c2753b8fe831cfcd0020342d7b3ffc82`. Work was isolated in
`TestResults/Load/worktree` to preserve unrelated changes on the original branch.
The service source is that baseline; added tooling was uncommitted during measurement
and its per-file SHA256 fingerprints are in the report.

Machine: Intel Core Ultra 7 270K Plus, 24 logical processors;
33,794,551,808 bytes physical RAM; Windows 11 Pro 10.0.26300, 64-bit.
Executed with Go **1.27.4** windows/amd64 and Windows PowerShell **5.1.26100.10248**.
The module declares Go 1.23; a Go 1.23 runtime was not available for a separate trial.

Recorded run: `TestResults/Load/directory-20261225T193943.847500600/` relative to the
feature worktree. Start `2026-12-25T19:39:43Z`; duration **18.166 s**; **8,905 requests**;
**490.21 req/s**; 48 workers plus the serialized management worker; peak **49** HTTP
operations in flight. Server binary SHA256:
`c2e219c5ce6653cdeab7921a72a2e32cf8cf978f345168e17172a48eb6d2b655`.

All-status latency in ms (healthy rows below consist entirely of successes):

| Phase | n | p50 | p95 | p99 | max | 2xx | other 4xx | 429 | 5xx |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| register | 1,794 | 0.000 | 0.510 | 1.501 | 2.999 | 1,794 | 0 | 0 | 0 |
| heartbeat | 1,794 | 0.000 | 0.509 | 1.500 | 3.000 | 1,794 | 0 | 0 | 0 |
| list | 1,819 | 0.000 | 1.000 | 2.000 | 4.006 | 1,819 | 0 | 0 | 0 |
| resolve | 20 | 0.499 | 0.499 | 0.499 | 0.499 | 20 | 0 | 0 | 0 |
| allocate + ACK ready | 48 | 21.031 | 22.034 | 22.034 | 22.034 | 48 | 0 | 0 | 0 |
| allocation-ack | 2 | 0.000 | 0.502 | 0.502 | 0.502 | 2 | 0 | 0 | 0 |
| issue-ticket | 1 | 0.501 | 0.501 | 0.501 | 0.501 | 1 | 0 | 0 | 0 |
| consume + replay | 6 | 0.000 | 0.498 | 0.498 | 0.498 | 3 | 3 | 0 | 0 |
| auth-register | 3 | 17.000 | 18.503 | 18.503 | 18.503 | 3 | 0 | 0 | 0 |
| auth-login | 3 | 17.360 | 18.001 | 18.001 | 18.001 | 3 | 0 | 0 | 0 |
| auth-me | 1,611 | 0.000 | 1.000 | 1.522 | 3.492 | 1,611 | 0 | 0 | 0 |
| auth-burst | 48 | 0.500 | 1.001 | 21.020 | 21.020 | 2 | 0 | 46 | 0 |
| auth-register-flood | 48 | 0.500 | 1.003 | 1.003 | 1.003 | 0 | 0 | 48 | 0 |
| resolve-flood | 48 | 0.500 | 0.500 | 0.500 | 0.500 | 10 | 0 | 38 | 0 |
| stale-ack | 48 | 0.501 | 0.501 | 0.501 | 0.501 | 0 | 48 | 0 | 0 |
| missing-room heartbeat | 1,611 | 0.000 | 0.509 | 1.501 | 3.009 | 0 | 1,611 | 0 | 0 |
| expired-room heartbeat | 1 | 0.000 | 0.000 | 0.000 | 0.000 | 0 | 1 | 0 | 0 |

Zero-duration samples reflect the observed timer resolution; they are not a claim
that processing takes no time. Small cohorts such as two ACKs and one join ticket
are coverage checks, not robust tail estimates. Healthy resolve has only 20 samples
because the test deliberately preserves the real per-IP rate limit.

Totals: **132 expected 429s**, **0 5xx**, **0 transport errors**, **0 unexpected
responses**, **0 double allocations**. All ten report gates passed. Clean service
exit, TCP port reuse and temporary DB removal were all verified.

| Directory process resource | p50 | p95 | p99 / max |
|---|---:|---:|---:|
| CPU, % of one logical core | 0.00 | 46.78 | 140.51 |
| WorkingSet, MiB | 169.84 | 175.61 | 177.72 |
| Private bytes, MiB | 164.70 | 170.61 | 172.66 |

91 memory samples and 90 CPU deltas were collected. First WorkingSet 45.30 MiB,
last 177.72 MiB: **+132.42 MiB** across startup/auth and this short workload. No
post-idle GC/retention or multi-run leak conclusion is justified by this result.

## Historical PR #150 verification and blockers

| Command | Exit | Observed result |
|---|---:|---|
| `git diff --check` | 0 | No whitespace errors |
| `powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Scaffold.ps1 -SkipEditorCheck` | 0 | Seven assemblies, graph/scaffold and metadata checks passed |
| `powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-InvokeFourPlayerHarness.ps1` | 0 | 87 checks; native watchdog/owned-process isolation included |
| `go test ./...` in `services/room-directory` | 0 | All four test packages passed; identity has no tests |
| `go test -race ./...` in `services/room-directory` | 1 | cgo disabled; see second attempt below |
| `$env:CGO_ENABLED='1'; go test -race ./...` | 1 | No C compiler `gcc` on PATH |
| `powershell -NoProfile -ExecutionPolicy Bypass -File tools/load/Test-LoadSuite.ps1` | 0 | 31 PowerShell checks plus Go self-tests |
| `powershell -NoProfile -ExecutionPolicy Bypass -File tools/load/Invoke-DirectoryLoad.ps1` | 0 | Live measurements above; all gates passed |
| Existing Unity build command, two attempts | 1 / 1 | Source ZIP extraction failed before Editor startup |
| Unity wrapper, `-Rounds 1 -Scenario SprintEnvironment -TimeoutSeconds 180` | 1 | Failed report written; instrumented player absent; no match measured |

Race diagnostics, in order:

```text
go: -race requires cgo; enable cgo by setting CGO_ENABLED=1
# runtime/cgo
cgo: C compiler "gcc" not found: exec: "gcc": executable file not found in %PATH%
```

No compiler or external tool was installed. Race acceptance remains open until an
existing approved C toolchain is configured and `go test -race ./...` executes.

Unity 6000.6.8f1 exists at `C:/Program Files/Unity/Hub/Editor/6000.6.8f1/Editor`.
Both executions of the existing build command failed in Windows PowerShell's
`Expand-Archive` cleanup, at `Microsoft.PowerShell.Archive.psm1:421`. The second
attempt with normal filesystem access returned:

```text
Remove-Item : Cannot find path 'C:\Users\tasdus_117\Desktop\SE2026-T17\TestResults\Load\worktree\TestResults\FourPlayerHarness\Source-0af2922c78194b7fbeffbe268300c2b0\Assets\Mirror.meta' because it does not exist.
```

The root extraction failure is not diagnosed; no successful build or player was
produced. Work on this failure stopped after two attempts. A sandboxed wrapper
attempt also recorded WMI `Access denied`; with normal WMI access it recorded
the actual missing player. That failed evidence is at
`TestResults/Load/unity-796b2f49eca448fe9e1d90995ed5ca2b/` (an earlier report revision).
At that checkpoint there were no measured Unity CPU/RAM or clock-spread values.
The later passing resource trial is recorded below; fixed-step work remains unmeasured.

The extraction/build failures above were resolved by the later harness update.
Use the current build/run commands at the start of this document. The legacy
three-round combat, 180s timeout and reconnect-combat scripts are not five-stage
acceptance oracles and now fail explicitly on staged sessions instead of hanging
on obsolete weapon assumptions. Their independent regression assertions are retained.
`ThreeRounds -Rounds 3` was not run and is not claimed as supported by this trial.

These local unrendered processes share CPU, scheduler, memory and loopback. Neither
the Go run nor a future localhost harness pass measures rendered clients on four
PCs, WAN loss/jitter, TLS/reverse-proxy behavior, server physics work, bandwidth,
GC pauses, 30-minute soak stability, process restart recovery, or a full registry
with many independent authenticated owners. Those remain separate acceptance work.

## Source-derived protocol harness and live Unity baseline

Measured on 26 December 2026 ICT, on branch `fix/four-player-harness-v13` from merged
PR #150 at `origin/main@10567f7097d6cd4ac2ddbe1e354e2ffbabaf3979`. The feature
worktree is `TestResults/Load/harness-v13`. Gameplay and asset inputs come from that
commit; the opt-in instrumentation changes were uncommitted during the build and
are fingerprinted in `four-player-build.json` and archived with the run.

Build and run read `ReconnectProtocol.Version` from `ReconnectContracts.cs`; the
measured value is **13**. Build identity and every worker must agree with that
source value. Telemetry format is 3. No PowerShell wire-protocol version literal
or change to the production protocol constant is required.

The build exports a native Git tar archive into a short, owned temporary directory
and always cleans it. The previous extraction target for the longest Mirror entry
would be **281 characters** in this worktree. A temporary, ownership-checked
`SUBST` drive also shortens Unity's project/package paths; it is removed in
`finally`. Reimport through that drive repairs failed long-path import caches.
Build validation checks critical MonoScript component types and rejects missing
component script warnings, rather than accepting a structurally broken player.
The existing define, build environment opt-in and runtime CLI opt-in remain required.

Runtime uses the real Guest action, LAN host dialog and client Direct Connect
controls, followed by the production LAN challenge/admission flow. It does not
inject authenticated identities or disable auth guards. Fixtures remain on the
active island; world-weapon assertions independently enforce caps **0/8/6/6/10**
and per-stage weapon permissions. Preparation is checked at 10 seconds; short
sprint movement must spend the real 50-point stamina budget without exhaustion.

Build attempts: native tar resolved the PowerShell extraction error. The first
Unity import still failed on long `Library/PackageCache` paths (2 build errors).
The short-drive build succeeded but initially retained missing-script import
artifacts: the first live trial failed with three startup exceptions, including
`ServerLootRespawnController.OnEnable`, and cleanup passed. Reimporting source
assets through the short drive resolved those artifacts. The final build succeeded
with **0 errors, 15 compiler/analyzer warnings**, and no missing-component warnings.
No production script, scene, prefab, package or project setting was edited.

Final build identity:

- Source commit: `10567f7097d6cd4ac2ddbe1e354e2ffbabaf3979`
- Binary SHA256: `8060790b33cf3ca520e289bf961094e2ed5473c7fad5d6148d8489e96055d27b`
- Full build content SHA256: `61d93ee8af9c07abcaa3fe391081e0a1c427ec6203acc66b51b0aa0a16a82ca8`
- Tooling SHA256: `2bb96957f637f685bcea7467698332cc64088deffe850e34df825ee7468a9375`

The Mono player executable is a reusable launcher: the full content hash is needed
to distinguish managed assemblies/data as well as the executable itself.

Executed command:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/load/Invoke-UnityLoad.ps1 -Rounds 1 -Scenario SprintEnvironment -TimeoutSeconds 180
```

Report directory, relative to the feature worktree:
`TestResults/Load/unity-6edfd48f8bb54e51b9a07bd4ef3b6677/`.
The directory contains `unity.json`, `unity.md`, `process-samples.json`, child-engine
logs, and `harness/3815639aa00e483088b56c6448b62c53/summary.json` with player logs,
source archives, build identity, commands and observations.

Started `2026-12-25T20:37:38.9771882Z`; total wrapper duration **27.279 s**, including
preflight/startup and 10-second preparation. **1 Host + 3 independent Clients**,
Guest LAN, localhost KCP, batchmode/nographics, target 30 FPS, nominal resource
poll interval 500 ms. Hardware/OS are the same 24-logical-processor Intel Core Ultra
7 270K Plus / 33,794,551,808-byte RAM / Windows 11 Pro 10.0.26300 machine described
above. Windows PowerShell 5.1.26100.10248 and Unity 6000.6.8f1 were used.

Nearest-rank resource statistics below are **p50 / p95 / max**; CPU 100% means one
logical core, and memory is MiB. Samples cover startup, preparation, movement,
respawn and teardown, rather than a steady-state combat soak.

| Process | PID | Samples | CPU % | WorkingSet MiB | Private MiB |
|---|---:|---:|---|---|---|
| Host (role 0) | 24504 | 40 | 7.69 / 44.36 / 94.87 | 235.05 / 239.31 / 239.39 | 332.52 / 337.54 / 337.60 |
| Client 1 | 17244 | 38 | 7.49 / 34.52 / 96.44 | 236.48 / 240.73 / 240.87 | 333.88 / 336.38 / 336.86 |
| Client 2 | 32012 | 38 | 7.56 / 54.23 / 101.34 | 231.98 / 237.61 / 237.81 | 326.26 / 328.70 / 329.20 |
| Client 3 | 10372 | 38 | 7.83 / 51.74 / 103.71 | 235.04 / 239.07 / 239.70 | 327.24 / 329.98 / 330.29 |

Three four-observer convergence checkpoints produced clock-spread seconds
**p50 0.083334 / p95 0.100001 / p99 0.100001 / max 0.100001**.
Host observation cadence (59 intervals) was p50 **116.667 ms**, p95 **300.225 ms**,
max **1200.263 ms**. Harness observation gaps are included; these intervals are not
simulation work timings or evidence of a 1.2-second server tick.

Observed walk/sprint distances for 0.3s intent were **1.500 m / 2.400 m**;
sprint stamina changed **50 -> 44**. The gap fall produced one environmental death,
zero kill/damage credit and a healthy next life. Explicit client leave, continuing
host clock, host leave, scene/identity cleanup and all four exit codes were checked.
Final results: **Passed=True, ErrorCount=0, CleanupVerified=True**, all four workers
exited 0, no owned survivors and UDP port reusable.

Final executed verification for this worktree:

| Command | Exit | Observed result |
|---|---:|---|
| `git diff --check` | 0 | No whitespace errors |
| `tools/Verify-Scaffold.ps1 -SkipEditorCheck` | 0 | Seven-assembly graph, metadata and scaffold passed |
| `tools/Test-InvokeFourPlayerHarness.ps1` | 0 | 104 passed, 0 failed; protocol/stage/tar/drive checks included |
| `powershell -NoProfile -ExecutionPolicy Bypass -File tools/load/Test-LoadSuite.ps1` | 0 | 31 PowerShell checks plus all nine top-level Go tests passed |
| `powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-FourPlayerHarness.ps1 -Commit HEAD` | 0 | Final nested-worktree build: 0 errors, 15 warnings, 228,152,685 bytes |
| `powershell -NoProfile -ExecutionPolicy Bypass -File tools/load/Invoke-UnityLoad.ps1 -Rounds 1 -Scenario SprintEnvironment -TimeoutSeconds 180` | 0 | Four real processes; Passed=True; ErrorCount=0; CleanupVerified=True |

This is a first-island resource smoke, not a completed five-stage round
(`RoundsCompleted=0` is intentional for this scenario). The final-island cap is
covered by regression tests, not by this live first-island trial. Three complete
staged rounds, staged timeout/combat/reconnect scenarios, rendered clients,
multi-PC/WAN, 30-minute resource retention, bandwidth, GC pauses and fixed-step
simulation work remain unverified. `TickWorkMS` remains null. PowerShell 7 was
not installed and was not executed.
