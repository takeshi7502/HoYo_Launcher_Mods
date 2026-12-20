using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class ModFoldersPage : Page, ICachedPage
{
    public ModFoldersViewModel Vm { get; private set; } = null!;
    private readonly AppStateService _state = App.Services.GetRequiredService<AppStateService>();
    private Flyout? _colorFlyout;
    public ModFoldersPage()
    {
        InitializeComponent();
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Activate(e.Parameter);
    }
    public void Activate(object? parameter)
    {
        if (Vm is null)
        {
            Vm = new ModFoldersViewModel(
                App.Services.GetRequiredService<AppStateService>(),
                App.Services.GetRequiredService<ModFolderService>(),
                App.Services.GetRequiredService<ToastService>());
            Bindings.Update();
        }
        else
        {
            Vm.Attach();
            Vm.Refresh();
        }
        if (parameter is ValueTuple<string, string> nav &&
            nav.Item1 == "modfolders" && !string.IsNullOrWhiteSpace(nav.Item2))
        {
            FocusMod(nav.Item2);
        }
    }
    public void FocusMod(string modName)
    {
        if (Vm is null) return;
        var group = Vm.Groups.FirstOrDefault(g => g.Model.Mods.Any(en => en.ModName == modName));
        if (group == null) return;
        Vm.SelectedGroup = group;
        Bindings.Update();
        var entry = group.Entries.FirstOrDefault(en => en.ModName == modName);
        if (entry == null || EntriesList is null) return;
        void Scroll()
        {
            try
            {
                EntriesList.ScrollIntoView(entry, ScrollIntoViewAlignment.Leading);
                EntriesList.UpdateLayout();
            }
            catch
            {
            }
        }
        if (EntriesList.IsLoaded) Scroll();
        else EntriesList.Loaded += (_, _) => Scroll();
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Deactivate();
    }
    public void Deactivate()
    {
        Vm?.Detach();
    }
    private async void CreateGroupButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { PlaceholderText = Loc.T("Tên thư mục mod (ví dụ: Bộ trang phục dạ hội)...") };
        var dialog = new ContentDialog
        {
            Title = Loc.T("➕ Tạo thư mục mod"),
            Content = nameBox,
            PrimaryButtonText = Loc.T("Tạo"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            Vm.CreateGroup(nameBox.Text);
        }
    }
    private async void MergeEnabledButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Text = Loc.T("Tất cả mod đang bật"),
            PlaceholderText = Loc.T("Tên thư mục mới (ví dụ: Loadout Cuối Tuần)...")
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("Tạo thư mục mod MỚI chứa tất cả các mod hiện đang bật ở Nhân vật / Vũ khí / ") +
                   "Hiệu ứng / Chưa phân loại — sau này bấm \"✅ Bật cả nhóm\" ở thư mục đó là " +
                   "khôi phục đúng bộ mod này.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = ThemeService.GetBrush("AppTextSecondaryBrush")
        });
        panel.Children.Add(nameBox);
        var dialog = new ContentDialog
        {
            Title = Loc.T("📥 Gộp toàn bộ mod đang bật vào một thư mục"),
            Content = panel,
            PrimaryButtonText = Loc.T("Gộp"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            Vm.MergeEnabledModsIntoOneFolder(nameBox.Text);
            Bindings.Update();
        }
    }
    private async void RenameGroupButton_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedGroup == null) return;
        var nameBox = new TextBox { Text = Vm.SelectedGroup.Name, PlaceholderText = Loc.T("Tên thư mục mod...") };
        var dialog = new ContentDialog
        {
            Title = Loc.T("✏️ Đổi tên thư mục mod"),
            Content = nameBox,
            PrimaryButtonText = Loc.T("Lưu"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            Vm.RenameGroup(nameBox.Text);
        }
    }
    private void ChangeColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedGroup == null) return;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(4) };
        foreach (var hex in ModFoldersViewModel.ColorPalette)
        {
            var swatch = new Button
            {
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Tag = hex,
                Background = new SolidColorBrush(ModFolderVm.ParseColor(hex))
            };
            swatch.Click += ColorSwatch_Click;
            panel.Children.Add(swatch);
        }
        _colorFlyout = new Flyout { Content = panel };
        _colorFlyout.ShowAt(ChangeColorButton);
    }
    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex })
        {
            Vm.SetGroupColor(hex);
            Bindings.Update();
        }
        _colorFlyout?.Hide();
    }
    private void RemoveEntryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ModFolderEntryVm entryVm })
        {
            Vm.RemoveEntry(entryVm);
        }
    }
    private async void AddModsButton_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedGroup == null) return;
        var already = Vm.SelectedGroup.Model.Mods
            .Select(m => (m.Category, m.Entity, m.ModName))
            .ToHashSet();
        var list = new StackPanel { Spacing = 10 };
        void AddSection(string categoryKey, string categoryLabel, System.Collections.Generic.Dictionary<string, EntityGroup> group)
        {
            foreach (var (entityName, entityGroup) in group)
            {
                if (entityGroup.Mods.Count == 0) continue;
                var header = new TextBlock
                {
                    Text = $"{categoryLabel} — {entityName}",
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Margin = new Thickness(0, 6, 0, 2)
                };
                list.Children.Add(header);
                foreach (var mod in entityGroup.Mods)
                {
                    var key = (categoryKey, entityName, mod.Name);
                    var cb = new CheckBox
                    {
                        Content = mod.Name,
                        Tag = new ModFolderEntry { Category = categoryKey, Entity = entityName, ModName = mod.Name },
                        IsChecked = already.Contains(key),
                        IsEnabled = !already.Contains(key)
                    };
                    list.Children.Add(cb);
                }
            }
        }
        AddSection("characters", "Nhân vật", _state.Database.Characters);
        AddSection("weapons", "Vũ khí", _state.Database.Weapons);
        AddSection("effects", "Hiệu ứng", _state.Database.Effects);
        if (_state.Database.Unsorted.Count > 0)
        {
            list.Children.Add(new TextBlock { Text = Loc.T("Chưa phân loại"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
            foreach (var mod in _state.Database.Unsorted)
            {
                var key = ("unsorted", "", mod.Name);
                var cb = new CheckBox
                {
                    Content = mod.Name,
                    Tag = new ModFolderEntry { Category = "unsorted", Entity = "", ModName = mod.Name },
                    IsChecked = already.Contains(key),
                    IsEnabled = !already.Contains(key)
                };
                list.Children.Add(cb);
            }
        }
        var scroller = new ScrollViewer { Content = list, MaxHeight = 420 };
        var dialog = new ContentDialog
        {
            Title = Loc.T("➕ Thêm mod vào nhóm"),
            Content = scroller,
            PrimaryButtonText = Loc.T("Thêm mod đã chọn"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        foreach (var child in list.Children.OfType<CheckBox>())
        {
            if (child.IsChecked == true && child.Tag is ModFolderEntry entry)
            {
                Vm.AddEntryToSelectedGroup(entry);
            }
        }
    }
}
