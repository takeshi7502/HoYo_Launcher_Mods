using System;
using System.IO;

namespace AlyaPet;

/// <summary>
/// Cấu hình pet. Các giá trị có thể đổi lúc chạy qua named pipe từ launcher;
/// launcher gọi lệnh ngay sau khi Start() và mỗi lần người dùng chỉnh slider.
/// </summary>
public static class PetSettings
{
    public const int WindowWidth = 420;      // DIP, dùng làm tỉ lệ khung hình
    public const int WindowHeight = 640;
    public const float MouseRange = 30f;     // Param_M_X/Y chạy -30..30
    public const bool InvertMouseX = false;
    public const bool InvertMouseY = false;
    public const float Response = 12f;
    public const float Zoom = 1.0f;
    public const float BottomMargin = 0.0f;
    public const string PipeName = "AlyaPetControl";

    // Do launcher điều khiển
    public static int Fps = 60;      // WGL ve ~1 ms/khung nen 60 FPS van nhe
    public static int ScalePercent = 30;
    public static int PositionXPercent = 100;
    public static int PositionYPercent = 95;
    public static bool ClickThrough = true;
    public static bool MouseFollowEnabled = true;
    public static bool KeyReactionEnabled = true;
    public static bool SwayEnabled = true;
    // Phai khop mac dinh cua Live2DBotModels.PerformanceMode (false = 60 FPS).
    // Truoc day de true -> --selftest in ra "fps=60 perf=True" mau thuan, de hieu nham.
    public static bool PerformanceMode = false;

    // Đường dẫn model (do launcher truyền qua đối số dòng lệnh)
    public static string ModelDirectory = "Alya";
    public static string ModelName = "Alya";

    public static int ClampPercent(int v) => v < 0 ? 0 : v > 100 ? 100 : v;

    /// <summary>
    /// Đọc pet-settings.json do launcher ghi cạnh file exe trước khi bật pet.
    /// Thiếu file thì giữ nguyên mặc định.
    /// </summary>
    public static void LoadFromFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            int Int(string key, int fallback) =>
                root.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number
                    ? v.GetInt32() : fallback;
            bool Bool(string key, bool fallback)
            {
                if (root.TryGetProperty(key, out var bv))
                {
                    if (bv.ValueKind == System.Text.Json.JsonValueKind.True) return true;
                    if (bv.ValueKind == System.Text.Json.JsonValueKind.False) return false;
                }
                return fallback;
            }

            Fps = Math.Clamp(Int("fps", Fps), 10, 240);
            ScalePercent = ClampPercent(Int("scalePercent", ScalePercent));
            PositionXPercent = ClampPercent(Int("positionXPercent", PositionXPercent));
            PositionYPercent = ClampPercent(Int("positionYPercent", PositionYPercent));
            ClickThrough = Bool("clickThrough", ClickThrough);
            MouseFollowEnabled = Bool("mouseFollowEnabled", MouseFollowEnabled);
            KeyReactionEnabled = Bool("keyReactionEnabled", KeyReactionEnabled);
            SwayEnabled = Bool("swayEnabled", SwayEnabled);
            PerformanceMode = Bool("performanceMode", PerformanceMode);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("pet-settings.json loi: " + ex.Message);
        }
    }
}
