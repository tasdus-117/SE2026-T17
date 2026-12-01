# TV3 acceptance handoff — 27-Nov-2026

See the [01-Dec technical follow-up](#technical-follow-up--01-dec-2026) for the
fresh main candidate, local gates, same-player window measurements and three-round run.
The original dated evidence below remains historical.

**Partial/provisional; #26/#27/#28 remain open.** Agent-assisted work for
TV3 @tasdus-117. No human approval, merged candidate cooldown or gameplay rollout.
Baseline after fetch: main/origin main and existing acceptance branch all
`89f2674fa993ff13e30fcd56cca46cec5333494c`; clean at recovery. PR #13/#30
are merged. #39 stays separate. No applicable repository AGENTS.md was found
in the project search. Sources, commands and limits below belong to this date.

## Recovery → delivery

| Task | Existing local evidence | Completed in this session | Still required |
|---|---|---|---|
| #19 | 8-case JSON/helper/logs | Source/archive parity, all diagnostics/exits checked, fixture restoration verified; [report](tv3-scaffold-acceptance.md) | Delivery review before closure |
| PlayMode | Interrupted log, no XML/exit | Preserved old attempt; one new full run and current XML gate | #42/#43 stability/root-cause work belongs TV1/TV2; not resolved by one pass |
| #26 | build-attempt3, window720 log | Content hash and retrospective source parity; real UI Host/Join/Ready/Start, HP/clock, timeout/result/lobby survey | Complete device/visual matrix on agreed same build as #27 |
| #40 | Merged #13 | World axes/jump/revoke/restore source review, current-main native regression | Real held input and TV1/TV2 delayed-packet decision; human approval separate |
| #20/#24 | Merged contracts/oracle | Camera/aim/muzzle/layers/HUD/copy cross-check | Same-build final visible outcomes and owner confirmations |
| #41 | Current #39 head | Separate candidate source review and focused native tests | Real held-fire/lifecycle windows; reviewer/rollout decisions |
| #28 | Prepared novice sheet | [Published preparation sheet](tv3-novice-playtest.md) | Three actual novices after #26 basic survey is complete |
| #25/#27 | TV1 harness/oracle interfaces | Handoff of provisional source/build/gates and explicit limits | TV1 agrees integrated SHA/build and runs final topology; TV2 rules confirmation |

## Native recovery

Original `Run-Native.ps1`/args/PID/log were read. PID13156 was no longer a Unity
process; no Editor/player was running at recovery. Old log ends during the suite,
without completion, XML or exit receipt. **Cause of original termination remains
unknown**; logs alone cannot determine killed process/crash/interrupted runner.
No invented exit code or pass count. No retry-until-green.

After process inventory and successful exclusive-open check, stale copy-project
`Temp/UnityLockfile` was renamed to `UnityLockfile.preserved-20261127`. Reused
the existing runner in `Native-recovery`, changing only output/project paths:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/TV3-20261127/Native-recovery/Run-Native.ps1 -Phase PlayMode
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Assert-UnityTestResults.ps1 -XmlPath TestResults/TV3-20261127/Native-recovery/playmode.xml -MinPassedCount 431 -MinProjectPassedCount 429 -MaxVendorSkippedCount 2
```

Unity6000.6.8f1, 15:57:49–16:01:14 UTC, XML duration205.735s. Runner/Unity exit0;
gate exit0: **433 total, 431 pass (429 project +2 vendor), 2 vendor skip,
0 failed/inconclusive**. Skip reasons remain in XML; skips are not passes.
Main source parity rechecked after tests, allowing only CRLF/LF normalization.
This run does not prove #42 ten-run stability or resolve #43 clock race. No
assertion loosened, fixture/protocol/server rule modified or failure masked.
Full EditMode/strict/compiler/LAN/final #27 are not claimed for this handoff.

Raw ignored [XML](../../TestResults/TV3-20261127/Native-recovery/playmode.xml),
[log](../../TestResults/TV3-20261127/Native-recovery/playmode.log), args/PID/exit
and runner live alongside it. Original attempt remains in the parent directory.

## Build identity and real-window survey / #26

**Provisional build**, not an agreed integrated #27 build. Existing production
player: `TestResults/TV3-20261127/Scaffold/Builds/WindowsStandalone/SmallArena.exe`.
Read build-attempt3.log, builder/verifier, build-report.json and build/editor logs:
reported Succeeded, Windows x64 Mono2x, Unity6000.6.8f1, 0errors/15warnings,
113883520bytes, MainMenu0/Bootstrap1/Arena2. That log is historical output,
not a newly observed builder exit receipt. 15 warnings are vendor/build messages.

All 2917 tracked source/archive files currently match baseline Git objects after
line-ending normalization, including config/prefabs/input and the restored fixture.
However, there was **no pre-build manifest**, so this retrospective audit cannot
prove binary-to-source provenance. No old binary certifies a newer source.
203 player-directory files are SHA256-listed in ignored `identity-audit.json`.
Content identity (SHA256 of sorted JSON rows path/sha256/bytes, Python sort_keys):
`319e30a570e2b45d383834a6f7e0e35cd84f211d4d51591e0e48f0585097639c`.
Default M3 H10/D1/C1/R1.8, no harness instrumentation added. #39 absent.

Launched same directory twice, PIDs10256(host720) and21024(client1080), localhost
KCP/UDP7777. Command for each, replacing WxH/log name:

```text
SmallArena.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "<evidence>/visual-720-new.log"
SmallArena.exe -screen-fullscreen 0 -screen-width 1920 -screen-height 1080 -logFile "<evidence>/visual-1080-new.log"
```

Computer Use screenshots include window borders:720 capture1282×752;
1080 capture1920×1080. Thus requested1080 client area was **not independently
measured** (bordered capture is not proof of a1920×1080 render target). Final
resolution certification must measure actual client area. Artifacts remain local
ignored, hash-listed in `artifact-manifest.json`; they are not in a fresh clone.

| Case / expected | Actual | Raw artifact in TestResults/TV3-20261127 |
|---|---|---|
| MainMenu/Multiplayer/lobby readable; four slots and ownership | Observed at both requested sizes, no obvious clipping/overlap | 720-mainmenu.png,720-multiplayer.png,720-lobby.png,1080-mainmenu.png,1080-lobby.png |
| Host/Join → Ready → Start through normal UI | Observed two actual processes, no debug route | 720-start-transition.png; visual logs |
| HP10/10, Damage1 unarmed, clock runs; controls readable | Observed both; no damage taken during survey | 720-match.png,1080-match.png |
| Timeout all-zero tie → host rank1/client rank2, readable result | Client DEFEAT—Rank#2; rows Player1 rank1,Player2 rank2, K/D/damage0. Host result screenshot missed; NOT VERIFIED at720 | 1080-result.png |
| Automatic lobby return keeps slots, resets Ready | Observed host lobby ROOM2/4, both Not Ready | 720-returned-lobby.png |
| Countdown/FIGHT, HP loss, buff, Tab hold, kill feed, respawn, rematch reset | NOT VERIFIED in real windows | Require fresh exact-build captures/device operation |
| Focus/pause/resume, disable-enable, held movement/jump/fire across death/rematch; UI click cannot attack | NOT VERIFIED | Escape injection attempts had no visible pause; not enough to identify game vs injection cause |

Capture helper sometimes returned an occluding window or user-input/minimized
guard. Only inspected foreground captures above support visual observations;
files named720-pause*/1080-escape-attempt do **not** prove pause. Recovery failed
to provide a stable further input session. Current sky API exposes press_key,
not key-down/hold across transitions; do not replace device QA with native tests.
Only the two survey processes were stopped after matching PID/executable/log
command line; cleanup receipt `owned-player-cleanup.json`. No user process closed.

## Next actions and ownership

TV1 @xzviett: agree source/build for #27 with TV3, retain complete pre-build
source/config and player content manifests; run full gates and three rounds
through existing #25 harness. Supply exact same player directory to #26; resolve
#42/#43 with TV2 before final acceptance. New source/build requires affected UI
checks again. No final same-build agreement was present in the read issue threads.

TV3 + a real keyboard/mouse operator: finish every NOT VERIFIED row at actual
1280×720 and1920×1080 client areas, capture expected/actual per lifecycle phase,
then replay affected cases on the agreed #27 player. Investigate Escape with
hardware first; no production bug is asserted from injection failure alone.

TV1/TV2: answer delayed higher-sequence/current-life receipt semantics in #40;
TV2 confirms oracle/copy. Human reviewers submit their own approvals; maintainers
own #29 rollout. See [source review](tv3-source-review-20261127.md).

#28 is BLOCKED by incomplete basic #26 matrix and absence of three real novices.
Prepared sheet is ready; no observations, fabricated participants or unsupported
copy changes. Schedule P1/P2/P3 only after basic survey, record actual assistance
and outcomes, propose at most two small evidence-backed copy/display fixes.

## Technical follow-up — 01-Dec-2026

**PARTIAL / Draft handoff.** Candidate main after fetch:
`92f0e4a2e223c918bacc0fc9a1f433beea5680dd`, Unity6000.6.8f1, Windows x64 Mono,
Mirror/KCP, current M3 defaults. User requested this candidate for independent
technical work; **owner confirmation remains pending**, superseding an earlier
chat indication that a confirmation reference would follow. No human approval,
novice results, rollout decision or issue closure is supplied.

Worktree `.worktrees/tv3-acceptance-20261201`, branch
`codex/tv3-acceptance-20261201`. Original checkout stayed on main with its two
uncommitted ProjectSettings files. This follow-up changes documentation/evidence
only: no reproducible new TV3 runtime defect justified a production patch.

### Scope and reused deliveries

| Tracker / owner | Existing delivery checked | New evidence / remaining work |
|---|---|---|
| #26 / TV3 | #52 character presentation; #53 Hub/lobby and existing input/HUD | Measured both client areas and partial live view survey below; complete hardware/visual matrix still pending |
| #27 / TV1, TV3 visual support | #38 harness/XML gates and #45 test repairs | Fresh native suites, two builds and localhost3rounds; final owner acceptance/LAN/impairment pending |
| #20/#24 / TV2, TV3 view review | #30 `d34ecfa`, current contracts/oracle | [Source follow-up](tv3-source-review-20261127.md#source-follow-up--01-dec-2026); TV2 sampling rationale and required reviews pending |
| #40 / TV2, TV3 input review | #13 `1bc4e4a`; TV1 receipt-time clarification | Existing native movement/lifecycle tests pass; physical transition matrix pending, no protocol change |
| #41 / TV2, TV3 presentation review | Final #39 `2243451`, merge `b26326f` | Runtime parity with prior-reviewed cooldown source checked; current native shot/HUD/replica cases pass; held-fire device cases pending |
| #28 / TV3 | [Existing novice sheet](tv3-novice-playtest.md) | User will arrange participants; no observations received, pending basic #26 completion and three actual novices |

GitHub inventory contained no newer issue than #54. #18/#19/#25/#42/#43 are
closed. #13/#30/#38/#39/#44/#45/#48/#49/#52/#53 are merged. PR#50 rolled product
back; #51 reverted that rollback: `git diff --quiet b26326f 628fc07` exits0.
No duplicate implementation of room directory/code, Hub or character presentation.

### Fresh local verification and identity

Counts belong only to the candidate above; they do not combine historical runs.
Machine-readable [evidence receipt](evidence/tv3-20261201.json) includes native
XML hashes, relevant suites, skip reasons, builds, sampling and artifact hashes.
Raw logs/XML/full manifests are **local ignored artifacts**, not available in a
fresh clone; the receipt records their exact relative paths and SHA256 values.
Base for those paths is the worktree above.

| Check actually run | Result |
|---|---|
| Scaffold / Input / strict C#9 compilation | exit0;40input assertions;7project assemblies, project warnings as errors |
| Domain / native EditMode |329/329 each, no fail/skip/inconclusive; not summed as distinct coverage |
| Native PlayMode / unchanged XML gate |468discovered,466passed (464project+2vendor),2allowed vendor skips,0fail/inconclusive; Unity/gate exit0 |
| Configuration / layout |5321 /5932 assertions; exit0 |
| XML / Windows build validators |55/55 and30/30; exit0 |
| Harness regression |56/56 outside sandbox; exit0 |
| Production Windows build |exit0;0errors/15vendor warnings;114019269bytes |
| Instrumented Windows build |exit0;0errors/15vendor warnings;114034334bytes |

Commands: existing `Verify-Scaffold.ps1`, `Verify-Input.ps1`,
`Compile-UnityAssemblies.ps1`, `Run-DomainTests.ps1`, configuration/layout and
validator scripts; native `-batchmode -nographics -runTests -testPlatform
EditMode/PlayMode` with distinct XML/log/args/PID/exit receipts under
`TestResults/TV3-20261201/`. XML floors remain261project EditMode and
408total/406project PlayMode; no assertions/tolerances/skips were weakened.

Before import, `source-before.json` saved tracked source/config/tool hashes.
Harness exported the committed Assets/Packages/ProjectSettings archive; archive
hash, source manifest and tooling hashes were saved before its build.
`source-pre-build.json`/`source-post-build.json` record the production build.
Native import cleared URP Global Settings' runtime-settings list; the exact
import delta and after-native manifest are retained. Post-build comparison of
2934worktree files and2886exported product files matches committed source after
CRLF/LF normalization, audited before restoring generated worktree settings.
All six changed post-build setting/asset hashes equal the committed LF bytes;
the build regenerated the URP list. Native/pre-build URP still had the recorded
list-clear delta, so this is not unchanged-serialized-config certification of
the native run. Four generated instrumentation sources/metadata are
additional to the exported product tree and are not production changes.

| Player | Whole player identity |
|---|---|
| Instrumented, used for **both** this #26 survey and #27 run | `TestResults/H1/Builds/WindowsStandalone/SmallArena.exe`;204files including identity sidecar; all-files SHA256 `7537d2c5ea26bee12bf8c7721c65678fdd0b7db6e7736540dc17fad2ffa2d9e5` |
| Production, build validation only | `Builds/WindowsStandalone/SmallArena.exe`;203files; all-files SHA256 `a1cc61b9aa00d585f52db15a8abc2b41cc3e5f4ac524f76280fc76a428b3489b` |

All-files hash uses compact JSON, sorted keys, path-sorted Path/Bytes/SHA256
rows; full per-file manifests are retained. Existing harness content hash
`7c2b9232eb74b88dc92eb138a7b4cf1fe70b18b871fe3d77587918a5da44d459`
excludes only `four-player-build.json` by the existing helper's documented rule.
Production content hash by that helper:
`386d5f9c031aa90ba71c86ef58a8b4e21da4bb868bf613cf842e7897f42bba73`.

Initial failures remain separate: input/compile before Mirror import; sandbox
watchdog child exit1 instead of124; PowerShell Expand-Archive/long-path failures
while preparing the harness. After native import, compile passed; unchanged
watchdog regression passed outside sandbox. Invoking-shell tar extraction and
short validation path recovered preparation without repository-tool edits.
A sandbox-denied attempt to restore generated import settings changed no files;
the build manifests record actual settings. No Unity test failure/retry was hidden.

### #27 localhost run, same instrumented directory

```powershell
# Build wrapper only substitutes tar for failing Windows Expand-Archive;
# committed builder/tooling and their hashes remain unchanged.
./tools/Build-FourPlayerHarness.ps1 -Commit 92f0e4a2e223c918bacc0fc9a1f433beea5680dd -ValidationProject TestResults/H1
./tools/Invoke-FourPlayerHarness.ps1 -Player TestResults/H1/Builds/WindowsStandalone/SmallArena.exe -ExpectedCommit 92f0e4a2e223c918bacc0fc9a1f433beea5680dd -Rounds 3
```

Run `51f0c3c314bb4957abbdde6aee011091`:3/3rounds,367.7775s,12terminal-observer
literal accounting/rank checks; Ready/Start, damage/death/respawn/buff loss/loot,
result/lobby/new-session resets and client/host leave passed existing assertions.
Four independent processes, KCP localhost UDP54060; all exit0, cleanup true,
zero owned survivors, UDP reusable. Per-process logs/commands/streams and summary
are under `TestResults/FourPlayerHarness/Runs/<run>/`.

Max observed clock spread0.2000419s <=.75s. Nominal sampling is0.2s/5Hz, not
the oracle's still-stale0.1s claim. Measured max snapshot gaps per worker:
0.2890/2.1291/2.1486/2.1295s. Per [TV1 policy](https://github.com/tasdus-117/SE2026-T17/issues/24#issuecomment-7238963125),
**timing NOT VERIFIED** because gaps exceed.5s; convergence results remain
scoped to their assertions. Early cooldown/protection/deadline boundaries rely
on native tests, not these sampled frames. No new tolerance or retry was added.
The runner still labels oracle review `PENDING_TV2_ORACLE (#24)`.

Harness CLI sets background=true,30fps/vsync0 and injects movement/legacy melee
Commands plus placement fixtures. The visual processes below use the **same
player directory** without `--four-player-harness`: no fixture, movement override
or background/framerate override from that instrumentation. Neither route is
LAN across machines, impairment testing or complete physical-input acceptance.

### #26 live windows: expected / actual / artifact

Both visual processes use `-popupwindow -screen-fullscreen 0 -screen-width W
-screen-height H -logFile ...`. Read-only GetClientRect/GetDpiForWindow measured
PID28664/HWND1050106 at1280x720 and PID2796/HWND787978 at1920x1080, DPI96 each
(`client-area.json`). Thus1080client-area evidence supersedes the old requested-size
limitation for **this** player only. Borderless is the tested window configuration.

Artifacts below are relative to `TestResults/TV3-20261201/`; their hashes are in
the receipt. Observed screens are not a complete certification of every path.

| Expected | Actual | Artifact |
|---|---|---|
| MainMenu/Hub labels and room list readable at both sizes | Observed, no clipping/overlap of main information on these screens;4/4 In-Game row shown disabled | `720-mainmenu.png`, `720-hub-after-leave.png`, `1080-mainmenu.png`, `1080-hub.png` |
| Leave returns to Hub; Back returns MainMenu | Observed at720; polling-stop behavior additionally covered by native Hub test, not measured from UI alone | `720-hub-after-leave.png`, `720-mainmenu.png` |
| Same room code,2ready members; Copy confirms | Room5D5ZPL andReady observed on both; Copy showsCopied! at720 | `720-lobby-ready.png`, `1080-lobby-ready.png`, `720-copy-code.png` |
| Start displays loading, then HP/Damage/clock | Start/loading observed720; live HUD readable both; hostHP9/10 also observed in client peer bar, clientHP10/10, Damage1 | `720-loading.png`, `720-match-hp9.png`, `1080-match.png`, `1080-peer-hp9.png` |
| Complete Host/Join-code/Join-list/Ready input trace, errors and Copy clipboard contents | Setup input before some captures was not reliably attributable; only observed state above is claimed. Join errors/clipboard content not independently verified in live windows | Native Hub/code tests pass; real-window replay pending |
| Countdown, Tab hold, full feed/buff/death/respawn/result/rematch matrix at both sizes | NOT VERIFIED by this survey | Native suites/harness do not replace these captures |
| Held WASD/Space/LMB through focus/pause/death/disable/rematch; UI-click isolation; cursor/Tab | NOT VERIFIED with physical devices; user offered to test, no results received at handoff | Pending operator record |

Computer Use initially reported repeated user-input guards and occasionally
returned an occluding VSCode image. Those images were not saved as game evidence.
A fresh accessibility read plus foreground key action recovered some UI captures;
Escape injection did not establish pause. No game bug or input pass is inferred
from dropped/guarded automation. No arbitrary aim replication/novice/LAN claim.

Final acceptance remains pending #26's missing cases, TV1/TV2 baseline/oracle
confirmations and #28's three real participants. User explicitly requested a
Draft PR after technical checks pass, without waiting for those dependencies.
