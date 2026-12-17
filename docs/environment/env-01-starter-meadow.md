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
