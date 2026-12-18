# ENV-01 — Starter Meadow, Concept V3

Baseline `9589dd1` đã hợp nhất PR #120. Starter Meadow là đảo trung tâm của Arena_MVP. Các đảo vệ tinh giữ hình dạng, tọa độ và vật cản theo seed cũ.

## Địa hình và va chạm

- Đường biên bản play scale X/Z ×1,13 quanh gốc. Tâm và mặt phẳng thi đấu ở y=0. Vòng bán kính 6 m phẳng, chuyển dần sang relief cũ đến 8 m. MeshCollider, kiểm tra biên và bot dùng cùng cấu hình `ArenaTerrain`.
- Giữ nguyên bảy điểm làm phẳng cho spawn đã có, ngưỡng rơi −5 m và luồng chuyển đảo theo stage. Baseline dùng vực mở giữa các đảo và không có cầu để nối lại. Khoảng vực ngắn hơn nhưng vẫn lớn hơn tầm nhảy sprint cộng 1,5 m.
- Thay 4–7 vật cản hỗn hợp ngẫu nhiên của đảo trung tâm bằng hai thân cây capsule nhỏ và hai tảng đá sphere ở rìa. Colliders bám mẫu cây/đá hiện có, kiểm tra clearance trước khi đặt. Giữ thứ tự lấy số ngẫu nhiên của baseline cho các vật cản đảo vệ tinh.

## Hiển thị

- Mặt đấu dùng map 1024² có mạch lát đá, họa tiết sao la bàn và đường chuyển sang cỏ. Hoa và bụi cỏ thấp tránh vòng đấu và vùng spawn góc. Cây/đá dùng asset procedural hiện hành.
- Vách xếp lớp cỏ, đất và đá có ba LOD. Vách, bậc rêu, mảnh đá trôi và hai thác là mesh client-only, không có collider hoặc nguồn sáng mới. Normal map vách 512², mipmap và lọc anisotropic 4×. Dùng chung material và shader cuộn UV cho hai thác, một thác đổ thẳng và một thác qua bậc.
- Các mesh và material riêng thuộc vòng đời của `ArenaTerrainSurface`; không cập nhật mesh trong mỗi frame. Dedicated chỉ tạo mesh gameplay.

## Đo và tái kiểm tra

Diện tích gross là tổng diện tích tam giác mặt trên chiếu xuống XZ. Diện tích net trừ hình chiếu collider cây/đá/hộp của layout seed 42, không trừ vùng dành riêng cho spawn vì người chơi vẫn đi được. Khoảng cách vực lấy mẫu contour 128 điểm mỗi đảo. Ảnh và số đo Unity Editor ghi ở `TestResults/ENV01/`. Các góc máy dùng cùng vị trí, scene, seed và độ phân giải trước/sau. Số liệu Editor gồm cả overhead của Editor và không thay thế benchmark Standalone.


| Seed 42 | Baseline | Concept V3 |
|---|---:|---:|
| Kích thước X × Z | 21,822 × 20,743 m | 24,659 × 23,440 m |
| Diện tích gross | 395,596 m² | 505,137 m² (+27,69%) |
| Diện tích net | 390,929 m² | 502,949 m² (+28,65%) |
| Vực ngắn nhất | 10,000 m | 8,600 m |
| Cao độ tâm | 0 m | 0 m |
| Vật cản Starter Meadow | 6 | 4 |

Benchmark Unity Editor 6000.6.8f1 trên i5-12450H và RTX 3050 Laptop. Mỗi mẫu lấy 90 frame sau 25 frame làm ấm, trong cảnh offline ở pha chuẩn bị với camera cố định.

| Góc / kích thước | FPS | Median / P95 (ms) | Draw calls | Tam giác | RAM Unity (MiB) |
|---|---:|---:|---:|---:|---:|
| combat 1920x1080 | 43.77 → 20.35 | 14.58 / 69.65 → 13.26 / 243.38 | 440.0 → 519.0 | 1120213.0 → 1356237.0 | 621.9 → 616.7 |
| overview 1920x1080 | 107.01 → 115.85 | 8.83 / 14.26 → 8.46 / 11.32 | 432.0 → 432.0 | 656135.0 → 660503.0 | 621.9 → 616.7 |
| underside 1920x1080 | 108.00 → 95.96 | 8.32 / 15.52 → 9.98 / 13.76 | 583.0 → 585.0 | 1141781.0 → 1199343.0 | 622.0 → 616.7 |
| neighbor 1920x1080 | 109.68 → 106.02 | 8.23 / 12.69 → 9.02 / 12.86 | 579.0 → 575.0 | 1204773.0 → 1261451.0 | 622.0 → 616.7 |
| combat 1280x720 | 86.09 → 104.54 | 7.77 / 14.82 → 9.39 / 12.91 | 440.0 → 519.0 | 1120213.0 → 1356237.0 | 622.2 → 616.9 |
| overview 1280x720 | 115.26 → 98.26 | 7.23 / 11.46 → 8.11 / 12.45 | 432.0 → 432.0 | 656135.0 → 660503.0 | 622.0 → 616.9 |
| underside 1280x720 | 115.19 → 92.92 | 8.06 / 14.06 → 9.17 / 18.02 | 583.0 → 585.0 | 1141781.0 → 1199343.0 | 622.0 → 616.9 |
| neighbor 1280x720 | 86.44 → 91.41 | 9.88 / 25.60 → 10.20 / 15.71 | 579.0 → 575.0 | 1204773.0 → 1261451.0 | 621.9 → 616.9 |

Một số góc vượt mục tiêu median +10%. P95 ở góc combat 1080p có spike lớn khi Editor chạy cùng tác vụ biên dịch. Cần phép đo Standalone riêng để kết luận chi phí GPU/CPU. Ảnh so sánh nằm trong `TestResults/ENV01/{before,after}/`.

## R01 — Sửa kiểm tra layout và hoàn thiện hiển thị

- Verify-ArenaLayout biên dịch `ArenaTerrain` và `SprintRules` cùng verifier. Cổng kiểm tra đủ năm đảo hợp lệ và khoảng cách giữa các cạnh mesh theo dữ liệu thực. Reference `BaselineMeadow` vẫn phục vụ bố trí đảo vệ tinh. Lỗi regex cũ tái hiện trên commit review và đã được loại bỏ.
- Tầm nhảy lấy vận tốc ngang tối đa 8 m/s, chiều cao sprint 1,62 m và trọng lực 20 m/s². Cận trên dùng chênh cao lớn nhất của cả hai mesh theo từng chiều, cộng hai lần bán kính + skin width của capsule. Test CharacterController mô phỏng giữ sprint và hướng thẳng qua vực đến khi xuống dưới FallHeight. Kiểm tra này áp dụng cho sprint-jump không có xung lực combat.
- `StarterMeadowPaving.png` và `StarterMeadowNormal.png` là asset nén có mipmap và anisotropic 4×. Client nạp asset sẵn thay vì tạo pixel, normal map và upload mỗi lần dựng đảo. `StarterMeadowWater.mat` tham chiếu shader WaterfallRibbon để player build giữ shader.
- Vách có bụi cây, rễ và dây rủ gộp vào mesh theo LOD. Cây dùng canopy mesh tròn nhẹ hơn và chỉ thân cây đổ bóng. Đá bo tròn và có rêu. Hai thác dùng chung material, có nguồn nước và bọt ở LOD gần. LOD xa giảm số đỉnh và bỏ lớp bọt riêng. Không thêm vào collider layout.
- Preflight Dedicated bị chặn do máy thiếu Unity Linux Dedicated Server Build Support Mono. Compile với `UNITY_SERVER` kiểm tra được việc tách mã hiển thị, nhưng không thay runtime smoke.

### Standalone R01

Hai player Windows x64 Mono có BuildReport Succeeded, 0 lỗi và 0 cảnh báo. Benchmark D3D11 trên RTX 3050 Laptop dùng bản sao validation, cùng seed 42, script camera, thiết lập và 180 frame sau 60 frame làm ấm cho mỗi góc. Bản baseline khôi phục source địa hình và vật cản từ `9589dd1`. Cờ cục bộ `--burst-disable-compilation` được áp dụng như nhau sau khi hai build mặc định gặp khóa file cache Burst. Script chụp và cấu hình máy chỉ tồn tại trong bản sao.

VSync thực tế là 1 trên màn 144 Hz, không có FPS cap riêng (−1). Vì vậy median xấp xỉ 6,94–6,95 ms cho cả hai. Dữ liệu cho thấy GPU combat cao hơn nhẹ và draw calls giảm, nhưng không đủ để kết luận ngân sách median ở chế độ uncapped. Counter GC theo frame không có trong player này.

| Độ phân giải / góc | FPS | Median / P95 (ms) | CPU / GPU (ms) | Draw / SetPass | Tam giác | RAM Unity (MiB) |
|---|---:|---:|---:|---:|---:|---:|
| 1280 combat | 142.44 → 142.43 | 6.94 / 6.95 → 6.94 / 6.95 | 6.98 / 1.21 → 6.98 / 1.24 | 524.4 / 206.1 → 508.6 / 223.1 | 1,285,081 → 1,436,783 | 376.3 → 379.4 |
| 1280 neighbor | 144.02 → 144.02 | 6.94 / 6.95 → 6.94 / 6.95 | 6.94 / 1.56 → 6.94 / 1.60 | 585.8 / 217.7 → 546.9 / 210.8 | 1,303,976 → 1,181,329 | 382.9 → 381.8 |
| 1280 overview | 144.02 → 144.02 | 6.94 / 6.95 → 6.94 / 6.95 | 6.94 / 1.41 → 6.94 / 1.41 | 427.6 / 126.3 → 423.7 / 124.3 | 652,253 → 643,964 | 383.3 → 383.5 |
| 1920 combat | 142.44 → 141.66 | 6.94 / 6.95 → 6.95 / 6.95 | 6.99 / 1.86 → 7.02 / 1.98 | 557.4 / 230.9 → 394.5 / 167.3 | 1,455,358 → 1,395,508 | 378.8 → 363.6 |
| 1920 neighbor | 144.02 → 144.02 | 6.95 / 6.95 → 6.94 / 6.95 | 6.94 / 1.49 → 6.94 / 1.51 | 559.0 / 198.7 → 533.0 / 209.8 | 1,237,863 → 1,218,426 | 383.2 → 371.4 |
| 1920 overview | 144.02 → 144.02 | 6.95 / 6.95 → 6.94 / 6.95 | 6.95 / 1.35 → 6.94 / 1.35 | 427.9 / 126.4 → 423.6 / 125.3 | 652,283 → 643,962 | 381.5 → 371.7 |

Thời gian từ yêu cầu tải scene đến hết frame đầu giảm 4.025,0 → 3.870,1 ms ở 720p và 3.908,0 → 3.717,2 ms ở 1080p. Phép đo bao gồm cả scene và shader, không tách riêng texture upload hay cấp phát lúc load. Ảnh, CSV, BuildReport và log ở `TestResults/ENV01/R01/`. Ảnh gần hai thời điểm xác nhận cuộn UV tại thác bậc. Thác đứng và thác bậc đều xuất hiện trong góc nhìn ngang và từ xa.

| Cặp mép mesh | Khe chính xác (m) | Tầm ra / về có tính capsule (m) | Biên nhỏ nhất (m) |
|---|---:|---:|---:|
| Meadow / Twin Hills | 8,7016 | 7,9369 / 8,4912 | 0,2104 |
| Meadow / Crater Bowl | 8,6790 | 8,2665 / 8,1334 | 0,4125 |
| Meadow / Diagonal Ridge | 8,6042 | 8,0369 / 8,3559 | 0,2484 |
| Meadow / Stepped Plateau | 8,6843 | 7,9574 / 8,4246 | 0,2597 |

Bảng khe mesh dùng phép đo cạnh-đoạn trên polygon 64 cạnh của MeshCollider. Số 8,600 m ở báo cáo Concept V3 đến từ lấy mẫu contour liên tục.

## R03 — Hoàn thiện thác nước và nghiệm thu

PR #121 tại commit `6d668a4` đã có CI run `50262851625` thành công trước khi sửa R03. R02 giữ snapshot spawn từ Awake và fixture camera căn trục ném. R03 chỉ thay shader, material, mesh trang trí và kiểm thử tương ứng.

Thác Starter Meadow giữ nguyên tuyến ribbon từ R01. Material `StarterMeadowWater` bật biến thể `_MEADOW_EFFECTS` của shader WaterfallRibbon bằng tham chiếu asset hiện có. UV2 phân biệt ribbon, bọt mặt nước và billboard sương. Vertex shader xoay billboard theo camera; fragment shader làm mờ biên và cuộn noise theo thời gian. Hiệu ứng dùng chung material và cùng mesh, không có component Update riêng.

- LOD gần có ribbon 5 cột đỉnh, bọt ở nguồn và bậc, sương nhẹ. LOD trung có ribbon 3 cột và bọt ít đỉnh hơn. LOD xa chỉ giữ ribbon chuyển động, ngưỡng cuối bằng 0 để silhouette còn hiện ở xa.
- Không đổi `ArenaTerrain.cs`, collider, bố trí vật cản, tọa độ đảo vệ tinh hay texture đã bake. Diện tích gross +27,69%, net +28,65% ở seed 42, bốn vật cản, hai thác, không cầu. Khe mesh nhỏ nhất 8,6042 m, biên an toàn sprint-jump nhỏ nhất 0,2104 m theo R01/R02.
- Dedicated compile tiếp tục dùng `UNITY_SERVER`. Smoke thực tế bị chặn vì thiếu module `LinuxStandaloneSupport/Variations/linux64_server_mono` của Unity 6000.6.8f1. Cần cài module tương ứng qua Unity Hub, sau đó chạy `tools/Build-LinuxDedicatedServer.ps1` và thử server trong môi trường Linux với Directory đã cấu hình.


### Benchmark Standalone R03 (uncapped)

Hai b?n Windows x64 Mono strict build th?nh c?ng, 0 l?i/c?nh b?o. B?n baseline d?ng source ENV tr??c thay ??i t?i `9589dd1`; b?n cu?i d?ng source R03. C?ng b?n sao validation, RTX 3050 Laptop D3D11, seed 42, ba process ??c l?p m?i ?? ph?n gi?i cho m?i b?n, 60 frame warm-up v? 180 frame ?o m?i g?c. Harness ri?ng ch? ph?c v? ?o, d?ng profile t?m, VSync = 0, targetFrameRate = -1 v? `--burst-disable-compilation` cho c? hai b?n v? kh?a cache Burst ?? g?p ? l?n build tr??c. FPS l? trung b?nh theo ba l?n, c?c ch? s? kh?c l? median c?a k?t qu? m?i l?n. C?c bot v?n ch?y trong scene th?c, n?n t?i combat c? dao ??ng.

| ?? ph?n gi?i / g?c | FPS | Median / P95 (ms) | CPU / GPU (ms) | Draw / SetPass | Tam gi?c (ngh?n) | Unity native (MiB) | Kho?ng median 3 l?n (ms) | Delta median |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 1280 combat | 273.3 ? 234.6 | 3.54/4.43 ? 3.87/5.16 | 3.60/1.16 ? 3.98/1.14 | 612.4/257.5 ? 553.2/254.1 | 1554.5 ? 1486.9 | 382.2 ? 371.1 | 3.46?3.85 ? 3.68?4.55 | +9.32% |
| 1280 neighbor | 262.5 ? 261.9 | 3.57/4.41 ? 3.73/4.65 | 3.66/0.86 ? 3.73/0.90 | 578.9/198.0 ? 507.9/187.2 | 1307.2 ? 1231.3 | 387.7 ? 375.8 | 3.42?4.11 ? 3.46?3.94 | +4.48% |
| 1280 overview | 303.7 ? 302.6 | 3.31/4.34 ? 3.14/4.13 | 3.35/0.66 ? 3.19/0.66 | 384.3/94.8 ? 378.9/96.8 | 610.6 ? 601.9 | 385.6 ? 375.0 | 3.07?3.4 ? 2.98?3.67 | -5.14% |
| 1920 combat | 213.0 ? 248.8 | 4.88/6.73 ? 4.11/5.90 | 4.51/2.00 ? 4.08/2.08 | 582.0/252.6 ? 485.6/214.4 | 1525.9 ? 1356.4 | 381.2 ? 379.2 | 4.54?5.52 ? 3.96?4.77 | -15.78% |
| 1920 neighbor | 218.7 ? 226.9 | 4.69/6.41 ? 4.20/7.18 | 4.53/1.47 ? 4.43/1.70 | 513.3/185.1 ? 541.6/218.5 | 1178.2 ? 1223.0 | 383.4 ? 382.8 | 4.48?5.13 ? 3.95?4.56 | -10.45% |
| 1920 overview | 238.4 ? 277.5 | 4.20/5.96 ? 3.68/5.21 | 4.22/1.28 ? 3.57/1.41 | 372.8/95.5 ? 373.1/94.6 | 600.9 ? 596.8 | 383.0 ? 381.9 | 4.03?4.5 ? 3.62?3.78 | -12.38% |


C? s?u k?ch b?n ??t ng?n s?ch median +10% theo ph??ng ph?p tr?n. Combat 720p s?t ng??ng (+9,32%); GPU time ? 1080p t?ng nh? v? P95 neighbor t?ng. Kh?ng k?t lu?n ??y l? b?o ??m tr?n m?i c?u h?nh. Counter GC/frame, texture memory v? mesh memory ri?ng kh?ng kh? d?ng ? release player. T?ng native memory ?? ?o ???c.

### Kh?i t?o v? teardown

Th?i gian marker (ms), cold / reload, baseline ? R03. SharedTextureInit g?m vi?c t?o texture d?ng chung v? g?i upload ph?a CPU; kh?ng ?o ri?ng upload GPU. MeadowDecorInit n?m trong VisualInit. Scene load g?m c?c h? th?ng c?n l?i.

| ?? ph?n gi?i | Scene load cold | TerrainInit | ColliderMesh | SharedTextureInit | VisualInit | MeadowDecorInit R03 |
|---|---:|---:|---:|---:|---:|---:|
| 1280 | 5235.1 ? 3789.4 | 234.29/25.43 ? 221.74/25.03 | 38.02/4.71 ? 31.99/4.21 | 59.59/0.62 ? 57.17/0.91 | 169.16/6.38 ? 165.69/12.39 | 17.55/5.15 |
| 1920 | 3032.2 ? 3160.1 | 232.53/20.13 ? 232.97/19.29 | 33.47/4.73 ? 26.56/3.31 | 55.19/0.81 ? 52.20/0.53 | 175.87/5.90 ? 184.79/9.08 | 22.86/4.91 |


?nh th?c t? v? CSV t?i `TestResults/ENV01/R03/{baseline,final}/{1280,1920}/run1..3/`, b?ng t?ng h?p `summary.json`. Hai c?p `continuous.png` / `continuous_motion.png` v? `cascade.png` / `cascade_motion.png` ghi h?nh ri?ng th?c ??ng v? th?c b?c. Player ghi shader supported=True v? effects=True. G?c th?c ??ng b? ??o l?n c?n che m?t ph?n, HUD respawn c? th? xu?t hi?n trong ?nh v? scene v?n ch?y combat; hi?u ?ng s??ng r?t nh?, kh?ng ?? ?? x?c nh?n r? to?n b? s??ng ? t?t c? kho?ng c?ch ch? b?ng ?nh. GPU shader bi?n th?, UV2 v? LOD ???c ki?m tra t? ??ng ri?ng. T?ng h?p ?nh `contact-1280.jpg` v? `contact-1920.jpg`. C?n l?u ? s? kh?c bi?t pixel gi?a hai ?nh kh?ng t? n? ch?ng minh h??ng cu?n UV; h??ng xu?ng ???c x?c ??nh t? t?a ?? UV v? c?ng th?c shader.

### Tr?ng th?i ENV-01

| M?c | Tr?ng th?i | B?ng ch?ng / gi?i h?n |
|---|---|---|
| 01.1 | PASS | Gross +27,69%, net +28,65%; R03 gi? geometry R02. |
| 01.2 | PASS | B?n v?t c?n, kh?ng c?u, khe 8,6042 m; gi? ki?m ch?ng spawn v? nh?y R01/R02. |
| 01.3 | PASS | Motif ?? ph?ng, trung t?m m? v? chuy?n m?u c?. |
| 01.4 | PASS | C?y/??/th?m th?c v?t ngo?i vi ?? ho?n thi?n R01; ?nh R03. |
| 01.5 | PASS | Th?n ??o nhi?u l?p, ba LOD, t?i nguy?n trang tr? kh?ng collider. |
| 01.6 | PARTIAL | Hai th?c v? shader animation c? trong Standalone; b?ng ch?ng c?n s??ng c?n h?n ch?. |
| 01.7 | PARTIAL | Paving/normal baked gi? nguy?n; thi?u counter upload GPU v? memory t?ng lo?i. |
| 01.8 | PARTIAL | Median ??t 6/6; Linux Dedicated runtime ch?a th?c hi?n ???c, GC/frame thi?u. |

### Ki?m th? R03

- Strict compile 7 assembly v? Mirror, dedicated compile 5 production assembly: PASS (compile.log, server-compile.log).
- PlayMode filter `StarterMeadow_ExpandedFootprintMatchesDeterministicCollider`, seed 80731, repeat 2: XML 1/1 PASS, 0 fail/skip, 4,92 s; log ghi 3 l?n d?ng footprint 395,596 ? 505,137 m?. Gi? nguy?n test identity; ki?m tra mesh d?ng l?i gi?ng vertices/triangles, ba LOD, material keyword, gi?i ph?ng mesh khi destroy. Kh?ng c? asset builder c?n ch?y l?i v? kh?ng ??i input bake.
- C? s?u process R03 ??u ghi previousTerrainDestroyed=True khi reload. Counter native t?ng sau reload t? 379,88 ??n 401,44 MiB; ch?a c? ?? counter ?? x?c nh?n leak theo t?ng lo?i t?i nguy?n.
- File build report n?m trong th? m?c validation v? GitCommit ph?n ?nh repo cha, baseline source ???c kh?i ph?c ri?ng t? 9589dd1. Build strict Mono ch?y v?i harness ?o c?c b?, kh?ng ??a harness ho?c bypass ??ng nh?p c?a m?i tr??ng ?o v?o source s?n ph?m.
