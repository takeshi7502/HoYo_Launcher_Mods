using System.Text.Json;

namespace AutoSkipStoryV2Plugin;

/// <summary>Cấu hình lưu trong settings.json của riêng plugin.</summary>
internal sealed class V2Settings
{
    /// <summary>0 = file cũ (chưa có field này), 1 = schema thêm option/delay, 2 = đổi mặc định ClickMode.</summary>
    public int SettingsVersion { get; set; }

    /// <summary>Nhịp bấm hội thoại tối thiểu (ms). Cho phép xuống 50ms.</summary>
    public int IntervalMs { get; set; } = 500;

    /// <summary>Jitter âm/dương quanh nhịp bấm (ms).</summary>
    public int JitterMinMs { get; set; } = 10;
    public int JitterMaxMs { get; set; } = 30;

    /// <summary>Ngưỡng so khớp template (0.82 = 82%). Ảnh ngoài cốt truyện đo được ≤ 0.59.</summary>
    public double MatchThreshold { get; set; } = 0.82;

    /// <summary>0 = Ctrl+Alt+S, 1 = Ctrl+Alt+Shift+S, 2 = Ctrl+Alt+F12, 3 = tự đặt, 4 = tắt.</summary>
    public int HotkeyPreset { get; set; } = 0;

    /// <summary>Tổ hợp do người dùng gán (dùng khi HotkeyPreset = 3).</summary>
    public bool CustomCtrl { get; set; } = true;
    public bool CustomAlt { get; set; } = true;
    public bool CustomShift { get; set; }
    public int CustomMainVk { get; set; } = 0x53; // S

    /// <summary>0 = chọn dòng đầu tiên (mặc định BetterGI), 1 = dòng cuối cùng (hành vi cũ).</summary>
    public int OptionStrategy { get; set; }

    /// <summary>BetterGI beforeClickConfirmDelay — chờ thêm trước mỗi cú click (ms).</summary>
    public int BeforeClickDelayMs { get; set; }

    /// <summary>BetterGI afterChooseOptionSleepDelay — chờ thêm sau khi chọn đáp án (ms).</summary>
    public int AfterChooseDelayMs { get; set; }

    /// <summary>BetterGI autoWaitDialogueOptionVoice — chờ cố định sau khi vào cốt truyện (ms).</summary>
    public int VoiceWaitMs { get; set; }

    /// <summary>Không bấm khi chụp được frame gần như trống (màn hình loading/chuyển cảnh).</summary>
    public bool LoadingGuardEnabled { get; set; } = true;

    /// <summary>BetterGI autoPick: nhặt đồ bằng icon thay vì OCR tên vật phẩm.</summary>
    public bool AutoPickEnabled { get; set; }

    /// <summary>Phím nhặt đồ (VK). Mặc định F, cùng BetterGI pickKey.</summary>
    public int PickKeyVk { get; set; } = 0x46;

    /// <summary>
    /// 0 = SendInput chuột thật, mượn con trỏ rồi TRẢ VỀ chỗ cũ khi hết cốt truyện;
    /// 1 = SendInput chuột thật, để nguyên con trỏ ở chỗ vừa bấm;
    /// 2 = phím Space gửi vào cửa sổ game;
    /// 3 = PostMessage nền (mặc định) — gửi WM_ACTIVATE trước như BetterGI; nếu sau
    ///     10 nhịp khung hình không đổi thì tự chuyển sang 0.
    /// Thứ tự này trùng với thứ tự trong combo "Cách bấm".
    /// </summary>
    public int ClickMode { get; set; } = 3;

    public static V2Settings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new V2Settings { SettingsVersion = 2 };
            var s = JsonSerializer.Deserialize<V2Settings>(File.ReadAllText(path))
                    ?? new V2Settings { SettingsVersion = 2 };

            // File cũ chỉ có 0..3, trong đó 3 = "Tắt phím tắt". Schema mới đẩy
            // "Tắt" lên 4 để chèn preset "Tự đặt" ở vị trí 3.
            if (s.SettingsVersion == 0)
            {
                if (s.HotkeyPreset == 3) s.HotkeyPreset = 4;
                s.SettingsVersion = 1;
            }

            // v2: đổi nghĩa ClickMode cho khớp thứ tự combo. Số 0,1,2 tình cờ vẫn
            // giữ đúng ý cũ, riêng 0 thì từ "PostMessage" thành "chuột thật + trả
            // con trỏ" — đúng thứ cần, vì Genshin đọc vị trí con trỏ thật nên
            // PostMessage không bao giờ ăn. Chỉ cần đánh dấu schema mới.
            if (s.SettingsVersion < 2) s.SettingsVersion = 2;

            s.IntervalMs = Math.Clamp(s.IntervalMs, 50, 60_000);
            s.JitterMinMs = Math.Clamp(s.JitterMinMs, 0, 5_000);
            s.JitterMaxMs = Math.Clamp(s.JitterMaxMs, s.JitterMinMs, 5_000);
            s.MatchThreshold = Math.Clamp(s.MatchThreshold, 0.6, 0.99);
            s.HotkeyPreset = Math.Clamp(s.HotkeyPreset, 0, 4);
            s.OptionStrategy = Math.Clamp(s.OptionStrategy, 0, 1);
            s.BeforeClickDelayMs = Math.Clamp(s.BeforeClickDelayMs, 0, 2_000);
            s.AfterChooseDelayMs = Math.Clamp(s.AfterChooseDelayMs, 0, 5_000);
            s.VoiceWaitMs = Math.Clamp(s.VoiceWaitMs, 0, 5_000);
            s.PickKeyVk = Math.Clamp(s.PickKeyVk, 1, 254);
            s.ClickMode = Math.Clamp(s.ClickMode, 0, 3);
            if (s.CustomMainVk <= 0 || s.CustomMainVk > 255) s.CustomMainVk = 0x53;
            return s;
        }
        catch
        {
            return new V2Settings { SettingsVersion = 2 };
        }
    }

    public void Save(string path)
    {
        try
        {
            SettingsVersion = 2;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(this,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
