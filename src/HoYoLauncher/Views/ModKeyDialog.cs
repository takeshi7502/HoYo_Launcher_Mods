using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Views;
public sealed class ModKeyDialog : ContentDialog
{
    private sealed class KeyRow
    {
        public ModKeyEntry Entry { get; }
        public ComboBox Combo { get; } = new();
        public Button CaptureButton { get; } = new();
        public KeyRow(ModKeyEntry entry) => Entry = entry;
    }
    private readonly List<KeyRow> _rows = new();
    private readonly GlobalKeyboardHookService _hook;
    private readonly CheckBox _includeDuplicatesBox = new();
    private KeyRow? _captureRow;
    public ModKeyDialog(string modName, ModKeyScanResult scan, GlobalKeyboardHookService hook)
    {
        _hook = hook;
        Title = Loc.Tf("⌨️ Key của mod: {0}", modName);
        if (scan.Keys.Count == 0)
        {
            Content = new TextBlock
            {
                Text = Loc.T("Không tìm thấy phím tắt (key) nào trong các file .ini của mod này.\n\n") +
                       "Một số mod không dùng key bấm nhanh — không cần cài đặt gì thêm.",
                Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420
            };
            CloseButtonText = Loc.T("Đóng");
            return;
        }
        PrimaryButtonText = Loc.T("💾 Lưu thay đổi");
        CloseButtonText = Loc.T("Đóng");
        DefaultButton = ContentDialogButton.Primary;
        var list = new StackPanel { Spacing = 10 };
        foreach (var key in scan.Keys)
            list.Children.Add(BuildRow(key));
        var scroll = new ScrollViewer
        {
            Content = list,
            MaxHeight = 440,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 4, 8, 4)
        };
        _includeDuplicatesBox.Content = Loc.T("Áp dụng cho cả các file/section khác có cùng tên section & key cũ");
        _includeDuplicatesBox.IsChecked = true;
        ToolTipService.SetToolTip(_includeDuplicatesBox,
            "Nhiều mod khai báo cùng một phím ở nhiều file ini — bật để launcher sửa đồng loạt tất cả.");
        var hint = new TextBlock
        {
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush"),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("💡 Bấm 🎯 rồi nhấn phím muốn dùng, hoặc chọn/gõ trực tiếp (vd: VK_F1). ") +
                   "Nếu mod yêu cầu modifier, thêm đuôi sau tên phím (vd: \"VK_F1 shift\", \"VK_F1 no_modifiers\")."
        };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(scroll);
        panel.Children.Add(_includeDuplicatesBox);
        panel.Children.Add(hint);
        Content = panel;
        _hook.KeyEvent += OnHookKeyEvent;
        Closed += (_, _) => { EndCapture(); _hook.KeyEvent -= OnHookKeyEvent; };
    }
    private FrameworkElement BuildRow(ModKeyEntry entry)
    {
        var row = new KeyRow(entry);
        _rows.Add(row);
        var sectionText = new TextBlock { TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        sectionText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = "🔑 " + (string.IsNullOrEmpty(entry.Section) ? Loc.T("(không có section)") : entry.Section),
            FontWeight = FontWeights.SemiBold,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextPrimaryBrush")
        });
        sectionText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = Loc.Tf("   ·   {0} (dòng {1})", entry.FileName, entry.LineIndex + 1),
            FontSize = 11,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush")
        });
        var currentValue = new TextBlock
        {
            Text = Loc.T("Key gốc: ") + entry.RawValue,
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["AppAccentBrush"]
        };
        var descText = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 3,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush")
        };
        descText.Text = string.IsNullOrEmpty(entry.Description)
            ? "📘 Không tìm thấy mô tả cho phím này trong readme của mod"
            : $"📘 {entry.DescriptionSource}: {entry.Description}";
        row.Combo.Width = 170;
        row.Combo.IsEditable = true;
        row.Combo.ItemsSource = ModKeyService.KeySuggestions;
        row.Combo.Text = entry.RawValue;
        row.Combo.Loaded += (_, _) => row.Combo.Text = entry.RawValue;
        ToolTipService.SetToolTip(row.Combo, "Chọn hoặc gõ tên phím theo chuẩn 3DMigoto");
        row.CaptureButton.Content = new TextBlock { Text = "🎯", FontSize = 13 };
        row.CaptureButton.Padding = new Thickness(6, 4, 6, 4);
        row.CaptureButton.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(row.CaptureButton, "Bấm vào đây rồi nhấn phím muốn dùng — launcher tự điền");
        row.CaptureButton.Click += (_, _) => BeginCapture(row);
        row.CaptureButton.KeyDown += (_, args) =>
        {
            if (_captureRow == row && args.Key == Windows.System.VirtualKey.Escape) args.Handled = true;
        };
        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(sectionText);
        left.Children.Add(currentValue);
        left.Children.Add(descText);
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Top
        };
        right.Children.Add(row.Combo);
        right.Children.Add(row.CaptureButton);
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
    private void BeginCapture(KeyRow row)
    {
        EndCapture();
        _captureRow = row;
        try { _hook.Start(); } catch {   }
        row.Combo.PlaceholderText = Loc.T("Bấm phím…");
        row.CaptureButton.Background = (Brush)Application.Current.Resources["AppAccentBrush"];
    }
    private void EndCapture()
    {
        if (_captureRow == null) return;
        _captureRow.Combo.PlaceholderText = "";
        _captureRow.CaptureButton.ClearValue(BackgroundProperty);
        _captureRow = null;
    }
    private void OnHookKeyEvent(GlobalKeyboardHookService.KeyEventArgs args)
    {
        if (_captureRow == null || !args.IsKeyDown || args.IsInjected) return;
        var vk = args.VirtualKey;
        if (vk == 0x1B) { EndCapture(); return; }
        if (ModKeyService.IsModifierOrMouseKey(vk)) return;
        var name = ModKeyService.VirtualKeyToIniName(vk);
        if (name == null) return;
        var row = _captureRow;
        EndCapture();
        row.Combo.Text = name;
    }
    public List<ModKeyEdit> Edits { get; private set; } = new();
    public List<string> Warnings { get; private set; } = new();
    public bool IncludeDuplicates => _includeDuplicatesBox.IsChecked == true;
    public void CollectEdits()
    {
        Edits = new List<ModKeyEdit>();
        Warnings = new List<string>();
        foreach (var row in _rows)
        {
            var newValue = row.Combo.Text?.Trim() ?? "";
            if (newValue.Equals(row.Entry.RawValue, StringComparison.OrdinalIgnoreCase)) continue;
            if (!ModKeyService.IsValidKeyValue(newValue))
            {
                Warnings.Add(Loc.Tf("Section \"{0}\": giá trị \"{1}\" không hợp lệ — bỏ qua.", row.Entry.Section, newValue));
                continue;
            }
            Edits.Add(new ModKeyEdit(row.Entry.IniFile, row.Entry.Section, row.Entry.RawValue, newValue));
        }
    }
}
