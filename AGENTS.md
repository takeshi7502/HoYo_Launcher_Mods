# AGENTS.md — HoYo Launcher Mods

Tài liệu bàn giao kỹ thuật cho AI agent và người phát triển tiếp dự án. Cập nhật theo trạng thái workspace ngày 21/12/2026. Hãy đọc tài liệu này cùng mã nguồn thực tế trước khi bắt đầu. Khi nội dung cũ hơn mã nguồn, ưu tiên mã nguồn và kết quả kiểm thử mới.

## 1. Dự án và mục tiêu

HoYo Launcher Mods là ứng dụng desktop Windows để quản lý mod Genshin Impact sử dụng 3DMigoto/GIMI. Launcher hỗ trợ lưu trữ mod, bật/tắt bằng junction NTFS, khởi chạy game, quản lý bộ sưu tập, kiểm tra INI và các tiện ích liên quan.

Dự án đã trải qua hai thế hệ.

- Bản 2.3.10 là C# / .NET 8 / WinUI 3, có nhiều chức năng chuyên sâu và plugin riêng. Mã được giữ trong `src/` và `plugins/` để đối chiếu.
- Bản 3.0.0 là ứng dụng mới dùng **Rust + Tauri 2 + React 19 + TypeScript + Vite 6**, chạy bằng WebView2. Đây là hướng phát triển chính mà chủ dự án đã chọn.

Mục tiêu dài hạn là thay thế toàn bộ launcher C# bằng bản mới có đầy đủ backend thực tế, trải nghiệm sử dụng thuận tiện, giao diện cân đối và phát hành portable. Bản 3.0 đã sử dụng được để quản lý mod/cài đặt loader/khởi chạy game, nhưng vẫn thiếu một số tính năng của bản 2.x. Không đánh đồng việc có một trang giao diện hoặc một command với việc đã hoàn thiện toàn bộ tính năng.

### Yêu cầu đã thống nhất với chủ dự án

- Ưu tiên Rust cho xử lý filesystem, tiến trình Windows, quản lý dữ liệu, tích hợp runtime và logic nghiệp vụ. GUI hiện tại dùng React trong Tauri.
- Giữ cấu trúc portable. Chỉ cần chép EXE đến thư mục có quyền ghi, khi mở ứng dụng tự tạo dữ liệu và giải nén 3DMigoto đi kèm.
- Tự tìm game qua HoYoPlay và các vị trí phổ biến. Có cách chọn đường dẫn thủ công khi chưa tìm được.
- Giữ UI tiếng Việt rõ ràng, hiện đại vừa phải và nhất quán.
- Sau yêu cầu giảm 30% kích thước cửa sổ, mặc định là **924 × 595**, tối thiểu **672 × 462**. WebView zoom luôn **100%**. Font điều hướng/nút khoảng **13 CSS px**, không thu nhỏ font cùng cửa sổ. Tiêu đề trang khoảng 28 px. Header 40 px ở kích thước mặc định, 46 px ở viewport cao hơn 760 px.
- Sau khi sửa chức năng, ưu tiên build và cập nhật EXE để chủ dự án có thể chạy thử.

## 2. Cấu trúc repository

Workspace được ghi nhận tại `D:\project2026\HoYo_Launcher_Mods`. Các đường dẫn trong tài liệu này mặc định tương đối với root repository. Không hardcode đường dẫn máy phát triển vào logic portable.

```text
HoYo_Launcher_Mods/
├── AGENTS.md                  # Tài liệu bàn giao này
├── README.md                  # Hướng dẫn 3.0 ở đầu, phần lớn còn mô tả 2.x
├── package.json               # Lệnh frontend và Tauri
├── package-lock.json
├── HoYoLauncher.bat           # Mở artifact trước, fallback sang target/build
├── frontend/
│   ├── public/                # app-icon.png, cover.jpg
│   ├── src/
│   │   ├── main.tsx           # App shell, điều hướng, status, IPC context
│   │   ├── pages.tsx          # Dashboard, mod, collection, trash, fix, settings
│   │   ├── utility-pages.tsx  # Macro, StarLuxe, HoYoLAB, resource, pet, plugin, system
│   │   ├── ui.tsx             # Thành phần dùng chung, invoke, dialog, ảnh
│   │   ├── types.ts           # Kiểu dữ liệu frontend và snapshot mặc định
│   │   └── styles.css         # Toàn bộ theme, layout và breakpoint
│   ├── vite.config.ts
│   ├── tsconfig.json
│   └── dist/                  # Sản phẩm build, tự sinh
├── src-tauri/
│   ├── Cargo.toml
│   ├── Cargo.lock
│   ├── build.rs
│   ├── tauri.conf.json
│   ├── capabilities/default.json
│   ├── assets/
│   │   ├── gimi-runtime.zip    # Runtime GIMI nhúng vào EXE
│   │   └── story-icons.bin     # Dữ liệu nhận diện Auto Skip
│   ├── icons/
│   ├── src/
│   │   ├── main.rs            # Entry point, state, Tauri commands
│   │   ├── store.rs           # Database, settings, JSON, snapshot
│   │   ├── portable.rs        # Bootstrap, repair runtime, relocate
│   │   ├── detection.rs       # Auto detect Genshin
│   │   ├── game.rs            # Quản lý tiến trình, launch, macro playback
│   │   ├── mods.rs            # Nhập mod, junction, collection, trash
│   │   ├── fix.rs             # Kiểm tra/sửa INI, DDS, backup, undo
│   │   ├── story.rs           # Auto Skip Story bằng nhận diện hình ảnh
│   │   ├── tools.rs           # Tiện ích, HTTP, preset, pet
│   │   └── tests.rs           # Kiểm thử backend
│   └── target/                # Cargo outputs, tự sinh
├── scripts/
│   ├── pack-release.ps1
│   └── HoYoLauncher.bat
├── docs/                      # FONT-VI.md, ORFIX-GUIDE.md
├── src/                       # Mã C# legacy
│   ├── HoYoLauncher/
│   ├── HoYoLauncher.DragHelper/
│   ├── HoYoLauncher.PluginContracts/
│   ├── HoYoLauncher.Updater/
│   └── Live2DCSharpPet/
├── plugins/                   # Plugin C# legacy
│   ├── AutoSkipStoryV2Plugin/
│   ├── GameBananaUpdaterPlugin/
│   └── Live2DPlugin/
└── artifacts/HoYo_Launcher/   # Bản phát hành người dùng chạy
```

`HoYoLauncher.sln`, `Directory.Build.props` và `global.json` thuộc hệ build .NET cũ. Build launcher chính bằng npm/Cargo/Tauri. Các project legacy vẫn hữu ích để đọc lại hành vi nghiệp vụ.

## 3. Cách build, chạy và phát hành

### Môi trường

- Windows x64, Rust stable toolchain MSVC, Microsoft C++ Build Tools, Node.js/npm và WebView2 Runtime.
- Runtime GIMI đóng gói là các binary x64. Script có tham số x86/ARM64, nhưng chưa xác nhận các kiến trúc này chạy được GIMI. Phát hành x64 là luồng đã kiểm chứng.
- Dùng PowerShell. `npm.cmd` tránh vấn đề policy khi chạy npm.ps1.
- Giữ nguyên lockfile, chỉ cập nhật dependency khi công việc thực sự cần.

### Lệnh từ root

```powershell
npm.cmd ci
npm.cmd run desktop
```

`desktop` chạy Tauri dev với Vite tại `127.0.0.1:1420`. Có thể dùng `npm.cmd run dev` để kiểm tra bố cục frontend. Trong browser thông thường, các Tauri command cần mock vì IPC thật chỉ có trong ứng dụng desktop.

```powershell
cargo fmt --manifest-path src-tauri/Cargo.toml --check
cargo test --manifest-path src-tauri/Cargo.toml
npm.cmd run build
npm.cmd run desktop:build
```

- `npm.cmd run build` typecheck TypeScript và build frontend vào `frontend/dist/`.
- `npm.cmd run desktop:build` gọi `tauri build --no-bundle`, tạo `src-tauri/target/release/hoyo-launcher.exe`. Tauri tự build frontend trước.
- Chạy đóng gói từ root bằng lệnh bên dưới để build và chép EXE đi phát hành.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\pack-release.ps1
```

ExecutionPolicy trong lệnh chỉ áp dụng cho process PowerShell đó. Nếu môi trường đã cho chạy script, có thể chạy `.\scripts\pack-release.ps1` trực tiếp. Mặc định script chạy npm ci, build release x64 và copy EXE vào `artifacts\HoYo_Launcher\hoyo-launcher.exe`. Thêm `-IncludeExtras` khi cần kèm BAT, LICENSE và docs. Script giữ dữ liệu runtime đã có.

Nếu chỉ vừa build bằng npm, có thể copy EXE mới thủ công vào artifact. Kiểm tra hash hai file để chắc chắn BAT sẽ mở bản mới. Khi EXE cũ đang chạy bị khóa, tránh tự ý đóng game hoặc launcher của người dùng. Có thể giữ bản cũ ở tên backup và thay EXE nếu Windows cho phép, hoặc cung cấp bản mới riêng và thông báo rõ. Không xóa cả thư mục artifact để giải quyết lỗi copy.

### Artifact tại thời điểm bàn giao

- File `artifacts/HoYo_Launcher/hoyo-launcher.exe` là bản release đã build và copy thành công sau bản sửa Fix Mods.
- Kích thước 19.439.104 byte, khoảng 18,5 MiB.
- SHA-256 tại thời điểm bàn giao: `6B8295C8CD734A0F39549273597A4AFDE8D5A7ABA0B39F73565E12D826C825B5`.
- `artifacts/HoYo_Launcher/preview.png` là ảnh dashboard thực tế đã chụp ở đợt cải tiến portable/header trước đó.
- `HoYoLauncher.bat` tại root ưu tiên artifact. Vì vậy build target mới mà chưa cập nhật artifact có thể khiến người dùng vẫn thấy lỗi cũ.

## 4. Portable, 3DMigoto và game detection

Khi mở EXE, `main.rs` xác định thư mục EXE bằng `current_exe()` và khởi tạo `Store` qua `portable::root` / `initialize`. Cấu trúc bên dưới được tạo trong quá trình chạy bình thường.

```text
<thư mục chứa EXE>/
├── hoyo-launcher.exe
└── HoYoData/
    ├── database.json
    ├── Data Mods/
    │   ├── datalauncher.json
    │   ├── datalauncher.json.rust.bak
    │   ├── Characters/<nhân vật>/<mod>/
    │   ├── Weapons/<vũ khí>/<mod>/
    │   ├── Effects/<nhóm>/<mod>/
    │   └── Trash/                 # Sinh khi sử dụng
    └── 3DMigoto/
        ├── 3DMigoto Loader.exe
        ├── d3d11.dll
        ├── d3dcompiler_46.dll
        ├── nvapi64.dll
        ├── d3dx.ini
        ├── README.txt
        ├── Mods/
        │   ├── ORFix.ini
        │   ├── ORFixAPI.ini
        │   ├── BufferValues/HealthBar.ini
        │   └── <mod-id>/           # Junction khi mod bật
        ├── ShaderFixes/
        └── ShaderCache/
```

- Nếu thư mục cạnh EXE không ghi được, fallback sang thư mục dữ liệu local của Tauri, hiện dự kiến là `%LOCALAPPDATA%\com.hoyolauncher.mods\HoYoData`. `HOYO_LAUNCHER_CONFIG_DIR` có thể override root, hữu ích cho kiểm thử cô lập.
- `gimi-runtime.zip` dùng `include_bytes!` trong `portable.rs`. Gói hiện có 26 file, lấy từ 3DMigoto của release 2.3.10 có sẵn trên máy. Giữ GIMI/ShaderFixes/ORFix/BufferValues và README gốc, bỏ file backup, thiết lập cá nhân và các EXE fix mod độc lập trong gói cũ. Không cần tải runtime trong lần chạy đầu.
- Bootstrap giải nén file thiếu hoặc 0 byte, giữ file hiện có khác. Đây là cơ chế repair cơ bản, chưa phải xác minh checksum toàn bộ hoặc cập nhật phiên bản runtime.
- `detection::valid` kiểm tra đường dẫn tuyệt đối đến `GenshinImpact.exe`, file tồn tại và có thư mục `GenshinImpact_Data` bên cạnh.
- `detection::detect` ưu tiên registry HKCU của HoYoPlay, gồm `Software\Cognosphere\HYP\1_0\hk4e_global` với `GameInstallPath`, sau đó đường dẫn launcher và miHoYo legacy, thư mục cạnh EXE và một số vị trí trên ổ đĩa fixed. Không quét đệ quy toàn ổ. Bản hiện tại hướng đến Genshin global.
- Khi một game path lưu sẵn còn hợp lệ, giữ nó. Khi không hợp lệ, cố tìm lại. Người dùng có nút **Tự tìm game**, **Dùng bản tích hợp** và chọn file thủ công trong Cài đặt.
- `portable::sync_target` chỉ thay giá trị `target` trong section `[Loader]` của `d3dx.ini` bản tích hợp, giữ những cấu hình khác. Không tự ghi đè INI của loader ngoài do người dùng chọn.
- `game::launch` kiểm tra game/loader, khởi chạy loader bằng đúng working directory, chờ tiến trình, đợi theo launchDelay rồi mở game. Có xử lý Windows UAC nếu CreateProcess trả lỗi cần elevation. Hạn chế chạy trùng tiến trình. `game::running` lọc tên tiến trình và đường dẫn executable.
- Khi chuyển cả EXE và HoYoData sang thư mục mới, `relocate` cập nhật đường dẫn thuộc kho nội bộ, gồm mod, ảnh, trash, fix history, và sửa junction mod bật còn trỏ đến thư mục cũ. Kho JSON ngoài vẫn giữ vị trí riêng.

Đã xác nhận trên máy phát triển việc auto detect đúng bản game cài qua HoYoPlay, launcher hoạt động khi EXE ở thư mục trống có dấu tiếng Việt, khôi phục DLL thiếu và giữ nguyên cấu hình tùy chỉnh. Từng kiểm tra tiến trình Genshin đang chạy đã nạp `d3d11.dll` và `nvapi64.dll` từ chính thư mục 3DMigoto tích hợp, cùng 2 junction mod hợp lệ. Kết quả này xác nhận runtime nạp được ở thời điểm đó, chưa thay cho kiểm thử hình ảnh từng mod trong game.

## 5. Kiến trúc dữ liệu và IPC

### Rust

`AppState` trong `main.rs` quản lý `Mutex<Store>` và các AtomicBool/AtomicU32 cho launch, macro và Auto Skip. Tauri expose các command trong `generate_handler!`. Lỗi backend trả `Result<T, String>` để frontend hiện toast.

`store.rs` có các struct `Settings`, `ModItem`, `Group`, `Database`, `ModView` và `Store`.

- JSON dùng camelCase. Bốn nhóm `characters`, `weapons`, `effects`, `unsorted`. Ba nhóm đầu là map tên entity thành Group (icon/thumb/mods), nhóm cuối là danh sách.
- ModItem chứa id, name, folder, icon, thumb, enabled, pinned. Database chứa collections (`modFolders`), trash, recentMods, fixHistory, macros, macroPros, enabledPlugins.
- Settings chứa gameExe, loaderExe, modsPath, dataPath, theme, launchDelay, heroImage, minimizeToTray, closeToTray.
- `serde(default)` và `serde(flatten)` giữ phần mở rộng JSON cũ. Các schema cũ được bảo toàn khi save, nhưng vẫn cần kiểm thử với từng dạng dữ liệu legacy.
- `database.json` chứa đường dẫn trỏ đến kho JSON đang dùng, ưu tiên đường dẫn tương đối với root nếu cùng thư mục. `datalauncher.json` chứa dữ liệu chính. `Store::save` giữ một bản `.rust.bak` trước khi ghi thông qua file temp và rename.
- `snapshot()` là payload chung của frontend, gồm settings, danh sách mod phẳng, entities, collections, trash, accounts, history, trạng thái portableRoot/gameReady/loaderReady/configured. Trường mật như cookie HoYoLAB không được trả về trong snapshot.
- Khi thêm trường/command phải cập nhật cả Rust, `frontend/src/types.ts` và gọi đúng tên/args ở frontend. Tôn trọng enum/vị trí trường JSON cũ.

### Frontend

- `ui.tsx` cung cấp `call<T>(command, args)` gọi Tauri invoke, native dialog, `Button`, `PathField`, `Modal`, `Section`, `Tag`, `Switch`, `Toast`, `LocalImage`.
- `main.tsx` cung cấp `AppContext`: data, status, busy, run, mutate, setData, notify, go, theme, search. Mở app gọi snapshot, poll game_status mỗi 2,5 giây.
- `ctx.run` trả kết quả command hoặc undefined sau khi hiển thị lỗi. `ctx.mutate` dành cho command trả về snapshot mới; command trả payload tùy biến cần xử lý riêng (import/fix/check-in).
- Dark/light theme, sidebar thu gọn, thanh tiêu đề tùy biến với thao tác minimize/maximize/close, status bar. CSS dùng breakpoints theo kích thước viewport để layout thích ứng; giữ font đọc được.
- Có 14 mục điều hướng chính. Các trang tiện ích và mod chung nằm trong hai file pages.tsx/utility-pages.tsx. Hãy tách module khi công việc thực sự cần, đồng thời giữ các thành phần và luồng dữ liệu hiện có.

## 6. Cơ chế quản lý mod

Người dùng thực hiện theo luồng Thư viện mod → Thêm mod → chọn danh mục và entity → chọn thư mục hoặc ZIP → Nhập → bật công tắc.

- `mods::import` copy thư mục hoặc giải nén ZIP vào kho Data Mods bằng thư mục staging, sau đó rename và ghi database. Hỗ trợ đặt tên tránh trùng, tìm ảnh đại diện cơ bản. File gốc giữ nguyên. RAR/7Z cần giải nén trước. Chưa có kéo thả/import tự động và phân loại thông minh như legacy.
- Mod mới mặc định tắt. Bật mod tạo junction tại `settings.modsPath/<mod.id>` trỏ đến folder thật trong Data Mods. Tắt mod xóa junction đã kiểm tra, giữ folder gốc. Cùng nhóm nhân vật sẽ tắt các mod cạnh tranh theo logic hiện tại.
- `mods::reconcile` xác định enabled theo trạng thái junction thật. Khi chuyển thư mục phải xử lý cả junction đứt bằng read_link. Không xóa đệ quy một junction để tắt mod.
- Bộ sưu tập lưu các mod tham chiếu, bật/tắt theo nhóm. Có ghim và danh sách gần đây.
- Thùng rác di chuyển dữ liệu thuộc kho vào Data Mods/Trash, lưu metadata để khôi phục; nếu đang bật thì tắt liên kết trước.
- Người dùng có thể chép trực tiếp mod vào 3DMigoto/Mods và game có thể load, nhưng launcher hiện chưa tự import hoặc đồng bộ mod chép thủ công vào database. Đây là phần cần phát triển tiếp.
- Với ZIP và đường dẫn từ người dùng, giữ kiểm tra path traversal, tên Windows reserved, giới hạn thao tác trong thư mục chỉ định và tránh copy một thư mục vào chính nó. Không đọc/ghi/xóa nhầm đích của junction.

## 7. Fix Mods — trạng thái mới nhất

`fix.rs` hiện hỗ trợ quét INI, tham chiếu filename, file DDS/BUF/IB/VB/INI 0 byte, header DDS cơ bản và nhóm lệnh ps-t nhận diện ORFix/NNFix.

- Với ORFix/NNFix, chỉ thêm run khi nhóm texture rõ ràng (normal/diffuse/light hoặc diffuse/light), nhận diện section hợp lệ và chưa có lệnh tương thích. Chỉnh sửa hiện giới hạn INI UTF-8 có hoặc không BOM. Có đọc encoding Windows-1252 để chẩn đoán.
- Auto fix chọn theo **file**, quét lại trước khi sửa, sao lưu `.bak` theo history id, rollback các thay đổi đã áp dụng nếu lỗi và lưu fixHistory. Undo kiểm tra nội dung hiện tại khớp bản đã sửa trước khi khôi phục.
- Lỗi thiếu tài nguyên, DDS header hoặc file 0 byte hiện cần kiểm tra thủ công. Không có cơ sở để tự tạo lại file texture/mesh chính xác từ INI. Có thể đề xuất khôi phục file từ gói mod gốc hoặc sửa đường dẫn sau khi tìm được file đúng.
- Fix Mods mới phân biệt số file có thể tự sửa và số lỗi cần xử lý thủ công, có thông tin lý do và nút mở thư mục chứa file.

### Lỗi đã xử lý gần nhất

Người dùng thấy 174 cảnh báo thiếu tài nguyên và 0 file có thể sửa trong kho 5 mod. Kiểm tra thực tế xác định 170 cảnh báo phát sinh từ các INI biến thể có tiền tố `DISABLED` trong mod đã gộp. GIMI tích hợp có `exclude_recursive = DISABLED*`. Bộ quét cũ đọc cả các file đó nên báo thiếu texture mặc dù biến thể đã được gộp và vô hiệu hóa.

Đã sửa `WalkDir::filter_entry` để bỏ qua các file/thư mục có tiền tố DISABLED, không phân biệt hoa thường. Không đổi tên, bật lại hoặc xóa các INI đó. Thêm regression test giữ nguyên cảnh báo thiếu tài nguyên thực trong INI đang dùng. Sau khi loại bỏ các mục bị vô hiệu hóa, kiểm tra kho lúc đó còn 4 tham chiếu thiếu thật (1 DDS, 3 IB). Không tìm thấy file cùng tên trong mod và chưa thấy tham chiếu trực tiếp đến các khai báo resource tương ứng. Chưa xác nhận ảnh hưởng khi chơi. Không tự xóa các section resource vì có thể tồn tại tham chiếu từ INI khác hoặc namespace.

Bản EXE sau khi sửa đã build thành công và chuyển vào artifact. Khi gặp lỗi tương tự, phân biệt báo nhầm, lỗi đường dẫn có thể khôi phục, thiếu dữ liệu nhị phân thật và lỗi tương thích phiên bản game.

## 8. Tiến độ chức năng

| Nhóm | Trạng thái thực tế | Phần còn thiếu |
| --- | --- | --- |
| GUI, dashboard, điều hướng, theme | Đã triển khai và kiểm tra bố cục | Những hành vi tray, tích hợp desktop và theme nâng cao của legacy |
| Portable và autodetect | Đã kiểm thử | Mở rộng detection, xác minh runtime theo phiên bản, xử lý môi trường đặc biệt |
| Khởi chạy, theo dõi game/loader | Đã triển khai, từng xác nhận game nạp GIMI | Test thêm đầy đủ UAC, quyền thấp, nhiều bản game, thoát/khởi động lại |
| Quản lý mod | Đã triển khai và kiểm thử | Auto scan mod ngoài, rar/7z, kéo thả, phân loại nhân vật, bulk import, thumbnail nâng cao |
| Bộ sưu tập, ghim/gần đây, thùng rác | Có backend thực | Đối chiếu dữ liệu legacy và các trường hợp lỗi/khôi phục phức tạp |
| Fix Mods | Có scan/fix/undo cơ bản | Port quy tắc GIMI/ORFix/NNFix nâng cao, kiểm tra tương thích và tài nguyên đầy đủ; test các mod đa dạng |
| Macro / Macro Pro | Lưu/sửa bước, record keyboard trong cửa sổ launcher, playback qua Win32 SendInput, đếm ngược 3 giây, focus game, Pause để dừng | Global recording, Raw Input, trigger/hotkey, jitter/stop modes đầy đủ, recorder chuột và bảo đảm nhả phím khi lỗi |
| Auto Skip Story | Có backend Rust chụp vùng client game, nhận diện icon/đáp án/skip, click khi focus | Chưa xác nhận thực tế trên nhiều độ phân giải, ngôn ngữ, loại cảnh và DPI |
| GameBanana | Có truy vấn thông tin mod từ URL | Tự theo dõi phiên bản, tải/cập nhật, xử lý archive và bảo toàn mod/cấu hình |
| HoYoLAB | Thêm tối đa 5 account cookie và điểm danh thủ công bằng HTTP | Chưa test tài khoản thực, tự điểm danh, đồng bộ profile/note/resin/inventory, đổi code đầy đủ, lưu cookie an toàn hơn |
| StarLuxe | Tìm preset và sửa ReShade.ini, mở link tài nguyên | Tải/cài runtime, backup/restore, tích hợp ReShade khi launch và quản lý preset hoàn chỉnh |
| Cơ sở dữ liệu / Calculator | Mở các dịch vụ web qua trình duyệt mặc định | WebView nhúng, dữ liệu và đồng bộ như 2.x |
| Live2D | Khởi chạy AlyaPet ngoài và điều khiển qua named pipe | Runtime/model chưa đóng gói trong EXE Rust, cần hoàn thiện tích hợp và test |
| Plugin | Auto Skip và GameBanana đã có xử lý Rust riêng | Chưa có plugin host quản lý lifecycle/extension tương đương C# |
| Update launcher | Truy vấn metadata GitHub release, mở trang release | Tải, kiểm tra tính toàn vẹn, thay EXE, rollback/migrate dữ liệu, self-update thực tế |

Trạng thái dựa trên mã nguồn, kiểm thử đã chạy và hành vi đã quan sát. Khi nhận yêu cầu hoàn thiện 100%, coi bảng này là danh sách việc cần xác minh/migrate, không báo hoàn thành toàn bộ chỉ vì build thành công.

## 9. Nguồn tham chiếu C# để port tiếp

Mã nghiệp vụ cũ tại `src/HoYoLauncher/Services/` và `src/HoYoLauncher/ViewModels/`. Đọc model, service và nơi được gọi trong ViewModel trước khi port để giữ đúng hành vi. Bảng dưới đây chỉ ra các file tham chiếu theo tính năng.

| Tính năng | Nguồn legacy |
| --- | --- |
| Khởi động, setup, tìm game | BootstrapService.cs, SetupScanService.cs, GamePathScanService.cs, StartupScanService.cs, LaunchService.cs, D3dxIniService.cs, ElevationService.cs, GameRunningWatcherService.cs |
| Kho mod | DatabaseService.cs, ArchiveExtractService.cs, BulkModImportService.cs, FolderScanService.cs, JunctionService.cs, ModFileService.cs, ModFolderService.cs, ThumbnailService.cs; ModManagementViewModel.cs, ModFoldersViewModel.cs, TrashViewModel.cs |
| Fix Mods | FixModsScanService.cs, IniFixRules.cs, IniFixValidator.cs, IniTextFile.cs, ModCompatRules.cs, GimiDeepFixService.cs, ModDiagnosticService.cs, ModIndividualFixService.cs, FixHistoryService.cs, OrFixUpdateService.cs; FixModsViewModel.cs, ModDiagnosticViewModel.cs |
| Macro | MacroEngineService.cs, MacroPlaybackService.cs, MacroRecorderService.cs, MacroProEngineService.cs, MacroProPlaybackService.cs, MacroProRecorderService.cs, GlobalKeyboardHookService.cs, RawMouseInputService.cs, MacroPanicService.cs |
| HoYoLAB | HoYoLabAccounts.cs, HoYoLabCheckInService.cs, HoYoLabNoteService.cs, HoYoLabProfileService.cs, HoYoLabInventoryService.cs, HoYoLabBagService.cs, HoYoLabCookieSync.cs, RedeemCodeService.cs |
| UI/native integration | ThemeService.cs, FontScaleService.cs, LocalizationService.cs, GameWindowStyleService.cs, ShellIntegrationService.cs, InGameLauncherHotkeyService.cs |
| StarLuxe, update | StarLuxeService.cs, LauncherUpdateService.cs, LauncherUpdateStarter.cs, UpdaterUpdateService.cs; src/HoYoLauncher.Updater/Update.csproj |
| Live2D | Live2DPetService.cs, Live2DOverlayService.cs, Live2DBotService.cs; src/Live2DCSharpPet/AlyaPet/, src/Live2DCSharpPet/HUONG-DAN.md |
| Plugin | src/HoYoLauncher.PluginContracts/ và ba thư mục plugins/ |

README.md có mô tả nhiều chức năng 2.x và `docs/ORFIX-GUIDE.md` cung cấp bối cảnh quy tắc Fix Mods. Thông tin ở các phần mô tả legacy cần được đối chiếu trước khi dùng cho bản Rust.

## 10. Kiểm thử và tiêu chí bàn giao

Lần kiểm thử cuối, `cargo test` thông qua cả **5 tests** trong `src-tauri/src/tests.rs`.

1. `detect_only_game_installations` — chỉ nhận game đúng tên có Data folder.
2. `portable_bootstrap_and_repair_preserve_settings` — bootstrap runtime, khôi phục DLL thiếu, giữ config, di chuyển root và sửa junction còn bật.
3. `import_toggle_collection_fix_and_restore` — nhập mod, bật/tắt, collection, fix run, undo, trash, restore và mở lại JSON.
4. `legacy_json_fields_survive_rust_save` — bảo toàn field custom và cookie legacy khi save, không trả cookie trong snapshot.
5. `scan_skips_disabled_variants_and_keeps_real_missing_resources` — bỏ qua INI/thư mục disabled và giữ cảnh báo thiếu file thật, không tự sửa file thiếu.

TypeScript/Vite production build và Rust release build đã thành công. Các đợt trước đã kiểm tra 14 trang ở viewport mặc định, layout ở kích thước tối thiểu/lớn và chụp dashboard ứng dụng Windows thật. Đợt mới nhất sửa bộ quét Fix Mods đã chạy 5 tests, build và kiểm chứng hash artifact. Chưa có hệ E2E desktop tự động cố định trong repository.

### Checklist thực dụng khi thay đổi

- Chạy kiểm thử Rust và build frontend phù hợp phạm vi sửa. Nếu đổi command hoặc schema, test từ GUI tới Rust.
- Khi đổi portable/runtime, chỉ copy EXE vào thư mục temp mới (có thể dùng tên tiếng Việt và dấu cách), kiểm tra tạo runtime/database, mở lần 2 và giữ cấu hình. Thử sửa file thiếu và di chuyển cả portable root đối với thay đổi liên quan.
- Khi đổi giao diện, kiểm tra 924×595, 672×462, cửa sổ lớn, header/sidebar và font ở zoom 100%. Nội dung có thể cuộn theo chiều dọc. Tránh cắt nút hoặc overflow ngang ngoài các bảng cần cuộn.
- Khi sửa lỗi mod, dùng fixture INI/DDS giả và thư mục temp hoặc bản sao mod. Kiểm tra cả kết quả scan, apply, backup, undo và trường hợp lỗi. So sánh trước/sau để tránh báo sai đã sửa.
- Test thao tác trên game thật, macro, HoYoLAB và dịch vụ ngoài khi phù hợp với yêu cầu và môi trường đang có. Không mặc định xem việc chạy được EXE là test thành công toàn bộ các chức năng này.
- Build bản release và cập nhật artifact nếu người dùng yêu cầu bản chạy thử. Nêu rõ phần đã test và phần còn chưa kiểm chứng.

Để cô lập smoke test, dùng thư mục test riêng, có thể đặt `HOYO_LAUNCHER_CONFIG_DIR` và `WEBVIEW2_USER_DATA_FOLDER` cho process test. Không quét in toàn bộ database thật ra log. Khi kiểm tra trạng thái thực, chỉ lấy trường cần thiết và số lượng.

## 11. Hướng triển khai tiếp

Chủ dự án muốn hoàn thiện bản Rust đến mức sử dụng thuận tiện và thay thế bản legacy. Ưu tiên tùy yêu cầu mới. Nếu được giao tiếp tục hoàn thiện tổng thể, có thể thực hiện theo thứ tự kỹ thuật dưới đây.

1. Củng cố luồng sử dụng mod chính — import thư mục/ZIP, quét mod mới từ kho, phân loại và xử lý mod gộp. Đồng bộ junction với trạng thái thư viện, không tạo bản sao dư thừa. Bổ sung import RAR/7Z nếu có giải pháp đóng gói phù hợp.
2. Hoàn thiện Fix Mods từ quy tắc đã tồn tại bên C#, có fixture cho mod thường, merged mod, resource chia sẻ, ini disabled, nhiều section/encoding và rollback. Tìm đúng tài nguyên nếu đường dẫn lệch; với file nhị phân thất lạc cần nguồn gốc hợp lệ để khôi phục. Xác minh logic update theo bản game.
3. Hoàn thiện trải nghiệm vận hành launcher — auto detect mở rộng, repair runtime, hỗ trợ kho cũ, import/relocate, thông báo và trạng thái loader. Xử lý custom loader cẩn thận.
4. Port các tính năng Macro và plugin theo từng luồng có thể kiểm thử, dựa trên mã C# cũ.
5. Hoàn thiện StarLuxe, HoYoLAB, database/calculator và Live2D. Xác định cách đóng gói thành phần phụ theo kích thước, dependency và nhu cầu thực tế.
6. Hoàn thiện updater và quy trình release, bảo vệ HoYoData/JSON/mods khi nâng cấp. Chạy regression toàn bộ trước khi coi bản 3.x tương đương legacy.

Không cần thay đổi cả hệ thống theo danh sách trên khi người dùng chỉ yêu cầu sửa một lỗi cụ thể.

## 12. Quy tắc bảo toàn workspace và dữ liệu

- Workspace bàn giao chứa nhiều thay đổi chưa commit từ quá trình chuyển C# sang Rust. Tại thời điểm ghi tài liệu, git HEAD là `d2b7580`. Nhiều thư mục mới còn untracked và một số ZIP/trang thông báo legacy hiện bị đánh dấu deleted trong working tree. Đây là trạng thái có sẵn của dự án. Không chạy git reset --hard, git clean, restore hàng loạt hoặc xóa legacy chỉ để làm git status sạch.
- `.gitignore` bỏ qua artifacts, node_modules, target, dist, dữ liệu HoYoData, Data Mods, 3DMigoto bên ngoài, log, backup. **Gói nguồn `src-tauri/assets/gimi-runtime.zip` cần có trong repository** và không bị ignore. Phân biệt asset nhúng với runtime sinh ra khi app chạy.
- Không ghi dữ liệu test vào kho mod của người dùng. Bảo vệ JSON, mod gốc, junction, các file backup và dữ liệu tài khoản trong mọi thay đổi liên quan.
- Database có thể chứa cookie HoYoLAB trong Settings.extra. Không đưa cookie, token hoặc nội dung riêng tư vào response, log, tài liệu hay commit. Chỉ dùng dữ liệu giả/thích hợp trong tests.
- Không xóa thư mục target của junction khi chỉ muốn tắt mod. Đọc link và xác minh đường dẫn trước khi sửa hoặc xóa.
- Giữ hành vi đang dùng được, nhất là portable, auto detect, import, toggle, JSON migration và cỡ chữ. Không thay toàn bộ GUI khi chỉ cần sửa backend nhỏ.
- Làm việc dựa trên bằng chứng thực tế, kiểm tra mã đang chạy và artifact đang được mở. Khi cần thông tin về phiên bản mới của GIMI, Tauri hoặc dịch vụ web, xác minh tài liệu nguồn chính thức và phiên bản lockfile của dự án.
- Không tuyên bố tính năng hoàn thiện nếu chỉ có GUI, stub, link mở trình duyệt hoặc kết quả test giả lập. Ghi rõ giới hạn và phần còn cần kiểm thử.
