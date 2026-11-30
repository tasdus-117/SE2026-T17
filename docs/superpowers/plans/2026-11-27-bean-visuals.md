# Bean visuals implementation checklist

Goal/spec: approved bean character (bulging offset eyes, smile/tooth/cheeks/curl),
mint/peach/cream/lavender slots, fish water-toy and goofy stick; real Unity 3D assets.
Architecture: nested visual prefab beneath unchanged gameplay roots; Client-only
presentation reads NetworkHealth.SlotIndex/NetworkCombat and Domain IDamageSource.
Unity6000.6.8f1/URP/Mirror; no dependency, collider, authority, tuning or input changes.
User approved inline execution and intermediate decisions; no repeat design approval.

- [x] G1 read live issues/PRs: main89f2674, #42/#43 pending TV1/TV2, #39 separate.
- [x] Inspect reference and root/collider/renderer/pickup/camera/HP consumers.
- [x] V1 RED saved-prefab visual boundary test; run existing native launcher.
- [x] V1 Editor BeanVisualBuilder: reusable primitive meshes/materials/model and two weapon prefabs;
  stable asset paths/GUIDs, repeat build structural/identity check; front/side/back/four-color preview.
- [x] V2 nested VisualRoot in Player/Bot and pickup visual child; preserve root IDs,
  transforms, scripts and scene overrides. Keep legacy renderer as hidden compatibility anchor.
- [x] V3 mutation RED slot/material-isolation, buff/lifecycle and root-immobility tests; Client BeanVisual
  polls replicated slot/real damage, animates observed pose only. No attack animation.
- [x] PickupVisual uses authored child when present, hides it when legacy collected renderer disables.
- [x] Camera occlusion combines actor visual bounds for collider-disabled replicas; regression.
- [x] Update exact legacy primitive-only verifier/test assumptions with explicit decorative-only guards.
- [x] Focused native input/movement/pickup/lifecycle/HUD/visual regressions, scaffold/strict/layout gates.
- [ ] Build+identity, real-window QA at requested720/1080; four executable slot survey using existing harness.
- [ ] Review, selective commits, draft PR and TV1/TV2 handoff; novice #28 needs real people.

Ruling: buff pickup is the existing melee upgrade, so it displays the stick. There is no
selected-gun state: fish is authored/previewed, not an invented inventory or mode.
Ruling: face points toward gameplay camera (-Z) inside VisualRoot; root heading stays +Z.
Risks to check: offline prefab component removals; spawn/respawn slot arrival; renderer
material sharing; pickup anchor immobility; capsule-disabled camera and overhead health.
Raw evidence stays ignored TestResults/BeanVisuals; no gameplay acceptance closed here.

Evidence: regression192/192 exit0; mutation1 expected failure exit2; restored37/37 exit0.
Independent final agent review: no critical/important authored-code defects; not human approval.
