# Khung tài liệu giao thức

## Gameplay sprint stamina — gameplay protocol 13

Protocol 13 bumps `ReconnectProtocol.Version` (`12 -> 13`) because `NetworkMovement` adds owner-only (`SyncMode.Owner`, `syncInterval >= 0.1s`) serialized sprint budget state (`stamina` byte `0..100`, `exhausted`, `sprinting`) published exclusively by `ServerPlayerMovement`. Server authority and offline play share `SprintStamina` (`100` max, `20/s` drain while actively sprinting, `1s` regen delay, `20/s` recovery, `30` recovery lockout threshold after exhaustion). Respawn and stage transitions (`LifeId` change / offline teleport) reset stamina to `100`, while reconnect/rebinding retains the active budget and rejects stale input sequences. Clients display only authoritative sprint feedback and stamina; legacy v12 and older peers must rebuild together.

## M6-UI-09 — gameplay protocol 12 (historical wire version)

Protocol 12 replaces client-asserted LAN names with a server-issued `LanChallenge` (32 hex nonce) and single-use proof in `LobbyAdmissionRequest.AdmissionTicket`. Both ends use the same Auth backend over HTTPS (HTTP only on loopback). The host verifies before admitting a member. Legacy peers must rebuild. Dedicated allocation and join tickets, RoomOwnerClaim v2, Directory REST v5 and retained reconnect credentials keep their existing checks. Settings use authenticated HTTP only.

## Five-island parity extension — protocol 10 (historical wire version)

This branch implements the approved five-island match for online multiplayer and
socket-free offline play (one player and three bots). Both use `MatchSessionRuntime`,
`MatchStageRules`, `CombatLoadout`, `SlipperChargeRules`, and `HitZoneResolver`.
The older milestone contracts below are historical where this section supersedes them.

| Island | Duration | Authorized damage | Pickup interval |
| --- | --- | --- | --- |
| Đảo Tát | 60s | Unarmed melee only | None |
| Đảo Dép | 60s | Slipper throws only | Slipper 3s |
| Đảo Chổi | 60s | Broom | Broom 8s |
| Đảo Súng | 60s | FishGun | FishGun 8s |
| Đảo Tổng Lực | 90s | All weapon kinds | One wave every 4s |

Every stage begins with 10s prep: clear prior pickups/flights/charge, reset HP and
loadouts, place combatants randomly on the active island, then unlock gameplay.
Placement failure leaves the body/input locked and retries; there is no other-island
fallback. The announcement appears only during prep elapsed [0,4); late reconnects
and HUD re-enabling do not restart it. MaxHealth is 10; respawn delay is 4s.

`StageWeaponSpawnSchedule` is shared between adapters. First pickup is due one
interval after combat begins. A common cap of four includes uncollected ground
and thrown weapons, excludes equipped weapons and bullets. Mixed-stage due kinds
rotate fairly. Failed placement retains eligibility; full caps never accumulate
catch-up bursts. Each successful spawn restarts that kind's interval. Before a
throw consumes its held weapon, both adapters check the same world-cap rule. A
full cap reserves room by retiring a stationary ground pickup, never a flight;
if no ground slot can be reclaimed, reject without spending the held weapon or
cooldown. This keeps all four equipped players able to throw after ground refill.

Requests and impacts both validate stage, phase and weapon permission. A rejected
attack spends no cooldown/ammo/durability and deals no damage. In particular, unarmed
attacks on islands 2?4 and slipper melee are rejected. Environmental/fall damage
retains its independent authority path. Throw charge uses server receipt times,
clamped to 1.2s; charged slipper base damage is 1/2/3. Slipper durability starts at
four and decreases only once per accepted damaging throw impact; misses, cover and
rejected/protected contacts do not consume a use.

Hit zones use capsule-relative impact height and victim facing: face +1, slipper
head +1, broom rear +2, fish-gun head +4. There are no extra body colliders. Scores
accumulate across all stages: kills minus deaths, then kills descending, actual
damage dealt descending, slot ascending. Environmental death adds a death without
crediting an opponent kill. Final standings after stage 5 determine the winner.

Protocol 10 supersedes this branch's protocol 9 by adding the reliable
`CmdCancelThrowCharge(ShotIntent)` command. Begin/cancel share a monotonically
increasing sequence and the existing ownership, life, binding, timestamp and
baseline-ACK checks. A valid cancel clears only that owner's matching charge;
it never spends durability/cooldown or launches a weapon. Menu, focus, disabled
input and changed bindings invalidate both the local bar and server timer.
Releasing the configured charge action normally still throws. `ChargeThrow` is
a held input action, defaults to RMB, and uses persisted keybind overrides and
the existing reserved-key/conflict validation. Held controls must return to
neutral after invalidation, including a rebound charge key.

Protocol 9 introduced the five-island wire state on top of protocol 8 (`NET-R02`
owner admission hardening remains in effect with `ReconnectProtocol.Version = 10`): `AttackExecutedEvent.StageIndex`
retains launch context; `MatchBaselineSnapshot.PrepDurationSeconds` accompanies its
existing `StageIndex`/`StageCount`/`PhaseDeadline`. Rebuild matching peers together;
v9/v8/v7/v6 builds are rejected before ticket consumption. Build metadata reads
the same protocol constant; RoomOwnerClaim v2 and Directory REST v5 are unchanged.
Ownership, `BindingGeneration`, `ShotRequestGate`, replay/sequence checks and exact
baseline ACK input lock remain mandatory. Prep countdown and announcement use the
authoritative phase clock; clients never transition the match or calculate gameplay
damage.

Offline bots use the same participant/loadout/cooldown/HP rules and human movement,
sprint, jump, collision and knockback parameters. They prioritize the permitted
pickup on weapon islands; unarmed attacks there are never submitted. HUD consumers
are shared: timer, four-second announcement, damage/bonus feedback, charge meter,
local K/D/Score and held-Tab roster. Menu entry does not start a Mirror session.

## Dedicated owner admission protocol hardening — lịch sử bump protocol 8

`ReconnectProtocol.Version` is bumped `7 -> 8` (NET-R02) because `DedicatedRoomAdmissionRequest` adds `public int ProtocolVersion;` as its first wire field before `RoomOwnerClaim Claim`, `AdmissionTicket`, and `AllocationGeneration`.
- `RoomOwnerClaim.ContractVersion` remains `2` and **Directory REST `protocolVersion`** remains `5` (`/v1/*`); they are independent of gameplay `ReconnectProtocol.Version = 8`.
- `ReceiveDedicatedAdmission` validates `request.ProtocolVersion == LobbyAdmissionRequest.CurrentVersion` (`8`) before `VerifyAdmission`, preventing mismatched owner clients from consuming admission tickets or creating partial room state.
- Because `ProtocolVersion` is the leading `int32` field, unmodified legacy v7/v6 servers deserialize `8` into `Claim.Version` (`8 != 2`) and reject v8 owners immediately before ticket consumption; v8 servers reject v7/v6 owners and joiners alike.

## Arena islands & sprint — lịch sử bump protocol 7

Baseline `main@9b41173` (12/12/2026), sau PR #88/#90. [Source/QA/debt](../testing/arena-islands-sprint-baseline.md) đối chiếu terrain/Sprint với Auth/MainMenu/HTTPS guard đã merge. Gameplay version 7 trước đây độc lập **Directory REST protocolVersion5**, RoomOwnerClaim2 và HTTP `/v1/*`; hiện normative gameplay protocol là **10**.

`ReconnectProtocol.Version` was previously bumped `6 -> 7` because `MovementInput` added `public bool Sprint;` before `LifeId` / `BindingGeneration`. Matching client and server binaries must be rebuilt together; v7 and v6 peers are rejected at the admission and reconnect handshakes.

Server-authoritative sprint (`SprintRules.IsActive`) requires `|move|^2 >= 0.25` (`|move| >= 0.5`) so idle and sub-threshold analog/crafted inputs never activate sprint speed, jump, or throw scaling. `SprintRules.ThrowUpwardSpeed` is `3.5` for terrain-rise clearance across the 5-island arena.

## Expressive combat — approved extension, lịch sử bump protocol 6

The expressive-combat implementation extends the existing weapon and reconnect
contracts. `WeaponMode` numeric values remain unchanged. `WeaponKind` is explicit:
Unarmed=0, Slipper=1, FishGun=2, Broom=3. Existing serialized DamageBuff pickup=0
intentionally presents/equips the slipper; RangedWeapon=1 remains ranged;
Ammo=2 remains unsupported; Broom pickup=3 is appended.

The expressive-combat extension previously bumped protocol 5 to 6; the active
ReconnectProtocol.Version is now **7** after PR #88. Rebuild matching client/server
binaries: the participant baseline includes exact weapon kind and a pending
melee action; attack/impact events include kind and absolute contact time. Mirror
spawn state replicates the same state and NetworkHealth's protection deadline.
Existing version rejection and baseline ACK barriers remain mandatory.

Equipped melee reserves resources/cooldown at acceptance, captures its profile,
and resolves once at server contact time: slipper 0.08 s, broom 0.20 s. Unarmed
contact remains immediate. The last durability use resolves with its captured
weapon even though the loadout becomes empty. Impact confirmation is distinct
from acceptance. Stale life/binding/session and terminal-phase contact is canceled.
FR-205: pending melee captures same-session target netId/LifeId pairs before
deferral, like bullets/throws. Contact may hit only a captured, unchanged target
life; a replacement life stays untouched even after protection expires. A target
rebind retaining that life remains eligible. This is a server-local guard with
no wire change; see [TV2-007 evidence](../testing/tv2-007-results.md).
Protection uses the existing half-open interval ending at ProtectionUntil; it
rejects damage and knockback from melee, projectiles and throws. Reconnect never
adds time. Impulses are computed by authority and integrated through the existing
collision-aware movement; clients provide no force, muzzle origin or damage.

This approved extension changes equipped-melee tuning only. Unarmed M3 defaults,
HP, damage/resource counts, throw physics, room capacity and phase/input gates
remain as specified by the existing contracts. See the approved
[design](../superpowers/specs/2026-12-05-expressive-combat-design.md) for tuning.

Hợp đồng logic cần được mô tả dù Mirror phụ trách serialization và truyền mạng.

| Thông điệp dự kiến | Hướng | Ý nghĩa | Kiểm tra chính |
|---|---|---|---|
| JoinLobby | Client → Server | Xin vào phòng | Phiên bản, quyền truy cập, còn chỗ |
| SetReady | Client → Server | Đổi trạng thái sẵn sàng | Đang ở lobby, đúng chủ thể |
| PlayerInput | Client → Server | Hướng di chuyển, input sequence | Số hữu hạn, phạm vi giá trị, thứ tự, tần suất |
| FireRequest | Client → Server | Xin thực hiện phát bắn | Còn sống, cooldown, đạn, hướng và nguồn bắn hợp lệ |
| MatchSnapshot | Server → Client | Trạng thái được xác nhận | Client bỏ bản cập nhật cũ theo quy tắc đã chốt |
| ResumeSession | Client → Server | Xin phục hồi phiên | Token hợp lệ, còn hạn, không chiếm phiên người khác |
| ActionRejected | Server → Client | Báo lỗi theo mã | Không lộ token hoặc thông tin nhạy cảm |

Đây là tên logic dự kiến; triển khai có thể dùng message, Command/RPC hoặc đồng bộ trạng thái của Mirror. Không tạo thêm message cho dữ liệu framework đã truyền đủ nếu không cần.

Với mỗi thông điệp, ghi rõ: trường, kiểu, đơn vị, khoảng hợp lệ, giới hạn kích thước, thứ tự/độ tin cậy cần thiết, giới hạn tần suất, xử lý lặp/mất/đến muộn và mã lỗi. Không tin timestamp client mà không kiểm tra giới hạn.

Không coi Player ID là bằng chứng sở hữu phiên. Không commit token thật hay ghi token đầy đủ vào log.

## MovementInput đã triển khai ở TV1.2

Mirror Command `NetworkMovement.CmdSubmitMovement` đi Client → Server trên kênh Unreliable, yêu cầu quyền sở hữu identity mặc định của Mirror. Payload thuộc Shared.Protocol:

| Trường | Kiểu | Ý nghĩa và xử lý |
| --- | --- | --- |
| Sequence | uint | Tick input tăng theo gói gửi; bỏ lặp/đến muộn bằng so sánh serial uint có wrap, không dùng để cấp thêm thời gian mô phỏng |
| MoveX, MoveZ | float | Trục thế giới X/Z; phải hữu hạn; server clamp độ dài ≤ 1, giữ magnitude analog dưới 1 |
| JumpSequence | uint | Bộ đếm cạnh Space; heartbeat lặp lại giá trị, server chỉ tiêu thụ cạnh mới và chỉ nhảy khi grounded |
| Sprint | bool | Ý định giữ Left/Right Shift; nằm ngay trước LifeId. Server chỉ bật Sprint khi input fresh, move đã clamp có magnitude ≥0,5 và actor được phép hành động |
| LifeId | long | Thế hệ sống hiện hành; server đối chiếu NetworkHealth.LifeId khi lifecycle đã bind; gói đời cũ bị từ chối |
| BindingGeneration | uint | Fence binding hiện hành và baseline ACK/commit; gói binding cũ/unacked bị từ chối |

Thứ tự wire chính xác: `uint Sequence, float MoveX, float MoveZ, uint JumpSequence, bool Sprint, long LifeId, uint BindingGeneration` ([source](../../Assets/_Project/Scripts/Shared/Protocol/MovementInput.cs)). Client gửi tối đa60 heartbeat/giây theo clock cục bộ. Server bridge kiểm binding; `ServerPlayerMovement.ReceiveInput` kiểm life/sequence/finite/clamp, rồi `Simulate` dùng `SprintRules.IsActive` với input còn fresh. Physics chỉ chạy fixed delta server: base5 m/s, Sprint8 m/s; jump height1,2→1,62 m. Không có client delta, tốc độ, vị trí hoặc rotation trong payload.

NaN/Infinity, old sequence/life không gia hạn timeout; quá0,25s không còn move/Sprint active. Focus loss/pause/menu disable/clear input; reconnect/lifecycle change và authority revoke/despawn reset + neutral-release barrier bao gồm Shift. Server binding reset/retained lock/disable clear intent; sau resume vẫn đợi baseline ACK/server commit. Chi tiết [input lifecycle/source](../testing/arena-islands-sprint-baseline.md#doc-03--protocol-và-input-lifecycle). Normal/Sprint throw dùng10/15 m/s ngang và cùng upward3,5 m/s; FishGun projectile không đổi.

State position/rotation đi Server → mọi client quan sát, gồm owner, bằng NetworkTransformReliable cấu hình ServerToClient; không thêm RPC snapshot trùng lặp. Xem [thiết kế movement](../architecture/tv1.2-server-movement.md).

## TV2-004 logical contracts and integration review

Lịch sử 22/11/2026, main `995e6a4`: xem [CT-201–205/runtime/evidence](tv2-004-contracts.md). M3 đã thêm LifeId vào movement, attack và pickup; client/server phải cùng build. Attack hiện là reliable owner Command `(Vector3 aimDirection, long lifeId)`, pickup `(uint itemNetId, long lifeId)`. Các thay đổi tài liệu này không đổi wire. Raycast/reconnect và revisioned presentation adapter vẫn chờ scope/owner; không coi bảng thông điệp dự kiến đầu trang là danh sách API production.

Hiện hành 25/11/2026 tại main74a6c56: #31/#37 đã có CmdSubmitShot(ShotIntent), server-origin raycast, shooter TargetFeedback và production presentation provider. Xem [source audit CT-201–205](../testing/tv2-current-contract-audit.md); các câu chờ adapter ở trên là lịch sử. Retained reconnect vẫn ngoài scope.

## Draft giao thức Milestone 4

Combat hiện hành: ranged được bật trong prefab multiplayer production, dùng projectile server thay hitscan ranged; melee M3 giữ nguyên. `CmdFacing` và `CmdThrow` là reliable owner Commands mang LifeId, BindingGeneration, sequence và timestamp; server kiểm tra binding/ACK, phase, tuổi input và replay trước khi commit. Client chỉ gửi hướng nhìn hữu hạn/chuẩn hóa, không gửi origin, velocity hoặc damage. Server tạo đường bay và xác nhận impact riêng với event chấp nhận hành động; `AttackExecutedEvent.Sequence` là ID do server cấp theo actor, không phải ID request.

`ShotIntent.AimDistance` bổ sung khoảng cách ngắm ngang trong `[0, 30]` m: `0` giữ API gửi hướng cũ; mouse fire gửi hướng từ tâm nhân vật tới điểm chuột trên mặt phẳng muzzle và khoảng cách (client giới hạn tối đa 30 m). Server từ chối NaN/infinity/âm/vượt giới hạn trước khi commit ammo/cooldown; từ tâm authoritative và hướng đã chuẩn hóa, server dựng lại điểm ngắm rồi tính hướng từ nòng lệch vai tới điểm đó. Đây là dữ liệu ngắm, không phải client-origin hay client-velocity. Nòng vẫn được kiểm tra vật cản; speed, range/lifetime, va chạm và damage vẫn do server quyết định. Host/client phải rebuild cùng source vì layout `ShotIntent` trong phiên bản PR này đã thay đổi.

**ReconnectProtocol v4** bổ sung facing, trạng thái/vận tốc/danh tính flight và ammo/cooldown của vật ném vào baseline. Mirror spawn/SyncVar truyền trạng thái hiện hành cho replica; không phát lại action đã kết thúc. Giới hạn baseline loot là 64 vật combat + 3 pickup đầu round. Flight có thể đã kết thúc khi baseline tới, nên không chờ identity flight cũ để ACK. Host/client phải rebuild cùng phiên bản. Xem [quy tắc và bằng chứng combat](../testing/combat-implementation.md); [báo cáo M4.4 ban đầu](../testing/m4.4-combat-ballistics.md) được giữ làm lịch sử.

[M4.0 — Room Directory/Code, Public Multiplayer Hub và Retained-Session Reconnect](tv1-m4-contracts.md) đề xuất CT-401–408, baseline ACK barrier và checklist review TV1/TV2/TV3. Đây là draft chưa ký duyệt/chưa triển khai; không thay wire, luật hoặc phạm vi nghiệm thu M3 hiện hữu.


### Single weapon and offline parity (02/12/2026)

M?i participant ch? gi? m?t g?y ho?c m?t s?ng. `DamageBuff` ???c gi? t?n enum
?? t??ng th?ch d? li?u asset, nh?ng nay l? g?y trang b? 12 l??t, +1 damage so
v?i tay kh?ng; kh?ng c?ng d?n l?n s?ng. `ToggleWeapon` v? `Ammo` lu?n b? t? ch?i
? domain/server. G?y d?ng h?t l??t bi?n m?t sau khi ??n cu?i resolve; s?ng b?n
h?t 12 vi?n v?n ???c gi?. Kh?ng reload/??n d? tr?. Pickup th?t b?i gi? nguy?n
v?t ph?m v? loadout. Drop c? Kind/Ammo/Durability/NextAttackAt; recovery d?ng
max deadline hi?n t?i v? deadline drop, kh?ng refill/reset cooldown.

SyncVar v? reconnect baseline v5 truy?n lo?i/ownership/??n/?? b?n/cooldown; hai
client ph?i c?ng build. Ready/Start >=2 v? t?i ?a4 ng??i trong multiplayer gi?
nguy?n. Offline kh?ng kh?i t?o Mirror: CombatController d?ng chung CombatLoadout,
WeaponProfile, CombatRaycastTrace, swept physics v? c?c interface presentation.

Camera orbit l? local presentation; movement intent ?? ??i sang h??ng XZ c?a
camera, server v?n clamp v? m? ph?ng. J/LMB d?ng c?ng horizontal camera aim.
??ng y?n look kh?ng g?i facing; input sau focus/menu/life/binding invalidation
ph?i v? neutral. Reconnect v?n kh?a ShotRequestGate/movement t?i baseline ACK.
Chi ti?t tuning, test v? th? nhanh: [single weapon/orbit](../testing/single-weapon-orbit.md).
