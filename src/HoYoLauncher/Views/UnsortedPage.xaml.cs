using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class UnsortedPage : Page, ICachedPage
{
    public UnsortedViewModel Vm { get; private set; } = null!;
    private readonly PickerService _picker = App.Services.GetRequiredService<PickerService>();
    public UnsortedPage()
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
            Vm = new UnsortedViewModel(
                App.Services.GetRequiredService<AppStateService>(),
                App.Services.GetRequiredService<JunctionService>(),
                App.Services.GetRequiredService<ModFileService>(),
                App.Services.GetRequiredService<ToastService>(),
                App.Services.GetRequiredService<ShellUtilityService>(),
                App.Services.GetRequiredService<ThumbnailService>(),
                App.Services.GetRequiredService<ModIndividualFixService>(),
                App.Services.GetRequiredService<ModFixerToolService>());
            Bindings.Update();
        }
        else
        {
            Vm.Attach();
            Vm.Refresh();
        }
        if (parameter is ValueTuple<string, string> nav &&
            nav.Item1 == "unsorted" && !string.IsNullOrWhiteSpace(nav.Item2))
        {
            FocusMod(nav.Item2);
        }
    }
    public void FocusMod(string modName)
    {
        if (ModList is null || Vm is null) return;
        var target = Vm.Mods.FirstOrDefault(m => m.Name == modName);
        if (target == null) return;
        void Scroll()
        {
            try
            {
                ModList.ScrollIntoView(target, ScrollIntoViewAlignment.Leading);
                ModList.UpdateLayout();
            }
            catch
            {
            }
        }
        if (ModList.IsLoaded) Scroll();
        else ModList.Loaded += (_, _) => Scroll();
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
    private async void AddModButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new ContentDialog
            {
                Title = Loc.T("➕ Thêm mod từ đâu?"),
                Content = new TextBlock
                {
                    Text = Loc.T("Chọn file nén (.zip, .rar, .7z...) để launcher tự giải nén, hoặc thư mục mod đã giải nén sẵn.\n") +
                           "💡 Chọn được NHIỀU file / NHIỀU thư mục cùng lúc (giữ Ctrl hoặc Shift).",
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = Loc.T("📦 File nén (.zip, .rar, .7z...)"),
                SecondaryButtonText = Loc.T("📁 Thư mục đã giải nén"),
                CloseButtonText = Loc.T("Hủy"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot
            };
            var fromArchive = await dialog.ShowAsync() switch
            {
                ContentDialogResult.Primary => (bool?)true,
                ContentDialogResult.Secondary => false,
                _ => null
            };
            if (fromArchive is null) return;
            if (fromArchive == true)
            {
                var archives = await _picker.PickFilesAsync(App.MainWindow, ArchiveExtractService.ArchiveExts);
                if (archives.Count == 0) return;
                var extractor = App.Services.GetRequiredService<ArchiveExtractService>();
                int added = 0;
                foreach (var archive in archives)
                {
                    try
                    {
                        var extract = await System.Threading.Tasks.Task.Run(() => extractor.Extract(archive));
                        try { await Vm.AddModAsync(extract.ContentRoot); added++; }
                        finally { ArchiveExtractService.DeleteContainer(extract.TempContainer); }
                    }
                    catch (Exception ex2)
                    {
                        Vm.StatusText = Loc.Tf("⚠️ Không thêm được {0}: {1}", System.IO.Path.GetFileName(archive), ex2.Message);
                    }
                }
                if (archives.Count > 1)
                    Vm.StatusText = added == archives.Count
                        ? Loc.Tf("✅ Đã thêm {0} mod.", added)
                        : Loc.Tf("⚠️ Đã thêm {0}/{1} mod (file lỗi đã được bỏ qua).", added, archives.Count);
            }
            else
            {
                var folder = await _picker.PickFolderAsync(App.MainWindow);
                if (string.IsNullOrEmpty(folder)) return;
                await Vm.AddModAsync(folder);
            }
        }
        catch (Exception ex) { Vm.StatusText = $"⚠️ {ex.Message}"; }
    }
    private void ModToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch ts && ts.Tag is ModItemVm modVm)
        {
            Vm.ToggleModCommand.Execute(modVm);
        }
    }
    private void ModPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: ModItemVm modVm })
            Vm.TogglePinModCommand.Execute(modVm);
    }
    private void ModOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: ModItemVm modVm })
            Vm.OpenModFolderCommand.Execute(modVm);
    }
    private async void ModShare_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ModItemVm modVm }) return;
        try
        {
            Vm.StatusText = Loc.Tf("Đang đóng gói \"{0}\" thành file zip...", modVm.Name);
            var package = await App.Services.GetRequiredService<ModShareService>()
                .PackageModAsync(modVm.Name, modVm.Folder);
            Vm.StatusText = Loc.Tf("Đã đóng gói \"{0}\" — kéo thẻ file sang ứng dụng muốn chia sẻ.", modVm.Name);
            var iconPath = ThumbnailService.DisplayPath(modVm.Model.Thumb, modVm.Model.Icon);
            new ShareModWindow(modVm.Name, iconPath, package).Activate();
        }
        catch (Exception ex)
        {
            Vm.StatusText = Loc.Tf("Lỗi đóng gói mod \"{0}\": {1}", modVm.Name, ex.Message);
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.Tf("⚠️ Không đóng gói được mod \"{0}\": {1}", modVm.Name, ex.Message), isError: true);
        }
    }
    private async void ModChangeIcon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ModItemVm modVm }) return;
        try
        {
            var path = await _picker.PickImageAsync(App.MainWindow);
            if (path != null) await Vm.ChangeModIconAsync(modVm, path);
        }
        catch (Exception ex) { Vm.StatusText = $"⚠️ {ex.Message}"; }
    }
    private async void ModDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ModItemVm modVm }) return;
        var dialog = new ContentDialog
        {
            Title = Loc.T("🗑️ Xoá mod?"),
            Content = Loc.Tf("Mod \"{0}\" sẽ bị tắt (nếu đang bật) và chuyển vào Thùng rác — không xoá vĩnh viễn ngay, có thể dọn hẳn sau trong tab Thùng rác.", modVm.Name),
            PrimaryButtonText = Loc.T("Xác nhận"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
            await Vm.DeleteModAsync(modVm);
    }
    private async void ModFix_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ModItemVm modVm }) return;
        var mode = await FixModeDialog.AskAsync(XamlRoot, modVm.Name);
        if (mode == FixMode.Normal) Vm.FixModCommand.Execute(modVm);
        else if (mode == FixMode.Deep) Vm.FixModDeepCommand.Execute(modVm);
    }
    private void ModRunFixerTool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: ModItemVm modVm })
            Vm.RunFixerToolCommand.Execute(modVm);
    }
    private async void ModKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ModItemVm modVm }) return;
        await ModManagementPage.ShowKeyDialogAsync(XamlRoot, modVm,
            App.Services.GetRequiredService<ModKeyService>(),
            App.Services.GetRequiredService<GlobalKeyboardHookService>(),
            Vm);
    }
    private async void ModRestore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ModItemVm modVm }) return;
        var dialog = new ContentDialog
        {
            Title = Loc.T("↩️ Khôi phục định dạng gốc?"),
            Content = Loc.Tf("Ghi đè lại đúng nội dung của \"{0}\" trước lần \"Sửa lỗi mod\" gần nhất. ", modVm.Name) +
                       "Mọi thay đổi trong file ini kể từ lúc đó sẽ mất.",
            PrimaryButtonText = Loc.T("Khôi phục"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
            await Vm.RestoreModOriginalCommand.ExecuteAsync(modVm);
    }
    private void ModContextFlyout_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout flyout) return;
        var subItem = flyout.Items.OfType<MenuFlyoutSubItem>().FirstOrDefault();
        if (subItem == null || subItem.Tag is not ModItemVm modVm) return;
        subItem.Items.Clear();
        if (Vm.ModFolders.Count == 0)
        {
            subItem.Items.Add(new MenuFlyoutItem { Text = Loc.T("(Chưa có thư mục mod nào)"), IsEnabled = false });
            return;
        }
        foreach (var folder in Vm.ModFolders)
        {
            var item = new MenuFlyoutItem { Text = folder.Name, Tag = (modVm, folder) };
            item.Click += AddToGroupItem_Click;
            subItem.Items.Add(item);
        }
    }
    private void AddToGroupItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: (ModItemVm modVm, ModFolder folder) })
            Vm.AddModToGroup(modVm, folder);
    }
}
