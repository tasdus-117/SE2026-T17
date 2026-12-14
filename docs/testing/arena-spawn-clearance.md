# Arena spawn clearance regression

## Contract and fix

Every generated obstacle must stay outside the complete reserved player spawn **AABB**, including its corners. This is deliberately more conservative than checking penetration between two rounded capsules. Do not replace the existing layout assertions with a weaker capsule-only test.

`ArenaObstacles.CreateLayout(seed, surface, reservations)` already excludes padded obstacle footprints from authored spawn reservations and has bounded placement attempts (4096 per obstacle, throwing if no safe placement fits). Offline and multiplayer stage placement subsequently move players to random terrain-supported positions, using independent `System.Random` instances and bounded retries (offline 96 + 32 fallback candidates; multiplayer 96). Those moved positions must respect the same box clearance contract.

`ArenaObstacles.BlocksSpawnClearance` checks cached live generated colliders' **actual world-space bounds**. Unity accounts for collider shape, position, rotation and scale. Both `OfflineMatchCoordinator` and `ServerMatchLifecycleController` reject an intersecting candidate before their existing exact capsule/environment/actor query. The capsule query, floor raycast, layer masks, minimum player distance, retry bounds, input locks and authoritative ownership remain intact. Rebuilding a layout clears the collider cache; retired inactive colliders cannot block a new layout. No new physics synchronization calls, collider changes, wire fields or bot AI changes are required.

## Evidence and attribution

Baseline: `4223f60823508607a351c3867965e7b7a9d0f4d7`, Unity 6000.6.8f1, `-batchmode -nographics -job-worker-count 2`.

- Latest successful parent: `d4034123175e0020034aaf5b8c00cd41997f337d`, [CI run 49257454867](https://github.com/tasdus-117/SE2026-T17/actions/runs/49257454867).
- PR #98 does not modify obstacle generation, spawn selection or the failing assertion. The randomized offline placement path originated in PR #93 (`08980bb`), alongside an older AABB layout contract. This is a latent clearance mismatch, not a demonstrated PR #98 implementation regression.
- [Post-merge run 49281321713](https://github.com/tasdus-117/SE2026-T17/actions/runs/49281321713): original artifact `16750658201` fails the separate bot movement test (0.13225 m versus >0.3 m); rerun artifact `16758025056` fails `ArenaLayoutTests.Spawns_DoNotOverlapEachOtherOrArenaGeometry` at line 523, `Obstacle_Capsule`. Each attempt has 787 passed / 1 failed / 2 vendor skips.
- Rerun NUnit test seed is `237131507`. It is **not** the obstacle seed: production uses `Guid.NewGuid().GetHashCode()` for obstacles and separate `System.Random()` instances for runtime spawn sampling. Neither actual generation nor spawn RNG seed was recorded in these CI artifacts; the exact CI layout cannot be reconstructed from the NUnit seed.
- Local RED diagnostic, before implementation: 30 independently loaded arenas; 1 AABB intersection, 0 physical penetrations. Obstacle seed `-1618647131`, Bot 2 center `(5.37171, 0.99526, 0.49578)`, half-extents `(0.5, 1, 0.5)`; sphere center `(5.88851, 0.41509, 1.42202)`, uniform scale `1.07382`, half-extents `0.53691`. `ComputePenetration` is false. Deterministic sphere and capsule corner fixtures exercise the same missed clearance condition without depending on either RNG.
- Initialization: `ArenaObstacles.Awake` (-100) builds terrain and previews offline obstacles; `OnStartServer` generates the authoritative SyncList layout for networking. `RenderLayout` already synchronizes transforms. Offline coordinator initializes later, registers the four combatants and relocates them with terrain/capsule checks. The test's setup also synchronizes transforms. Extra delays/sync calls do not correct the geometric contract mismatch.

## Regression coverage and reproduction

New fixture: `Assets/_Project/Tests/PlayMode/ArenaSpawnClearanceTests.cs`.

- Rounded capsule/sphere corners that pass an exact capsule query still reject the reserved box.
- Box, sphere and capsule colliders after rotation and non-uniform scale; old-layout cache cleanup.
- Exhausted placement fails boundedly without returning an unsafe partial layout.
- Actual rendered layouts for deterministic obstacle seeds **0 through 99**, generated twice for repeatability, against every configured reservation and all live actor bounds.
- **30 independent scene initializations/reloads**, every actor and configured reservation checked against all actual generated colliders, with each real obstacle seed recorded in the test log.
- Existing `ArenaLayoutTests.HundredSeeds_RespectActualColliderReservations_AndVaryLayouts` also covers **0 through 999**; original spawn overlap assertions are preserved and now report actor, bounds and the actual obstacle seed.

Use the repository XML gate after running tests. Local artifacts/logs are under ignored `TestResults/SpawnOverlap/`; do not commit them or the validation project's generated assets. Full validation results are recorded below after execution.

## Recorded obstacle seeds

These are obstacle seeds observed in the named diagnostics/regressions, not NUnit seeds or seeds for the independent actor-placement RNG. Deterministic layout sweeps cover every integer 0..99 in the new fixture and 0..999 in the existing fixture.

- `red`: `-1103235746, -1618647131, 726391466, -485407347, -541735696, -1386473140, -1118068060, -1774838340, -1441481298, 314382012, 883868528, 1405169098, 1211277107, -2111987873, 977583243, -2072213290, 498326356, 1503763829, -138838689, 1171704533, 367329468, 1437798730, 494337376, 1878074915, 1218771294, -395936478, 1952317710, 1586397560, 1370267703, 1039618300`
- `red-exact`: `-1094063298, -230354713, -1919607421, 2007452458, 1145088622, 1724187061, -1638902914, 360989756, 1318927067, -109207766, 1065097813, 1760650739, 236589398, 1817964265`
- `targeted`: `1792629827, -1186244614, -1928287931, -503838579, 163506221, -1483483567, -151890998, -1483310767, -1518919450, -1769432135, 2076158638, 68147499, -526894693, -1382852191, 1440734719, -571979387, -1488009627, -12646495, 1882825786, 1610594100, -141134914, 568090587, -260730322, -1254904148, 475154347, 904855563, -1825309497, -2043808869, 1753587182, 2013839482`
- `playmode`: `1026680102, 1822700494, -1871210005, -382485613, -1328197071, 2010700035, 1425634681, 916673191, 375868644, 1769694722, -1237478075, 1206616570, 1107379103, -121583772, 815767752, -408369451, -118757603, 417985910, -338256050, 1849952458, -1581864425, 1200623304, -1381733536, -1896868876, -454848603, -1885873895, 988985069, 1783823579, 1166326394, -189349821`
- `repeat30`: `-502114763, 447918975, -2012487454, 1028901793, -976265092, -170896856, -987178927, -1332699221, -1247434387, -1210733093, -1730395672, -316109861, -516917149, -1158461239, -134193779, -511859307, -973198443, 1493860922, -1785690827, -453678240, 1228648207, 1217966340, -788249757, 639758475, 1127315082, -168114863, -549130410, -1213555353, 2082151515, -1094212793`

The exact unchanged assertion on historical main failed on repeat execution 14: `Bot / Obstacle_Capsule`, obstacle seed `1817964265`; actor bounds center `(1.01, 0.88, -2.38)`, extents `(0.50, 1.00, 0.50)`; obstacle center `(1.52, 1.29, -1.65)`, extents `(0.31, 1.43, 0.31)`. The fixed original method passes 30 executions (`-repeat 29`, `repeatIteration=29`, 30 distinct obstacle seeds). Unity XML reports this as one test method, not 30 different test cases.

## Local validation (fixed working tree)

| Command / coverage | Result |
| --- | --- |
| `tools/Compile-UnityAssemblies.ps1` | All 7 project assemblies plus Mirror / CompilerSymbols pass, warnings treated as errors |
| Full `-runTests -testPlatform EditMode -batchmode -nographics` | 522 passed, 0 failed, 0 skipped |
| Full `-runTests -testPlatform PlayMode -batchmode -nographics` | 798 total: 796 passed (794 project + 2 vendor), 0 failed/inconclusive, 2 permitted vendor skips |
| Focused coverage in full run | ArenaLayout 35/35; ArenaSpawnClearance 8/8; OfflineFiveIslandBot 14/14; ArenaWorldEnvironment 5/5 |
| Original failing method, `-repeat 29` | 30 independent setup/test/teardown executions, 30 distinct logged obstacle seeds, all pass; XML is 1 method with repeatIteration 29 |
| Deterministic sweeps | New fixture 0..99 (actual rendered colliders); existing ArenaLayout fixture 0..999; no overlap failures |
| `Verify-Scaffold.ps1` | PASS, 7 asmdefs / metadata / routing |
| `Verify-ArenaConfiguration.ps1` | PASS, physics layers/collision matrix/URP and compilation probe |
| `Verify-ArenaLayout.ps1 -SkipCompilation` | PASS, 9726 saved-layout assertions, scene/prefab/UI wiring |
| `Verify-Input.ps1 -SkipCompilation` | PASS, 54 saved-asset/adapter assertions |
| `Build-WindowsStandalone.ps1 -ProjectPath TestResults/TV11/ValidationProject` | PASS, Windows x64 Mono2x PE32+ / runtime / scenes / build report, Protocol 10; 0 errors, 15 Mirror analyzer warnings |
| XML gate | PASS for full EditMode, full PlayMode and repeat run; CI workflows/thresholds unchanged |
| `git diff --check` | PASS |

The earlier targeted run was **118/119**: all clearance/layout/network/environment regressions passed; the existing bot-movement assertion failed with 0.07763 m vs >0.3 m. This independent intermittent failure also appears in the original CI artifact. The subsequent complete PlayMode run passed all 14 bot tests. This PR does not change bot AI, soften its assertions, or claim to resolve that separate intermittent result.

Build/test artifacts are isolated under the ignored validation copy. No persistent user database was opened, reset or migrated. No scenes, prefabs, protocol contracts, authentication rules or CI thresholds are changed. The local Windows build uses the verified working tree before the fix commit; its manifest therefore records parent `4223f60`, while the PR CI builds the published revision. Linux Server / public WAN runtime acceptance was not performed by this task.
