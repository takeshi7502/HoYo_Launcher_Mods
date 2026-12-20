using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.Services.Plugins;
using HoYoLauncherModsWinUI.ViewModels;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class PluginsPage : Page, ICachedPage
{
    public PluginsViewModel Vm { get; private set; } = null!;
    public PluginsPage()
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
        Vm = new PluginsViewModel(
            App.Services.GetRequiredService<PluginService>(),
            App.Services.GetRequiredService<ToastService>());
        RefreshUi();
    }
    public void Deactivate()
    {
    }
    private void RefreshUi()
    {
        PluginList.ItemsSource = Vm.Items;
        StatusBlock.Text = Vm.StatusText;
    }
    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = App.Services.GetRequiredService<PickerService>();
        var zipPath = await picker.PickFileAsync(App.MainWindow, ".zip");
        if (zipPath is null) return;
        BusyRing.IsActive = true;
        await Vm.ImportAsync(zipPath);
        BusyRing.IsActive = false;
        RefreshUi();
    }
    private async void PluginToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch { Tag: PluginItemVm itemVm } toggle) return;
        if (itemVm.HasError)
        {
            toggle.IsOn = false;
            return;
        }
        BusyRing.IsActive = true;
        await Vm.ToggleAsync(itemVm, toggle.IsOn);
        BusyRing.IsActive = false;
        StatusBlock.Text = Vm.StatusText;
        if (toggle.IsOn != itemVm.IsEnabled) toggle.IsOn = itemVm.IsEnabled;
    }
    private async void DeletePlugin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PluginItemVm itemVm }) return;
        var dialog = new ContentDialog
        {
            Title = Loc.T("🗑️ Xoá plugin?"),
            Content = Loc.Tf("Xoá hẳn plugin \"{0}\" khỏi ổ đĩa — không thể hoàn tác.", itemVm.Name),
            PrimaryButtonText = Loc.T("Xoá"),
            CloseButtonText = Loc.T("Huỷ"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        BusyRing.IsActive = true;
        await Vm.DeleteAsync(itemVm);
        BusyRing.IsActive = false;
        RefreshUi();
    }
}
