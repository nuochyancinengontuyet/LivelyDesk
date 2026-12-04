# ✨ LivelyDesk — Windows Desktop Live FX

**LivelyDesk** là công cụ làm sống động màn hình Windows 10/11 siêu gọn nhẹ (C# WPF native, không thư viện ngoài), được thiết kế để chạy mượt mà song song với **Lively Wallpaper** ở tần số quét thật của màn hình (60/120/144/165Hz+) và hỗ trợ ưu tiên chạy bằng **GPU rời (High Performance)**.

> **English:** A lightweight native Windows 10/11 desktop liveliness overlay (C# WPF, zero external dependencies) designed to pair smoothly with **Lively Wallpaper** — featuring 2D anime Chimera desktop pets, 10 custom cursor FX modes, a real-time WASAPI system audio visualizer, and click-through ambient particles.

---

## 🌟 Tính năng nổi bật / Key Features

### 🐾 1. Thú cưng Chimera 2D Anime trên Taskbar (Desktop Pet)
- Bộ sprite 2D cel-shaded anime vẽ tay tách nền sắc nét kèm vật lý bước nhảy parabol + nhún đáp êm + xoay quay đầu mượt ở 144Hz:
  - 👒 **Bubbles** *(chuẩn phong cách HoYoFair "Let's Bubbles Dance!")*
  - 🎀 **Firebright**
  - 🕶️ **Kafkanon**
  - 📸 **Sugarcrystal Camera**
  - 📂 **Nhập file GIF / PNG động tùy chỉnh** từ máy của bạn!
- Tự đi dạo gọn trong khoảng trống **góc trái Taskbar Windows 11** (không đè lên nút Start / Search / icon), đi theo chuột khi ở gần, thả tim `♥` khi vuốt ve/click, ngủ `Zzz`, và **nhảy nhót theo nhịp nhạc `♪`**.

| Bubbles | Firebright |
| :---: | :---: |
| ![Bubbles](docs/previews/bubbles.png) | ![Firebright](docs/previews/firebright.png) |

| Kafkanon | Sugarcrystal Camera |
| :---: | :---: |
| ![Kafkanon](docs/previews/kafkanon.png) | ![Sugarcrystal Camera](docs/previews/sugarcrystal.png) |

### ✨ 2. Bộ Custom Trỏ Chuột (10 chế độ + 5 kiểu Click + 5 bảng màu)
- **10 kiểu hiệu ứng theo trỏ chuột**:
  - ✨ Bụi sao lấp lánh (*Stardust*) · 🌈 Dải lụa Neon (*Neon Ribbon*) · ⭐ Ngôi sao xoay (*Sparkles*) · 🌸 Cánh hoa anh đào (*Sakura Petals*) · ⚡ Tia sét Cyber (*Lightning*) · 🔥 Lửa ma thuật (*Magic Flame*) · 🫧 Bong bóng cầu vồng (*Rainbow Bubbles*) · 🐾 Dấu chân Chimera (*Paw Prints*) · 🪐 Quỹ đạo tinh vân (*Orbit Halo*) · 🎯 Vòng ngắm Cyber (*Cyber Reticle*).
- **5 kiểu hiệu ứng khi Click chuột**: 🌊 *Sóng gợn + tia sáng*, 🎆 *Pháo hoa mini*, 💖 *Bắn tim & sao*, ⚡ *Xung điện lục giác*, hoặc tắt.
- **5 bảng màu riêng** (Theo Preset, Cầu vồng RGB, Hồng Sakura, Cyan–Tím Neon, Vàng Kim) + công tắc **💫 Vòng sáng hào quang quanh trỏ chuột**.

### 🎵 3. Sóng nhạc & Thẻ nền nhạc đang phát (YouTube / Spotify Now-Playing)
- **Thẻ nền nhạc góc trái Taskbar**: Tự động lấy **tên video/bài hát, tên kênh/ca sĩ và ảnh thumbnail thật** từ YouTube (Chrome, Edge, Brave, Firefox), Spotify, YouTube Music, VLC... thông qua Windows Media Session (SMTC).
  - Làm mờ nền thumbnail mượt mà ngay phía sau chữ, viền phát sáng tự đổi theo **màu chủ đạo của thumbnail** và nhấp nháy theo nhịp bass!
  - Tự động **cuộn chữ ngang mượt 144Hz** khi tên bài/video dài, tự căn lề để Chimera và sóng nhạc đứng gọn ngay bên cạnh.
- **Sóng nhạc WASAPI Loopback**: Bắt trực tiếp âm thanh hệ thống không cần driver ảo, 3 kiểu hiển thị (**Thanh Neon**, **Sóng gương**, **Hạt nổi**) + 3 chế độ màu.

### 🌸 4. Hạt phủ màn hình xuyên chuột (Ambient Particles)
- 5 chế độ: **Hoa anh đào (Sakura)**, **Tuyết rơi (Snow)**, **Đom đóm (Fireflies)**, **Mưa sao băng (Shooting Stars)**, **Bong bóng Neon (Neon Bubbles)**.
- Tương tác gió nhẹ khi rê chuột qua, **xuyên chuột 100%** (`WS_EX_LAYERED | WS_EX_TRANSPARENT` + `HTTRANSPARENT`), không ảnh hưởng click/gõ phím.

### 🎛️ 5. Bảng điều khiển hiện đại & System Tray
- **5 Preset nhanh**: *Sakura Chill*, *Cyberpunk Neon*, *Winter Night*, *Firefly Forest*, *Starry Night*.
- Hiển thị live **`GPU HW (Tier 2) • FPS`**, tùy chọn **Ưu tiên chạy bằng GPU rời**, **Tự tạm dừng khi chơi game / xem video toàn màn hình**, và **Tự khởi động cùng Windows**.
- Đóng cửa sổ sẽ tự thu gọn xuống **System Tray** (chuột phải để đổi nhanh Preset / hiệu ứng chuột / bật tắt từng tính năng).

---

## 📥 Tải về & Sử dụng ngay / Download & Run

1. Vào trang [**Releases mới nhất**](https://github.com/nuochyancinengontuyet/LivelyDesk/releases/latest).
2. Tải file **`LivelyDesk-Portable-win-x64.zip`** *(bản portable đóng gói sẵn, không cần cài thêm .NET!)*.
3. Giải nén ra bất kỳ thư mục nào.
4. Click đúp **`Launch_LivelyDesk.bat`** *(tự bật ưu tiên GPU rời và chạy app)* hoặc mở trực tiếp **`LivelyDesk.exe`**.
   - Nếu cần tắt nhanh mọi lúc: chạy **`Stop_LivelyDesk.bat`** hoặc chuột phải icon LivelyDesk dưới **System Tray → Thoát LivelyDesk**.

---

## 🛠️ Tự build từ mã nguồn / Build from Source

Yêu cầu: Windows 10/11 + [.NET 8 SDK trở lên](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/nuochyancinengontuyet/LivelyDesk.git
cd LivelyDesk
dotnet build -c Release -p:TargetFramework=net8.0-windows
```

Hoặc đóng gói thành 1 file `.exe` độc lập (portable):

```powershell
dotnet publish -c Release -r win-x64 -p:TargetFramework=net8.0-windows --self-contained true -p:PublishSingleFile=true -o publish
```

---

## 📄 Giấy phép / License

Phát hành theo giấy phép [MIT License](LICENSE).
*(Tạo hình Chimera được lấy cảm hứng từ nhân vật game Honkai: Star Rail cho mục đích phi thương mại / fan-made desktop pet.)*
