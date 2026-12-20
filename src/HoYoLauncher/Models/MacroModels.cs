using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
namespace HoYoLauncherModsWinUI.Models;
public enum MacroActionKind
{
    KeyDown = 0,
    KeyUp = 1
}
public class MacroStep
{
    [JsonPropertyName("kind")]
    public MacroActionKind Kind { get; set; }
    [JsonPropertyName("vk")]
    public int VirtualKey { get; set; }
    [JsonPropertyName("delayMs")]
    public int DelayMs { get; set; }
}
public enum MacroStopMode
{
    AnyKey = 0,
    TriggerAgain = 1,
    RepeatCount = 2
}
public class MacroDefinition
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonPropertyName("name")]
    public string Name { get; set; } = "Macro mới";
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;
    [JsonPropertyName("triggerKeys")]
    public List<int> TriggerKeys { get; set; } = new();
    [JsonPropertyName("steps")]
    public List<MacroStep> Steps { get; set; } = new();
    [JsonPropertyName("stopMode")]
    public MacroStopMode StopMode { get; set; } = MacroStopMode.TriggerAgain;
    [JsonPropertyName("repeatCount")]
    public int RepeatCount { get; set; } = 5;
    [JsonPropertyName("jitterMinMs")]
    public int JitterMinMs { get; set; } = 10;
    [JsonPropertyName("jitterMaxMs")]
    public int JitterMaxMs { get; set; } = 30;
    [JsonPropertyName("restrictToGame")]
    public bool RestrictToGame { get; set; } = true;
    public MacroDefinition Clone()
    {
        var clone = new MacroDefinition
        {
            Id = Id,
            Name = Name,
            Enabled = Enabled,
            StopMode = StopMode,
            RepeatCount = RepeatCount,
            JitterMinMs = JitterMinMs,
            JitterMaxMs = JitterMaxMs,
            RestrictToGame = RestrictToGame
        };
        clone.TriggerKeys.AddRange(TriggerKeys);
        foreach (var s in Steps)
            clone.Steps.Add(new MacroStep { Kind = s.Kind, VirtualKey = s.VirtualKey, DelayMs = s.DelayMs });
        return clone;
    }
}
public enum MacroProEventKind
{
    KeyDown = 0,
    KeyUp = 1,
    MouseMove = 2,
    MouseButtonDown = 3,
    MouseButtonUp = 4,
    MouseWheel = 5
}
public enum MacroMouseButton
{
    Left = 0,
    Right = 1,
    Middle = 2,
    X1 = 3,
    X2 = 4
}
public class MacroProStep
{
    [JsonPropertyName("kind")]
    public MacroProEventKind Kind { get; set; }
    [JsonPropertyName("vk")]
    public int VirtualKey { get; set; }
    [JsonPropertyName("button")]
    public MacroMouseButton Button { get; set; }
    [JsonPropertyName("dx")]
    public int Dx { get; set; }
    [JsonPropertyName("dy")]
    public int Dy { get; set; }
    [JsonPropertyName("wheel")]
    public int WheelDelta { get; set; }
    [JsonPropertyName("delayMs")]
    public int DelayMs { get; set; }
}
public class MacroProDefinition
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonPropertyName("name")]
    public string Name { get; set; } = "Macro Pro mới";
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;
    [JsonPropertyName("triggerKeys")]
    public List<int> TriggerKeys { get; set; } = new();
    [JsonPropertyName("steps")]
    public List<MacroProStep> Steps { get; set; } = new();
    [JsonPropertyName("stopMode")]
    public MacroStopMode StopMode { get; set; } = MacroStopMode.TriggerAgain;
    [JsonPropertyName("repeatCount")]
    public int RepeatCount { get; set; } = 5;
    [JsonPropertyName("jitterMinMs")]
    public int JitterMinMs { get; set; } = 10;
    [JsonPropertyName("jitterMaxMs")]
    public int JitterMaxMs { get; set; } = 30;
    [JsonPropertyName("restrictToGame")]
    public bool RestrictToGame { get; set; } = true;
    public MacroProDefinition Clone()
    {
        var clone = new MacroProDefinition
        {
            Id = Id,
            Name = Name,
            Enabled = Enabled,
            StopMode = StopMode,
            RepeatCount = RepeatCount,
            JitterMinMs = JitterMinMs,
            JitterMaxMs = JitterMaxMs,
            RestrictToGame = RestrictToGame
        };
        clone.TriggerKeys.AddRange(TriggerKeys);
        foreach (var s in Steps)
        {
            clone.Steps.Add(new MacroProStep
            {
                Kind = s.Kind,
                VirtualKey = s.VirtualKey,
                Button = s.Button,
                Dx = s.Dx,
                Dy = s.Dy,
                WheelDelta = s.WheelDelta,
                DelayMs = s.DelayMs
            });
        }
        return clone;
    }
}
