# AGENTS.md — Hướng dẫn Tự động Review Code (`SE2026-T17` / Small Arena)

## 1. Phạm vi & Bối cảnh Dự án
Tài liệu này quy định tiêu chuẩn review Pull Request cho dự án **Small Arena** (`Unity 6000.6.8f1`, `Mirror` + `KCP`, `Windows x64 Mono`).

### Baseline hiện hành — sau PR #88 / #90 (12/12/2026)

- `main@9b41173ec0607adaad5018a418435592b9f675ed` chứa Arena Islands & Sprint (#88, merge `bd3e0124422ceef971f7302d6178829d93035440`) và M5.4-E (#90). Auth/MainMenu/M5.4-A–E đã merge ở mức implementation; không tự đóng nghiệm thu VPS/WAN.
- Arena production có 5 đảo relief hữu cơ (Center/North/South/East/West), gap 2,4 m, 12–15 obstacles; `ArenaTerrain` thuần C#, `ArenaTerrainSurface` giữ MeshCollider trên `UNITY_SERVER` và tách visuals. `SprintRules` dùng chung Online authority/Offline; Left/Right Shift tăng speed ×1,6, jump height ×1,35, throw speed ×1,5; upward throw 3,5 m/s, chưa có stamina. `SprintSpeedFx`/FOV chỉ local presentation.
- **ReconnectProtocol.Version = 8** (bumped từ 7 qua NET-R02): `DedicatedRoomAdmissionRequest` đặt `ProtocolVersion` ở đầu struct trước `Claim` (`RoomOwnerClaim.ContractVersion = 2`), và `MovementInput` giữ thứ tự `Sequence, MoveX, MoveZ, JumpSequence, Sprint, LifeId, BindingGeneration`. Client và Dedicated phải rebuild cùng revision/protocol; owner/joiner/reconnect từ chối v7/v6. Không đồng nhất gameplay protocol với Directory REST v5 / `/v1/*` hoặc RoomOwnerClaim v2.
- Nguồn thông số, QA gaps và debt đã xác nhận: [baseline PR #88](docs/testing/arena-islands-sprint-baseline.md). Các luật M3 bên dưới là invariant không được tự đổi ngoài scope; chúng không thay thế profile weapon/arena mới đã được duyệt.

Tập trung phát hiện các lỗi thực tế do PR gây ra hoặc làm lộ ra liên quan đến:
- Tính đúng đắn của chức năng và nguy cơ hồi quy (regression) trên các mốc M1–M4.
- Ranh giới kiến trúc 7 assembly và hướng phụ thuộc.
- Quyền kiểm soát phía server (Server Authority) và đồng bộ mạng Mirror/KCP.
- Xác thực đầu vào, chống gian lận và bảo mật phiên (`ReconnectToken`, `RoomCode`).
- Vòng đời đối tượng Unity (`Awake`/`OnEnable`/`OnDisable`/`OnDestroy`), quản lý tài nguyên và dọn dẹp socket/event.
- Độ phủ kiểm thử tự động (EditMode & PlayMode) và tính tương thích ngược với CI.

---

## 2. Phân loại Mức độ Nghiêm trọng (Severity)
- **P0 - Nghiêm trọng (Critical):** Sập hệ thống, mất dữ liệu trận đấu, hoặc lỗ hổng bảo mật nghiêm trọng (ví dụ: chiếm quyền phiên `ReconnectToken`, client tự quyết định sát thương/điểm số).
- **P1 - Cao (High):** Hồi quy chức năng lớn, gãy luồng kết nối mạng/lobby/reconnect, hoặc vi phạm ranh giới assembly khiến CI thất bại.
- **P2 - Trung bình (Medium):** Lỗi logic cục bộ, rò rỉ event/socket khi teardown, hoặc vấn đề hiệu năng rõ rệt trong vòng lặp nóng.
- **P3 - Thấp (Low):** Vấn đề nhỏ nhưng có hướng khắc phục cụ thể, phạm vi ảnh hưởng hẹp.

*Nguyên tắc:* Phân loại đúng tác động thực tế, tuyệt đối không thổi phồng mức độ nghiêm trọng.

---

## 3. Quy tắc Bắt buộc của Dự án Small Arena

### 3.1. Kiến trúc 7 Assembly & Ranh giới Module
- Dự án khóa cứng **7 assembly** (`5` production + `2` test): `SmallArena.Shared.Protocol`, `SmallArena.Shared.Domain`, `SmallArena.Server`, `SmallArena.Networking`, `SmallArena.Client`, `SmallArena.EditMode.Tests`, `SmallArena.PlayMode.Tests` (`Client.UI` là namespace trong `SmallArena.Client`, không tạo `.asmdef` mới).
- **`SmallArena.Shared.Domain` và `SmallArena.Shared.Protocol` phải thuần C#:** Cấm tham chiếu `UnityEngine`, `Mirror`, hoặc gọi Unity API bên trong hai assembly này.
- **Không đưa file rác/tạm vào repo:** Từ chối ngay nếu PR chứa `Assets/_Recovery/`, `TestResults/`, `Builds/`, khoảng trắng thừa cuối dòng (`git diff --check`), hoặc làm gãy cấu trúc 6 tài liệu bắt buộc trong `tools/Verify-Scaffold.ps1`.

### 3.2. Server Authority & Đồng bộ Mạng (Mirror / KCP)
- **Server là nguồn chân lý duy nhất:** Mọi trạng thái cốt lõi (di chuyển, va chạm, sát thương, HP, hồi sinh, nhặt vật phẩm, bảng điểm, pha trận đấu, `RoomCode`, `ReconnectToken`) phải do server quyết định và kiểm tra. Client tuyệt đối không tự tính sát thương, điểm số hay kết quả thắng/thua.
- **Kiểm tra quyền sở hữu & thế hệ gắn kết (`BindingGeneration` / `CT-205`):** Xác thực `isOwned` / `connectionToClient` trước khi xử lý `[Command]`. Từ chối các gói tin từ kết nối cũ đã bị thu hồi quyền.
- **Luật M3 & Hợp đồng M4 (`docs/protocol/protocol.md`, `tv2-004-contracts.md`, `tv1-m4-contracts.md`):**
  - Không tự ý thay đổi thông số cận chiến mặc định của M3 (`H10 / D1 / C1 / R1.8`, buff `D2`) nếu PR không thuộc phạm vi điều chỉnh combat được duyệt.
  - Bảo toàn giới hạn `4` người chơi/phòng, điều kiện Ready/Start tối thiểu `2` người, và các cờ CLI `--arena-*` dùng cho CI harness.
  - Với Reconnect (M4.3): phải khóa input (`ShotRequestGate` và di chuyển) cho đến khi client nhận và xác nhận (ACK) `MatchBaselineSnapshot`.

- UI M6/M7 (models, maps, characters, Settings, HUD): follow [SA-UI design system](docs/ui/ui-design-system.md); preserve headless and auth guards.

### 3.3. Vòng đời Unity & Hiệu năng
- **Đăng ký/Hủy đăng ký sự kiện đối xứng:** Mọi event đăng ký trong `OnEnable` / `Start` phải được hủy trong `OnDisable` / `OnDestroy`.
- **Dọn dẹp tài nguyên mạng & UI:** Đóng sạch socket UDP (`LanRoomDirectoryService`), dừng coroutine/timer polling khi rời màn hình hoặc teardown scene; đặt lại input đang giữ (di chuyển/bắn) khi mất kết nối để tránh kẹt phím.
- **Hiệu năng vòng lặp nóng:** Tránh cấp phát bộ nhớ (allocation/LINQ) không cần thiết hoặc truy vấn `FindObjectOfType` / `GetComponent` lặp lại trong `Update` hoặc `FixedUpdate`.

### 3.4. Kiểm thử & Cổng CI
- Mọi thay đổi hành vi runtime phải đi kèm bài test tương ứng ở `EditMode` (logic domain thuần C#) hoặc `PlayMode` (tích hợp mạng/UI/scene), không dùng `[Ignore]` để né lỗi trên test dự án.
- Không làm thay đổi quy trình CI hiện tại (`Git diff`, `Static quality`, `Unity EditMode and PlayMode`, `CI Quality Gate`) trừ khi PR chuyên về hạ tầng CI.

---

## 4. Định dạng Kết quả Review

### Tổng quan (Overview)
- Tóm tắt mục đích của Pull Request.
- Liệt kê các thành phần/assembly chính bị ảnh hưởng.
- Nêu các thay đổi hành vi đáng chú ý.

### Các vấn đề cần xử lý (Actionable Findings)
Với mỗi vấn đề tìm thấy, trình bày đủ các mục sau (ưu tiên comment trực tiếp vào từng dòng file khi giao diện hỗ trợ):
- **Mức độ & Tiêu đề ngắn gọn:** (Ví dụ: `[P1] Chưa khóa ShotRequestGate trước khi nhận MatchBaselineAckMessage`)
- **Vị trí:** `đường/dẫn/tệp.cs:dòng`
- **Mô tả & Bằng chứng trong code:** Trích dẫn đoạn logic gây lỗi.
- **Điều kiện xảy ra & Tác động:** Khi nào lỗi kích hoạt và hậu quả đối với trận đấu/người chơi.
- **Đề xuất khắc phục:** Hướng sửa cụ thể, bám sát kiến trúc dự án.

*(Nếu không phát hiện vấn đề nào cần sửa, ghi rõ "Không phát hiện vấn đề nào cần khắc phục" — không tự bịa lỗi cho đủ bố cục).*

### Đánh giá Kiểm thử (Test Assessment)
- Các bài test đã thêm mới hoặc cập nhật.
- Các kịch bản biên quan trọng còn thiếu (đặc biệt là edge case đa người chơi, rớt mạng, teardown).
- Giới hạn của việc kiểm chứng (nếu chỉ review tĩnh mà chưa chạy Unity Test Runner).

### Kết luận Review (Review Conclusion)
Chọn một trong bốn trạng thái sau:
- **APPROVE:** Không có lỗi chặn (blocking issues).
- **APPROVE WITH NOTES:** Chỉ có lưu ý nhỏ (P3), không chặn merge.
- **REQUEST CHANGES:** Có lỗi P0/P1/P2 cần sửa trước khi merge.
- **INCOMPLETE:** Thiếu dữ liệu/ngữ cảnh để đánh giá đầy đủ.

---

## 5. Nguyên tắc Ràng buộc Khi Review
- Không bịa đặt lỗi, số dòng hay bằng chứng không có trong diff/mã nguồn.
- Không báo lỗi chỉ vì sở thích phong cách cá nhân nếu không vi phạm quy ước dự án.
- Không khẳng định bài test đã pass nếu chưa thực sự chạy kiểm thử.
- Không tự ý sửa đổi mã nguồn trong quá trình đóng vai trò reviewer; quyền quyết định merge cuối cùng thuộc về thành viên nhóm (`@xzviett`, `@HoangLong205`, `@tasdus-117`).
