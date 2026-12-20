using System;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
namespace HoYoLauncherModsWinUI.Services;
public sealed class WindowsToastService : IDisposable
{
    private bool _registered;
    public void Initialize()
    {
        try
        {
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch
        {
            _registered = false;
        }
    }
    public void Show(string title, string message)
    {
        if (!_registered) return;
        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch
        {
        }
    }
    public void Dispose()
    {
        try
        {
            if (_registered) AppNotificationManager.Default.Unregister();
        }
        catch {   }
    }
}
