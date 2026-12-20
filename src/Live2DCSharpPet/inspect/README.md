# Script kiểm tra pet Live2D viết bằng C#

Các script này dùng để **kiểm chứng** pet (`AlyaPet.exe`) mà không cần mở launcher.

| Script | Việc | Cách dùng |
|---|---|---|
| `run-pet.py` | Chạy pet ở chế độ `--opaque-test` (cửa sổ đặc nền hồng) rồi chụp màn hình bằng GDI. Nhanh, nhưng **không** kiểm được alpha. | `python run-pet.py "<đường dẫn model3.json>" <tên>` |
| `run-pet-alpha.py` | Chạy pet ở chế độ thật (nền trong suốt) rồi đọc pixel **thẳng từ framebuffer** (mode `--snapshot`) → PNG kèm kênh alpha. **Đây là cách kiểm chứng đúng nhất.** | `python run-pet-alpha.py "<đường dẫn model3.json>" <tên>` |
| `test-pipe.py` | Mô phỏng launcher: ghi `pet-settings.json`, chạy pet, gửi lệnh qua named pipe `AlyaPetControl`, kiểm tra cửa sổ đổi kích thước/vị trí, rồi `quit`. | `python test-pipe.py` |
| `core-test-align.py` | Kiểm tra file `.moc3` trực tiếp với Cubism Core (ctypes): version, consistency, revive. Không cần Avalonia. | `python core-test-align.py "<đường dẫn .moc3>"` |

Tất cả script ghi log của pet vào `..\Live2DPet\AlyaPet.log`.

## Ghi chú quan trọng

- **Bộ đệm moc3 phải căn 64 byte** (`csmAlignofMoc = 64`). Nếu không, `csmHasMocConsistency`
  trả 0 và `csmReviveMocInPlace` trả NULL — trông giống hỏng file moc.
- **Callback log của Cubism Core không được ném exception.** Nếu callback ném
  `UnauthorizedAccessException`, exception sẽ xuyên ngược vào native code và làm
  `csmReviveMocInPlace` treo vĩnh viễn. Pet dùng `PetLog` (ghi file) để tránh điều này.
