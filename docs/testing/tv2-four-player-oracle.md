# Four-player acceptance oracle — post-PR60 / PREP-03

> **12-Dec-2026 baseline notice:** PR #88/#90 are merged on main `9b41173`: gameplay reconnect is **7**, five organic islands/gap2.4m/12–15 obstacles and Shift Sprint are active alongside M5.4 Auth/Transport. Directory REST5 is independent. The dated v6 applicability notice and oracle/evidence below remain historical. Use [current source/QA/debt](arena-islands-sprint-baseline.md); rebuild matching Client/UNITY_SERVER and refresh harness expectations before claiming a new four-player acceptance run.

> **06-Dec-2026 applicability notice (TV2-006):** PREP-03's literals below predate
> expressive combat #68. Current reconnect is **v6**, equipped melee is slipper or
> broom with scheduled contact, and ranged is the fish gun. Do not use the old
> initial two-kind pool, immediate club timing, v5 labels or runner's old assertions
> as post-#68 acceptance. Refresh the runner and independent expectations together
> under [#24](https://github.com/tasdus-117/SE2026-T17/issues/24) (TV2 expectations,
> TV1 harness, TV3 visible outcomes), then rebuild matching binaries for #27/#26.
> [Expressive tuning](expressive-combat.md) and the [FR-204 contact matrix](tv2-006-results.md)
> govern the affected cases. The dated oracle and historical evidence below are
> preserved; this notice does not certify a new four-player run.

**Bản cập nhật để TV1/TV2/TV3 review, chưa human sign-off #24/#27.** Runtime M4 sau PR60, base cập nhật PREP-03 là `9149ab61f40265046e5d97b238e0de1b15a0e783` (PR62/PREP-02). Không ghi nhận một lượt nghiệm thu mới trong thay đổi tooling này. Oracle M3 ngày25/11/2026 được giữ nguyên trong phần Historical bên dưới, không dùng làm luật ranged hiện hành.

## 1. Identity, topology và scope

- **1 Host + 3 Client executable độc lập**, KCP localhost, **3 round hoàn tất liên tiếp**, rồi partial round thứ4 kiểm client Leave và Host Leave. MainMenu → MultiplayerHub → Host Room / Join Code, bốn slot, allReady → Start; không debug/bootstrap bypass.
- Build mặc định resolve **git HEAD** thành SHA40; `-SourceCommit` (alias của `-Commit`) và `-ExpectedCommit` cho phép pin rõ SHA. Không dùng SHA mặc định lịch sử. Product Assets/Packages/ProjectSettings được git archive từ SHA đã resolve, không lấy uncommitted runtime source.
- Cả4 process dùng một executable/data: sidecar kiểm SourceCommit, BinarySHA256, ContentSHA256, tooling hashes, telemetry version2/0.1s; build tooling manifest gồm oracle. Thay source/tool/oracle phải rebuild, không đổi sidecar để né kiểm tra. Source SHA không phải binary SHA256: phải ghi cả hai.
- Opt-in `SMALL_ARENA_FOUR_PLAYER_HARNESS` + CLI `--four-player-harness`; instrumentation chỉ chép vào validation project ignored. Fixture teleport trên host chỉ bố trí ca kiểm tra, không thay quyền damage/pickup/cooldown phía server. Aimed/throw/pickup vẫn đi qua Mirror Commands.
- Không thêm Phase3 job vào CI: GitHub Actions chỉ Phase1+Phase2. Kết quả localhost không chứng nhận Radmin/LAN nhiềuPC, NAT/Internet, impairment hoặc manual visual/input QA.

## 2. Expected values độc lập

Dùng literal/arithmetic dưới đây, không gọi production scoring/ranking để tính expected. Source chỉ xác định contract: [loadout](../../Assets/_Project/Scripts/Shared/Domain/CombatBallistics.cs), [loot](../../Assets/_Project/Scripts/Server/Combat/ServerLootRespawnController.cs), [flights](../../Assets/_Project/Scripts/Server/Combat/ServerCombatFlights.cs), [reconnect v5](../../Assets/_Project/Scripts/Shared/Protocol/ReconnectContracts.cs).

| ID | Tiền điều kiện / action | Expected server và mỗi observer sau convergence |
|---|---|---|
| P01 | Lobby bốn slot, Ready/Start | Host-only, ≥2/allReady; session mới, HP10, unarmed/ammo0/durability0, score/feed0, bindingReady; sealed spawn barrier rồi Countdown3 → InProgress180 |
| P02 | Ranged production, placement hợp lệ | Hai fresh weapon đầu là **Club (DamageBuff)** và **Gun (RangedWeapon)**; không Ammo item. Nếu chưa có chỗ an toàn thì retry0.5s, không spawn vào cover |
| P03 | E trong1.5m khi unarmed | Consume đúng netId, chỉ một owner; ClubD2/durability12 hoặc GunD1/ammo12. Không yêu cầu tổng loot về0 sau pickup |
| P04 | Đang giữ weapon, E weapon khác / Q legacy | Reject pickup, world item không mất; không weapon toggle/reload/reserve ammo. G→E→attack như PREP-02; neutral-release khi input bị revoke |
| P05 | Club:12 accepted misses/cover hoặc hits, cooldown1s | Mỗi lần mất1use; use cuối vẫn D2, sau đó unarmedD1/durability0. Rejected request không mất use/deadline. Script dùng12 misses, không cộng damage/kill |
| P06 | Gun:12 accepted shots | Mỗi lần mất1round kể cả miss/cover. D1, speed24m/s, range30m. HP chỉ đổi tại server swept impact; không client hit authority. Round cuối để gun rỗng còn equipped |
| P07 | Gun ammo0, fire | Không launch/HP/score/deadline mutation; vẫn equipped. G mới bỏ/ném weapon, không tự chuyển sang melee |
| P08 | Projectile/throw, cover gần hơn target | Cover chặn; projectile/throw journal ghi observer outcome. Không xuyên tường, không duplicate impact/score; target đời mới không bị flight đời cũ damage |
| P09 | G throw rồi E recovery | Throw contactD1 tối đa1lần; unarmed ngay sau throw. Khi settle không contact damage nữa. Pickup giữ original ammo/durability và max cooldown deadline; không refill |
| P10 | World weapon replenish | Mỗi fresh spawn sau hai initial cách spawn trước ít nhất configured30s; khi cap4 thì không thêm/xóa item để tạo chỗ. Count gồm non-bullet world weapons, kể cả dropped/flying throw; bullets không tính. Ranged không dùng timer30s từ carrier death |
| P11 | Carrier chết | Loadout reset unarmed/ammo0/durability0; không drop ở chân. Respawn3s HP10, LifeId mới, score giữ; protection1s chặn fire/damage, cho move. Melee-only lease30s là scope riêng, không áp cho P10 |
| P12 | Lethal hit | Actual damage clamp HP, kill/death một lần/life; self/environment không self-kill. Script first kill:1 projectile +1 throw +8 projectile =10actualdamage |
| P13 | Năm kills của Host | Host K5/D0/Damage50, victim K0/D5, idle players toàn0. KillsDESC→DeathsASC→DamageDESC→SlotASC; Host rank1/winner, VICTORY chỉ Host; Ended đóng input/respawn |
| P14 | Ended10s → Lobby / rematch | Giữ room/slots/connections, Ready=false; old actors/MatchState/loot/flights/feed/actions hết. Session round mới khác, HP10/unarmed/resource0/score0; lặp đủ3round |
| P15 | Partial round4: Client Leave rồi Host Leave | Voluntary leave không grace; departing avatar removed, remaining clock chạy. Sau Host Leave: allMainMenu/offline, no identities/members. Cả4 exit0, zero harness-owned survivors, UDP reusable |
| P16 | Unexpected reconnect, protocolv5 | Grace15s giữ participant/score/LifeId/body/resources, slot vẫn chiếm capacity4; token/session/room proof, BindingGeneration tăng. Baseline gồm weapon/ammo/durability/deadline/active flights/layout |
| P17 | AwaitingBaselineAck | Không move/fire/pickup; chỉ unlock sau ACK đúng snapshot/session/revision/generation và commit. Target rebind cùngLife không hủy flight của attacker hợp lệ; attacker rebind không hợp thức hóa old-generation flight |
| P18 | Timeout/unsafe spawn/invalid input/protection boundaries | Match end180s, respawn retry0.5s, replay/age/life/ownership checks giữ contract; không suy headless happy path đã cover mọi rejection boundary |

**P16–P18 không phải kết quả multi-process đã chạy.** Reconnect-during-flight/fencing có regression native PREP-02; runner PREP-03 hiện quan sát life/generation/bindingReady và dùng v5, không cưỡng bức transport disconnect/rebind. Phải ghi phần này NOT TESTED ở acceptance report nếu chưa thực thi ca riêng.

Phân bổ coverage: runner happy-path kiểm P01–P03/P05–P07/P09–P15; P04 rejection/Q, P08 cover/new-life và P16–P18 cần native hoặc ca riêng. Aimed/throw/pickup automation gọi production command adapters, không mô phỏng phím vật lý/chuột orbit; held-fire/focus/cursor/camera feel và HUD thật thuộc QA#26. Không lấy matrix expected làm danh sách tests đã chạy.

## 3. Sampling, event và tolerance

- Snapshot mục tiêu **0.1s /10Hz** trên worker30fps; ghi sequence/server-clock timestamp từng sample để thấy jitter/gap thực tế. Poll0.1s không bảo đảm quan sát state chỉ tồn tại dưới100ms.
- Launch/impact dùng reliable observer event journal `combat-<worker>.jsonl`, khóa `(session, actorNetId, LifeId, BindingGeneration, sequence, launch/impact)`. Snapshot giữ16 event gần nhất và tổng actionCount trong round; JSONL giữ full history để tránh nhân kích thước artifact theo mỗi sample. Không lấy việc thiếu bullet trong một snapshot làm bằng chứng shot không tồn tại.
- So phase/session/life/HP/K/D/damage/rank/weapon/ammo/durability/generation/bindingReady/loot IDs chính xác **sau convergence**; không average. Position/velocity đang bay không ép bằng nhau tại bốn thời điểm sample khác nhau.
- Clock spread≤0.75s; checkpoint timeout≤90s, tổng watchdog mặc định900s: đây là watchdog/convergence tolerance, không phải latency SLA. Pose khi dừng: provisional≤0.15m sau2s; cần TV1/TV3 đồng ý theo interpolation thực tế.
- Native deterministic boundary tests dùng server time và epsilon phù hợp, không cho phép early resource/cooldown/damage. Harness first-seen fresh-spawn timestamps có độ trễ quan sát: kiểm interval≥29.85s (30s trừ0.15s sampling/frame allowance), ghi số đo raw. Đây **không** cho phép runtime respawn sớm0.15s; muốn chứng minh boundary30.000s phải dùng event/server-clock probe hoặc native test riêng.
- Renewals có thể late vì unsafe placement/cap, không chặn ngược countdown vào death. Runner chờ cap4 rồi giữ qua renewal deadline kế tiếp, không dùng carrier-death timestamp nữa.
- Impact callback cuối trận có thể bị phase-context presentation gate loại sau Ended; chốt terminal outcome bằng authoritative score/HP/result convergence. Không yêu cầu VFX event sau khi context đã kết thúc.

## 4. Kịch bản automation hiện hành

Mỗi round: initial Club+Gun → client1 Club12 accepted misses/vỡ → Host Gun12 → aimed shotD1 → throwD1 → settle/recover ammo11/deadline → tiếp tục aimed combat. Khi gun hết12round, thử fire bị reject/still equipped, throw gun rỗng, đánh unarmed tới HostK5/Damage50. Kiểm newLife/HP/resource reset, replenishment/cap qua next deadline, Ended/freeze/rank, Lobby reset. Tổng3round rồi partial teardown round.

Fixture phải chọn corridor có collider clearance cho actor/muzzle/throw và dùng exact pickup netId. Instrumentation không tạo weapon/resource miễn phí hoặc thay tuning180s/30s/1s. Nếu không đủ safe layout, timeout/failure cần ghi rõ, không tắt cover gameplay để giả pass.

```powershell
$sha = (git rev-parse HEAD).Trim()
powershell -ExecutionPolicy Bypass -File tools/Build-FourPlayerHarness.ps1 -SourceCommit $sha
powershell -ExecutionPolicy Bypass -File tools/Invoke-FourPlayerHarness.ps1 -ExpectedCommit $sha -Rounds 3
```

Build và runner mặc định cũng resolve HEAD; vẫn nên pin `$sha` một lần và ghi lại. Rebuild cùng source/tool/oracle trước khi chạy. Output ignored `TestResults/FourPlayerHarness/`: source/tool/binary/content identities, command lines/PIDs/port, player/stdout/stderr logs, snapshot/combat/event JSONL, summary với rounds/exit/cleanup. Script chỉ báo success sau cleanup/port check.

## 5. Evidence / sign-off

PREP-03 là **code-update**, không chạy full tests/build/4-process acceptance. Static/strict compilation không chứng nhận weaving, discovery LAN, coroutine timing hoặc ba round thực tế. Native tests, localhost4process, Radmin/LAN multi-PC, latency/loss, real-window QA#26 và novice#28 là các scope riêng. TV1/TV2/TV3 phải review oracle và ghi SHA/build trước chốt #24/#27; không tự close issue/merge từ một provisional pass.

## Historical — oracle M3 ngày25/11/2026

<details>
<summary>Bản M3 gốc, giữ nguyên evidence/giới hạn; không phải active ranged oracle</summary>

# TV2 four-player rules oracle / #24 — 25-Nov-2026

Prepared for TV1 @xzviett and TV3 @tasdus-117 by TV2 Long/23001901.
Candidate source baseline: `74a6c56f8e9baeddfa2ef11273b2bf5f21cf9837`.
**Delivered oracle for review; no agreed final integrated build or human sign-off.**
Use M3 H10/D1/C1/R1.8, pickup D2, 5kills or180s, unlimited lives, countdown3,
respawn3/protection1, safe distance1.5, loot30, postmatch10. Approved08-Nov gun
profile H100/D25/C.5/R30 is a separate Configure-seam test profile; do not use
its values as the localhost M3 oracle. No retained reconnect in this matrix.

## Independent expected values

Expected numbers below are literal arithmetic and sorted explicit rows, never
computed by MatchSessionRuntime/ComputeFinalStandings/production hit functions.
Source locators establish observed behavior, not the expected-value calculator:
[lifecycle/config](../../Assets/_Project/Scripts/Server/Sessions/ServerMatchLifecycleController.cs),
[session](../../Assets/_Project/Scripts/Shared/Domain/MatchSessionRuntime.cs),
[health](../../Assets/_Project/Scripts/Networking/NetworkHealth.cs),
[loot](../../Assets/_Project/Scripts/Server/Combat/ServerLootRespawnController.cs),
[replicas/feed](../../Assets/_Project/Scripts/Networking/NetworkMatchController.cs),
[lobby](../../Assets/_Project/Scripts/Server/Sessions/ServerLobbyController.cs).

| ID / precondition and action | Expected server | Expected each client / measurable assertion |
|---|---|---|
| O01 Waiting, sealed4, one not spawned | No gameplay; wait within10s grace, no clock consumed | Four slots; loading/Waiting; no movement/attack/pickup effect |
| O02 all4 spawned; wait3s countdown | Countdown then InProgress; no input mutation before FIGHT; match clock starts180 at actual transition | All peers agree phase; countdown positive then FIGHT; no early HP/score changes |
| O03 one missing at10s grace; fewer than2 eligible before FIGHT | Missing participant disconnected; abort without winner if fewer than2 | No winner/result credit; Lobby recovery. With >=2 spawned, continue countdown |
| O04 InProgress Alive, held move(1,1) for1s obstacle-free | Horizontal displacement <=5m; world XZ; no client speed/delta truth; age exactly.25 fresh, later stale | All poses converge; no continuing held direction/jump after timeout. Fresh current-life input works |
| O05 same sequence, older sequence, invalid float, wrong LifeId; then fresh | Reject without freshness extension/watermark rollback; fresh newer/current-life accepted | No old-life movement/attack; no stuck control after valid input |
| O06 victim HP10, attacker D1; 3 accepted attacks >=1s apart outside protection | HP9,8,7; attacker DamageDealt1,2,3, kills0; victim deaths0 | HP/damage bars and Tab agree with those exact integers |
| O07 victim HP3, attacker D2; two accepted attacks | HP1 then0; actual damage credited2 then1 (total3); kill+1/death+1 once; duplicate lethal callback no extra credit | Single death per life, one feed entry; never HP-1 or DamageDealt4 |
| O08 reject cooldown/invalid aim/wrong owner/life/phase/protection | No HP, score or gameplay deadline mutation; accepted miss/cover consumes C once | Rejection shown only shooter as applicable; no false hit or health prediction. Next valid permitted request still works |
| O09 unprotected HP7 falls belowY=-5 after opponent damaged earlier | HP0, death+1, no last-damager kill/damage credit for environmental remainder | Environment feed (empty attacker), one death, no opponent kill increment |
| O10 death at t0, safe spawn available | No respawn beforet0+3; first eligible update at/after creates LifeId+1, HP10, baseD1, retained K/D/actual damage/cooldown; clear movement/jump/vertical; teleport before life publication | All peers see one new life and grounded pose, no old-life hit/move; HUD buff clears, respawn countdown disappears |
| O11 all markers unsafe at deadline | Remain Respawning, retry no earlier than.5s; never force unsafe spawn; match-end cancels | Pending/respawn view; no fake full-HP actor or early movement. Record geometry/pose if delayed |
| O12 fresh respawn at ts; damage/fire ts+.999 then ts+1 | Protection blocks fire/damage beforets+1; boundary permits if other gates/C met; movement allowed during protection | Fresh movement works; held input from prior life does not replay; no HP loss in protection |
| O13 pickup E, carrier dies/disconnects at tloss | One map item consumed, D2; loss resets carrier buff. No replacement beforetloss+30; safe candidate first eligible update >=30, retry if placement blocked; at most one item | Item disappearance/reappearance converges; no auto pickup or duplicate buff; all clients D/HP agree |
| O14 A kills5 before180s | Ended once, A winner rank1, gameplay frozen; no late damage/respawn | Clock/result stable; VICTORY only A; Tab retains final exact rows |
| O15 timeout at180s; rows A(slot0)K2/D1/dmg21; B(slot1)K2/D1/dmg20; C(slot2)K2/D2/dmg30; D(slot3)K1/D0/dmg40 | Rank A,B,C,D. Exact all0 tie ranks slot0,1,2,3, slot0 winner in **M3**, not Draw | Same ranks/winner on4; do not apply original rules-v0.1 Draw policy to M3. Deadline processed before attack/respawn at/after180 |
| O16 Ended wait10s or Host Return | Lobby, connections/slots retained, Ready=false, old avatars/MatchState/feed destroyed | No stale result/feed; ready again; next session new identity, HP10/D1/K0/D0/damage0/feed0 |
| O17 repeat O02/O06/O10/O13/O14/O16 for3rounds | Independent sessions, no accumulated score/item leases/timers | Four processes remain; all3 final standings agree; no stale Ready/input/life context |
| O18 client3 Leave, then Host Leave in partial fourth round | No retained resume; removed client identity; remaining clocks advance. Host teardown stops network | Client MainMenu; then all MainMenu, no orphan identities/room members, no process/callback leak |
| O19 disable/re-enable, pause/resume, focus loss, death/rematch while holding WASD/Space/LMB | #13 final integrated motor clears intent/freshness/jump/vertical but retains sequence/jump watermark until new avatar server start | At1280x720 and1920x1080: no replay until fresh permitted input; UI clicks do not attack; Tab/cursor/resume correct |

## Tolerances and observation rules

HP, K/D, actual damage, life IDs, session, phase, item count, Ready, winner/rank
must agree exactly after convergence, never average. Use server monotonic time for
cooldown/protection/respawn/loot/deadline boundaries; no early mutation allowed.
Floating clock boundary unit tests use explicit epsilon1e-6s. Localhost harness
allows clock spread <=.75s and checkpoint convergence <=90s (watchdog, **not** a
latency target); snapshots publish about.1s at30fps. Placement/update/network
delays may make respawn/loot late, never early; record actual delta and reason.
Pose convergence tolerance .15m is provisional for stopped actors after2s;
TV1 must approve against send/interpolation settings. A surviving upward impulse
or sustained old horizontal intent is failure regardless of visual tolerance.
LAN/latency-loss thresholds require measured network profile and team agreement.

## Runnable matrix and coverage limits

Run from a checkout containing current #38 tools, with the pinned installed editor:

```powershell
$sha = '<agreed full integrated commit SHA>'
powershell -ExecutionPolicy Bypass -File tools/Build-FourPlayerHarness.ps1 -Commit $sha
powershell -ExecutionPolicy Bypass -File tools/Invoke-FourPlayerHarness.ps1 -ExpectedCommit $sha -Rounds 3
```

Build exports the exact commit into ignored validation project; instrumentation
and player content hashes recorded separately. One host and3 separate SmallArena
processes, localhost KCP; no second production collector or gameplay changes.
Existing runner covers spawn/countdown, movement convergence, attacks,5kills,
death/respawn, loot30s, standings, Lobby resets,3rounds/client+host leave/cleanup.
It drives legacy melee Commands via instrumentation; **does not certify mouse
held-fire/normal device input, real-window HUD, all rejection boundaries,
environmental death, full180s timeout/tie or unsafe-spawn branch**. Use focused
native tests for deterministic boundaries; TV1 manually extends runs/records
O03/O09/O11/O15 as required rather than claiming runner coverage it lacks.

TV1 #27 records exact integrated SHA, config dump, full XML gate, build+content+
tool hashes, four command lines, logs, snapshots, monotonic timings and teardown
(all exits, zero owned survivors, UDP reusable). TV3 #26 uses the **same player
content** with real windows at both resolutions for O01–O19 visible assertions,
especially O19 after #13; capture expected/actual + image/video/time/PID.
Review packet: TV1 authority/life/time/order/watermarks and oracle measurability;
TV3 axes/jump/aim/HUD/copy/focus and oracle visibility. Actual approvals pending.

Localhost/headless results, LAN across real machines, latency/loss measured runs,
visual/input QA and novice playtest #28 are separate reports. No issue closure
from a provisional localhost pass. #20 final publication follows same-build
#26/#27 evidence. Retained reconnect/new FR-204 implementation are later work.

</details>
