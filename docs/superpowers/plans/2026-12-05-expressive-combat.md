# Expressive Combat Implementation Plan

> **For agentic workers:** Use executing-plans to implement task-by-task with test-first verification.

**Goal:** Implement the approved slapstick weapons, authoritative reactions and angel respawn.
**Architecture:** Extend current loadout, attack/impact events, CharacterController movement and BeanVisual. Preserve seven assemblies and current ownership/life/binding gates.
**Tech Stack:** Unity 6000.6.8f1, Mirror/KCP, Windows Mono, uGUI/TMP.
**Spec:** `docs/superpowers/specs/2026-12-05-expressive-combat-design.md`

## Global Constraints

- Preserve existing render-texture modification, UI, GUIDs, resource rules and CI floors.
- No new dependencies, inventory, animation framework or per-frame cosmetic messages.
- No push, merge, deployment, or force-closing Editors.
- Exact tuning and scope follow the approved spec.

## Review Focus

- Final-use consumption must not replace captured kind/damage/range with unarmed state.
- Delayed melee and flight impacts must reject stale life/binding/phase and protected targets.
- Host RPC and baseline restoration must not replay an accepted action twice.
- Offline bot displacement must collide and retain fall-death without changing round rules.
- Disable/replay/rematch must clear impulses, callbacks, facial transforms and pending contacts.

### Task 1: Identity and resources

Files: CombatBallistics.cs, OnlineCharacterState.cs, NetworkHealth.cs, CombatFeedback.cs,
ICombatPresentationSource.cs, ReconnectContracts.cs, ServerReconnectController.cs;
CombatBallisticsDomainTests.cs and presentation fixtures.

Produces: WeaponKind, CombatLoadout.Kind/Profile, WeaponProfile.For(kind),
CombatPickupKind.Broom=3; WeaponKind in participant and action state.

- [x] Add failing domain tests for distinct kind, exact ranges/cooldowns, resource consumption and broom transfer/deadline.
- [x] Run `tools/Run-DomainTests.ps1`, retain RED output.
- [x] Implement identity/profile selection and propagate through adapters and baselines; version 6.
- [x] Run domain suite and `tools/Compile-UnityAssemblies.ps1`; inspect failures without weakening checks.

### Task 2: Timing, displacement and protection

Files: NetworkCombat.cs, NetworkBallistics.cs, NetworkWeaponThrow.cs, CombatController.cs,
ServerCombatFlights.cs, OfflineCombatFlights.cs, NetworkHealth.cs, Health.cs,
ServerPlayerMovement.cs, PlayerController.cs, protocol interfaces and pure impulse helper.

Consumes Task 1 kind/profile. Produces one pending equipped melee per actor, original
server timestamps in baseline, trusted collision-aware impulse receivers, protection deadline.

- [x] Add failing domain impulse/boundary tests and native network/offline tests for contact delay, final use, hit/miss/protected/rejected, recoil acceptance and lifecycle cancellation.
- [x] Implement captured contact scheduling; separate acceptance from hit confirmation.
- [x] Apply accepted-damage direction and accepted-shot recoil through existing motors; add minimal offline bot motor.
- [x] Replicate existing protection deadline and offline start protection; preserve phase/input rules.
- [x] Run focused native suites, domain and compile checks; record RED/GREEN evidence.

### Task 3: Weapon models and animation

Files: CombatModels.cs, BeanVisual.cs, NetworkLootPresentation.cs, BeanVisualBuilder.cs,
saved visual/actor/loot prefabs and relevant builders.

Consumes kind and timestamped accepted events. Produces identical recognizable
slipper/broom/fish shapes across held/pickup/throw, per-kind motion and authoritative muzzle alignment.

- [x] Add native tests for model identity, muzzle rest position, attack phases, last-use visibility and deduplicated events.
- [x] Implement procedural geometry and deterministic authored phase curves; preserve host fixed-sample gait.
- [x] Ensure server path creates no render helpers; update existing assets in place.
- [x] Run focused presentation tests and compile checks.

### Task 4: Expressions and angel entrance

Files: BeanVisual.cs, health/presentation interfaces and builder-created face/effect children.

Consumes HP/life and absolute protection deadline. Produces death > respawn > hurt >
attack/recoil > locomotion > idle priority with full lifecycle restoration.

- [x] Add failing native tests for hurt only on HP decrease, death priority, restoration, expired events and protection timing.
- [x] Implement X eyes/tongue, flinch, visual-child descent, halo/landing and gentle pulses.
- [x] Run expression, network visual, replay/rematch and teardown suites.

### Task 5: Integration and evidence

Files: loot spawn controllers, CombatFeedbackPresenter.cs, saved assets/builders,
docs/protocol and docs/testing evidence manifest.

- [x] Verify all weapon kinds are obtainable under existing lease/cap/renewal rules; update HUD wording only.
- [x] Run scaffold/input/configuration/layout, strict seven-assembly compile, domain and full native EditMode/PlayMode suites; apply existing result validators.
- [x] Build Windows Mono and validate dedicated-server compilation.
- [x] Capture real offline and separate rendered host/client animation clips at ordinary/high FPS with source/build hashes.
- [x] Perform fresh whole-change review and fix concrete findings with regression tests.
- [x] Document actual receipts, protocol compatibility, clips and exact untested limitations.

## Progress ledger

- Inspection/design: complete; approved. Baseline main 90ddce2, remote verified.
- User file preserved: MenuCharacters.renderTexture SHA256 27A52B9AA99BA6DFA6501E10B83B5261A075C2CE8C9AC6603D60526D8A586680.
- Execution ruling: inline on a dedicated branch in requested checkout; do not create a second Unity import or copy the user change.
- Execution ruling: user authorized autonomous work after design checkpoint; this plan needs no further approval round.
- Task 1: domain RED 369 pass / 2 fail; GREEN 371 pass, later 375 with impulse checks. Seven-assembly strict compilation passes.
- Task 2: native timing/recoil RED 0/3, GREEN 3/3; offline final-use RED reproduces immediate damage, GREEN included in 7/7 focused run.
- Tasks 3/4: native geometry/hurt/angel RED 0/3, GREEN in focused 7/7 run. Assets migrated with existing GUIDs; bot motor collision RED retained, integration verification pending.
- Static gates: scaffold, input, arena configuration and domain passed after migration. User render-texture SHA256 unchanged.
- Full PlayMode attempt: batch runner stopped after seven minutes without log progress; no success claimed. Raw log saved as TestResults/expressive-playmode-stalled.log. Temporary per-test progress callback added for diagnosis; remove temporary test source before handoff.
- Review: one fresh whole-change review completed. Six concrete findings reproduced RED, fixed, then 33/33 focused native GREEN. Irregular impulse integration now consumes elapsed intervals once; disabled ingress, captured heading, action/impact order, phase cleanup and final-use pose are covered.
- Contact timing: native RED showed the slipper still 65 degrees from contact at the damage boundary. Curve corrected; regression passed in the full run.
- Offline regression: full run 582 total / 575 passed / 5 failed / 2 vendor skips exposed optional event invocation suppressing the resolver when no impact observer existed. Five existing damage assertions retained; bounded physics waits replace render-frame assumptions. Related projectile/throw no-observer regression also reproduced RED; resolution is now evaluated before optional notification. Focused GREEN 3/3.
- Input ruling: preserve existing online protection attack gate; incoming offline protection must not add an outgoing attack/throw lock. New native RED then GREEN verifies the scope correction.
- Reconnect: native active-protection/pending-broom baseline case passed; no protection or contact deadline extension, exact ACK gate preserved.
- Current final domain: 377 passed, 0 failed. Strict seven-assembly compilation, scaffold/input/configuration, 7,714 saved-layout assertions and five production UNITY_SERVER compilation checks passed. Final native suites/build/rendered evidence remain in progress.

- Task 5: complete. Final native PlayMode: 585 total, 583 passed, 0 failed, 2 existing vendor skips (581 project passed). Native EditMode: 401/401. Existing XML validators passed unchanged floors. Final cleanup static gates passed: 7 assemblies, 1,627 metadata pairs, 7,709 layout assertions; strict compile and five production UNITY_SERVER builds passed.
- Rendered evidence: real KCP loopback host/client and offline scripted scenario passed. Clips, event audit and file-hash manifests are under docs/testing/evidence/expressive-combat-20261206; observed medians approximately 60 and 232-234 render FPS. Captures sample up to 10 fps, encoded 15 fps.
- Production build: Windows x64 Mono2x, 0 errors/0 warnings, 114,307,278 bytes. QA/test-progress temporary sources, generated test scenes and Python cache removed; only no-content Unity settings changes restored. User render-texture hash unchanged.
- Final limitations: no Linux module/build/runtime or multi-machine LAN, no separately rendered reconnect capture, no human playtest. Native reconnect/protection/in-flight/ACK suites ran. At validation handoff there was no push, merge, commit, dependency or CI policy change. Detailed handoff: docs/testing/expressive-combat.md.
- PR publication: the user subsequently authorized committing, pushing and opening a new PR. Preserve the existing local render-texture edit outside the commit; retain capture-time manifests unchanged. Do not merge.
