# Bean visuals — TV3 handoff

Agent-assisted implementation on `codex/tv3-bean-visuals`, based on
`89f2674fa993ff13e30fcd56cca46cec5333494c`. Separate from gameplay acceptance PR #44
and cooldown candidate PR #39. No human approval or rollout decision is implied.

## Assets and state

`Prefabs/Visuals/Bean.prefab`, `GoofyStick.prefab`, and `FishWaterToy.prefab` are saved
3D assets, with materials/meshes under `Assets/_Project/Art/Bean`.
Player/Bot contain a nested `VisualRoot`; gameplay root IDs, scale, collider,
network identity/transform, scripts, and `ShotMuzzle (0,.25,0)` remain unchanged.
Legacy actor renderers remain as disabled compatibility anchors.

The existing damage pickup shows the stick only after actual buff state arrives.
There is no selected-gun state in this baseline: the fish is a prefab/preview only.
It does not introduce inventory, firing mode, muzzle changes, or attack animation.
`BeanVisual` reads replicated `NetworkHealth.SlotIndex` and actual combat/health;
offline actors read existing Domain interfaces. Animation observes actor pose and
only moves decorative children. No input collector or root motion is added.

| Slot | Material | Offline |
|---|---|---|
| 0 | Mint | Player |
| 1 | Peach | Bot |
| 2 | Cream | — |
| 3 | Lavender | — |

Edit the four material assets to change palette; renderers share references but
runtime code never changes their colors. Adjust the nested `VisualRoot` to fit
the existing capsule, never the gameplay root. Weapon prefab origins are grip
pivots; adjust `Bean/WeaponSocket` or the nested stick's local pose for the hand.
Keep `ShotMuzzle` unchanged. Details have no collider, Rigidbody, or NetworkIdentity.
Pickup bob/rotation changes its `VisualRoot`, not the collection anchor/collider.

Unity menu **Small Arena / Build Bean Visuals** creates missing assets and reuses
existing GUIDs/manual edits. **Open Bean Preview** shows front/side/back, four colors,
and both weapons; **Rebuild Bean Preview** explicitly replaces only the preview scene
layout. BeanPreview is not in production build settings.

## Verification and remaining owners

Raw local artifacts are ignored under `TestResults/BeanVisuals` in the visual
worktree; the first Unity screenshot is also under the main checkout's
`TestResults/BeanVisuals-QA/unity-preview.png`. These are real Unity captures, not concept art.

| Lane | Evidence/status | Next owner |
|---|---|---|
| G1 | Main baseline inspected; #42/#43 and #39 remain separate | TV1/TV2 resolve existing fixture/cooldown acceptance |
| V1 | Saved assets and Unity preview; repeat builder exit 0, 37 file hashes unchanged | TV3 |
| V2 | Native boundary/pickup/occlusion regressions; unchanged root/muzzle assertions retained | TV3 |
| V3 | Native offline 0/1 and Mirror 2/3 mapping; actual buff, death/respawn, disable/enable, shared-material isolation | TV3 |
| R1 | Focused PlayMode 192/192, Unity exit 0; XML policy gate passed | TV1/TV2 integrated four-process/rematch acceptance |
| Q1 | Unity preview captured; production-window survey pending | TV3; final integrated build must match R1/#27 |

Commands used: native launcher copied from the existing TV3 evidence runner;
`regression/playmode-args.txt` records the exact 13-class filter (prefab, visual,
camera, input/movement, pickup, combat/HUD, lifecycle and rematch).
`tools/Assert-UnityTestResults.ps1 -XmlPath TestResults/BeanVisuals/regression/playmode.xml -MinPassedCount 192 -MinProjectPassedCount 192`
passed with no skipped/inconclusive cases. `tools/Verify-ArenaLayout.ps1` passed
including strict C# 9 compilation; `tools/Verify-Scaffold.ps1 -SkipEditorCheck`
passed with 1553 metadata pairs. The latter is static validation, not a runtime test.

Mutation check inverted the buff comparison: the new network visual test failed
with `Expected False / actual True`, Unity exit 2 (`mutation/playmode.xml`). Restoring
the source produced 37/37 focused visual/arena passes, exit 0 (`restored/playmode.xml`).
Independent agent code review found no critical/important defect; this is not human approval.

Earlier red runs are retained: missing model (2 failures), missing pickup/occlusion
integration (2 failures), builder compile failure, and intermediate verifier failures.
Do not combine these counts or claim they passed. Four-process rendering, late
observer/rematch visuals and final 720/1080 input/focus survey require executable QA.
For #28 reuse the prepared novice sheet linked from PR #44; three real new players
must test the stable visual build. No novice observations have been collected.
