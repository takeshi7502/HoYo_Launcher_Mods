# Alya desktop pet bằng C# (Avalonia + OpenGL + Live2DCSharpSDK)

Nhân vật Live2D nằm ở góc dưới màn hình, nền trong suốt, luôn trên cùng, theo chuột, phản ứng phím W/A/S/D/Tab,
không dùng trình duyệt hay Electron.

## 0. Mức độ đã kiểm tra (đọc trước)

| Phần | Trạng thái |
|---|---|
| `PetSettings`, `PetInput`, `PetBehavior`, `PetPipe` | **Đã build + chạy thật.** |
| `PetGlControl`, `PetWindow`, `App`, `Program` | **Đã build + chạy thật**, model vẽ đúng với nền trong suốt (đã đọc pixel trực tiếp từ framebuffer để kiểm chứng alpha). |
| `AvaloniaApi.cs`, `FpsTimer.cs` | Copy nguyên từ sample của SDK (MIT). |
| Tích hợp launcher | **Đã kiểm tra**: `pet-settings.json` → `AlyaPet.exe` → named pipe (`show/scale/pos/clickthrough/mouse/sway/perf/quit`) → pet thoát với exit code 0. |
| Chạy thật trên Windows | **Có** — đã kiểm với model `Alya` và model `星野` (moc3 2.5 MB, 132 drawable, 4 texture 2048). |

Ba lỗi đã tìm ra khi chạy thật (xem mục 9) — đã sửa:

1. **Pet treo cứng khi nạp model.** `Console.WriteLine` được đăng ký làm callback log cho Cubism Core;
   khi pet chạy dưới launcher (stdout không hợp lệ) `Console.WriteLine` ném `UnauthorizedAccessException`,
   exception xuyên ngược vào native code làm `csmReviveMocInPlace` không bao giờ trả về.
   → Sửa: callback log ghi vào file `AlyaPet.log` qua `PetLog` (không bao giờ ném exception).
2. **Model không hiện ra.** Cubism Core 6 báo `canvas = 1 x ~1.25` và vertex đã ở tọa độ chuẩn hóa,
   nên `SetWidth/CenterX/Bottom` (tính theo kích thước canvas) đặt model lệch hẳn ra ngoài màn hình.
   → Sửa: `PetBehavior.Place` tự tính bbox thật của vertex rồi canh giữ + vừa khung.
3. **Viewport sai tỉ lệ DPI.** `VisualRoot is TopLevel` không đúng trong Avalonia 12 nên viewport
   lấy đúng số DIP (164×249) thay vì pixel thật (205×312) → model bị lệch góc dưới-trái.
   → Sửa: dùng `TopLevel.GetTopLevel(this).RenderScaling`.

Một phát hiện khi kiểm tra: hook `PhysicsInputUpdate` chỉ có ở bản fork của SoufflePet, **không có** ở bản Hakoyu.
Project này dùng hook thật của bản Hakoyu: `LAppModel.CustomValueUpdate = true` + `LAppModel.ValueUpdate`.

## 1. Yêu cầu

- Windows 10/11 x64
- .NET 10 SDK, git
- Live2DCubismCore.dll (x64), tải từ trang Live2D (Cubism SDK for Native), theo giấy phép của Live2D

## 2. Cài đặt

1. Giải nén, mở PowerShell trong thư mục `alya-csharp-pet`.
2. Chép `Live2DCubismCore.dll` vào `AlyaPet\` (file nằm trong `Core\dll\windows` của Cubism SDK for Native, bản x86_64).
3. Chạy:
   ```
   .\setup.ps1
   dotnet run --project .\AlyaPet -c Release
   ```
   `setup.ps1` sẽ clone `https://github.com/Hakoyu/Live2DCSharpSDK` (MIT) cạnh thư mục `AlyaPet`, rồi build.
4. Thoát: dùng launcher gửi lệnh `quit` (mục 7), hoặc kết thúc tiến trình `AlyaPet` trong Task Manager.
   Muốn có phím thoát nhanh, thêm vào `PetWindow` một kiểm tra phím trong `PetInput`.

Cấu trúc:
```
alya-csharp-pet/
  setup.ps1
  Live2DCSharpSDK/            (do setup.ps1 clone)
  AlyaPet/
    AlyaPet.csproj  app.manifest  Program.cs  App.axaml(.cs)
    PetSettings.cs   <- mọi thứ cần chỉnh
    PetInput.cs      <- chuột + phím toàn cục
    PetBehavior.cs   <- ghi tham số model + đặt vị trí model
    PetGlControl.cs  <- control OpenGL vẽ model
    PetWindow.cs     <- cửa sổ trong suốt, click-through, nhận lệnh
    PetPipe.cs       <- named pipe nhận lệnh từ launcher
    PetLog.cs        <- ghi log vào AlyaPet.log (không dùng Console)
    PetDebug.cs      <- cờ kiểm thử (--opaque-test, --snapshot)
    AvaloniaApi.cs  FpsTimer.cs  (copy từ sample SDK)
    Alya/            <- model (texture 2048)
  PetDiag/         <- console chẩn đoán moc3 (không cần Avalonia)
  Live2DPet/       <- bản publish (AlyaPet.exe + Core + model)
  Launcher-WinUI3/PetController.cs
```

## 3. Cách hoạt động

**Vòng lặp mỗi khung hình** (`LAppModel.Update` trong bản Hakoyu):
nạp tham số đã lưu → motion → lưu tham số → các updater (chớp mắt 200, biểu cảm 300, kéo/nhìn 400, thở 500, vật lý 600, pose 800)
→ **`ValueUpdate` (code của mình)** → `Model.Update()` → vẽ.

Vì `LoadParameters` khôi phục tham số mỗi khung hình, ta phải **ghi lại mọi khung hình**. `PetBehavior.Apply` làm việc này.

**Chuột:** `PetInput` poll `GetCursorPos` mỗi 16ms (cách SoufflePet cũng dùng, vì sự kiện chuột Avalonia chỉ nổ khi con trỏ nằm
trong cửa sổ), chuẩn hóa về -1..1 theo màn chính, nhân `MouseRange` (30, đúng dải trong `Alya.vtube.json`),
ghi vào `Param_M_X` và `Param_M_Y`.

**Phím** (theo các file `.exp3.json` của Alya):

| Phím | Tham số |
|---|---|
| W | `Param_W` = 1, `ParamW` = 60 |
| A | `Param_A` = 1, `ParamS` = +30 |
| D | `Param_D` = 1, `ParamS` = -30 |
| S | `Param_S` = 1 |
| Tab | `Param_tab` = 1 (bấm bật/tắt) |

Đọc bằng `GetAsyncKeyState` nên không cần focus và không cần cài hook.

**Làm mượt:** `v += (target - v) * (1 - exp(-Response * dt))`, độc lập với FPS.

**Vật lý:** `Alya.physics3.json` dùng đầu vào là `ParamAngleX/Y/Z`, `ParamBodyAngleX/Y/Z`, `ParamBreath`, `ParamEyeBallX`,
`ParamEyeLOpen/ROpen` (đã kiểm tra), **không** dùng `Param_M_X/Y` hay phím. Vì vậy việc `ValueUpdate` chạy sau bước vật lý
không làm mất hiệu ứng nào của tóc.

**Cửa sổ:** trong suốt (`TransparencyLevelHint = Transparent`, nền `Transparent`, `BGColor` alpha 0), không viền
(`WindowDecorations.None`), `Topmost`, không hiện taskbar, đặt ở góc phải dưới theo `Screens.Primary.WorkingArea`.

**Đặt model:** Cubism Core 6 trả `canvas = 1 x ~1.25` và vertex đã ở tọa độ chuẩn hóa (thường `-0.5..0.5`).
Vì vậy `PetBehavior.Place` **không** dùng `SetWidth/CenterX/Bottom` (chúng tính theo kích thước canvas nên ra sai),
mà tự tính bbox thật của các vertex đang hiện rồi:
- `s = min(1.85 / (sx·bboxW), 1.85 / (sy·bboxH))` — 1.85 là 92.5% khung clip `[-1, 1]`,
- `sx, sy` là hệ số của projection do SDK dùng (phải khớp đúng, nếu không model sẽ lệch),
- sau đó canh giữ cả hai chiều: `TranslateX(-s·centerX)`, `TranslateY(-s·centerY + BottomMargin)`.

BBox được tính 1 lần rồi cache (`_bboxReady`) vì tham số/hành động chỉ làm model nhấp nháy, không đổi đáng kể.

**Viewport theo DPI:** `Bounds` của Avalonia tính bằng DIP, còn framebuffer OpenGL tính bằng pixel.
Dùng `TopLevel.GetTopLevel(this).RenderScaling` để quy đổi (màn hình 125% → 164×249 DIP = 205×312 px).
(Lưu ý: `VisualRoot is TopLevel` **không** dùng được trong Avalonia 12.)

**Click-through:** `WS_EX_TRANSPARENT` chỉ có tác dụng trên cửa sổ layered; theo ghi chú trong SoufflePet, cửa sổ trong suốt của
Avalonia 12 không tự có `WS_EX_LAYERED`, nên `SetClickThrough` gắn thủ công cả hai cờ (và `WS_EX_TOOLWINDOW` để ẩn khỏi Alt+Tab).

**Giảm RAM/CPU:** FPS 30 qua `FpsTimer`; `Pause` khi ẩn; `System.GC.ConserveMemory=5`; texture 2048.

## 4. Chỉnh theo ý bạn (`PetSettings.cs`)

| Muốn | Chỉnh |
|---|---|
| Kích thước cửa sổ | `WindowWidth`, `WindowHeight` |
| Phóng to nhân vật | `Zoom` |
| Nhân vật chạm đáy / nhấc lên | `BottomMargin` (+ nhấc lên) |
| Đầu quay ngược | `InvertMouseX/Y` |
| Phản ứng nhanh/chậm | `Response` (lớn = nhanh) |
| Đỡ tốn CPU | `Fps` = 24 hoặc 30 |

Thêm phím mới: thêm biến trong `PetInput` (mã phím ảo: Space 0x20, Z 0x5A, X 0x58...) và thêm dòng `Set("Param_xxx", ...)`
trong `PetBehavior.Apply`. Danh sách tham số nằm trong `Alya/Alya.cdi3.json`.

## 5. Bấm/kéo được nhân vật

Gửi lệnh `clickthrough off` (mục 7) để bỏ `WS_EX_TRANSPARENT`. Muốn kéo cửa sổ, làm như SoufflePet: bắt `PointerPressed/Moved`
rồi `ReleaseCapture()` + `SendMessage(hwnd, WM_NCLBUTTONDOWN, HTCAPTION, 0)`. Muốn chỉ xuyên chuột ở vùng trong suốt,
đọc 1 pixel alpha dưới con trỏ từ framebuffer sau mỗi lần vẽ (cách SoufflePet làm; code của họ là GPL nên đừng copy, hãy tự viết).

## 6. Lệnh điều khiển qua named pipe

Pet mở pipe `AlyaPetControl` (đổi tên ở `PetSettings.PipeName`). Mỗi dòng là một lệnh:

| Lệnh | Tác dụng |
|---|---|
| `show` / `hide` | hiện / ẩn pet (ẩn thì ngừng vẽ để tiết kiệm CPU) |
| `quit` | thoát pet (exit code 0) |
| `clickthrough on` / `off` | bật / tắt `WS_EX_TRANSPARENT` (xuyên chuột) |
| `scale <0-100>` | kích thước cửa sổ theo % chiều cao màn hình |
| `pos <x> <y>` | vị trí trong vùng làm việc (100,100 = góc phải dưới) |
| `mouse on` / `off` | nhân vật nhìn theo chuột |
| `keys on` / `off` | phản ứng phím W/A/S/D/Tab |
| `sway on` / `off` | đung đưa nhẹ khi đứng yên |
| `perf on` / `off` | chế độ tiết kiệm (24 fps thay vì 30) |
| `fps <10-120>` | đặt FPS |

Muốn thêm lệnh (ví dụ `zoom 1.2`) thì sửa `PetWindow.HandleCommand`.

## 7. Gắn vào launcher WinUI 3

Copy `Launcher-WinUI3\PetController.cs` vào launcher (chỉ dùng thư viện .NET chuẩn):

```csharp
var pet = new PetController();
pet.Start(@"C:\path\to\AlyaPet.exe");   // khi người dùng bật tính năng
await pet.HideAsync();                  // ẩn tạm (pet dừng vẽ)
await pet.ShowAsync();
await pet.QuitAsync();                  // khi tắt tính năng hoặc đóng launcher
```
Pet chạy tiến trình riêng nên nếu launcher crash thì pet vẫn sống; hãy gọi `QuitAsync()` khi launcher đóng nếu muốn đóng kèm.

## 8. Đóng gói

```
dotnet publish .\AlyaPet -c Release -r win-x64 --self-contained false -o Live2DPet
```
Bên cạnh `AlyaPet.exe` phải có `Live2DCubismCore.dll` và thư mục `Alya\`. Máy chạy cần .NET 10 Desktop Runtime
(hoặc dùng `--self-contained true` để đóng kèm, file nặng hơn).
Single-file đôi khi làm native DLL khó tìm; nếu lỗi, bỏ `PublishSingleFile`.

Thư mục `Live2DPet\` đã được publish sẵn (149 MB). Launcher tìm pet theo thứ tự:
1. `Live2DPet\` cạnh file exe của launcher (bản publish),
2. `System\Live2DCSharpPet\Live2DPet\` (bản đang dev).

Khi publish launcher, target `CopyLive2DPet` tự copy thư mục này cạnh exe (bỏ qua nếu đặt `-p:SkipLive2DPet=true`).

## 9. Ghi log và chẩn đoán

- **Log của pet:** `AlyaPet.log` cạnh file exe (ghi bằng `PetLog`, không dùng `Console` —
  xem lỗi #1 ở mục 0). Ghi kèm thông tin model: canvas, số drawable, texture, ma trận, bbox vertex, lỗi GL.
- **Chụp ảnh để kiểm tra:** chạy `AlyaPet.exe <model3.json> --snapshot <file.raw>`
  → file raw gồm 8 byte kích thước (int32) + pixel RGBA8 theo thứ tự hàng trên→dưới.
  Dùng cho kiểm chứng cả kênh alpha (cửa sổ trong suốt không chụp được bằng GDI).
- **`--opaque-test`:** cửa sổ đặc nền hồng để chụp màn hình bằng GDI (nhanh hơn, không kiểm được alpha).
- **Console chẩn đoán moc3:** `dotnet run --project .\PetDiag -- <đường dẫn .moc3>` —
  kiểm tra `csmGetMocVersion`, `csmHasMocConsistency`, `csmReviveMocInPlace` mà không cần Avalonia.
- **`--snapshot2 <file.raw> <khung>`:** chụp ảnh thứ hai ở khung khác, để so sánh xem
  nhân vật có chuyển động (đung đưa) hay đứng im.
- **`--param ParamAngleX=30`:** ép một tham số cố định mỗi khung. Dùng để kiểm tra
  model có thực sự rig tham số đó không (ép hai giá trị khác nhau mà ảnh giống hệt
  thì tham số đó không gắn vào part nào).
- **`--gl=wgl|angle|software`:** chọn backend đồ hoạ. Mặc định `wgl` (OpenGL native,
  nhanh hơn ANGLE ~34 lần) rồi mới tới `angle`.
- **Script kiểm tra** trong `inspect/`: `bench.py` (ms/khung, FPS), `test-mouse.py`
  (chuột ở hai mép), `test-sway.py` (hai ảnh cách nhau 2 giây), `test-pipe.py`.
- **Nén texture:** `python tools/resize-textures.py <thư mục 4096> <thư mục 2048>`.
  Script resize **RGB và alpha riêng biệt**; nếu premultiply rồi unpremultiply thì
  pixel trong suốt thành đen và sinh viền đen ở rìa model.

## 10. Danh sách đã kiểm chứng / còn lại

**Đã kiểm chứng:**
1. **Build:** Avalonia 12.2.0 + .NET 10, 0 lỗi 0 cảnh báo.
2. **Nền trong suốt:** đọc pixel từ framebuffer → alpha đúng (nền trong suốt, nhân vật đục).
3. **Vị trí model:** dùng bbox thật → nhân vật vừa khung, canh giữ, không bị cắt.
4. **Căn sát lề:** đặt 100% → mép phải còn **2 px**, mép trái **4 px**, đáy **6 px**
   (đo bằng `inspect/verify-edge.py`, so với vùng làm việc thật). Cơ chế: đo hộp
   alpha từ framebuffer rồi **dịch cả cửa sổ** ra ngoài, KHÔNG dịch trong ma trận
   model (`ModelMatrix` bị nhân với projection nên 1 đơn vị ≠ 1 pixel).
5. **DPI:** viewport 205×312 px trên màn 125%.
5. **Click-through & các lệnh pipe:** đã gửi đủ 7 lệnh, cửa sổ đổi kích thước/vị trí đúng.
6. **Thoát:** `quit` → exit code 0.
7. **Hiệu năng:** 0,8 ms/khung, khoảng cách khung 16,66 ms = **60 FPS** (backend WGL).
8. **Chuột:** đầu dịch **+8,8 px** (`Alya`) / **+9,8 px** (`星野`) giữa hai mép màn hình.
9. **Đung đưa:** 11,2% pixel đổi giữa hai ảnh cách nhau 2 giây, tâm ngang chỉ lệch
   0,7 px → thở/đung đưa thân trên như bản Electron (do `CubismBreathUpdater` của SDK
   cộng dao động vào `ParamAngleX/Y/Z`, `ParamBodyAngleX`, `ParamBreath`). Muốn có
   hiệu ứng này thì phải ghi tham số bằng **`AddParameterValue`**, không dùng
   `SetParameterValue` (ghi đè, xoá mất dao động của SDK).
10. **Chất lượng texture:** bản 2048 tạo bằng `tools/resize-textures.py` khớp bản 4096 gốc
    (rìa tối 26,6% so với 26,4%).

**Còn lại (cần bạn kiểm trên máy thật):**
1. **Chuột trục Y:** nhân vật nhìn lên khi chuột lên? Nếu ngược, `InvertMouseY = true`.
2. **Click-through:** click có xuyên qua nhân vật không.
3. **Phím trong game quyền Admin:** nếu không nhận, chạy AlyaPet bằng Admin, hoặc đổi sang hook bàn phím mức thấp (thư viện SharpHook).
4. **Nhiều màn hình:** `PetInput` dùng màn chính. Muốn đúng nhiều màn, dùng `Screens.ScreenFromPoint`.
5. **RAM:** texture 4096 chiếm ~675 MB working set (2048: ~114 MB). Nén lại bằng
   `tools/resize-textures.py` nếu cần nhẹ.

Nếu gặp lỗi, gửi lại `AlyaPet.log` hoặc ảnh chụp, mình sửa tiếp.

## 11. Giấy phép

- Live2DCSharpSDK (Hakoyu): MIT (xem `AlyaPet/LICENSE-Live2DCSharpSDK-MIT.txt`; `AvaloniaApi.cs` và `FpsTimer.cs` đến từ đó).
- Live2D Cubism Core: thỏa thuận riêng của Live2D, bạn tự tải và tự tuân thủ.
- SoufflePet: GPL-3.0, chỉ dùng để tham khảo cách làm; code trong project này tự viết, không copy từ đó.
- Model Alya: tác phẩm của yuzuru233, kiểm tra điều khoản của tác giả nếu chia sẻ lại.
