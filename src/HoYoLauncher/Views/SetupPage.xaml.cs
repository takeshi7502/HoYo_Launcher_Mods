using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;

namespace HoYoLauncherModsWinUI.Views;

public sealed partial class SetupPage : Page, ICachedPage
{
    public SetupViewModel Vm { get; private set; } = null!;

    public SetupPage()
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
        Vm = new SetupViewModel(
            App.Services.GetRequiredService<AppStateService>(),
            App.Services.GetRequiredService<PickerService>(),
            App.Services.GetRequiredService<SetupScanService>(),
            App.Services.GetRequiredService<FamilyPathService>(),
            App.Services.GetRequiredService<EffectsDataService>());

        Bindings.Update();
    }

    public void Deactivate()
    {
    }
}
