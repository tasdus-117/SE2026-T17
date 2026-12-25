# M5.4 — Security-First Auth và User System (SEC-ADR-01–07)

Baseline: `main` **9b41173ec0607adaad5018a418435592b9f675ed**, đối chiếu ngày **12/12/2026**, chứa PR #88 Arena Islands & Sprint (`bd3e012`), PR #89 M5.4-D3 và PR #90 M5.4-E. A–E đã merge ở mức implementation, không đồng nghĩa VPS/WAN/encrypted KCP đã nghiệm thu. [Baseline/QA/debt PR #88](../testing/arena-islands-sprint-baseline.md) xác nhận gameplay ReconnectProtocol7; Directory REST5 / RoomOwnerClaim2 / HTTP `/v1/*` giữ hợp đồng độc lập.

## Trạng thái và nguồn chuẩn

| Phần | Trạng thái implementation | Nguồn chính |
|---|---|---|
| M5.4-A | Hoàn tất, đã merge | `services/room-directory/internal/auth/`: SQLite, Argon2id, opaque sessions |
| M5.4-B | Hoàn tất, đã merge | `internal/directory/{allocation,tickets}.go`: quota, generation, single-use proof |
| M5.4-C | Hoàn tất, đã merge | `ArenaTicketAdmission`, `TicketConsumptionClient`, `ServerLobbyController`, `ServerReconnectController` |
| M5.4-D/D2/D3 | Hoàn tất, đã merge | RAM-only `ClientAuthSessionStore`, `AuthSessionCoordinator`, `ClientAccountRuntime`, AuthMenu/MainMenu/profile UX |
| M5.4-E | Đã merge PR #90; evidence local trước merge được giữ cuối trang, chưa chứng nhận deployment | `DirectoryTransportPolicy`, `internal/httpapi/security.go`, `M5_4E_SecurityAcceptanceTests` |
| M6 deployment acceptance | **PENDING / public WAN release BLOCKED** | Chứng chỉ/reverse proxy thực tế, encrypted KCP + server identity, Linux/VPS, impairment, rotation/drain/rollback |

[M5-00](m5-dedicated-server-cd.md) giữ vai trò spec/audit lịch sử. Những giới hạn cũ về chưa có account/database trong M5-00 không mô tả implementation hiện tại. Lệnh runtime: [README gốc](../../README.md), [Go service](../../services/room-directory/README.md).

## Trust boundary và invariants

```mermaid
flowchart LR
    C[Unity Client: tokens chỉ trong RAM] -->|HTTPS public / HTTP loopback dev| P[HTTPS reverse proxy]
    P -->|private upstream + header được overwrite| G[Go Auth + Directory]
    G --> S[(SQLite WAL)]
    G --> R[RAM Registry: rooms / quotas / tickets]
    C -->|single-use ticket / encrypted WAN game transport required| U[Unity Dedicated]
    U -->|HTTPS management bearer / ticket consume| P
```

- Giữ 7 asmdef; Shared.Domain/Protocol thuần C#. Game state, combat và authority vẫn do Unity server quyết định.
- User access/refresh token, management secret, owner proof và reconnect token là các credential riêng. Không dùng RoomCode, DisplayName hoặc connection ID làm bằng chứng account.
- Client không giữ management secret; Dedicated không nhận user access/refresh token hay password/hash. Secret không vào source, asset, PlayerPrefs, disk token cache hoặc log.
- Go authenticate SQLite **trước** registry mutex; không chạy SQL/Argon2 trong registry lock. HTTP session không quyết định HP/score hoặc thay thế retained game session.

## SEC-ADR-01 — Admission ticket tách khỏi HTTP login

`POST /v1/rooms/allocate` và `POST /v1/rooms/{roomId}/tickets` yêu cầu user Bearer. Ticket opaque CSPRNG32 byte/43 Base64URL, TTL **30s**, bound `(UserID, AuthSessionID, RoomID, AllocationGeneration, ProtocolVersion=5)`; registry giữ hash SHA-256.

Dedicated gọi `POST /v1/internal/tickets/consume` bằng management Bearer, body `{ticket,roomId,allocationGeneration,protocolVersion,admissionAttemptId}`. Consume atomic, từ chối replay/expired/cross-room/stale generation; trả `{userId,username,displayName,authSessionId}` đã xác minh. Body strict JSON tối đa8192 bytes. Admission timeout5s và connection/attempt/generation fencing ngăn commit response muộn.

Directory retry proof được mã hóa trong RAM; idempotency không biến ticket đã dùng thành proof mới. `releasedAdmissions` heartbeat dùng hash/generation/attempt receipt để không giải phóng nhầm admission khi replay bị từ chối. Ticket identity là snapshot khi issue; logout không tự thu hồi ticket chưa dùng trong TTL30s hiện tại.

## SEC-ADR-02 — HTTPS, trusted proxy và game transport

**Unity:** `DirectoryTransportPolicy.Validate` được dùng qua `DirectoryConnectionOptions.Read` bởi client auth, directory browser/reporter và ticket-consumption HTTP client. HTTP chỉ cho hostname `localhost` hoặc IP loopback (IPv4/IPv6); mọi domain/IP public hoặc LAN khác bắt buộc HTTPS. Không DNS-resolve để đoán loopback. Reject malformed URL, userinfo, path/query/fragment, whitespace/control/backslash. Không có cờ bỏ qua HTTPS. URL sai bị từ chối trước HTTP/credential transmission. Redirect bị tắt; TLS dùng certificate validation mặc định của platform, không trust-all callback.

**Go:** mặc định `ROOM_DIRECTORY_ADDR=127.0.0.1:8080`. Backend Go vẫn HTTP, **không tự terminate TLS**. Bind non-loopback chỉ được phép khi cấu hình cả `ROOM_DIRECTORY_TRUSTED_PROXIES` (IP/CIDR cụ thể, cấm wildcard `/0`) và `ROOM_DIRECTORY_AUTH_TOKEN`. Startup validate trước khi mở SQLite/listener.

- Proxy mode: chỉ peer trong allowlist được gửi đúng một `X-Forwarded-Proto: https` và đúng một `X-Forwarded-For` chứa một IP hợp lệ. Cấm chuỗi comma/duplicate headers. Proxy phải overwrite, không append header do client gửi.
- Chỉ sau xác minh proxy mới chuyển IP đã xác minh vào `RemoteAddr` cho rate limits. Header forwarded từ peer khác bị bỏ qua; HTTP không thuộc loopback-dev/trusted-HTTPS-proxy bị từ chối403 trước handler/body. Không dùng mọi XFF như peer identity.
- `/v1/internal/*` fail-closed401 nếu management secret thiếu/sai, kể cả loopback. `/healthz` cho phép private HTTP readiness, không chứa auth/room state. Management register/heartbeat cũ chỉ giữ dev-open semantics trong loopback mode không secret.
- Middleware đặt `X-Content-Type-Options: nosniff`, `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, CSP `default-src 'none'; frame-ancestors 'none'`; HSTS khi TLS/trusted HTTPS. Error HTTP là code cố định, không lộ SQL/DB paths/credentials.

**Game WAN chưa được chứng nhận:** HTTPS control plane không mã hóa Mirror/KCP. Prefab KCP hiện tại chưa được task này chuyển sang encrypted transport/pinned server identity. **Không public WAN gameplay** trước khi M6 hoàn tất encrypted game transport, admission/reconnect proof capture/replay review và network budgets. Không tuyên bố SEC-ADR-02 public deployment đã PASS chỉ từ local HTTP tests.

### Contract VPS reverse proxy cho M6

1. Client/Dedicated dùng origin `https://directory.example.com`, certificate chain hợp lệ (TLS1.2+), không public HTTP credential endpoints. Rotation có readiness/rollback; không log Authorization/body auth/ticket.
2. Go upstream chỉ loopback cùng host hoặc private container bridge; không publish backend port8080 ra Internet. Upstream off-host cần TLS/mTLS hoặc encrypted tunnel, không dựa vào LAN plaintext.
3. Cấp management secret qua deployment secret store cho Go và Dedicated, không đưa vào Unity client. Allowlist proxy IP cụ thể; firewall chặn direct backend. `/v1/internal/` cần thêm network/IP ACL tại proxy và vẫn bắt buộc Bearer.
4. Proxy phải đặt lại header, ví dụ trong location proxy HTTPS:

```nginx
proxy_set_header X-Forwarded-Proto $scheme;
proxy_set_header X-Forwarded-For $remote_addr;
proxy_set_header Forwarded "";
proxy_pass http://127.0.0.1:18080;
```

Go cùng host cấu hình `ROOM_DIRECTORY_ADDR=127.0.0.1:18080`, `ROOM_DIRECTORY_TRUSTED_PROXIES=127.0.0.1/32,::1/128` và management secret. Không bật wildcard proxy trust. Sau CDN, chỉ dùng real-IP rewriting khi đã allowlist CDN; backend không tự parse/trust chuỗi proxy tùy ý. Cloudflare HTTP proxy không proxy raw KCP UDP.

## SEC-ADR-03 — RAM-only tokens, rotation và session generations

Access opaque32 byte TTL15m; refresh idle60m/absolute8h, chỉ hash trong SQLite. Atomic refresh rotation và family-reuse revocation giữ nguyên. Client single-flight refresh với lead60s; `ClientAuthSessionStore.Generation` fencing giữ late response không đổi/xóa phiên mới. Logout bounded5s, chờ/join refresh trước revocation, local cleanup trong finally; backend outage không được treo UI hoặc tái sử dụng refresh proof cũ.

Profile revision độc lập token generation: PATCH tên không reset tokens/expiry, refresh đến muộn không kéo tên đã lưu về giá trị cũ. HTTP auth expiry không tự ngắt trận hoặc bỏ qua **ReconnectProtocol7**, grace15s, BindingGeneration và baseline ACK/commit (reliable sender cap8192 bytes). Wire movement có Sprint trước LifeId/BindingGeneration; v6 peers bị reject ở admission/resume. HTTP/ticket protocolVersion vẫn5, không gán theo gameplay7.

## SEC-ADR-04 — Password, profile và bounded resource usage

Username ASCII3–20; password **15–128 Unicode scalars**, không ép composition, embedded common-password denylist. Argon2id PHCv19 salt16 byte, mặc định m32768KiB/t2/p2/key32. Login policy không chặn gửi existing credentials ngắn trước generic server verification.

Register có thể bỏ displayName (mặc định username); field legacy được cung cấp giữ trim/printable2–20. `PATCH /v1/auth/display-name` cần user Bearer, trim/printable2–24, SQLite authoritative; profile/ticket validators thống nhất24.

Hash semaphore/queue mặc định2/16, wait≤3s, saturation503 Retry-After; IP/account limits trước hashing và dummy verification cho unknown user. Login5/IP/phút, register3/IP/giờ; profile10/user/phút và30/IP/phút. Maps/TTL hữu hạn; limits process-local. XFF chỉ ảnh hưởng peer identity qua middleware trusted-proxy ở SEC-ADR-02.

## SEC-ADR-05 — SQLite và secret isolation

Pure-Go modernc SQLite, WAL/busy_timeout5000/foreign_keysON; migrations versioned, một DB connection, parameterized queries, transaction ngắn. Parent POSIX0700/DB0600; parent đã có không private bị từ chối, không nới permission checks. Windows Chmod không thay NTFS ACL. DB/WAL/SHM không commit. POSIX permission branches cần Linux execution trong M6; Windows pass không phải chứng nhận Unix permissions.

Cleanup worker theo server context, HTTP drain trước close DB. Dedicated chỉ giữ verified game identity, không giữ password/user HTTP bearer. Secret rotation/restart/quota reconciliation thực tế là deployment acceptance M6.

## SEC-ADR-06 — Quota, allocation fencing và verified identity

User tối đa1 room, gồm reservation/pending ticket/active membership; reservation30s. `Idempotency-Key` scoped user/auth-session, TTL60s, không allocate server thứ hai khi retry cùng proof chưa dùng. Generation tăng khi lease mới; room delete/TTL/reset và released-admission receipts cleanup quota/tickets. Restart/multi-replica reconciliation chưa được nghiệm thu.

`ServerLobbyController` dùng claims từ backend, không tin tên/ID client. Duplicate UserID bị từ chối; retained session bind verified UserID ngoài reconnect proof và BindingGeneration. Tên profile mới được backend đọc khi issue ticket tiếp theo, không dùng DisplayName để cấp Leader.

## SEC-ADR-07 — Bắt buộc xác thực Online & Quyền Guest Offline/LAN (M6-UI-09 / M7.2)

AuthMenu cung cấp **Sign In**, **Create Account** và lựa chọn phụ **Play as Guest (Offline & LAN only)**. Tham số legacy `--arena-*` không tự động mở phiên Online; fixture giả chỉ hoạt động trong Unity Editor chạy test (`-runTests`). Dedicated Server (`IsDedicatedServer == true`) tự khởi động độc lập và **luôn fail-closed** bắt buộc single-use admission ticket từ `/v1/internal/tickets/consume`.

- **Tách biệt trạng thái Guest (`GuestSession` vs `AuthenticatedUserSession`):** Guest tồn tại hoàn toàn trong RAM với định danh cố định `Guest-XXXX` (không cho sửa DisplayName trên `MainMenu`) và `GuestId` CSPRNG 43 ký tự; **tuyệt đối không** tạo token giả, không ghi đĩa/PlayerPrefs, không gọi `/v1/auth/*` hay `/me/settings`. `OnlineAuthorized` luôn bằng `false` với Guest; thoát Guest (`ExitGuestToAuth`) xóa sạch trạng thái RAM mà không gọi `/v1/auth/logout`.
- **Phạm vi được phép cho Guest:** `MainMenu`, `Singleplayer`, `Tutorial` (không ghi `PUT /me/tutorial-completion`), `Settings` cục bộ theo thiết bị (`ClientSettingsService.Shared.Activate(null)` — không đồng bộ cloud, không rò rỉ cache tài khoản), và **Offline LAN Listen Server**. `MultiplayerHub` mở thẳng chế độ **LAN** cho Guest; tab **Online** và mọi lời gọi `AllocateOnlineRoom`/`ResolveOnlineRoom` vẫn bị chặn hoàn toàn với nút quay lại `AuthMenu`.
- **Offline LAN Listen Server (`!IsDedicatedServer`):** vẫn dùng `LanChallenge` theo connection (`Nonce` 32 ký tự + `HostUserId`, để trống khi Host là Guest) mà không thay đổi wire format hay `ReconnectProtocol.Version` (`13`). Khi cả hai bên đã xác thực và client gửi `AdmissionTicket` không rỗng, host vẫn gọi `/v1/auth/lan-consume` và **từ chối** ticket giả/replay/hết hạn. Khi Host hoặc Peer ở chế độ Guest hoặc VPS không truy cập được, client gửi `AdmissionTicket = ""` (không gọi `/v1/auth/lan-proof`); listen host tự cấp danh tính tạm thời duy nhất (`Guest-XXXX` + `UserId`/`AuthSessionId` CSPRNG không trùng lặp trong phòng, không tin tên/ID do client gửi). Host bảo toàn giới hạn `4` người, quy tắc Ready/Start, `BindingGeneration`, và cửa sổ giữ chỗ reconnect 15 giây theo `UserId` do server cấp. **Giới hạn mô hình đe dọa:** tương tự M6-UI-09, KCP trên LAN không mã hóa nên không chống MITM trên mạng không tin cậy và không chống listen host bị xâm nhập; Dedicated/Online vẫn tách biệt hoàn toàn và không chấp nhận Guest.

Settings API xác định chủ sở hữu từ phiên HTTP. Cache local là dữ liệu tùy chọn không có quyền xác thực, bảo vệ quyền ghi liên tiến trình bằng OS handle độc quyền (`.cache.lock`, `FileShare.None`, tự giải phóng khi tiến trình thoát/crash) cùng file `.tmp` định danh duy nhất + `.bak` atomic; tiến trình thứ hai mở cùng thư mục báo `Cache locked` (chạy song song cần tách `SMALLARENA_SETTINGS_DIR`). Khi `Detach()` gặp lỗi ghi đĩa, pending edits vẫn được giữ trong bộ nhớ theo `UserId` bất biến để khôi phục khi đĩa ghi lại được mà không rò rỉ sang tài khoản khác (không cam kết bền vững qua crash tiến trình nếu đĩa chưa ghi được). Xung đột keybind đồng thời giữ nguyên scalar edits hợp lệ và bộ keybind hợp lệ của server, báo trạng thái `Keybind conflict` nêu rõ action xung đột, dừng retry tự động vô hạn cho tới khi người dùng rebind/reset/retry. Settings lỗi không được ngắt trận.

## Ownership và security acceptance gate

- TV1: Go/Auth/SQLite/network security, admission/reconnect và deployment contract; TV3: auth/profile UX; TV2: gameplay giữ nguyên.
- Go: `go test -race ./...` gồm `internal/httpapi/security_test.go`, auth no-store/rate/error tests, actual single-use/cross-room/expired ticket tests và existing SQLite/rotation/concurrency tests.
- Unity: strict7/7 assemblies; chỉ filter `M5_4E_SecurityAcceptanceTests` cho EditMode và PlayMode. URL validation không gửi HTTP trước rejection; Dedicated missing/replayed/expired proof fail-closed và valid proof bind backend identity.
- Gate local PASS không thay full CI regression hoặc M6 cert/VPS/encrypted-KCP/Linux/impairment acceptance. Không giảm CI thresholds, không thêm Ignore/skip để đạt gate.
- Kết quả local 11/12/2026: Go race **51 top-level tests / 91 test-subtest nodes**, 0 failed; Unity filter EditMode **19/19**, PlayMode **2/2**, 0 failed/inconclusive/skipped và XML gate PASS. Strict compile **7/7**, scaffold và layout **7.901 assertions** PASS. Windows TDM-GCC dùng `go test -race -ldflags=-linkmode=external -json ./...` để tránh lỗi native loader; không đổi cấu hình CI/Linux.
