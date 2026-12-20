# Phông chữ & hiệu ứng chữ của launcher

## 1. Phông chữ

**Baloo 2** (SIL OFL 1.1) — béo, bo tròn, hỗ trợ đầy đủ tiếng Việt.

- Tệp: `System/Resources/Assets/Fonts/Baloo2.ttf` (686.468 byte, bản **variable**, trục `wght` 400–800)
- Khai báo: `ms-appx:///Assets/Fonts/Baloo2.ttf#Baloo 2` — khoá `LgFont` trong `System/Resources/Styles/LiquidGlass.xaml`
- Giấy phép: `Assets/Fonts/OFL.txt` (đi kèm, không sửa)
- Nguồn: `google/fonts` → `ofl/baloo2/Baloo2[wght].ttf`
- Phủ: 1601 glyph / 856 codepoint, có đủ Ă Đ Ơ Ư, 5 dấu thanh (U+1EA0–U+1EF9) và `₫`

### Vì sao phải chỉnh lại số liệu font

Bản gốc của Baloo 2 phục vụ cả Devanagari nên dòng rất cao và chữ rất nhỏ so với em:

| | Baloo 2 gốc | Sau khi chỉnh | Fredoka (bản cũ) |
|---|---|---|---|
| `unitsPerEm` | 1000 | **1163** | 1000 |
| cap height | 602 | **700** | 700 |
| ascent / descent (typo) | 1078 / −524 | **1120 / −300** | 974 / −236 |
| giãn dòng (ascent−descent)/upem | 1,602 | **1,221** | 1,210 |
| `USE_TYPO_METRICS` | không | **có** | — |

Không chỉnh thì chữ trong app nhỏ đi ~14% mà dòng lại cao thêm ~32% (đúng cái bẫy đã ghi ở
`Docs/FONT-CHART-VI.md` cũ): nhãn trong hàng có `Height` cố định bị cắt, chữ trông lệch cỡ.

Cách tái tạo (fontTools ≥ 4.5x):

```python
from fontTools.ttLib import TTFont
from fontTools.ttLib.scaleUpem import scale_upem
f = TTFont("Baloo2[wght].ttf")
scale_upem(f, 1163)                      # 1000 * 700/602 → cap 602 thành 700
h, o = f["hhea"], f["OS/2"]
h.ascent, h.descent, h.lineGap = 1120, -300, 0
o.sTypoAscender, o.sTypoDescender, o.sTypoLineGap = 1120, -300, 0
o.usWinAscent, o.usWinDescent = 1120, 300
o.fsSelection |= 1 << 7                  # USE_TYPO_METRICS
f.save("Baloo2.ttf")
```

`scale_upem` co giãn cả `glyf`, `gvar`, `HVAR` nên các weight 500–800 vẫn đúng, không bị lệch trục.

## 2. Hiệu ứng chữ "sticker"

`Controls/OutlineText.cs` — chữ **trắng + viền đen + bóng đổ cứng**, dựng bằng 10 lớp `TextBlock`
(1 bóng, 8 viền theo 8 hướng, 1 chữ trắng). WinUI không có thuộc tính stroke cho chữ nên đây là cách
duy nhất giữ được font nạp qua `ms-appx` (vẽ bằng Win2D sẽ phải đăng ký font riêng với DirectWrite).

Dùng qua style: `LgOutlineTitle` (21px Bold, viền 1,5) và `LgOutlineCard` (16px SemiBold, viền 1,2).
Màu: `Fill` = `LgInkBrush`, `OutlineBrush` = `LgTextOutlineBrush` (đen ở theme tối, trắng ở theme sáng);
bóng luôn đen.

Đang áp ở: nút "Bắt đầu game" (36px), 8 tiêu đề trang, 2 tiêu đề thẻ.

**Không** áp cho chữ nội dung 11–13px: viền 1px ở cỡ đó làm chữ nhoè, và mỗi chỗ là 10 `TextBlock`
(432 chỗ hiện có sẽ thành ~4.300 phần tử). Chữ nội dung giữ `TextBlock` + màu `LgInkBrush`
(theme tối là `#F3F5FF`, gần trắng).

> Lưu ý emoji: tiêu đề có emoji (🔄 🧩 🗑️ 🔒 🎨) vẫn vẽ đủ 10 lớp, mà glyph emoji là font màu nên
> `Foreground` không ăn — viền quanh emoji là 8 bản sao màu lệch 1,5px, nhìn hơi dày. Muốn sạch thì
> tách emoji ra `TextBlock` riêng cạnh `OutlineText` (đổi lại phải bỏ khoá i18n gộp chuỗi).

## 3. Đổi sang phông khác (checklist)

1. Font phải có **variable hoặc đủ weight**, kiểm tra phủ tiếng Việt: `cmap` có `Ă ă Đ đ Ơ ơ Ư ư`
   và U+1EA0–U+1EF9. Kiểm tra luôn `₫` (U+20AB) — Coiny và Fredoka **thiếu** ký hiệu này.
2. Chép vào `Assets/Fonts/<TenFont>.ttf`, thay `OFL.txt` theo font mới.
3. Sửa 2 chỗ: `Content Include` trong `HoYoLauncher.csproj` và khoá `LgFont` trong `LiquidGlass.xaml`.
4. **Fragment `#Family` phải là tên family mà DirectWrite nhận ra — KHÔNG phải nameID 1.**
   Font variable thường có **nameID 16** (typographic family) khác nameID 1, và DirectWrite
   ưu tiên nameID 16:

   | File | nameID 1 | nameID 16 | Fragment đúng |
   | --- | --- | --- | --- |
   | `Baloo2[wght].ttf` | `Baloo 2` | — | `#Baloo 2` |
   | `Nunito[wght].ttf` | `Nunito ExtraLight` | `Nunito` | `#Nunito` |
   | `Fredoka[wdth,wght].ttf` | `Fredoka Light` | `Fredoka` | `#Fredoka` |
   | `MPLUSRounded1c-ExtraBold.ttf` | `Rounded Mplus 1c ExtraBold` | `Rounded Mplus 1c` | `#Rounded Mplus 1c` |

   Bằng chứng trong chính dự án: bản XAML cũ dùng `Fredoka.ttf#Fredoka` trong khi nameID 1
   là `Fredoka Light` — nếu fragment phải khớp nameID 1 thì chữ đã rơi về Segoe UI.
5. Nếu số liệu dòng lệch lệch nhiều, chỉnh như mục 1 rồi mới build.
6. Build trong `System\`: `dotnet build Resources/HoYoLauncher.csproj -p:Platform=x64 -c Release -p:SkipShareDragHelper=true`.
7. Kiểm tra `bin/HoYoLauncher.pri` và `bin/Styles/LiquidGlass.xbf` có đúng tên file + đúng
   fragment family (UTF-16). Sai tên → app chạy nhưng chữ rơi về Segoe UI, không báo lỗi.
8. Deploy `robocopy /E` cả thư mục `bin`, rồi **xoá font cũ** còn sót (`/E` không xoá file thừa).

## 4. Tự đổi màu chữ theo nền phía sau (từng khối văn bản một)

Tính năng này **không** đổi font mà đổi màu chữ: mỗi khối văn bản tự đo độ sáng của
vùng nền đang nằm ngay dưới nó rồi chọn màu trắng hay đen. Vì đo trên **màn hình thật**
nên chạy được cả ở chế độ cửa sổ trong suốt (nền phía sau là desktop / cửa sổ khác).

Chi tiết cơ chế, cách bật và giới hạn: xem `README.md` §24. Tóm tắt:

| File | Vai trò |
| --- | --- |
| `Services/ScreenToneService.cs` | Chụp vùng client của cửa sổ (GDI `BitBlt`), tìm cụm sáng đông nhất = nền, loại cửa sổ khỏi ảnh chụp khi đang trong suốt. |
| `Services/InkFlipTracker.cs` | Quyết định đảo màu của một khối chữ: độ trễ chuyển + xác nhận 3 lần → chống nhấp nháy ở vùng nền chuyển tiếp. |
| `Services/WindowInkService.cs` | Duyệt cây XAML, tính vùng của từng khối chữ, giao màu. |
| `Controls/AutoContrast.cs` | Cơ chế cũ (đo trên **file ảnh** thẻ nhân vật) — `IsManaged()` để hai bên không giành nhau. |

Quy tắc màu: giữ nguyên **bậc** màu (chính / phụ / mờ / mờ nhất), chỉ đảo sáng↔tối.
Màu có ý nghĩa (accent, thành công, cảnh báo, lỗi) và màu riêng của nút "Bắt đầu Game"
được giữ nguyên.

Người dùng có thể khoá màu chữ trong **Cài đặt → Giao diện → Màu chữ**: *Tự động theo
nền* / *Luôn chữ sáng* / *Luôn chữ đậm* / *Theo theme*.

## 5. Đối chiếu phông "béo, bo tròn, tiếng Việt đầy đủ"

Đã tải về và kiểm bằng `fontTools` (đọc `cmap` + `fvar` + `OS/2` + `name`) 30 font Google
Fonts. Kết quả: **chỉ một số font thoả cả ba điều kiện** (béo, bo tròn, tiếng Việt đủ).

| Font | File | Phủ tiếng Việt | Weight | Nét chữ/cap | Fragment | Kết luận |
| --- | --- | --- | --- | --- | --- | --- |
| **Baloo 2** (đang dùng) | `Baloo2[wght].ttf` | **Đủ** (856 cp, 0 thiếu) | variable 400–800 | 0,280 | `#Baloo 2` | ✅ Chọn rồi |
| **Rowdies Bold** | `Rowdies-Bold.ttf` | **Đủ** (595 cp, 0 thiếu) | tĩnh, 1 weight | bo tròn nhất (1,06) | `#Rowdies` | ✅ Dự phòng "béo nhất" |
| **Nunito** | `Nunito[wght].ttf` | **Đủ** (938 cp, 0 thiếu) | variable 200–1000 | 0,254 | `#Nunito` | ✅ Dự phòng "bo tròn" |
| M PLUS Rounded 1c | `MPLUSRounded1c-ExtraBold.ttf` | Đủ (8 201 cp) | tĩnh | 0,233 | `#Rounded Mplus 1c` | ⚠️ 3,5 MB + 8,5k glyph Nhật |
| M PLUS Rounded 1c | `MPLUSRounded1c-Black.ttf` | Đủ | tĩnh | 0,274 | `#Rounded Mplus 1c` | ⚠️ như trên |
| Coiny | `Coiny-Regular.ttf` | Đủ (684 cp) **thiếu `₫`** | tĩnh, 1 weight | 0,329 | `#Coiny` | ⚠️ thiếu ₫ |
| Paytone One | `PaytoneOne-Regular.ttf` | Đủ (593 cp) | tĩnh, 1 weight | 0,327 | `#Paytone One` | ✅ góc vuông hơn |
| Varela Round | `VarelaRound-Regular.ttf` | Đủ (746 cp) | tĩnh | 0,129 | `#Varela Round` | ⚠️ quá mảnh |
| **Fredoka** (font CŨ) | `Fredoka[wdth,wght].ttf` | ❌ **thiếu 89 cp** + thiếu `₫` | variable 300–700 | 0,262 | `#Fredoka` | ❌ **Không dùng** |
| Sniglet ExtraBold | `Sniglet-ExtraBold.ttf` | ❌ thiếu 89 cp | tĩnh | 0,340 | `#Sniglet` | ❌ |
| Bagel Fat One | `BagelFatOne-Regular.ttf` | ❌ thiếu 87 cp | tĩnh | 0,289 | `#Bagel Fat One` | ❌ |
| DynaPuff | `DynaPuff[wdth,wght].ttf` | ❌ thiếu 87 cp | variable | 0,306 | `#DynaPuff` | ❌ |
| Gabarito | `Gabarito[wght].ttf` | ❌ thiếu 85 cp | variable | 0,266 | `#Gabarito` | ❌ |
| Chango / Modak / Shrikhand / Sigmar One / Marcellus | — | ❌ thiếu 87–89 cp | tĩnh | — | — | ❌ |

> "Thiếu" = không có `Ă ă Đ đ Ơ ơ Ư ư` và **toàn bộ** dải U+1EA0–U+1EF8 (26 chữ
> tiếng Việt có dấu: ằ ắ ẳ ẵ ặ ầ ấ ẩ ẫ ậ ẹ ẻ ẽ ế ề ệ ỉ ĩ ị ọ ỏ õ ố ồ ộ ớ ờ ợ
> ụ ủ ũ ứ ừ ử ữ ự ỳ ỵ ỷ ỹ). Thiếu thì WinUI vẽ ô vuông trống (.notdef).
> Cột "Nét chữ/cap" = độ đậm nét so với chiều cao chữ hoa (càng lớn càng béo).

### 5.1 Phát hiện quan trọng: Fredoka KHÔNG phủ tiếng Việt

Font **Fredoka** (dùng trước Baloo 2) thiếu **89 codepoint** tiếng Việt — gồm cả
6 chữ `Ă Đ Ơ Ư` và toàn bộ dải dấu `U+1EA0–U+1EF8`, cộng thêm ký hiệu `₫`. Nghĩa là mọi
câu tiếng Việt có `Đ`/`Ư`/`Ơ`/`Ă` hay dấu kiểu `ệ ộ ữ ầ` trong launcher đều hiện **ô vuông
trống**. Việc đổi sang **Baloo 2** đã sửa luôn lỗi này (Baloo 2 phủ đủ 856 codepoint).

Vì vậy khi đổi font về sau, **luôn kiểm phủ tiếng Việt** — nhiều font "bo tròn, béo"
nổi tiếng lại thiếu dấu tiếng Việt (xem checklist mục 3).

### 5.2 Nếu muốn đổi sang font khác — công thức chỉnh số liệu dòng

Baseline = bản Baloo 2 đang dùng (upem 1163, cap 700, typo 1120/−300, dòng 1,221 em):

| | Rowdies Bold | Nunito (var) | M PLUS ExtraBold | Baloo 2 (gốc) |
| --- | --- | --- | --- | --- |
| unitsPerEm | 1000 | 1000 | 1000 | 1000 |
| sCapHeight | 708 | 705 | không có (H yMax 730) | 602 |
| typo asc/desc/gap | 997 / −245 / 0 | 1011 / −353 / 0 | 860 / −140 / 90 | 1078 / −524 / 0 |
| hhea asc/desc/gap | 997 / −245 / 0 | 1011 / −353 / 0 | 1075 / −320 / 90 | 1078 / −524 / 0 |
| usWinAsc/Desc | 1250 / 700 | 1077 / 300 | 1075 / 320 | 1050 / 524 |
| USE_TYPO_METRICS | có | có | **không** | có |
| dòng (asc−desc)/upem | 1,242 em | 1,364 em | 1,395 em | 1,602 em |

Công thức chỉnh (cùng công thức với mục 1, đã tái tạo đúng số của Baloo 2):

* **Rowdies Bold**: `scale_upem(989)` → typo/hhea `953 / −255 / 0`, win `953/255`,
  bật `USE_TYPO_METRICS` → cap 700, dòng 1,221 em.
* **Nunito**: `scale_upem(993)` → `956 / −256 / 0`, win `956/256` → cap 700, dòng 1,221 em.
* **M PLUS ExtraBold**: `scale_upem(959)` → `924 / −247 / 0`, win `924/247`, **phải bật
  `USE_TYPO_METRICS`** (font gốc tắt) → cap 700, dòng 1,221 em.

Lưu ý riêng cho M PLUS Rounded 1c:

* Thư mục `ofl/mplusrounded1c/` trên `google/fonts` **không có `OFL.txt`** (404) → lấy
  giấy phép từ `coz-m/MPLUS_FONTS`.
* File nặng 3,5 MB và chứa ~8.500 glyph (kể cả kana Nhật) → nên **subset** lại còn Latin
  + tiếng Việt trước khi nạp vào app.
* Fragment phải là `#Rounded Mplus 1c` (nameID **16**), **không phải**
  `#Rounded Mplus 1c ExtraBold` — xem mục 3.


