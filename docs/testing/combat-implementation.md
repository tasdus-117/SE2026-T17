# Combat implementation — delta from d2245ca

> C?p nh?t 02/12/2026: lu?t m?t v? kh? h?u h?n, offline parity v? camera orbit thay th? h??ng d?n Q/ammo/cursor b?n d??i. Xem [h?nh vi v? ki?m ch?ng hi?n h?nh](single-weapon-orbit.md). C?c s? li?u b?n d??i l? b?ng ch?ng l?ch s? tr??c thay ??i n?y.
Requested scope and acceptance criteria are the user specification dated 2026-12-01. No new dependencies, assemblies, inventory slots or CI changes. Existing uncommitted ProjectSettings and root prefab edits are preserved. Git publication follows the user's subsequent explicit request for a new PR; merging remains a separate decision.

## Design and assumptions

- Keep the Domain configuration constructor opt-in; enable ranged on the production root prefab. Host configuration is authoritative.
- Extend the existing loot identity for both moving bullets and thrown weapons. Server owns swept collision, lifetime, current position, velocity and damage; replicas only draw the replicated sample. This reuses registered spawning and late-join state rather than introducing a second network spawning system.
- Bullet: 24 m/s, zero gravity over 30 m, radius 0.04 m. Throw: facing × 10 m/s + up × 3 m/s, gravity 18 m/s², radius 0.12 m. No ricochet damage. First solid impact consumes damage eligibility, including protection/invalid targets. A thrown item can continue falling with environment-only collision, then becomes an E pickup.
- G throws only the equipped gun or M3 buff stick, for exactly 1 damage. Gun ammo and the shared attack deadline travel with the item; pickup takes the later of player/item deadlines. Throw consumes one shared 1 s action deadline, including an empty gun. The buff lease transfers to the dropped stick; loss outside the arena starts its existing 30 s respawn.
- Facing is normalized mouse aim sent by the existing input collector over an owner/life/binding/age/replay validated reliable Command, independent of movement/camera orientation. The server derives muzzle and velocity. Legacy J melee keeps world +Z geometry.
- Each flight captures attacker session/life/binding and the target life roster at launch. Attacker death/disconnect/rebind disables pending damage permanently. Round end/teardown removes all flights/drops. Maximum 64 round objects; bullet lifetime 1.25 s; thrown item lifetime 30 s, flight cutoff 4 s, void cutoff y < -10.
- Existing AttackExecutedEvent becomes action acceptance; delayed impact has its own observer event and owner confirmation. No local prediction. BeanVisual alone composes combat with locomotion; primitive gun/ammo geometry requires no packages.
- Expected LAN presentation skew is bounded operationally by 20 ms physics ticks + 16.7 ms send cadence + transport/interpolation and frame time, measured in the actual run; no same-frame guarantee or lag compensation.

## Short implementation plan

- [x] Domain: tests then atomic throw/reclaim, shared cooldown, buff lease transitions; run Run-DomainTests.ps1.
- [x] Network/server: delayed bullets, validated facing/throw, swept collision and lifecycle fences, persisted flight state; focused native PlayMode tests.
- [x] Presentation/input: G action in existing collector, gun/ammo/stick silhouettes, hand poses/recoil/throw, impact-only hit confirmation; native regression and visual inspection.
- [x] Verify: git diff --check, Verify-Scaffold.ps1, strict compile, Domain, full native EditMode/PlayMode; Windows build, MainMenu Editor and separate host/join processes, record evidence and limitations below.

Commands follow README section 5, using tools/Resolve-UnityEditor.ps1. Results and any unverified criteria are recorded below as they occur. Builds, TestResults and logs stay ignored.

## Evidence

- RED Domain: 360 passed, 1 failed; ranged projectile speed expected 24, existing hitscan value 0.

## Cách chơi và policy vật thể

Unity Hub → SE2026-T17 (6000.6.8f1) → scene MainMenu → Play → Multiplayer → Host Room; player khác Join phòng LAN/code → cả hai Ready → Host Start Match. Không cần `--arena-ranged-combat`; cờ cũ vẫn tương thích. WASD/Space di chuyển/nhảy, LMB ngắm và đánh/bắn, J melee legacy +Z, E nhặt, Q đổi, G ném. Domain constructor vẫn giữ mặc định opt-in; prefab production do host chọn cấu hình.

Vật thật được chuyển **loadout → flight → pickup → được nhặt/dọn**. Tay không không ném được. Gậy chỉ mang buff khi ở loadout; ném chuyển lease xuống map, không giữ buff trên người. Súng nằm đất giữ đúng số ammo và deadline, không tự nạp đầy. Súng rơi void/hết lifetime mất trong round đó; gậy buff bị mất khởi động lại respawn 30 s hiện có. Không có damage khi chạm lại vật đã impact hoặc nằm đất. Attacker mất life/binding/disconnect thì hủy khả năng gây damage đang chờ; vật ném vẫn có thể rơi thành pickup. Hết round dọn tất cả.

Đạn là sphere sweep rời rạc ở physics tick 20 ms, tối đa 30 m/1,25 s; không có lag compensation, prediction hoặc rollback. Client ngoại suy tối đa 40 ms từ sample server, không tự quyết va chạm. Vật ném dùng trọng lực và dừng ở sàn, không có ricochet damage; có thể được dọn nếu không dừng trong 4 s. Đây không phải mô phỏng Rigidbody đầy đủ và không hứa đồng bộ cùng một frame.

## Nghiệm thu thực tế

Source nghiệm thu: `d2245ca` cộng diff combat; tại thời điểm đo chưa commit. Build/source manifest local được ghi vào `TestResults/Combat/source-identity.json`.

Content SHA256 của `.cs/.asmdef/.prefab/.unity/.inputactions/.mat` dưới `Assets/_Project`: `c935e56737cf33c5ec1ca9db8d17c26c03545ab6e2fc7cec3f20053bc682e753`; đối chiếu từng file với validation copy: **0 khác biệt**. SHA256 executable RunD: `8060790b33cf3ca520e289bf961094e2ed5473c7fad5d6148d8489e96055d27b`. Hai helper tooling riêng được liệt kê trong manifest, không nằm trong production Assets.

- Native full trên project gốc trước hai chỉnh sửa cuối HUD/feedback: EditMode **364/364**, PlayMode **496 pass / 0 fail / 2 vendor skip** (494 project pass). Hai skip thuộc Input System, không tính là pass.
- Sau sửa vị trí HUD và bỏ báo Missed khi đạn đang bay: regression **71/71 pass**; có RED native riêng cho cả hai lỗi. **Full suite cuối PASS** trên validation copy cùng source gameplay/tests: EditMode **364/364**, PlayMode **498 tổng / 496 pass / 0 fail / 2 vendor skip** (494 project pass, 2 vendor pass). Chạy 01/12/2026, PlayMode kết thúc 23:53 giờ Việt Nam. XML: `TestResults/Combat/Final-EditMode.xml`, `Final-PlayMode.xml`; logs: `Logs/Combat-Final-*.log`. `Assert-UnityTestResults.ps1` đã kiểm cả XML, giữ floor 261 EditMode và 408 tổng/406 project PlayMode. Không project skip, không `[Ignore]` mới, không giảm assertion authority.
- Gate bàn giao: `git diff --check`, `Verify-Scaffold.ps1`, strict compile **7/7 assembly** và Domain **364/364** đều đạt sau chỉnh sửa source cuối. Shared.Domain/Protocol không tham chiếu engine; không đổi package/asmdef/CI. ProjectAuditorSettings/QualitySettings chưa commit của người dùng được giữ nguyên; Unity có thể đánh dấu lại ProjectSettings do serialization, không có semantic diff trong file đó.
- Windows x64 Mono validation build thành công, **0 errors / 0 warnings**, Unity 6000.6.8f1. Instrumentation chỉ có trong bản sao kiểm chứng, được bật bằng `--combat-smoke`; gameplay không thay bằng fake damage/physics. Fixture đặt vị trí trên server; hành động đi qua owner Commands và KCP thật.
- **RunD: PASS 26 mục**, hai process độc lập cùng executable, localhost KCP UDP 27944, render 960×640, không inject latency/loss. MainMenu → Host/Join → Ready/Start, gun/ammo pickup, Q, host bắn/ném → Join nhận, Join bắn/ném → Host nhận, throw/fire cooldown race, duplicate throw, giữ ammo 23 rồi 22 khi nhặt lại, melee đồng thời, ném khi chạy lùi, hụt rồi nhặt đồng thời chỉ một owner, Leave Match và teardown không còn actor/flight ở cả hai phía.
- Hai observer nhận cùng **12 action/impact IDs**, không duplicate. Độ lệch thời điểm nhận đo bằng UTC cùng máy: mean **9,67 ms**, max **16,00 ms**. Đây là skew nhận event, không phải phép đo độ lệch pixel/pose hay cam kết mạng Internet. Sample state mỗi 20 ms; frame/render và interpolation có thể thêm trễ.
- Log `flight-evidence.json` ghi nhận mỗi viên đạn có **5 vị trí khác nhau** trước impact: Host shot **167,91 ms**, Join shot **160,66 ms** từ acceptance tới impact ở fixture khoảng 5 m. Hai lượt ném trúng có 21/20 sample bay, impact sau **414,21/388,74 ms**. Đây là trạng thái đường bay thật, không phải tracer hitscan.
- **Editor thực tế:** mở từ Unity Hub, mở MainMenu, Play, Multiplayer/Host; player thường không có cờ harness/ranged tìm phòng qua LAN và Join, Ready/Start bằng UI. Quan sát arena/pickup/HUD, remote gun và HP host 8/10. Không đóng Editor đang có thao tác người dùng.

Ảnh thực tế local (BMP là framebuffer game, JPG là cửa sổ Editor):

Ảnh đưa vào PR để review trực tiếp: [Host bắn](evidence/combat-20261201/host-shot.png), [Join quan sát Host bắn](evidence/combat-20261201/join-observes-host-shot.png), [Host quan sát Join ném](evidence/combat-20261201/host-observes-join-throw.png), [Editor: súng remote và HP](evidence/combat-20261201/editor-remote-gun.jpg). Ảnh chỉ chuyển BMP sang PNG hoặc sao chép JPG; không chỉnh sửa nội dung framebuffer.

- `TestResults/Combat/RunD/host-action-3-1.bmp`, `join-action-3-1.bmp`: gun, recoil/muzzle và đạn trên hai camera.
- `TestResults/Combat/RunD/host-action-4-2.bmp`, `join-action-4-2.bmp`: Join ném, replica quan sát.
- `TestResults/Combat/RunD/host-action-3-3.bmp`, `join-action-3-3.bmp`: melee đồng thời.
- `TestResults/Combat/EditorEvidence/editor-and-join.jpg`, `editor-remote-gun-hp8.jpg`: Editor từ Hub và player thường, remote gun/HP.
- `TestResults/Combat/RunD/summary.json`, `*-events.jsonl`, `*-frames.jsonl`: assertions, timestamps, loadout/HP/facing/flight states. RunB/RunC được giữ làm bằng chứng lần thử chưa đạt: fixture ném khỏi sàn và helper thoát sai luồng; RunD sửa fixture/helper, không nới assertion gameplay.

## Lệnh thực thi và tái lập

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Resolve-UnityEditor.ps1
git diff --check
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Verify-Scaffold.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Compile-UnityAssemblies.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-DomainTests.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/Combat/verify-native.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File TestResults/Combat/verify-final.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-WindowsStandalone.ps1 -ProjectPath TestResults/Combat/ValidationProject
python -u tools/Run-CombatStandaloneSmoke.py --player TestResults/Combat/ValidationProject/Builds/WindowsStandalone/SmallArena.exe --results TestResults/Combat/RunD --port 27944
```

Hai script `verify-*.ps1` là orchestration local đã chạy, nằm trong thư mục ignored. Lệnh Unity tương ứng theo README: `Unity.exe -batchmode -nographics -projectPath <project> -runTests -testPlatform EditMode|PlayMode -testResults <xml> -logFile <log>`, không `-quit`.

Để tái lập smoke từ clone: copy `Assets/`, `Packages/`, `ProjectSettings/` vào một validation project riêng dưới TestResults; copy `tools/CombatStandaloneSmoke.cs` vào `Assets/_Project/Scripts/Client/`, `tools/CombatSmokeSetup.cs` vào `Assets/_Project/Scripts/Networking/` của **bản sao**, rồi gọi build ở trên và chọn một results directory mới. Không thêm helper vào production Assets. Không mở hai Editor trên cùng project.

## Giới hạn còn lại

Chưa đo trên hai máy LAN riêng, mạng có jitter/loss, hoặc dedicated-server process riêng. Late join/reconnect/ACK, ownership/life, scoring, rematch và locomotion được native tests kiểm tra; chưa quay lại từng tình huống đó bằng hai camera trong smoke RunD. Chưa đo sai số vị trí muzzle bằng pixel hay thời điểm pose theo từng frame. Các giới hạn này không được suy thành đã pass chỉ từ test gọi hàm trực tiếp.

Đã tự rà soát correctness, ranh giới 7 assembly, quyền server/validation, vòng đời và giới hạn tài nguyên. Đạn/throw đều dùng một pipeline damage; actor context bị thu hồi không được chuyển kill credit sang life/binding mới. Query 128 collider đầy thì chặn, số vật round tối đa 64. Không thêm inventory framework, dependency, headshot, ricochet hoặc tuning melee mới. Builds/TestResults/logs không được đưa vào git; PR được tạo theo yêu cầu tiếp theo của người dùng, không tự merge.

## PR #59: sửa theo review Codex

- [Cache hướng sau J](https://github.com/tasdus-117/SE2026-T17/pull/59#discussion_r4757883980): đối chiếu cả facing authoritative trước khi bỏ qua mouse aim không đổi. Sau khi melee legacy tạm quay +Z, server nhận lại hướng chuột; lần G tiếp theo dùng hướng đã đồng bộ. Giữ giới hạn gửi 30 Hz và toàn bộ gate ownership/binding/life/ACK.
- [Kết quả melee legacy](https://github.com/tasdus-117/SE2026-T17/pull/59#discussion_r4757883989): dùng kết quả damage authoritative để ghi target/life, damage thực tế và Normal/Buffed/Elimination vào event trước RPC. Tái sử dụng `ResolveExecution`; giữ geometry M3, cooldown và deduplicate theo target. Mỗi đòn vẫn có một action event; nếu trúng nhiều đối thủ, event mô tả đối thủ cuối cùng nhận damage thành công.
- Native RED: **5/5 fail đúng lỗi**, gồm mouse đứng yên → J → G, thường/buff/kết liễu với target nhiều collider, và hit confirmation qua Mirror đến native client không phải host. Sau sửa, **5/5 pass**, không skip. XML local: `TestResults/Combat/Review-red.xml`, `Review-green.xml`.
- Full native PlayMode sau sửa: **503 tổng / 501 pass / 0 fail / 2 vendor skip**, gồm **499 project pass**, không project skip. `Assert-UnityTestResults.ps1 -XmlPath TestResults/Combat/Review-full.xml -MinPassedCount 501 -MinProjectPassedCount 499` đạt; đây là floor local, không đổi floor workflow. Log: `Logs/Combat-Review-full.log`. Chạy lại bằng `Unity.exe -batchmode -nographics -projectPath <project> -runTests -testPlatform PlayMode -testResults <xml> -logFile <log>`, không `-quit`.
- Strict compile 7 assembly, scaffold, 45 input assertions và Domain **364/364** đạt. Không đổi package, assembly, workflow hoặc floor CI.
- Chưa chạy lại hai standalone process hay chụp hình mới cho riêng bản sửa review này; bằng chứng hai process phía trên thuộc lần nghiệm thu trước đó.

### Review tiếp theo: pickup và điểm ngắm chuột

- [Vật bay che lựa chọn E](https://github.com/tasdus-117/SE2026-T17/pull/59#discussion_r4758248950): nearest pickup bỏ qua `IsFlying` và `IsBullet`; giữ nguyên guard trên server. Ba regression qua native client/transport kiểm tra bullet đang bay, vũ khí đang bay và bullet đã ngừng bay gần hơn vật dưới đất.
- [Parallax ở nòng lệch vai](https://github.com/tasdus-117/SE2026-T17/pull/59#discussion_r4758248961): mouse fire truyền hướng và khoảng cách ngắm; server dựng lại điểm ngắm từ tâm authoritative và tính trajectory từ nòng tới điểm đó. Giữ API gửi hướng (`AimDistance = 0`) cho callers/harness cũ. `IShotAimPointSink` là capability tùy chọn của sink hiện tại, không thêm collector.
- Khoảng cách ngắm hợp lệ `[0, 30]` m; client clamp điểm ngoài range, server từ chối NaN/infinity/âm/>30 trước ammo/cooldown. Không nhận client origin, velocity hoặc damage. Host/client cần rebuild cùng source vì wire `ShotIntent` có thêm field; range, speed, lifetime, muzzle clearance và toàn bộ gate phiên vẫn giữ nguyên.
- Native RED: ba case E thất bại, hai case cursor đo trajectory lệch **0,42 m**, một case intent khoảng cách giả mạo tiêu ammo sai. GREEN: **6/6 pass**, gồm đường đạn đi qua điểm chuột ở hai mép target cách 6 m và gây đúng 1 damage; intent sai không tiêu ammo/cooldown hay sinh bullet, intent hợp lệ tiếp theo vẫn bắn được. XML local: `Review-next-red.xml`, `Review-distance-red.xml`, `Review-next-green.xml` dưới `TestResults/Combat`.
- Full native sau sửa: EditMode **364/364** (`Review-next-edit.xml`), PlayMode **509 tổng / 507 pass / 0 fail / 2 vendor skip**, gồm **505 project pass**, không project skip (`Review-next-full.xml`). Đã kiểm XML PlayMode với floor local 507/505 và EditMode 364/364; workflow CI giữ nguyên. Logs: `Logs/Combat-Review-next-*.log`. Lệnh Unity như phần trên, dùng `-testPlatform EditMode` hoặc `PlayMode` trên project gốc; không mở Editor thứ hai.
- Strict compile 7 assembly, Domain **364/364**, scaffold và 45 input assertions đạt. Không đổi package/assembly/workflow/floor CI. Chưa chạy lại hai standalone process hoặc chụp ảnh mới cho bản sửa này.
