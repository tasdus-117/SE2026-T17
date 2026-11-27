# Bean motion (TV3, agent assisted)

Extends the existing `BeanVisual` and saved prefab from `0b2b8b4`; no second
controller, model rebuild, gameplay/root/physics/input/protocol change.
Before capture is the actual Windows build with executable SHA256
`8060790b33cf3ca520e289bf961094e2ed5473c7fad5d6148d8489e96055d27b`.
Its component is enabled and skin/limb references are present. Runtime idle bob
was only a few pixels; limb rotation about ellipsoid centers made steps hard to see.
New motion parameters are explicitly serialized into Bean.prefab. During mutation
testing Unity's imported prefab retained a zero default from the mutated script
even after source restoration; a focused serialized-value test reproduced this.
Do not rely on C# field initializers alone for already-imported spawn prefabs.

Animation reads observed actor displacement, not local input. Idle has breathing,
sway and eye/pupil blink. Walking uses distance phase, damped velocity/blend,
alternating foot lift and opposite arm swing; no steps against an unmoving wall.
The weapon arm swings less, and the existing socket follows its local offset.
Jump/fall blend into stretched/tucked poses; landing squashes briefly and recovers.
Only the decorative root/limbs/eyes/socket are written, always from cached rest poses.
Camera, overhead health and authoritative ShotMuzzle remain outside this hierarchy.

Ground support reuses isGrounded only for an active CharacterController, otherwise
one local sphere cast against the existing Environment layer, plus45ms loss hysteresis.
Replica CharacterControllers need not be enabled.
An apex/packet plateau without floor support stays airborne. Death, terminal result,
disable, new session/life, frame gaps over250ms and pose jumps over2.5m reset history.
Initial spawn/teleport is not armed as a landing. No event subscriptions or per-frame
Find/GetComponents/material/mesh/coroutine allocations are added.

Limitation: no authoritative grounded/teleport bit is replicated. Moving platforms,
unannounced short teleports, or gaps beyond250ms would need additional integration;
they do not justify per-frame messages for this baseline. Hit/attack reactions are
omitted; animation does not claim a request hit or was accepted.
Remote standing on another avatar whose replica collider is disabled also lacks a
reliable support signal; TV1 would need to expose grounding to certify that case.

## Tuning

On the existing Bean prefab's BeanVisual component (or a deliberate prefab override):

| Field | Default | Meaning |
|---|---|---|
| idleSway / idleSeconds | 2.5 degrees / 2.6s | Idle lean and breathing/blink cycle |
| idleBreath | .015 | Relative body height change |
| strideLength | 1.5m | Distance per complete left/right cycle; smaller is quicker |
| walkSway / walkBounce | 7 degrees / .06m | Waddle lean and body bounce |
| landingSquash / landingSeconds | .10 / .22s | Height compression and recovery duration |

Feet are ellipsoids in the existing prefab. Their lowest transformed surface is
kept at or above the authored floor during grounded poses. Do not alter actor
scale/collider to tune animation. Weapon/color state still comes from existing
real health/damage/slot contracts; idle/locomotion stops on death/result.

## Evidence

Ignored artifacts: main checkout `TestResults/BeanMotion/before/idle-before.mp4`
and its raw timestamped frames; visual worktree `TestResults/BeanMotion/` contains
settings-before byte backups, native args/log/XML/exit receipts and later build/QA.
The baseline video is a real window capture at about6fps, not AI video.

Native RED: idle sway expected >1 degree, actual0; jump stretch expected true,
actualfalse. B GREEN6/6, C GREEN8/8, focused integration110/110, Unity exit0;
XML policy gate passed without skips/inconclusive. Counts are separate runs.
Mutation removing walk sway failed at2.5 degrees vs required>4. Restored40/41
exposed cached prefab parameters; binding diagnostic failed at actual0. After
explicit prefab configuration, binding/visual/arena/remote42/42 passed, exit0.
Layout/strict C#9 compile and static scaffold gate passed (1553 metadata pairs).
These checks do not certify visual appeal. Build/runtime survey still pending.

Real game survey on5f8f14a reproduced tucked air legs while standing on Bot support.
The first test did not reproduce the transition; the corrected Environment→jump→Bot
trace failed with footY=-.71 instead of-.87. The minimal fix reuses the enabled
controller's actual grounded value; disabled remote controllers retain the probe.
All original capture/failure artifacts are retained rather than relabeled as passing.
