# Arena Islands & Sprint — baseline sau PR #88

Đối chiếu source ngày **12/12/2026**, `origin/main = 9b41173ec0607adaad5018a418435592b9f675ed`. PR #88 merge `bd3e0124422ceef971f7302d6178829d93035440`; M5.4-E merge PR #90 tại `9b41173`. Đây là kiểm tra source/tài liệu, **không phải kết quả chạy test/build/smoke mới**. Các báo cáo theo SHA cũ giữ nguyên evidence và không chứng nhận baseline này.

## DOC-01/02 — geometry, controls và authority

| Hợp đồng hiện hành | Bằng chứng source tại baseline |
|---|---|
| 5 đảo Center/North/South/East/West; meadow, twin hills, crater, ridge, plateau; biên organic và chiều cao deterministic | `Assets/_Project/Scripts/Shared/Domain/ArenaTerrain.cs:108`, `:209`; `Islands` theo đúng thứ tự trên. Không phải một mặt sàn phẳng 16×16/10×8 m |
| Gap Center–mỗi satellite 2,4 m; bottom Y=-2,2; biên thực tế từ BoundsMin/Max, không dùng HalfExtent cũ | `ArenaTerrain.cs:196`, `:197`, `:225`, `:260`; minimum boundary distance dùng sampling, không khẳng định khoảng cách analytic tuyệt đối |
| MeshCollider non-convex dựng ở cả client/server; visuals/material/grass chỉ `!UNITY_SERVER` | `Assets/_Project/Scripts/Networking/ArenaTerrainSurface.cs:26` (`EnsureBuilt`), `:173`; `BuildMesh` dùng cùng geometry. Loại visuals không được loại physics |
| 12–15 obstacle: 4–7 Center + 2 trên mỗi satellite, seeded placement theo footprint/height/reservations; collider layout authoritative qua SyncList | `Assets/_Project/Scripts/Networking/ArenaObstacles.cs:38`, `:60`, `:112`, `:138`. Seed obstacle được server cấp, không phải mọi round có cùng seed; visual tree/rock không thêm gameplay collider |
| Left Shift hoặc Right Shift giữ Sprint; chỉ active khi move hữu hạn và magnitude ≥0,5 (`MinimumMoveSquared=0.25`), chưa có stamina | `Assets/_Project/Input/SmallArena.inputactions:177`, `:188`; `Assets/_Project/Scripts/Shared/Domain/SprintRules.cs:8`–`:23` |
| Move ×1,6; jump **height** ×1,35; horizontal throw ×1,5 | `SprintRules`; base server move 5 m/s → Sprint 8 m/s; base jump 1,2 m → 1,62 m (`Assets/_Project/Scripts/Server/Simulation/ServerPlayerMovement.cs:14`, `:150`, `:161`). Đây là thông số height, không phải nhân trực tiếp vertical jump velocity |
| Normal throw 10 m/s, Sprint throw 15 m/s, cả hai có upward 3,5 m/s | `SprintRules.cs:11`–`:25`; 15 là kết quả `ThrowSpeed(true)`, **không có constant tên SprintThrowSpeed**. FishGun projectile vẫn 24 m/s, không nhận Sprint multiplier |
| Server nhận intent qua ownership/BindingGeneration/LifeId/sequence/clamp rồi mô phỏng FixedUpdate; client không chọn speed/throw velocity | `Assets/_Project/Scripts/Networking/NetworkMovement.cs:31`, `:48`; `ServerPlayerMovement.cs:103`, `:130`. `SprintRules.IsActive` dùng move đã clamp và input còn fresh |
| Offline dùng cùng SprintRules, Online throw lấy IsSprinting phía server | `Assets/_Project/Scripts/Client/Presentation/PlayerController.cs:60`, `:68`; `Assets/_Project/Scripts/Server/Combat/CombatController.cs:201`; `OfflineCombatFlights.cs:35`; `ServerCombatFlights.cs:44` (hai file flights cùng thư mục Server/Combat) |
| Local FOV +7°, SmoothDamp 0,12s, speed lines; không làm remote actor/server Sprint hoặc tăng authority | `Assets/_Project/Scripts/Client/Presentation/ThirdPersonCameraController.cs:25`, `:135`, `:149`; `Assets/_Project/Scripts/Client/UI/SprintSpeedFx.cs:13` (UNITY_SERVER no-op). Smoothing 0,12s không phải guaranteed completion deadline |
| Terrain không bị camera occlusion ẩn; loot/spawn lấy floor thật qua raycast và độ dốc, không giả định y=0 | `Assets/_Project/Scripts/Client/Presentation/CameraOcclusionController.cs:96`; `Assets/_Project/Scripts/Server/Combat/LootSpawnPlacement.cs:27`, `:63`; `Assets/_Project/Scripts/Server/Sessions/ServerMatchLifecycleController.cs:189`, `:206` |

## DOC-03 — protocol và input lifecycle

Nguồn wire: [MovementInput](../../Assets/_Project/Scripts/Shared/Protocol/MovementInput.cs), [ReconnectContracts](../../Assets/_Project/Scripts/Shared/Protocol/ReconnectContracts.cs). Thứ tự serialized struct:

```text
uint Sequence
float MoveX
float MoveZ
uint JumpSequence
bool Sprint
long LifeId
uint BindingGeneration
```

`ReconnectProtocol.Version=7` (`ReconnectContracts.cs:5`). `LobbyAdmissionRequest.CurrentVersion` tham chiếu constant này (`Networking/LobbyMessages.cs:35`); `ArenaRoomDirectory.ReceiveRoomAdmission` kiểm equality trước verify ticket (`:179`). `ServerReconnectController.Resume` kiểm version và trả `ProtocolMismatch` (`Server/Sessions/ServerReconnectController.cs:91`); v6 peers không được admit/resume. Không có negotiated downgrade. Host/Client/Dedicated cùng version là điều kiện cần; phải rebuild cùng source để tránh các DTO khác lệch layout.

HTTP `/v1/*`, Directory REST protocolVersion **5**, RoomOwnerClaim **2** và gameplay ReconnectProtocol **7** là các hợp đồng độc lập. Không thay HTTP allocation/ticket `protocolVersion` thành 7: Go `internal/directory/directory.go:233`, `tickets.go:160` vẫn kiểm 5. M5.4-A–E không tự đổi gameplay version về 6.

Focus loss/pause/menu block → disable/clear input; reconnect/lifecycle change → invalidate + neutral-release barrier, gồm Shift (`Client/Input/PlayerInputHandler.cs:98`, `:205`, `:286`, `:306`). Authority revoke/despawn không giữ Sprint. Server timeout mặc định 0,25s làm input không fresh và IsSprinting=false; binding reset/retained lock/disable clear intent (`ServerPlayerMovement.cs:79`, `:95`, `:139`, `:142`). Gói LifeId cũ bị bỏ tại `:109`; lifecycle/binding reset xử lý state hiện hành, không chấp nhận gói cũ để gia hạn Sprint. Reconnect vẫn giữ grace 15s và khóa command tới baseline ACK/server commit.

## QA-01 — trạng thái và smoke trước triển khai

**Verified source:** #88 và M5.4 Auth/MainMenu/Transport cùng tồn tại trên main; production build order Bootstrap → AuthMenu → MainMenu → Arena_MVP (`ProjectSettings/EditorBuildSettings.asset:8`). Shared vẫn 7 asmdef, không thêm dependency UI vào Domain/Protocol trong PR tài liệu này. HTTPS control-plane guard và trusted-proxy/internal bearer đã merge; [ADR](../architecture/m5-4-security-auth-adr.md) giữ giới hạn KCP/WAN.

**Coverage có sẵn trong source, chưa chạy lại trong docs task:**

| Fixture | Scenario đã viết |
|---|---|
| EditMode `CombatBallisticsDomainTests` | `SprintRulesRequireMovementAndScaleSpeedJumpAndThrow` (:252); terrain deterministic (:269); five organic islands/gaps (:331) |
| PlayMode `ArenaLayoutTests` | MeshCollider 5 đảo (:96), 12–15 obstacles (:222), fall vào gap (:257), seed layouts (:293) |
| `NetworkMovementTests` | server speed/jump (:665), timeout/reset (:709), wire version7 (:730), sub-threshold input (:734) |
| `PlayerInputHandlerTests` | both Shift keys (:554), focus/menu/block/neutral release (:566) |
| `CombatTests` / `NetworkCombatBallisticsTests` | OfflineSprintThrow (:486) / OnlineSprintThrow (:1019); target/attacker reconnect-during-throw (:910/:958) |
| `ThirdPersonCameraTests` | terrain occlusion (:183), local Sprint FX (:351), remote exclusion (:412), Online local/death (:429) |
| `NetworkRetainedReconnectTests` | version-minus-one rejected ProtocolMismatch (:251); sau bump 7 case này gửi 6 |
| `M5_4E_SecurityAcceptanceTests` | URL security + fail-closed backend-verified admission; evidence local trước merge E không thay smoke tích hợp sau #88 |

Paths fixtures: `Assets/_Project/Tests/EditMode/` và `Assets/_Project/Tests/PlayMode/`. Có test không đồng nghĩa đã PASS trên build triển khai. Checklist còn **NOT RUN trong task này**:

- [ ] Ghi SHA/source hash, OS, Unity target/subtarget, protocol7 và hash executable Windows Client + Windows/Linux `UNITY_SERVER`; không reuse server v6 hoặc client asset cũ.
- [ ] LAN discovery multi-instance (gameplay ports 7777–7784), room code/list/Direct Host+Port, 2+ Ready → Leader Start; Guest LAN không cần HTTP auth.
- [ ] AuthMenu Login/Register/Guest → MainMenu: RAM-only tokens, Logout/revocation/refresh generation; Guest Online bị chặn. Loopback HTTP dev hoặc public HTTPS cert-valid, không management secret trong client.
- [ ] Online allocate/ticket → Dedicated fail-closed admission, verified DisplayName/UserID, leader transfer; Directory REST5/RoomOwnerClaim2 cùng gameplay7. Direct production Dedicated không bypass ticket.
- [ ] Trên 5 đảo: walk/jump/Sprint qua gap, no idle Sprint, normal/Sprint throw 10/15 với upward3,5, collision/loot/respawn theo terrain; remote presentation không đổi local FOV. So sánh Offline/Online.
- [ ] Disconnect/reconnect trong grace15s, giữ life/resources/flights; reset held Shift/move/fire; chưa ACK/commit không được command. Version6 admission/resume bị reject, không phá retained slot.
- [ ] Death/respawn, round Ended/rematch, voluntary leave/empty reset và socket teardown; build server giữ collider nhưng không dựng visual FX.
- [ ] Linux POSIX0700/0600, TLS/proxy/cert/secret rotation và encrypted KCP/server identity + impairment/VPS được nghiệm thu riêng trước public WAN. Không dùng local HTTP PASS thay các mục này.

## DEBT-01 — backlog xác nhận F8 (không sửa code)

| Mục còn tồn tại | Bằng chứng tại main | Tác động/đề xuất tối thiểu, chưa phải lỗi runtime đã reproduce |
|---|---|---|
| Trùng setup clone URP material | `Networking/ArenaTerrainSurface.cs:195` (`CloneUrpMaterial`) và `Networking/ArenaObstacles.cs:222` (`MakeObstacleMaterial`) cùng clone/fallback Lit, BaseColor/Color/Smoothness | Rủi ro drift shader setup. Khi sửa visual tiếp theo, cân nhắc dùng chung phần trùng trong Networking; giữ texture-specific behavior, `!UNITY_SERVER` và cleanup riêng. Không thêm abstraction vào PR docs |
| Trùng assembly launch velocity | `Server/Combat/ServerCombatFlights.cs:47`–`:48` và `OfflineCombatFlights.cs:35`–`:36` cùng direction×speed + upward | Constants/ThrowSpeed **đã dùng chung SprintRules**; chỉ công thức ghép Vector3 còn trùng. Rủi ro parity drift khi thay physics; thêm parity assertion hoặc gom phần math thuần C# khi thực sự sửa trajectory |
| Unused legacy constant | `Shared/Domain/ArenaTerrain.cs:192` khai báo `HalfExtent=8.0`; tìm toàn `Assets/_Project` và `tools` không thấy caller | Có thể gây nhầm với bounds 5 đảo. Xác minh external tooling rồi xóa ở task code riêng; hiện không dùng làm arena extent |

Không ghi harmonic parameters là unused: `a1..a5/p1..p5` được đọc trong `RadiusAt` (`ArenaTerrain.cs:72`), Amplitude/WaveFrequency dùng trong `HeightAt` (:117), BottomInset dùng trong dựng cliff (`ArenaTerrainSurface.cs:127`, `:159`). Một số coefficient bằng 0 ở từng shape không phải bằng chứng dead code. Các mục backlog chưa được Project Owner đóng/duyệt lịch sửa.
