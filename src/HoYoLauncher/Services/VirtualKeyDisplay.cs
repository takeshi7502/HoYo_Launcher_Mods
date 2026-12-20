using VirtualKey = Windows.System.VirtualKey;
namespace HoYoLauncherModsWinUI.Services;
public static class VirtualKeyDisplay
{
    public static string Name(int vk)
    {
        var key = (VirtualKey)vk;
        return key switch
        {
            VirtualKey.Space => "Space",
            VirtualKey.Escape => "Esc",
            VirtualKey.Enter => "Enter",
            VirtualKey.Tab => "Tab",
            VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl => "Ctrl",
            VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu => "Alt",
            VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift => "Shift",
            VirtualKey.LeftWindows or VirtualKey.RightWindows => "Win",
            >= VirtualKey.Number0 and <= VirtualKey.Number9 => ((int)key - (int)VirtualKey.Number0).ToString(),
            >= VirtualKey.F1 and <= VirtualKey.F24 => "F" + ((int)key - (int)VirtualKey.F1 + 1),
            _ => key.ToString()
        };
    }
}
