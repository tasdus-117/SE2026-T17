# PR #93 integration with main / PR #94

## Git provenance and scope

- Branch: `feat/five-island-gameplay-and-offline-bots`.
- Original PR HEAD: `e818f353f2a16a13acebf31b520348a8a09e3ed3`.
- Fetched main: `356644b6d4c807c8d4bda63cc71a775928eea46c` (PR #94 merge).
- Common ancestor: `9b41173ec0607adaad5018a418435592b9f675ed`; original divergence: 3 ahead / 11 behind.
- Working tree was clean before switching. Backup: `backup/pr93-before-main-20261213-222338`.
- Integration uses `git merge --no-ff --no-commit origin/main`; no rebase, reset, replacement PR, force push or main mutation.
- Final commit and working-tree status are reported in the delivery message; this document cannot contain its own commit hash.

## Actual textual conflicts

All paths below are relative to `Assets/_Project/`, except where noted. Base/ours/theirs snapshots and the exact unmerged list were retained under ignored `TestResults/PR93Integration/` for local review.

| File | PR #93 / ours | main / theirs | Resolution and coverage |
|---|---|---|---|
| `Scripts/Client/UI/CombatFeedbackPresenter.cs` | Charge bar, hit-zone damage popup, offline sources | Weapon icons, finite-use labels without hardcoded prompts, geometric loadout | Keep both features on main layout/tokens. CombatPresentationTests, OfflineFiveIslandBotTests, PocketArenaUiTests. |
| `Scripts/Client/UI/MatchLifecycleHudView.cs` | Stage/preparation banners and offline/online state source | Text-only mm:ss clock, shadow, final-five-second warning | Preserve clock and add stage banner below it, populated from actual state. Native stage and HUD tests. |
| `Scripts/Client/UI/MatchResultHudView.cs` | Offline replay, shared ranking state, LeaveButton test seam | SA-UI result card and leader-aware navigation | Combine styling with shared result/ranking state; preserve callbacks and online return authority. Offline/menu/rematch tests. |
| `Scripts/Client/UI/NetworkHealthBarView.cs` | Damage flash | Geometric frame and synced low-HP palette | Flash restores the current HP-ratio color instead of stale initial color; retain subscription fencing. HUD tests. |
| `Scripts/Client/UI/PocketArenaStyle.cs` | Legacy palette plus new emphasis helper | Competitive SA-UI palette/components | Keep main palette; map new damage/emphasis semantics to Error/Accent and use existing typography. No second design system. |
| `Tests/PlayMode/NetworkMovementTests.cs` | Stage-related v8 bump | Admission-related v8 bump/name | Assert the genuinely combined v9 contract; preserve movement and protocol-rejection assertions. |

## Semantic integration

### Wire contract and admission

The independent v8 branches are incompatible: PR #93 adds `ShotIntent.AimY`, hit-zone/charge feedback, replicated stage state and reconnect `StageIndex`/`StageCount`; main v8 adds the leading owner-admission protocol prefix and defensive readers. The integrated **ReconnectProtocol.Version is 9**. RoomOwnerClaim remains **2** and Directory REST remains **5**.

Main's admission serializers, early protocol rejection, authenticated ticket consumption, verified identities, reservation release and reconnect fencing are retained. Tests reject v8 owner/joiner before consuming tickets or creating players, accept matching v9 peers, exercise raw canary/truncated payloads, and check exact valid reader boundaries. Baseline ACK still gates control. New coverage resumes during preparation after a transition, then during active play with increasing BindingGeneration. The original reconnect credential remains valid across bindings; there is no invented token-rotation event.

Build metadata reads the shared protocol constant; the local launcher reads the source constant and manifest. A real existing protocol-8 Windows artifact was rejected before service/database startup after the bump to 9. Client/server must be rebuilt together.

### Effective bindings and charge lifecycle

`ClientKeybindService` remains the persistence/conflict/reserved-key authority. Charged slipper throw now reads the effective **Throw** action, not hardcoded RMB. Default G can be held/released; a rebound action immediately replaces it. Existing LMB quick throw and non-slipper throw behavior remain. No charge duration, damage, speed, hit-zone or ranking tuning was changed.

Menu/focus/rebinding invalidation clears transient charge and requires neutral release. An owner/life/binding-fenced cancel command also clears server charge so a canceled hold cannot boost the next quick throw. Death, stage transitions, reconnect and teardown keep existing lifecycle cleanup. Targeted tests cover the effective binding, menu/rebind cancellation and no server-side charge carry-over.

### Gameplay, UI and persistence

- Five stages retained: 10s preparation each; unarmed / slippers / brooms / fish guns at 180s each; final all-weapons stage 300s.
- Offline 1 player + 3 bots, hit zones, stage weapon spawning and authoritative online flow retained.
- Ranking remains kills minus deaths, then kills, damage and slot as deterministic tie-breaks; offline reads shared standings.
- Main's icons, low-HP threshold, clock warning, result/lobby navigation, auth UI, Settings semantics and input persistence retained.
- Auth/backend/launcher files match fetched main; no credential, quota, SQLite persistence or directory authentication implementation was replaced.
- No existing user DB was read, reset or deleted. Runtime acceptance must use the explicit isolated `-DatabasePath` below.
- Existing scenes/prefabs/GUIDs retained; stage state is composed at runtime. Do not regenerate the gameplay scene using a legacy layout builder.

## Verification status

- Domain runner: **399 passed**, no failures/skips/inconclusive.
- Go: `go test -count=1 ./...` passed; JSON rerun recorded **57 top-level / 97 including subtests**, no failures/skips.
- Strict compilation, scaffold, physics/layers/URP and layout passed during integration. Native source counts and final gates are in the delivery report.
- Targeted PlayMode: **324/324 passed**, no failures/skips/inconclusive.
- Full EditMode: **508/508 passed**, no failures/skips/inconclusive.
- Full PlayMode: **737 total, 735 passed, 2 vendor skipped**, 733 project passes; no failed/inconclusive. XML gates used unchanged CI minimum floors (EditMode 261 project; PlayMode 408 total/406 project), with at most 2 vendor skips.
- Production Windows build and runtime checks: pending at report drafting; update before delivery.
- Additional Windows Go race check failed before test execution (`0xc0000139`) for all backend packages and a standalone arithmetic-only test. The race executable imports `WaitOnAddress`/`WakeByAddressAll`/`WakeByAddressSingle` from kernel32.dll; these exports were absent there and present in kernelbase.dll on this machine. Go 1.27.3 / GCC TDM64 9.2.0; no toolchain/PATH/system changes were made. This is an environment/runtime loader blocker, not a passing race gate; Linux CI must still verify `-race`.
- Artifacts are ignored under `TestResults/PR93Integration/`; generated builds/logs/DBs must never be staged.

## Live runtime acceptance and manual commands

Native Unity fixtures are not a substitute for live graphical multi-client verification. Do not claim live Offline/Online/LAN acceptance without actually exercising the built players. Use two distinct synthetic accounts; never place access/refresh/admission tokens in CLI arguments or files.

```powershell
# Explicit isolated DB; do not use -ResetDb on the user's persistent default database.
.\tools\Start-LocalOnlineStack.ps1 -ServerExe .\Builds\WindowsStandalone\SmallArena.exe -DatabasePath .\Temp\pr93-acceptance\private\auth.db
# Start two graphical client windows, then register/sign in through AuthMenu.
Start-Process .\Builds\WindowsStandalone\SmallArena.exe -ArgumentList '--directory-url http://127.0.0.1:18080 -screen-width 1280 -screen-height 720 -screen-fullscreen 0'
Start-Process .\Builds\WindowsStandalone\SmallArena.exe -ArgumentList '--directory-url http://127.0.0.1:18080 -screen-width 1280 -screen-height 720 -screen-fullscreen 0'
```

Offline: Guest -> Single Player; verify 3 bots, all five preparations/stages, charged/rebound throw, weapon spawning, HUD, ranking, replay/menu. Online: distinct accounts -> allocate/list/join (1/4 -> 2/4), Ready/Start, stages/charge, disconnect and resume in preparation/active, ranking/return-to-lobby. LAN: two Guests -> LAN host/discover/join/start, stages and clean disconnect. Record actual results separately.

Linux Dedicated Server Build Support (Mono) is not installed in the local Editor; Linux/UNITY_SERVER build/runtime acceptance is blocked by that module. Windows player headless dedicated mode must not be described as a Linux Server build. Public WAN/TLS/encrypted-gameplay/VPS acceptance remains outside this local integration.
