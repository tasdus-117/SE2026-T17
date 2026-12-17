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
