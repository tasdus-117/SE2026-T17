# TV3 — Online Hub và dedicated lobby

Ngày 08/12/2026; base `origin/main` `1e360daf0f2739f66beec3a2b103a069694ed000` (PR72). Nhánh `codex/tv3-online-hub`; evidence dưới đây được ghi trước commit. Kết quả dưới đây thuộc working tree có source manifest/diff riêng, không chứng nhận binary chỉ từ SHA base.

## Trạng thái hiện hành

Code baseline đã có `HttpRoomDirectoryService`, allocate/resolve, owner admission, generation fencing, dedicated boot và server leadership. Các mô tả chưa có HTTP adapter trong tài liệu UI/M5-00 là ghi nhận lịch sử ở source cũ.

Thay đổi TV3 này:

- Tách lỗi/trạng thái list khỏi thao tác Create/Join và validation. Polling không khóa hai thao tác, không thay lỗi room code bằng lỗi service. Lỗi cùng loại ở lần retry tiếp theo vẫn hiển thị; có hướng phục hồi cho full/in-progress/no-capacity/access-denied/version/service-timeout.
- Phân biệt tải list, list trống và Online chưa cấu hình. Khi nút đang focus bị khóa, chuyển focus sang Back để hủy hoặc LAN khi Online unavailable; modal vẫn ưu tiên.
- Dedicated lobby có thông báo đổi Leader dựa trên room epoch và `PlayerSessionId` từ server. Không thông báo ở render đầu/new room; reconnect đổi connection ID không tạo thông báo giả hoặc tự lấy quyền. Badge/Start/Return tiếp tục theo snapshot server.
- Leave hint phân biệt LAN host đóng room, LAN guest rời room, Online creator/leader/client rời dedicated room, và offline kết thúc solo match. Lobby về Hub, menu trong trận về Main Menu.
- Client hỗ trợ file public URL theo môi trường; không thêm settings screen, endpoint mặc định hay credential vào asset.

Directory REST đang nhận `protocolVersion=5`; đây là contract của directory, không suy ra từ reconnect protocol và không đổi version/schema trong công việc này. Public errors hiện không có Retry-After/deadline cho retry; UI không tạo countdown.

## Cấu hình client phát hành

Thứ tự ưu tiên **CLI `--directory-url` > env `SMALLARENA_DIRECTORY_URL` > `StreamingAssets/ClientDirectory.json` > Online unavailable**. Env có mặt với chuỗi rỗng chủ động tắt fallback. Dedicated server dùng cấu hình riêng hiện có, không đọc fallback client.

File JSON chỉ có public URL:

```json
{"directoryUrl":""}
```

TV1 phải cung cấp **URL gốc HTTPS thật** trước khi điền giá trị. Không có deployment URL được xác nhận trong task này, nên không ship endpoint giả. URL không có path riêng, query, fragment hoặc user info; HTTP chỉ cho loopback, theo validator hiện hành. Không đặt bearer token, OwnerKey hoặc ReconnectToken trong file, URL, clipboard hay log.

Hai cách đóng gói cùng một file:

1. Trước build: đặt tại `Assets/StreamingAssets/ClientDirectory.json`, để Unity tạo/giữ `.meta`, rồi chạy pipeline build hiện có.
2. Sau build Windows: tạo `SmallArena_Data/StreamingAssets/ClientDirectory.json` cạnh dữ liệu của `SmallArena.exe`. Có thể phân phối cùng binary cho từng môi trường mà không rebuild.

File vắng, JSON hỏng hoặc URL file không hợp lệ: Online unavailable, vẫn dùng LAN/offline. CLI/env không hợp lệ vẫn bị validator từ chối theo behavior cũ; không âm thầm bỏ qua override sai.

Chạy client với service loopback:

```powershell
.\SmallArena.exe --directory-url http://127.0.0.1:18080 -screen-fullscreen 0 -screen-width 1280 -screen-height 720
```

Hoặc đặt env cho process client rồi mở game, vào Multiplayer → Online:

```powershell
$env:SMALLARENA_DIRECTORY_URL = 'http://127.0.0.1:18080'
.\SmallArena.exe
```

## Setup local thật

Trong `services/room-directory`, với Go đã có:

```powershell
$env:ROOM_DIRECTORY_ADDR = '127.0.0.1:18080'
go run ./cmd/room-directory
```

Trong thư mục build Windows, khởi động process dedicated riêng:

```powershell
.\SmallArena.exe -batchmode -nographics --dedicated-server --port 28777 --public-host 127.0.0.1 --directory-url http://127.0.0.1:18080 -logFile dedicated-local.log
```

Mở hai client thường với URL trên. Client A vào Online → Create Room; B Join bằng code/list, Ready cả hai rồi Leader Start. Leader rời: B tiếp tục trên server, UI phản ánh leader mới. Không đưa token server vào client. Chế độ directory không đặt admin token chỉ dành cho loopback dev; giữ bearer/env hiện có cho môi trường triển khai thật.

Đây là local HTTP + dedicated/KCP, không phải Internet acceptance. Public deployment/WAN encryption, Linux/VPS/CD và nghiệm thu nhiều máy thuộc dependency TV1.

## Kiểm chứng working tree

- Baseline trước sửa: Online Directory + Pocket Arena UI + Multiplayer Hub **23/23 PlayMode pass**, 0 skip.
- RED native: lỗi validation bị polling thay thế; focus Online unavailable rỗng; thiếu leader/Leave hint; pause hint thiếu hậu quả Leave. Một test hủy resolve đã pass trên code cũ và được giữ làm regression.
- RED domain bổ sung: retry cùng lỗi lần hai kẹt thông báo Creating; fallback public URL chưa tồn tại. Đã sửa trạng thái theo từng attempt.
- Hai giả định fixture được sửa: wire peer mở server sau resolve callback (manager từ chối connect nếu đã có server active); Escape phải chờ baseline-ready. Không nới product guard.
- Targeted cuối: **73/73 PlayMode pass**, 0 fail/skip; full EditMode **413/413 pass**, 0 fail/skip. XML gate hiện có pass.
- Full PlayMode cuối (`playmode-final`): **618 tổng, 616 pass, 0 fail, 2 vendor skip**; trong đó **614 project pass**, 0 project skip. Strict XML gate hiện có pass.
- EditMode chạy lại khi bàn giao (`editmode-handoff`): **413/413 pass**, 0 fail/skip; strict XML gate pass.
- Windows x64 Mono player build (`windows-build`): **Succeeded, 0 errors, 15 warnings**, Unity 6000.6.8f1. Build không có public deployment URL. Cấu hình loopback dùng cho QA đã được gỡ sau thử nghiệm.
- Gate tĩnh lượt đầu: scaffold 7 asmdefs/1637 metadata pairs; input; strict Roslyn đủ 7 project assemblies; arena configuration; **7756 layout assertions** pass. Roslyn/probe compile không thay native runtime test.

Evidence local ở checkout gốc `TestResults/OnlineHub/`: mỗi lượt `validate.ps1` ghi `base-sha.txt`, `source.diff`, `source-manifest.json` (SHA256), XML/log riêng. Không commit TestResults/Builds. Chỉ so sánh manifest của lượt đó với source bàn giao; kết quả lịch sử M5-03 được giữ nguyên.


## Bàn giao sau khi tiếp tục ngày 08/12/2026

Đã kiểm tra player Windows thật với directory HTTP và dedicated KCP riêng trên loopback. Client A 1280×720 đọc URL từ file JSON trong build, client B 1920×1080 dùng CLI. Ảnh PNG nằm tại checkout gốc `TestResults/OnlineHub/rendered/`; không đưa thư mục này vào Git.

| Kịch bản | Expected / Actual quan sát được | Evidence |
| --- | --- | --- |
| Không có cấu hình Online, 720p | Create/Join/Refresh khóa; hướng dẫn chọn LAN; LAN và Back vẫn có sẵn — đúng | `03-online-unconfigured-720.png` |
| URL từ file, directory có list rỗng, 720p | Hiện list trống, Create Room dùng được — đúng | `04-online-file-empty-720.png` |
| Chưa có server capacity; Create hai lần | Cả hai lần hiện lỗi có hướng thử lại, không kẹt Creating — đúng | `05-no-capacity-720.png`, `06-no-capacity-retry-720.png` |
| Server xuất hiện; Create lại, 720p | Có tiến trình Creating rồi vào room 1/4, Leader và leave hint dedicated — đúng | `07-create-progress-720.png`, `08-dedicated-leader-720.png` |
| Client 1080p xem list và Join | Room hiện đúng code; vào lobby 2/4, guest chờ Leader, không thông báo promotion ở lần render đầu — đúng | `10-room-list-1080.png`, `11-guest-lobby-1080.png` |
| Leader rời lobby | Người rời về Hub; client còn lại vẫn kết nối, trở thành Leader và hiện thông báo — đúng | `12-leave-returns-hub-720.png`, `13-leader-transfer-1080.png` |
| Creator cũ Join lại, hai client Ready và Leader mới Start | Người quay lại là guest; trận bắt đầu; sau một round cả hai trở lại lobby; Leave từ lobby về Hub — đúng | `14-rejoin-guest-720.png`, `15-both-ready-1080.png`, `16-returned-lobby-720.png`, `17-post-round-leave-hub-720.png` |

Giới hạn kiểm chứng: phím Escape gửi qua Computer Use không mở menu trong trận và cũng không kích hoạt Escape ở lobby, trong khi mouse click hoạt động. Đã làm mới focus/binding và thử cả hai API Computer Use; chưa xác định được nguyên nhân, nên không chứng nhận physical keyboard/pause/resume acceptance từ lượt player này. Test native dùng Input System vẫn kiểm chứng được Escape, pause hint theo session, giữ baseline gate, xóa input và resume không phát lại nút đang giữ. Cần thử bàn phím thật trước khi đóng phần nghiệm thu input; không sửa hoặc nới guard dựa trên lỗi nhập phím chưa rõ nguyên nhân.

Source C#/scene/prefab khớp manifest của `playmode-final` và `windows-build`. Ba khác biệt hash raw ở `PC_RPAsset.asset`, `UniversalRenderPipelineGlobalSettings.asset`, `GraphicsSettings.asset` đã đối chiếu: chỉ LF/CRLF, cả nội dung hiện tại và snapshot đều khớp Git HEAD sau chuẩn hóa newline. EditMode được chạy lại vì fixture PlayMode đã được tách sau lượt EditMode cũ. Source manifest, diff, hash binary và hash ảnh cuối nằm trong evidence `handoff-*`.

Dependency còn lại: TV1 cung cấp public HTTPS directory URL và kiểm chứng Internet/WAN trên hạ tầng triển khai; lượt loopback này không thay cho nghiệm thu đó. Tại thời điểm thu evidence, chưa commit, push, tạo PR, đổi issue hay deploy. Checkout gốc và render texture ban đầu được giữ nguyên. Các process QA và file URL loopback tạm đã được dọn.

Gate bàn giao cuối (`static-handoff`): scaffold **7 asmdefs / 1636 metadata pairs**, compile đủ 7 assembly với project warnings là errors, input gate, arena configuration **5465 assertions**, layout **7755 assertions** và `git diff --check` đều pass. Render texture checkout gốc vẫn có SHA256 `27A52B9AA99BA6DFA6501E10B83B5261A075C2CE8C9AC6603D60526D8A586680`.


## Ảnh dành cho review PR

Ba ảnh chọn từ lượt player loopback được lưu cùng source để reviewer có thể xem mà không cần thư mục TestResults local:

- [Online chưa cấu hình, 720p](evidence/online-hub-20261208/03-online-unconfigured-720.png).
- [Danh sách Online, 1080p](evidence/online-hub-20261208/10-room-list-1080.png).
- [Thông báo chuyển Leader, 1080p](evidence/online-hub-20261208/13-leader-transfer-1080.png).


## Kiểm chứng trước khi mở PR

Sau khi người dùng cho phép commit, push và mở PR, đã chạy lại toàn bộ native Unity suites trên cùng mã nguồn runtime: **EditMode 413/413 pass**, **PlayMode 616 pass / 0 fail / 2 vendor skip**, trong đó **614 project pass / 0 project skip**. Strict XML gate, scaffold, input, strict compile đủ 7 assembly, arena configuration/layout và `git diff --check` đều pass. Evidence local: `TestResults/OnlineHub/publish-*`; bản tóm tắt hash và kết quả ở [verification.json](evidence/online-hub-20261208/verification.json).

Review tĩnh độc lập không tìm thấy vấn đề cần khắc phục; đây không phải chữ ký nghiệm thu của thành viên nhóm. Sáu file Unity settings chỉ thay newline/serialization đã được đối chiếu, backup local và khôi phục về HEAD; không đưa vào commit. Source runtime và scene/prefab của build/ảnh đã bàn giao không đổi. Không build lại hoặc ghi hình lại trong bước xuất bản PR. Bàn phím thật và public URL/WAN vẫn còn giới hạn đã nêu ở trên.
