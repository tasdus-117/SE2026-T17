# Bean motion checklist

Approved: extend existing BeanVisual on codex/tv3-bean-visuals, baseline0b2b8b4.
Preserve existing settings changes, actor/gameplay roots, model/color/weapon state.

- [x] A: baseline build hash matched; enabled component and all four limb references exist.
  Actual game idle captured (ignored main TestResults/BeanMotion/before); bob is tiny.
  Original pivot-only limb rotation and per-frame delta.y threshold are inadequate.
- [x] B: regression RED then idle breathing/sway/blink and distance-driven blended waddle.
- [x] C: regression RED then support probe + pose smoothing/hysteresis, jump/fall/landing;
  death/result, lifecycle, teleport and disable reset all rest transforms/history.
- [ ] D: focused regressions/gates, fresh build, real game video and independent peers.
- [ ] Review, selective commit/draft PR, parameter guide and explicit QA limits.

Ruling: derive animation from observed pose and a local Environment support probe.
No replicated grounded flag exists; remote controllers are disabled. No server/protocol edits.
No hit/attack reaction without an existing reliable outcome event in this slice.

Evidence: B RED1failed -> GREEN6/6; C RED1failed/1passed -> GREEN8/8.
Focused integration110/110, exit0 and strict XML gate passed.
Mutation removing walk sway failed as expected (actual2.5deg vs required>4).
Restored run40/41 exposed cached missing prefab-field default0; binding diagnostic
failed at actual0. Explicit prefab values ->42/42pass, exit0. All failures retained.
Seven pre-existing settings retain their initial byte hashes; no settings staged.
