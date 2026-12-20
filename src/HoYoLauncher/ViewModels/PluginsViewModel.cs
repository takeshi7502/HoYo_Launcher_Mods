using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using HoYoLauncherModsWinUI.Models.Plugins;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.Services.Plugins;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class PluginItemVm : ObservableObject
{
    public PluginInfo Model { get; }
    public PluginItemVm(PluginInfo model) => Model = model;
    public string Name => string.IsNullOrWhiteSpace(Model.Manifest.Name) ? Model.Manifest.Id : Model.Manifest.Name;
    public string Author => Model.Manifest.Author;
    public string Version => Model.Manifest.Version;
    public string Description => Model.Manifest.Description;
    public string FolderPath => Model.FolderPath;
    public bool HasError => Model.LoadError is not null;
    public string? ErrorText => Model.LoadError;
    [ObservableProperty] private bool isEnabled;
    public string StatusText => HasError ? Loc.T("Lỗi") : (Model.IsLoaded ? Loc.T("Đang chạy") : (Model.Enabled ? Loc.T("Đang bật") : Loc.T("Đã tắt")));
}
public partial class PluginsViewModel : ObservableObject
{
    private readonly PluginService _plugins;
    private readonly ToastService _toast;
    public ObservableCollection<PluginItemVm> Items { get; } = new();
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "";
    public bool HasItems => Items.Count > 0;
    public bool NoItems => !HasItems;
    public PluginsViewModel(PluginService plugins, ToastService toast)
    {
        _plugins = plugins;
        _toast = toast;
        Reload();
    }
    public void Reload()
    {
        Items.Clear();
        foreach (var info in _plugins.ScanInstalled().OrderBy(p => p.Manifest.Name))
            Items.Add(new PluginItemVm(info) { IsEnabled = info.Enabled });
        StatusText = Loc.Tf("{0}/{1} plugin đang bật", Items.Count(i => i.IsEnabled), Items.Count);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(NoItems));
    }
    public async Task ImportAsync(string zipPath)
    {
        IsBusy = true;
        try
        {
            var info = await _plugins.ImportFromZipAsync(zipPath);
            Reload();
            _toast.Show(Loc.Tf("Đã cài plugin \"{0}\".", info.Manifest.Name));
        }
        catch (Exception ex)
        {
            _toast.Show(Loc.Tf("Cài plugin thất bại: {0}", ex.Message), isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }
    public async Task ToggleAsync(PluginItemVm item, bool enable)
    {
        IsBusy = true;
        try
        {
            await _plugins.SetEnabledAsync(item.Model.Manifest.Id, enable);
            item.IsEnabled = item.Model.Enabled;
            OnPropertyChanged(nameof(item.StatusText));
            StatusText = Loc.Tf("{0}/{1} plugin đang bật", Items.Count(i => i.IsEnabled), Items.Count);
        }
        finally
        {
            IsBusy = false;
        }
    }
    public async Task DeleteAsync(PluginItemVm item)
    {
        IsBusy = true;
        try
        {
            await _plugins.DeleteAsync(item.Model.Manifest.Id);
            Reload();
            _toast.Show(Loc.Tf("Đã xoá plugin \"{0}\".", item.Name));
        }
        catch (Exception ex)
        {
            _toast.Show(Loc.Tf("Xoá plugin thất bại: {0}", ex.Message), isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
