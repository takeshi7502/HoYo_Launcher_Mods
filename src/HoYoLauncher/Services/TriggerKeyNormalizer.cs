using System.Collections.Generic;
using System.Linq;
namespace HoYoLauncherModsWinUI.Services;
public static class TriggerKeyNormalizer
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLShift = 0xA0;
    private const int VkRShift = 0xA1;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;
    public static int Normalize(int vk) => vk switch
    {
        VkLShift or VkRShift => VkShift,
        VkLControl or VkRControl => VkControl,
        VkLMenu or VkRMenu => VkMenu,
        _ => vk
    };
    public static List<int> NormalizeAll(IEnumerable<int> vks) =>
        vks.Select(Normalize).Distinct().ToList();
}
