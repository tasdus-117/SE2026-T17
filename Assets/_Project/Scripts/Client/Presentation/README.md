TV3 sở hữu camera và presentation. Camera local orbit bằng chuột (pitch 5–65°),
cập nhật hướng nhìn trước input và theo vị trí nhân vật trong LateUpdate;
occlusion giữ nguyên collider gameplay. Đứng yên nhìn quanh không xoay nhân vật.
PlayerController chuyển WASD sang hướng camera trên XZ; offline mô phỏng cục bộ,
multiplayer chỉ gửi intent để server clamp và mô phỏng. Khi đánh, nhân vật theo
aim ngang của camera; pitch không tạo đạn 3D. Menu/focus/life/baseline invalidation
xóa input giữ và yêu cầu nhả phím trước khi tiếp tục.

BeanVisual, model pickup và HUD dùng cùng hợp đồng presentation cho offline và
network; không quyết định hit/damage hoặc dự đoán tài nguyên. Một gậy hoặc súng,
thanh lượt dùng/đạn, HP người chơi và feedback đều được bind vào nguồn tương ứng.
Chi tiết điều khiển, wiring và kiểm chứng:
[single weapon/orbit](../../../../../docs/testing/single-weapon-orbit.md).
