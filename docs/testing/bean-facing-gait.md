# Bean facing and waddle verification

Work branch: `codex/bean-facing-gait`, based on main `628fc07`.
The three already approved visual commits (`0b2b8b4`, `5f8f14a`, `331a93e`)
are carried as separate cherry-picks because their model assets are absent from main.
The repair extends the existing BeanVisual and saved Bean prefab; model, mesh,
colors, GUIDs, actor roots, colliders, input, combat and protocol are preserved.
No new animation controller, dependency or hierarchy is introduced.

## Diagnosis and implementation

The face mesh is authored on +Z (eyes/pupils/smile have positive local Z).
Player/Bot attach it at 180 degrees. The old animation only tilted this rest pose,
so it never followed displacement. A native regression measured a 180-degree
facing error; a separate regression measured 0.1006m of shoulder drift because
the arms rotated around ellipsoid centers.

BeanVisual now follows observed XZ displacement with 0.18/0.08m/s start/stop
hysteresis and exponential shortest-path rotation. Stops retain heading.
Lean and stride travel use visual-facing coordinates. Left/right are the existing
builder's Arm0/Arm1/Foot0/Foot1 mapping, not an inferred unordered component list.
Virtual shoulder and hip pivots leave all file IDs and references intact. Feet
alternate smooth lifted swing and linear stance; same-side arms counter-swing.
The buffed left arm swings at 30 percent. The socket follows the hand displacement
and keeps legacy melee +Z, outside body yaw/sway. ShotMuzzle/camera/HP stay outside
the animated hierarchy. Distance, rather than held input, advances the gait.

Discontinuities clear phase/velocity/lean/squash while retaining valid heading.
Review found and regressions reproduced a 90-degree body reset flash and a
90-degree weapon reset flash. Both now retain their appropriate world headings.
Rest limb poses are captured once in Awake, never from an animated re-enable pose.

Real standalone QA additionally exposed replica legs staying in the airborne pose
on a flat floor. The disabled-controller probe returned false at its 0.19m reach;
a long probe measured 0.190000057m at rootY=1.08, bottom=-1, Environment mask=64.
The 8cm CharacterController skin gap put it exactly at a float/contact boundary.
Adding 1cm of decorative probe margin fixes that contact without changing physics.
The corrected grounded -> airborne -> skin-height regression failed at footY=-.71
before the fix, expected -.87; focused movement/visual/network gates then passed
56/56. Earlier characterization attempts spawned initially unsupported and did
not arm landing, so they passed without reproducing the real transition; retained
raw receipts distinguish those attempts from the actual failing regression.

## Verification receipts

Raw logs, XML, exit codes, exact Unity arguments and source SHA receipts remain in
the main checkout's ignored `TestResults/BeanFacing/` directories:

- `red-facing-gait`: 9 pass / 2 fail; facing 180 degrees, shoulder drift 0.1006m.
- `green-facing-gait`: 11/11 pass.
- `integration`: 54/54 pass, including eight actual keyboard directions through
  Command -> server motor -> separate owner replica, with matching displacement.
- `red-reset-heading`, `red-reset-socket`: each reproduces its 90-degree flash.
- `mutation-reset`: inverted reset actor guard fails the heading regression.
  The mutation was removed, and source bytes checked against the saved implementation.
- First full PlayMode run: 460 pass / 1 fail / 2 vendor skips. The new test's exact
  scale assertion had been placed after idle breathing resumed; it now checks the
  reset frame with the same exact assertion. That original failure is retained.
- Final PlayMode: 463 total, 461 passed, 0 failed, 2 pre-existing Windows input
  integration vendor skips; Unity exit 0. The unchanged CI XML policy passed with
  its 408 total / 406 project pass floors. No project test is skipped.
- After the real-game contact fix, final full PlayMode: 464 total, 462 passed,
  0 failed, the same 2 vendor skips, Unity exit 0 (`final-all-contact-native`).
- Native EditMode: 314/314 pass, Unity exit 0; unchanged 261 project pass floor passed.

Static gates passed: scaffold/metadata/GUIDs; 40 input assertions; 5484 layout
assertions; strict C#9 compilation of all seven project assemblies; 314 domain
tests; 55 XML-validator and 30 Windows-build-validator regression cases.

## Tuning

Edit Bean.prefab's existing BeanVisual component:

| Field | Value | Effect |
|---|---:|---|
| turnResponse | 28/s | Larger turns faster; exponential response independent of frame rate |
| strideLength | 1.5m | Distance per complete left/right cycle; smaller steps faster |
| footLift | 0.16m | Swing height; stance remains planted |
| armSwing | 48 degrees | Unarmed shoulder swing; buffed left arm uses 30 percent |
| walkSway / walkBounce | 7 degrees / 0.06m | Alternating body lean and bounce |

## Remaining acceptance limits

**Draft blocker:** lifecycle raycasts accept arbitrary XZ aim, but the current
network contract exposes no observer aim direction (only owner outcome feedback).
The visible buff stick is also present in those matches. Socket +Z tests certify
legacy melee only, not remote raycast weapon/aim agreement. This repair does not
invent aim state, add per-frame messages, change attack direction or duplicate LMB.
Fish remains the approved preview asset; no equipped-gun state exists in this baseline.

Existing limitations remain for unannounced teleports below 2.5m and remote
standing on another avatar with a disabled replica collider: no authoritative
teleport/grounded flag is available. Headless tests do not certify visual appeal;
real rendered game evidence and its exact coverage are listed below.

## Real Windows player evidence

Animation source commits: `0c769bd0461ddf3c8fe48dc43a86b0fc8a33ad93`
and contact correction `b5eb177` (source contents match that commit).
Unity 6000.6.8f1, Windows x64, Mono2x, strict build, normal graphics/windowed
960x640. Build succeeded: 0 errors, 15 Mirror/vendor analyzer warnings and no
project compiler warning; saved build/output validation passed.

The temporary, uncommitted QA driver queues held keyboard states into the real
PlayerInputHandler/Command pipeline and invokes existing lobby buttons. It does
not move gameplay transforms or grant damage/weapons. For background windows it
simulates application focus; this is scripted QA, not a human playtest.
Both independent processes connect through the actual KCP transport on loopback.
Capture reads the rendered game backbuffer after EndOfFrame, preserving timestamps,
and encodes H.264 at 15fps. These are real game frames, not headless/AI video.

| View | Video | Duration | Coverage |
|---|---|---:|---|
| Host | [MP4](evidence/bean-facing-host.mp4) | 21.27s | Eight directions, sharp reversals, circles, stop, jump/land, obstacle push; observes client |
| Independent client | [MP4](evidence/bean-facing-client.mp4) | 19.47s | Same movement sequence, actual pickup/E and J melee with stick, observes host |
| Offline | [MP4](evidence/bean-facing-offline.mp4) | 15.67s | Eight directions, circles/reversal, jump/land, pickup and buffed movement/melee |

Final network traces contain both netIds 3/4 in each process. At finish, both
local actors have zero XZ displacement, grounded=true and footY=-.8700. Client
keeps the actual collected weapon. Raw UTC pose/input/accepted server intent,
legacy probe result, long-probe distance and visual grounding/foot pose are in
`TestResults/BeanFacing/runtime-final/{host,client}/pose.csv`. The offline trace's
legacy local flag includes both non-network actors; do not aggregate them as one
player. Use its footage and native controller tests for offline acceptance.

Earlier real captures (`runtime/`, `runtime-diagnostics/`) retain the observed
air-leg failure and the raw .190000057m contact measurement. Do not present them
as passing final footage. The final videos show corrected contact, body heading
and the alternating gait; humor/appeal still benefits from human review.

Preserved QA executable: main checkout
`TestResults/BeanFacing/qa-player/SmallArena.exe` (runs normally without the opt-in
`--bean-survey` driver flag). EXE SHA256 is
`8060790b33cf3ca520e289bf961094e2ed5473c7fad5d6148d8489e96055d27b`;
QA SmallArena.Client.dll SHA256 is
`5254de99c920ae5a9985b97f2a46d939a570e4b2b4f7b2e9e1422fb80b83993d`.
The EXE is Unity's common launcher: use the managed DLL hash and source commit
to distinguish animation builds. QA source/metadata, generated settings and all
raw capture/build/TestResults files are excluded from the commit.
