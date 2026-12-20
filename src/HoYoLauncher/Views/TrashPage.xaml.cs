using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class TrashPage : Page, ICachedPage
{
    public TrashViewModel Vm { get; private set; } = null!;
    public TrashPage()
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
            Vm = new TrashViewModel(
                App.Services.GetRequiredService<AppStateService>(),
                App.Services.GetRequiredService<ModFileService>(),
                App.Services.GetRequiredService<ToastService>());
            Bindings.Update();
        }
        else
        {
            Vm.Attach();
            Vm.Refresh();
        }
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
    private async void DeleteForever_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TrashItemVm itemVm }) return;
        var previewGrid = new Grid();
        if (itemVm.DisplayImage is { } img)
        {
            previewGrid.Children.Add(new Image { Source = img, Stretch = Stretch.UniformToFill, Opacity = 0.7 });
        }
        else
        {
            previewGrid.Children.Add(new FontIcon
            {
                Glyph = "\uEB9F",
                FontSize = 32,
                Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextTertiaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        var cryBadge = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(255, 34, 38, 47)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 248, 113, 113)),
            BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -8, -8, 0),
            Child = new TextBlock
            {
                Text = "😢",
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        previewGrid.Children.Add(cryBadge);
        var previewBorder = new Border
        {
            Width = 96,
            Height = 96,
            CornerRadius = new CornerRadius(10),
            Background = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppCardBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
            Child = previewGrid
        };
        var nameBlock = new TextBlock
        {
            Text = itemVm.ModName,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextPrimaryBrush"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        var messageBlock = new TextBlock
        {
            Text = Loc.T("Xoá vĩnh viễn khỏi ổ đĩa — không thể hoàn tác, không còn thùng rác nào để lùi lại nữa."),
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0)
        };
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        panel.Children.Add(previewBorder);
        panel.Children.Add(nameBlock);
        panel.Children.Add(messageBlock);
        var confirmStyle = new Style(typeof(Button));
        confirmStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromArgb(255, 220, 53, 69))));
        confirmStyle.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Colors.White)));
        var dialog = new ContentDialog
        {
            Title = Loc.T("🗑️ Xoá vĩnh viễn?"),
            Content = panel,
            PrimaryButtonText = Loc.T("Xoá vĩnh viễn"),
            PrimaryButtonStyle = confirmStyle,
            CloseButtonText = Loc.T("Suy nghĩ lại 🤔"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
            Vm.DeleteForever(itemVm);
    }
    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TrashItemVm itemVm }) return;
        await Vm.RestoreAsync(itemVm);
    }
    private async void EmptyTrashButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = Loc.T("🧹 Dọn tất cả thùng rác?"),
            Content = Loc.Tf("Xoá vĩnh viễn toàn bộ {0} mục đang có trong thùng rác — không thể hoàn tác.", Vm.Items.Count),
            PrimaryButtonText = Loc.T("Xoá hết"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
            Vm.EmptyTrash();
    }
}
