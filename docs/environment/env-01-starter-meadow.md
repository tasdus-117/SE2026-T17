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

Hai bản Windows x64 Mono strict build thành công, 0 lỗi/cảnh báo. Bản baseline dùng source ENV trước thay đổi tại `9589dd1`; bản cuối dùng source R03. Cùng bản sao validation, RTX 3050 Laptop D3D11, seed 42, ba process độc lập mỗi độ phân giải cho mỗi bản, 60 frame warm-up và 180 frame đo mỗi góc. Harness riêng chỉ phục vụ đo, dùng profile tạm, VSync = 0, targetFrameRate = -1 và `--burst-disable-compilation` cho cả hai bản vì khóa cache Burst. FPS là trung bình của ba lần, chỉ số còn lại dùng median theo lần chạy.

| Độ phân giải / góc | FPS | Median / P95 (ms) | CPU / GPU (ms) | Draw / SetPass | Tam giác (nghìn) | Unity native (MiB) | Khoảng median 3 lần (ms) | Delta median |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 1280 combat | 273.3 → 234.6 | 3.54/4.43 → 3.87/5.16 | 3.60/1.16 → 3.98/1.14 | 612.4/257.5 → 553.2/254.1 | 1554.5 → 1486.9 | 382.2 → 371.1 | 3.46-3.85 → 3.68-4.55 | +9.32% |
| 1280 neighbor | 262.5 → 261.9 | 3.57/4.41 → 3.73/4.65 | 3.66/0.86 → 3.73/0.90 | 578.9/198.0 → 507.9/187.2 | 1307.2 → 1231.3 | 387.7 → 375.8 | 3.42-4.11 → 3.46-3.94 | +4.48% |
| 1280 overview | 303.7 → 302.6 | 3.31/4.34 → 3.14/4.13 | 3.35/0.66 → 3.19/0.66 | 384.3/94.8 → 378.9/96.8 | 610.6 → 601.9 | 385.6 → 375.0 | 3.07-3.4 → 2.98-3.67 | -5.14% |
| 1920 combat | 213.0 → 248.8 | 4.88/6.73 → 4.11/5.90 | 4.51/2.00 → 4.08/2.08 | 582.0/252.6 → 485.6/214.4 | 1525.9 → 1356.4 | 381.2 → 379.2 | 4.54-5.52 → 3.96-4.77 | -15.78% |
| 1920 neighbor | 218.7 → 226.9 | 4.69/6.41 → 4.20/7.18 | 4.53/1.47 → 4.43/1.70 | 513.3/185.1 → 541.6/218.5 | 1178.2 → 1223.0 | 383.4 → 382.8 | 4.48-5.13 → 3.95-4.56 | -10.45% |
| 1920 overview | 238.4 → 277.5 | 4.20/5.96 → 3.68/5.21 | 4.22/1.28 → 3.57/1.41 | 372.8/95.5 → 373.1/94.6 | 600.9 → 596.8 | 383.0 → 381.9 | 4.03-4.5 → 3.62-3.78 | -12.38% |

Cả sáu kịch bản đạt ngân sách median +10%. Combat 720p sát ngưỡng (+9,32%); GPU time 1080p tăng nhẹ và P95 neighbor tăng. Counter GC/frame, texture memory và mesh memory riêng không khả dụng ở release player.

### Khởi tạo và teardown

Thời gian marker (ms), cold / reload, baseline → R03. SharedTextureInit gồm tạo texture và gửi upload phía CPU; chưa tách thời gian upload GPU. MeadowDecorInit nằm trong VisualInit.

| Độ phân giải | Scene load cold | TerrainInit | ColliderMesh | SharedTextureInit | VisualInit | MeadowDecorInit R03 |
|---|---:|---:|---:|---:|---:|---:|
| 1280 | 5235.1 → 3789.4 | 234.29/25.43 → 221.74/25.03 | 38.02/4.71 → 31.99/4.21 | 59.59/0.62 → 57.17/0.91 | 169.16/6.38 → 165.69/12.39 | 17.55/5.15 |
| 1920 | 3032.2 → 3160.1 | 232.53/20.13 → 232.97/19.29 | 33.47/4.73 → 26.56/3.31 | 55.19/0.81 → 52.20/0.53 | 175.87/5.90 → 184.79/9.08 | 22.86/4.91 |

Ảnh và CSV ở `TestResults/ENV01/R03/{baseline,final}/{1280,1920}/run1..3/`, tổng hợp `summary.json`. Cặp `continuous.png` / `continuous_motion.png` và `cascade.png` / `cascade_motion.png` ghi hình riêng hai thác. Player ghi shader supported=True, effects=True. Góc thác đứng bị che một phần; sương nhẹ nên bằng chứng cận cảnh còn hạn chế. Hướng cuộn UV xuống được xác định qua tọa độ UV và shader.

| ENV-01 | Trạng thái R03 |
|---|---|
| 01.1 | PASS: Gross +27,69%, net +28,65%. |
| 01.2 | PASS: Bốn vật cản, không cầu, khe 8,6042 m; giữ kiểm chứng spawn và nhảy R01/R02. |
| 01.3 | PASS: Motif đá phẳng, trung tâm mở. |
| 01.4 | PASS: Cây/đá/thảm thực vật ngoại vi R01. |
| 01.5 | PASS: Thân đảo nhiều lớp, ba LOD, không collider trang trí. |
| 01.6 | PARTIAL: Hai thác và shader animation có trong Standalone, ảnh cận sương còn hạn chế. |
| 01.7 | PARTIAL: Baked paving/normal giữ nguyên, thiếu counter upload GPU và memory riêng. |
| 01.8 | PARTIAL: Median đạt 6/6; Linux Dedicated runtime chưa thực hiện, GC/frame thiếu. |

### Kiểm thử R03

- Strict compile 7 assembly và Mirror, dedicated compile 5 production assembly PASS.
- PlayMode `StarterMeadow_ExpandedFootprintMatchesDeterministicCollider`, seed 80731, repeat 2: XML 1/1 PASS, 0 fail/skip, 4,92 s; log ghi 3 lần dựng footprint 395,596 → 505,137 m². Giữ test identity, kiểm tra mesh dựng lại giống vertices/triangles, LOD, keyword và giải phóng mesh.
- Cả 6 process R03 ghi previousTerrainDestroyed=True khi reload. Native memory sau reload 379,88–401,44 MiB, chưa có đủ counter để xác nhận leak từng loại.
- BuildReport của bản sao validation có GitCommit theo repo cha; source baseline được khôi phục từ `9589dd1`. Harness và bypass đăng nhập chỉ nằm trong bản sao dùng đo.

## R04 — Thay cây/đá V2 và polish

Starter Meadow dùng bốn mesh family procedural gốc do dự án tự tạo trong `MeadowPropModels.cs`. Không dùng asset bên ngoài. Do đề bài không cung cấp kích thước/file mesh V2 gốc, các kích thước reference dưới đây là kích thước V2 được author mới, đo từ Mesh.bounds tại LOD0. Placement áp dụng 0,60 đồng nhất đúng một lần cho cây; đá giữ đơn vị mét gốc. Các mesh đã được kiểm tra bằng ảnh runtime Unity Windows Standalone.

| Model | Reference X × Y × Z (m) | World X × Y × Z (m) | Tris LOD0/1/2 | Vertices LOD0/1/2 |
|---|---|---|---|---|
| Tree A — Broad Canopy | 4,070 × 4,478 × 2,348 | 2,442 × 2,687 × 1,409 | 912/608/384 | 508/356/236 |
| Tree B — Leaning Tree | 3,645 × 4,478 × 2,395 | 2,187 × 2,687 × 1,437 | 912/608/384 | 508/356/236 |
| Rock A — Mossy Boulder | 0,986 × 1,035 × 1,002 | 0,986 × 1,035 × 1,002 | 120/96/72 | 68/56/44 |
| Rock B — Low Rock Formation | 1,223 × 0,625 × 0,920 | 1,223 × 0,625 × 0,920 | 360/288/216 | 204/168/132 |

- Cây thay toàn bộ RoundedProp và thân thẳng bằng ring mesh thân cong, root flare, nhánh giao vào thân và các tán bán dẹt nhiều lớp. Đá thay mesh tròn bằng boulder bất đối xứng và nhóm đá thấp chồng nhau. Texture `MeadowRockV2.png` 256×256 có vân khoáng, rêu chuyển mượt và vết nứt nhỏ; mipmap, compression, aniso 4×. Dùng lại normal 512×512 của R01, UV seam có normals khớp nhau.
- Bốn material URP Lit opaque dùng chung (3 cây, 1 đá), tối đa bốn renderer LOD đang hiển thị, 12 renderer LOD tổng cộng cộng bốn renderer gốc vô hiệu. LOD thresholds 0,16 / 0,065 / 0, bóng chỉ LOD0. Các mesh cache theo obstacle generator và hủy lúc teardown; không có Update hay cấp phát mỗi frame. Mesh ước tính 164 KiB cho dữ liệu vertex/index GPU (48 byte/vertex và index 16-bit, chưa kể CPU copy và overhead Unity). Albedo 256 BC1 có mipmap khoảng 43 KiB nếu import dùng BC1; normal 512 đã dùng chung với địa hình. Counter memory từng loại không khả dụng trong harness release.
- Giữ nguyên bốn tọa độ X/Z và seed stream. Hai capsule cây 0,70 × 1,85 × 0,70 m và sphere Rock A đường kính 0,95 m giữ nguyên. Rock B dùng BoxCollider 0,76 × 0,52 × 0,72 m thay SphereCollider 0,95 m để phần blocking phù hợp với đá trung tâm thấp. Hai viên đá phụ thấp là phần trang trí của cùng mesh, không thêm collider. Collider được tạo từ ArenaObstacle Shape/Size chung trên client và server, kiểm tra spawn dựa trên footprint mới nhỏ hơn.
- Gross area 505,137 m² (+27,69%), net area tính theo collider 503,111 m² (+28,70%) theo cách trừ hình chiếu collider seed 42. Vị trí, terrain, khe 8,6042 m, không cầu, Islands 02–05 và code/material thác R03 không đổi.

### Bằng chứng hình ảnh

Ảnh `TestResults/ENV01/R04/accepted/{1280,1920}/run1/`: từng mẫu `{TreeA,TreeB,RockA,RockB}_{front,side,quarter,surface,LOD0,LOD1,LOD2,wireframe}.png`, ảnh `TreeA_scale.png` / `TreeB_scale.png` với Bean thật trong scene (pose combat/respawn có thể thấp hơn pose đứng). Wireframe là overlay đường cạnh từ mesh thực trong player diagnostic; không chỉnh ảnh gốc. Tổng hợp `models-final-720.jpg`, `models-final-1080.jpg`, `lod-final-1080.jpg`, `comparison-1080.jpg` và `detail-final-720.jpg`. Ảnh combat/neighbor/overview/tree/rock/side dùng cùng góc R03, trong trận offline với bot đang chạy.

Ảnh `MeadowWaterfall_mist.png` và `MeadowCascade_mist.png` dùng camera hướng vào vị trí source/impact UV2 thực, force LOD0 riêng cho close-up sau benchmark. Ảnh cascade thể hiện lớp bọt sáng ở bậc nhưng mist vẫn rất nhẹ. Thác đứng kết thúc vào void và R03 không có mist tại đầu mút dưới cùng; R04 giữ nguyên thác theo scope. Không có PO artistic acceptance tại thời điểm bàn giao.

### Hiệu năng R04 (uncapped)

Cùng harness R03, cùng seed 42, D3D11, Windows x64 Mono, VSync 0, cap -1, 60 frame warm-up và 180 frame lấy mẫu mỗi góc. Ba process độc lập mỗi độ phân giải. Dữ liệu R03 và pre-ENV lấy từ lần đo đã lưu ở R03; R04 đo lại sau thay model (thời điểm chạy khác nhau). Harness, camera diagnostic, profile tạm và bypass auth riêng trong bản sao validation không được commit. Hai bản dùng cùng cờ Burst local. Strict build R04 0 error/0 warning; các warning stripping URP depth-of-field/Panini đã tồn tại trong player R03, material prop mới hiện rõ trong player.

| Góc/độ phân giải | FPS R03 → R04 | Median / P95 (ms) | CPU / GPU (ms) | Draw / SetPass | Tris (nghìn) | Unity native (MiB) | Median so R03 / pre-ENV |
|---|---:|---:|---:|---:|---:|---:|---:|
| 1280 combat | 234.6 → 270.1 | 3.87/5.16 → 3.20/4.98 | 3.98/1.14 → 3.42/1.12 | 553.2/254.1 → 543.5/261.6 | 1486.9 → 1483.9 | 371.1 → 368.2 | -17.31% / -9.60% |
| 1280 neighbor | 261.9 → 293.9 | 3.73/4.65 → 3.35/4.61 | 3.73/0.90 → 3.43/0.91 | 507.9/187.2 → 536.8/224.5 | 1231.3 → 1337.4 | 375.8 → 372.7 | -10.19% / -6.16% |
| 1280 overview | 302.6 → 340.4 | 3.14/4.13 → 2.78/4.45 | 3.19/0.66 → 2.96/0.66 | 378.9/96.8 → 391.8/115.4 | 601.9 → 621.7 | 375.0 → 374.7 | -11.46% / -16.01% |
| 1920 combat | 248.8 → 253.4 | 4.11/5.90 → 3.92/6.08 | 4.08/2.08 → 4.01/2.02 | 485.6/214.4 → 581.9/274.9 | 1356.4 → 1506.1 | 379.2 → 372.7 | -4.62% / -19.67% |
| 1920 neighbor | 226.9 → 245.3 | 4.20/7.18 → 3.88/6.61 | 4.43/1.70 → 4.11/1.57 | 541.6/218.5 → 499.6/194.4 | 1223.0 → 1155.6 | 382.8 → 375.3 | -7.62% / -17.27% |
| 1920 overview | 277.5 → 278.1 | 3.68/5.21 → 3.66/5.45 | 3.57/1.41 → 3.55/1.27 | 373.1/94.6 → 387.8/111.4 | 596.8 → 621.6 | 381.9 → 375.4 | -0.54% / -12.86% |

Ngân sách median +10% so pre-ENV đạt 6/6 kịch bản; cả sáu median cũng giảm so với R03. P95 tại một số góc tăng nhẹ. CSV và từng run-to-run range ở `TestResults/ENV01/R04/summary.json`. Linux Dedicated Server runtime tiếp tục BLOCKED vì thiếu module Mono Linux Dedicated Server.

### Kiểm chứng R04

- Strict compile 7 assemblies + Mirror PASS (`compile-final.log`). `Verify-ArenaLayout.ps1 -SkipCompilation` PASS 13.200 assertions (`arena-layout.log`). Dedicated compile 5 production assemblies PASS (`server-compile.log`); Linux runtime chưa có module.
- Headless PlayMode seed 80731, 6/6 PASS, 0 failed/skip, 7,895 s theo `targeted.xml`. Các test footprint (net 503,111), mesh/LOD/material, collider/spawn, sprint-jump, scene replay và teardown. Log ghi hai iteration (repeat 1). Replay so sánh 12 mesh theo vertices và indices, xác nhận mesh cũ được hủy. Không đổi inventory, không có builder asset cần regenerate vì mesh dựng xác định tại runtime và PNG được nhập sẵn.
- Artifacts ở `TestResults/ENV01/R04/`. Source texture duy nhất mới là PNG procedural do dự án tạo; không có tài sản ngoại bộ hay package mới.
- Graphical PlayMode `FloorAndObstacles_HaveGrassCliffAndTreeVisuals_WithoutExtraColliders` 1/1 PASS, 0 fail/skip, 7,28 s (`editor-visual.xml`); bốn ảnh render camera Unity Editor 1280×720 ở `editor/` và `editor-models.jpg`, LOD0. Capture bổ sung chỉ trong bản sao validation. Lần compile capture đầu bị trùng tên biến local, đã sửa trong harness rồi chạy thành công; source/test tracked không bị lỗi đó.

## ENV-01-FINAL — tích hợp local (19/12/2026)

Baseline `b2806bad` (PR #121 đã merge, PR #123 hiện tại). Branch `feat/env-01-ai-environment-integration`. Nguồn AI do PO cung cấp trong workspace art R05.2 và FINAL; SHA-256 được lưu ngoài repo. Ban đầu PO chỉ cho chuẩn bị/kiểm thử local. Khi bàn giao cuối, PO đã xác nhận quyền phân phối các asset AI dẫn xuất từ R05.2 và GLB cây/đá qua repository GitHub của dự án.

- Authoritative terrain/obstacle, seed stream và collider giữ nguyên. Mesh hiển thị tách khỏi MeshCollider: chỉ bỏ index cliff Island 01 cũ, top geometry và bốn đảo còn lại giữ nguyên. Ground dùng atlas PBR R05.2 remap theo UV hiện hành. Cliff, Tree/Rock và hai water ribbon lấy mesh FBX native; vật liệu URP dùng normal và metallic/smoothness đã chuyển kênh. R03 shader có serialized reference, giữ LOD foam/mist. Cây đặt scale thế giới 1 vì mesh đã có kích thước R04.
- Vegetation thủ công Blade/Bush/Flower (Blender), deterministic theo vành ngoài, lọc theo spawn/obstacle layout và gộp mỗi material thành một mesh. Không thêm collider; client-only code dưới UNITY_SERVER guard. Tất cả mode dùng cùng ArenaTerrainSurface/ArenaObstacles; không đổi protocol. Không thay scene/prefab hoặc global quality.
- LOD budget trước khi visual acceptance: cliff 65k/32k/11.5k; water 17k/8k/2k; tree A 8.8k/3k/1k, B 8.1k/3k/1k; rock 3k/1.3k/.45k mỗi mẫu. Bản Tree vượt nhẹ mục tiêu 8k, cần đối chiếu visual/benchmark trước tối ưu thêm. Atlas 2048², mipmap, aniso 4×, compression. Hai thác sử dụng mesh UV flow và hiệu ứng R03. Các file generated local dưới `Resources/Environment/MeadowAI`; pipeline Blender/Python và source checksums ở workspace art FINAL.
- Kiểm chứng local: strict Roslyn 7/7 + Mirror, UNITY_SERVER 5/5, Verify-ArenaLayout 13.243 assertions PASS; 7/7 PlayMode (footprint, sprint jump, spawn, teardown, bot gần đá/vách). Lần đầu 0/5 do PPtr texture import type 2, đã sửa type 3 và đo lại. XML/log tại FINAL/report. Chưa nghiệm thu live đa client và chưa có kết quả benchmark cuối. Chứng cứ runtime/giới hạn cập nhật sau build.

### Kiểm tra Standalone và chỉnh lỗi hình ảnh

Bản Windows đầu tiên build thành công (0 error, 1 warning BuildHistory access denied). Đăng ký/đăng nhập tài khoản tổng hợp qua Directory local DB riêng, vào Singleplayer thật, di chuyển trong trận. Ảnh `FINAL/renders/first-build-visual-defects.png` cho thấy UV remesh cây lỗi và cliff bị lệch biên. Đã đo trực tiếp asset FBX bằng Unity Editor: Cliff_LOD0 z [-11,93; 11,49] trước sửa, tương đương Blender Y thay vì Unity Z=-Y; không phải sai collider. Hiệu chỉnh phản chiếu Blender Y và winding của cliff/cascade/waterfall ngay tại bước export, bổ sung mesh Edge theo đúng boundary và nearest source cliff (-visual-only). Test bổ sung đối chiếu min/max Z cliff với top mesh thực. Bỏ strip nâu, thay bằng texture chuyển tiếp rêu/đá. Cây reprojection UV bị lem ở đường may, sửa bằng Cycles emission bake từ GLB gốc lên topology voxel đã unwrap, atlas 1024² có padding; geometry normals giữ trên mesh, bỏ maps normal/MR cũ vì UV không còn tương thích. LOD cây mới 7595/2999/999 mỗi variant; đá, cliff và nước giữ atlas PBR. Sau sửa **7/7** PlayMode (6,276 s), zero fail/skip, `FINAL/report/playmode-final.xml`. Tiến độ nghiệm thu local trong các log FINAL/report.

### Tối ưu theo benchmark, 19/12

Bản instrumented Windows x64/DX11 cùng baseline `b2806bad`, vSync 0, targetFrameRate -1, 60 warmup + 180 mẫu mỗi góc, 6 góc. Frame Timing Stats chỉ bật trong worktree benchmark, không thay ProjectSettings sản xuất. Đăng nhập bằng tài khoản synthetic thật và bấm Single Player; probe chờ InProgress, không load scene hoặc bypass auth. Lần đo đầu 3/6 đạt median +10%. Draw/SetPass/tris tăng, đặc biệt 1080p combat/neighbor; ảnh thực tế cho thấy mesh nước AI bị che trong vách. Vì vậy giữ toàn bộ cliff AI, dùng lại ribbon/foam/mist URP R03 (2 góc 1,415 và 0,454 rad đo từ source water section), bỏ sáu FBX nước dư khỏi Resources, tăng LOD threshold cliff .82/.48, prop .25/.10, cull vegetation chi tiết ở xa. Edge strip nối sâu và chồng mí vào mesh cliff nguồn. Không sửa terrain domain, collider hoặc gameplay. Windows player chế độ `--dedicated-server` cũng bỏ visual init qua IsDedicatedServer (ngoài compile guard UNITY_SERVER). Kết quả benchmark sau tối ưu báo cáo riêng trong FINAL/report.

### Bàn giao bản Windows local cuối

Build Windows x64 Mono thành công, protocol 13, 0 error/1 warning, 219.400.187 byte. Thư mục ngoài repo: FINAL/build/Windows. Đăng nhập synthetic qua Directory thực tại 127.0.0.1:18131, bấm Single Player, vào đảo 1, bot tấn công, HP giảm, hồi sinh và di chuyển. Ảnh production-final-combat.png và production-final-movement.png trong FINAL/renders. Viền cliff vẫn có seam/khuyết nhỏ dễ thấy khi sát mép; chưa nghiệm thu nghệ thuật. Hai thác dùng ribbon có UV scroll và LOD từ R03; ảnh thực của bản benchmark tại FINAL/benchmarks/optimized-timing. Không có thay đổi gameplay để tối ưu.

Cliff cuối đã sửa khe hở nhỏ và giảm LOD từ bản benchmark xuống 44.999/18.000/10.870 tris. Compile 7 assemblies + Mirror, UNITY_SERVER và 13.238 kiểm tra layout PASS trước sửa riêng FBX cliff; PlayMode 7/7 (7,045 s), sau sửa cliff 2/2 (3,908 s). Không đổi inventory. Kết quả tại FINAL/report/{compile-optimized.log,server-optimized.log,layout-optimized.log,playmode-optimized.xml,cliff-repair.xml}.

Chỉ báo cáo hai góc 1080p từ lần đo Standalone có probe trước sửa FBX cliff cuối, cùng baseline main đã lưu:
| Góc | FPS main → bản đo | Median ms | P95 ms | Median delta |
|---|---:|---:|---:|---:|
| Combat | 244,4 → 201,7 | 4,24 → 5,28 | 6,07 → 6,95 | +24,54% |
| Neighbor | 265,0 → 239,3 | 3,82 → 4,47 | 5,50 → 5,96 | +17,00% |

Cả hai chưa đạt +10%. Không suy diễn thời gian của executable cuối từ mesh đã giảm; không build thêm bản instrumented. Tại lần đo này, quyền phân phối AI còn chờ xác nhận; PO đã xác nhận ở bước bàn giao cuối. Linux Dedicated Server runtime và LAN/Online runtime chưa nghiệm thu.
Preview Editor đồ họa cuối hoàn tất sau build đã có: FINAL/renders/editor-final-overview.png và editor-final-cliff-waterfall.png. Camera preview không chạy spawner hay gameplay; cả hai ribbon và foam hiện rõ, còn seam cliff. Log FINAL/report/editor-final-preview.log. Không rebuild thêm. Bốn thay đổi local ngoài phạm vi được kiểm tra SHA-256 nguyên vẹn, staged diff rỗng.

### Bản tích hợp và hotfix cuối

- Tất cả asset production nằm trong Resources/Environment/MeadowAI (19 FBX, 10 PNG, 7 material và metadata). Nguồn GLB/Blender giữ ngoài repo. Các material URP tham chiếu texture nội bộ, shader thác có material serialized; không cần đường dẫn workspace art khi build.
- Cliff hotfix giữ relief/UV gốc, sửa winding, thêm một vỏ kín theo hình dạng nguồn và bật back-face culling. LOD0/1/2 lần lượt 47.541/19.518/11.876 tam giác. Regression của cap xuyên mặt sân được tái hiện trên mesh đã import Unity (tối đa +0,28280 m); hạ phần nắp của vỏ hiện có xuống -0,31 m, chỉnh cục bộ LOD2 và viền, giữ nguyên số mặt và material. Không đổi mesh collider, terrain domain, obstacle layout, spawn hoặc bot.
- Test StarterMeadow_ExpandedFootprintMatchesDeterministicCollider cuối PASS 1/1 (4,523 s), 0/16.234 điểm xuyên, 1.200/1.200 tia kiểm tra thân/đáy/viền. Diện tích 505,137 m² (+27,69%). Strict compile 7 assemblies + Mirror PASS. Các kiểm chứng server compile, layout và PlayMode trước đó vẫn là bằng chứng cho thành phần không đổi.
- PO đã xác nhận quyền phân phối toàn bộ asset AI dẫn xuất từ R05.2, Meadow_Tree.glb và Meadow_Rock.glb qua GitHub dự án. Không đưa nguồn thô, file trung gian hoặc build vào Git.
- PO tự chạy tools/Build-WindowsStandalone.ps1 từ repo, output Builds/WindowsStandalone/SmallArena.exe; PO chịu trách nhiệm chạy game, duyệt hình ảnh và đo hiệu năng. Kết quả benchmark trước hotfix chưa đạt +10%; bản cuối chưa đo lại. LAN/Online và Linux Dedicated Server runtime chưa nghiệm thu.