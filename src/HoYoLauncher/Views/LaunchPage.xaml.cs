using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using Windows.Storage;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;

namespace HoYoLauncherModsWinUI.Views;

/// <summary>
/// Tab Khởi chạy — bản dựng lại theo ngôn ngữ "liquid glass".
/// Giữ nguyên toàn bộ nghiệp vụ của <see cref="LaunchViewModel"/>; chỉ phần trình bày
/// (hero, thẻ kính, vòng nhựa/xu, danh sách) là mới.
/// </summary>
public sealed partial class LaunchPage : Page, ICachedPage
{
    public LaunchViewModel Vm { get; private set; } = null!;
    private AppStateService _state = null!;

    public LaunchPage()
    {
        InitializeComponent();
        Unloaded += (_, _) => { _heroCurrentPath = null; };
    }

    // ═══════════════════════════════ VÒNG ĐỜI ═══════════════════════════════

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Activate(e.Parameter);
    }

    public void Activate(object? parameter)
    {
        if (Vm is null)
        {
            Vm = new LaunchViewModel(
                App.Services.GetRequiredService<AppStateService>(),
                App.Services.GetRequiredService<LaunchService>(),
                App.Services.GetRequiredService<Services.Plugins.PluginService>(),
                App.Services.GetRequiredService<WindowsToastService>(),
                App.Services.GetRequiredService<HoYoLabCheckInService>(),
                App.Services.GetRequiredService<RedeemCodeService>(),
                App.Services.GetRequiredService<HoYoLabNoteService>(),
                App.Services.GetRequiredService<HoYoLabBagService>());
            Vm.RequestHoYoLabLogin += ShowHoYoLabLoginWindow;
            Vm.NavigateToCharacterRequested += (category, name) =>
                (App.MainWindow as MainWindow)?.NavigateToEntity(category, name);
            Vm.RequestPostLaunchAction += minimizeToTray =>
            {
                if (minimizeToTray)
                {
                    var presenter = App.MainWindow.AppWindow?.Presenter as Microsoft.UI.Windowing.OverlappedPresenter;
                    presenter?.Minimize();
                }
                else
                {
                    Application.Current.Exit();
                }
            };
            Vm.RequestNavigateToSettings += () => (App.MainWindow as MainWindow)?.NavigateToSettings();
            _state = App.Services.GetRequiredService<AppStateService>();
            Bindings.Update();
        }
        else
        {
            Vm.Attach();
            Vm.RefreshOnActivate();
        }
        Vm.PropertyChanged -= OnVmPropertyChanged;
        Vm.PropertyChanged += OnVmPropertyChanged;
        ThemeService.ThemeChanged -= OnThemeChanged;
        ThemeService.ThemeChanged += OnThemeChanged;
        _state.DatabaseChanged -= OnStateDatabaseChanged;
        _state.DatabaseChanged += OnStateDatabaseChanged;

        StartRunningPoll();

        UpdateNoteRings();
        _heroFirstFrame = true;
        _heroCurrentPath = null;
        _heroImages.Clear();
        _heroIndex = -1;
        RefreshHeroImage();
    }

    private readonly List<string> _heroImages = new();
    private int _heroIndex = -1;
    private string? _heroCurrentPath;
    private DispatcherQueueTimer? _heroTimer;
    private bool _heroFirstFrame = true;

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Deactivate();
    }

    public void Deactivate()
    {
        ThemeService.ThemeChanged -= OnThemeChanged;
        if (Vm is not null) Vm.PropertyChanged -= OnVmPropertyChanged;
        StopRunningPoll();
        StopHeroTimer();
        if (_state is not null) _state.DatabaseChanged -= OnStateDatabaseChanged;
        Vm?.Detach();
    }

    private void OnThemeChanged()
    {
        Bindings.Update();
        UpdateNoteRings();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LaunchViewModel.HoYoLabNoteResinValueText)
            or nameof(LaunchViewModel.HoYoLabNoteCoinValueText)
            or nameof(LaunchViewModel.HoYoLabNoteVisible))
        {
            UpdateNoteRings();
        }
    }

    private void OnStateDatabaseChanged(object? sender, EventArgs e)
    {
        if (_state is null) return;
        RefreshHeroImage();
    }

    // ═══════════════════════════ ẢNH THẺ HERO ═══════════════════════════

    /// <summary>
    /// Nạp ảnh cho thẻ khởi chạy theo đúng thiết lập trong Cài đặt: ảnh tĩnh, hoặc
    /// phát lần lượt / ngẫu nhiên các ảnh trong "Thư mục ảnh của thẻ" với thời gian
    /// chuyển và hiệu ứng đã chọn. Tắt công tắc thì thẻ trở về dạng kính trong suốt.
    /// </summary>
    private void RefreshHeroImage()
    {
        if (_state is null) return;
        var settings = _state.Database.Settings;

        if (!settings.ShowHeroImage)
        {
            StopHeroTimer();
            SetHeroImage(null);
            return;
        }

        if (string.Equals(settings.HeroMode, "slideshow", StringComparison.OrdinalIgnoreCase))
        {
            var images = LoadHeroFolderImages(settings);
            if (images.Count > 0)
            {
                var listChanged = !images.SequenceEqual(_heroImages);
                if (listChanged)
                {
                    _heroImages.Clear();
                    _heroImages.AddRange(images);
                    PrepareHeroOrder(settings.HeroRandomOrder);
                }

                if (string.IsNullOrEmpty(_heroCurrentPath) || !_heroImages.Contains(_heroCurrentPath))
                    SetHeroImage(NextHeroImage());

                StartHeroTimer(settings);
                return;
            }
        }

        StopHeroTimer();
        _heroImages.Clear();
        SetHeroImage(ResolveHeroImagePath(settings));
    }

    private static List<string> LoadHeroFolderImages(LauncherSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.HeroFolder) || !Directory.Exists(s.HeroFolder))
            return new List<string>();
        return FolderScanService.FindAllImages(s.HeroFolder, topOnly: true)
            .Where(File.Exists)
            .ToList();
    }

    private void PrepareHeroOrder(bool random)
    {
        if (!random) return;
        for (var i = _heroImages.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (_heroImages[i], _heroImages[j]) = (_heroImages[j], _heroImages[i]);
        }
    }

    private string? NextHeroImage()
    {
        if (_heroImages.Count == 0) return null;
        _heroIndex++;
        if (_heroIndex >= _heroImages.Count) _heroIndex = 0;
        return _heroImages[_heroIndex];
    }

    private void StartHeroTimer(LauncherSettings s)
    {
        if (_heroImages.Count < 2) { StopHeroTimer(); return; }
        _heroTimer ??= DispatcherQueue.CreateTimer();
        var wanted = TimeSpan.FromSeconds(Math.Max(2, s.HeroIntervalSeconds));
        if (_heroTimer.IsRunning && _heroTimer.Interval == wanted) return;
        _heroTimer.Stop();
        _heroTimer.Interval = wanted;
        _heroTimer.IsRepeating = true;
        _heroTimer.Tick -= HeroTimer_Tick;
        _heroTimer.Tick += HeroTimer_Tick;
        _heroTimer.Start();
    }

    private void StopHeroTimer() => _heroTimer?.Stop();

    private void HeroTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var s = _state.Database.Settings;
        if (!s.ShowHeroImage || !string.Equals(s.HeroMode, "slideshow", StringComparison.OrdinalIgnoreCase))
        {
            StopHeroTimer();
            return;
        }
        var wanted = TimeSpan.FromSeconds(Math.Max(2, s.HeroIntervalSeconds));
        if (sender.Interval != wanted) sender.Interval = wanted;
        SetHeroImage(NextHeroImage());
    }

    private int _heroLoadToken;


    private void SetHeroImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            _heroLoadToken++;              // huỷ lần nạp đang chạy
            _heroCurrentPath = null;
            HeroCard.ImageSource = null;
            HideHeroPreviousImage();
            HeroCard.LensEnabled = true;   // không có ảnh thẻ → bật lại thấu kính
            return;
        }

        if (string.Equals(path, _heroCurrentPath, StringComparison.OrdinalIgnoreCase))
            return;

        _heroCurrentPath = path;
        HeroCard.LensEnabled = false;      // có ảnh thẻ → tắt thấu kính cho ảnh nguyên nét
        var animate = !_heroFirstFrame;
        _heroFirstFrame = false;
        _ = LoadHeroImageAsync(path, animate);
    }

    /// <summary>
    /// Giải mã ảnh XONG rồi mới gán vào thẻ và chạy hiệu ứng. Nếu gán BitmapImage
    /// trực tiếp thì khung hình mới chỉ hiện sau khi giải mã xong — thường muộn hơn
    /// thời lượng hiệu ứng, nên hiệu ứng bị "nuốt" và ảnh đổi như cắt ngang.
    /// </summary>
    private async Task LoadHeroImageAsync(string path, bool animate)
    {
        var token = ++_heroLoadToken;
        BitmapImage bmp;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
        }
        catch (Exception ex)
        {
            if (token != _heroLoadToken) return;
            DiagnosticsLog.Append("Ảnh thẻ (nạp)", path + "\n" + ex.GetType().Name + ": " + ex.Message);
            _heroCurrentPath = null;
            HeroCard.ImageSource = null;
            HideHeroPreviousImage();
            HeroCard.LensEnabled = true;
            return;
        }

        if (token != _heroLoadToken) return;   // đã có ảnh mới hơn

        // Giữ khung hình cũ ở lớp dưới để hiệu ứng có "nền" mà chuyển sang, thay vì
        // ảnh cũ biến mất tức thì rồi ảnh mới mờ dần trên khoảng trống.
        var previous = HeroCard.PreviousImageElement;
        var previousSource = HeroCard.ImageSource;
        if (animate && previous is not null && previousSource is not null)
        {
            previous.Source = previousSource;
            previous.Opacity = 1;
        }
        else
        {
            HideHeroPreviousImage();
        }

        HeroCard.ImageSource = bmp;
        // Ảnh mới đã lên thẻ → đo lại vùng nền dưới các khối chữ nằm trên ảnh.
        if (!animate) return;
        // Lỗi hiệu ứng chỉ ghi log — TUYỆT ĐỐI không xoá ảnh vừa nạp được, nếu không
        // thẻ sẽ trắng trơn sau mỗi lần chuyển ảnh.
        try
        {
            RunHeroTransition();
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Ảnh thẻ (hiệu ứng)", ex.GetType().Name + ": " + ex.Message);
            HideHeroPreviousImage();
            return;
        }

        // Hiệu ứng chạy xong thì bỏ lớp ảnh cũ (nhả bộ nhớ + để lần chuyển sau sạch sẽ).
        _ = HideHeroPreviousImageLaterAsync(token);
    }

    /// <summary>Xoá hẳn lớp ảnh cũ của thẻ.</summary>
    private void HideHeroPreviousImage()
    {
        var previous = HeroCard.PreviousImageElement;
        if (previous is null) return;
        previous.Opacity = 0;
        previous.Source = null;
    }

    /// <summary>
    /// Đợi hiệu ứng chạy hết rồi mới xoá lớp ảnh cũ. Nếu trong lúc đợi đã có ảnh mới
    /// hơn (token đổi) thì thôi — lớp đó đang được dùng cho lần chuyển kế tiếp.
    /// </summary>
    private async Task HideHeroPreviousImageLaterAsync(int token)
    {
        try
        {
            await Task.Delay(ImageTransitionHelper.DefaultDuration + TimeSpan.FromMilliseconds(150));
        }
        catch { return; }
        if (token != _heroLoadToken) return;
        HideHeroPreviousImage();
    }

    /// <summary>
    /// Hiệu ứng chuyển ảnh thẻ theo đúng lựa chọn "Hiệu ứng chuyển ảnh thẻ" trong
    /// Cài đặt. Chạy bằng Composition trên visual của chính phần tử ảnh trong
    /// template — Storyboard không trỏ được vào phần tử nằm trong ControlTemplate
    /// (GetTemplateChild) nên hiệu ứng cũ không có tác dụng.
    /// </summary>
    private void RunHeroTransition()
    {
        var incoming = HeroCard.ImageElement;
        if (incoming is null) return;

        var outgoing = HeroCard.PreviousImageElement;
        if (outgoing is not null && outgoing.Source is null) outgoing = null;

        var visual = ElementCompositionPreview.GetElementVisual(incoming);
        var compositor = visual.Compositor;
        var duration = ImageTransitionHelper.DefaultDuration;
        var ease = compositor.CreateCubicBezierEasingFunction(
            new System.Numerics.Vector2(0.2f, 0f), new System.Numerics.Vector2(0.2f, 1f));

        // "Translation" chỉ là property của CompositionPropertySet trên visual của
        // phần tử XAML: PHẢI bật cờ này trước khi chạm vào nó, nếu không sẽ ném
        // ArgumentException "The specified property was not found or cannot be
        // animated. Context: Translation" — và vì StopAnimation("Translation") nằm
        // trước cả switch nên MỌI hiệu ứng đều chết, kể cả "Làm mờ dần".
        ElementCompositionPreview.SetIsTranslationEnabled(incoming, true);
        ResetHeroVisual(visual);

        Microsoft.UI.Composition.Visual? outVisual = null;
        if (outgoing is not null)
        {
            outVisual = ElementCompositionPreview.GetElementVisual(outgoing);
            ElementCompositionPreview.SetIsTranslationEnabled(outgoing, true);
            ResetHeroVisual(outVisual);
        }

        var effect = ImageTransitionHelper.Normalize(_state.Database.Settings.HeroTransition);
        if (effect == ImageTransitionHelper.None) return;

        var width = (float)Math.Max(1, HeroCard.ActualWidth);
        var height = (float)Math.Max(1, HeroCard.ActualHeight);

        switch (effect)
        {
            case ImageTransitionHelper.Fade:
                Fade(visual, 0f, 1f);
                break;

            case ImageTransitionHelper.PushVertical:
                Slide(visual, new System.Numerics.Vector3(0f, height, 0f));
                if (outVisual is not null) Slide(outVisual, new System.Numerics.Vector3(0f, -height, 0f));
                break;

            case ImageTransitionHelper.PushHorizontal:
                Slide(visual, new System.Numerics.Vector3(width, 0f, 0f));
                if (outVisual is not null) Slide(outVisual, new System.Numerics.Vector3(-width, 0f, 0f));
                break;

            case ImageTransitionHelper.Perspective:
                Zoom(visual, 1.18f);
                Fade(visual, 0f, 1f);
                break;
        }

        // ── các mảnh animation dùng chung compositor/duration/ease ở trên ──
        void Fade(Microsoft.UI.Composition.Visual v, float from, float to)
        {
            var anim = compositor.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(0f, from);
            anim.InsertKeyFrame(1f, to, ease);
            anim.Duration = duration;
            v.StopAnimation("Opacity");
            v.Opacity = to;               // giá trị nền sau khi hiệu ứng kết thúc
            v.StartAnimation("Opacity", anim);
        }

        void Slide(Microsoft.UI.Composition.Visual v, System.Numerics.Vector3 from)
        {
            var anim = compositor.CreateVector3KeyFrameAnimation();
            anim.InsertKeyFrame(0f, from);
            anim.InsertKeyFrame(1f, System.Numerics.Vector3.Zero, ease);
            anim.Duration = duration;
            v.StopAnimation("Translation");
            v.Properties.InsertVector3("Translation", System.Numerics.Vector3.Zero);
            v.StartAnimation("Translation", anim);
        }

        void Zoom(Microsoft.UI.Composition.Visual v, float from)
        {
            var anim = compositor.CreateVector3KeyFrameAnimation();
            anim.InsertKeyFrame(0f, new System.Numerics.Vector3(from, from, 1f));
            anim.InsertKeyFrame(1f, System.Numerics.Vector3.One, ease);
            anim.Duration = duration;
            v.StopAnimation("Scale");
            v.Scale = System.Numerics.Vector3.One;
            v.StartAnimation("Scale", anim);
        }
    }

    /// <summary>Đưa visual của lớp ảnh về trạng thái gốc trước khi chạy hiệu ứng mới.</summary>
    private static void ResetHeroVisual(Microsoft.UI.Composition.Visual visual)
    {
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Translation");
        visual.StopAnimation("Scale");
        visual.Opacity = 1f;
        visual.Scale = System.Numerics.Vector3.One;
        visual.Properties.InsertVector3("Translation", System.Numerics.Vector3.Zero);
    }

    /// <summary>Ảnh riêng của thẻ → ảnh đầu trong thư mục → ảnh nền cửa sổ → ảnh nền đóng sẵn.</summary>
    private static string? ResolveHeroImagePath(LauncherSettings s)
    {
        // Thẻ khởi chạy chỉ nhận ẢNH (video đã bỏ khỏi tính năng này) — nếu cấu hình
        // cũ còn trỏ tới tệp video thì bỏ qua, không hiện gì cả.
        if (!string.IsNullOrWhiteSpace(s.HeroImage) && File.Exists(s.HeroImage)
            && !VideoMediaService.IsVideoPath(s.HeroImage)) return s.HeroImage;
        if (!string.IsNullOrWhiteSpace(s.HeroFolder) && Directory.Exists(s.HeroFolder))
        {
            var first = FolderScanService.FindAllImages(s.HeroFolder, topOnly: true).FirstOrDefault();
            if (first is not null) return first;
        }
        // Ảnh nền cửa sổ chỉ dùng được khi là ẢNH: nếu nền là video thì phát thêm
        // ở thẻ sẽ tốn gấp đôi CPU giải mã và nhìn thừa một bản trùng.
        if (!string.IsNullOrWhiteSpace(s.Background) && File.Exists(s.Background)
            && !VideoMediaService.IsVideoPath(s.Background)) return s.Background;
        // Không có ảnh nào dùng được → ảnh nền mặc định của bản phát hành, để thẻ
        // không trắng trơn và các lớp kính vẫn có "vật thể" phía sau mà làm mờ.
        // CỐ TÌNH dùng BackgroundOrNull (chỉ ẢNH JPG), không dùng video nền đóng
        // gói của cửa sổ: nếu thẻ cũng phát video sẽ tốn gấp đôi CPU giải mã và
        // nhìn thừa một bản trùng (xem DefaultAssets.FallbackBackgroundOrNull).
        return DefaultAssets.BackgroundOrNull;
    }

    // ═══════════════════════════ VÒNG NHỰA / XU ═══════════════════════════

    /// <summary>Đọc cặp "112/200" từ ViewModel rồi vẽ cung tiến trình.</summary>
    private void UpdateNoteRings()
    {
        ApplyRing(ResinRing, Vm?.HoYoLabNoteResinValueText, 200);
        ApplyRing(CoinRing, Vm?.HoYoLabNoteCoinValueText, 2400);
    }

    private static void ApplyRing(Controls.RingMeter? ring, string? text, double fallbackMax)
    {
        if (ring is null) return;
        if (string.IsNullOrWhiteSpace(text))
        {
            ring.Value = 0;
            return;
        }
        var parts = text.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || !double.TryParse(parts[0], out var value))
        {
            ring.Value = 0;
            return;
        }
        var max = parts.Length > 1 && double.TryParse(parts[1], out var parsedMax) && parsedMax > 0
            ? parsedMax
            : fallbackMax;
        ring.Maximum = max;
        ring.Value = value;
    }

    // ═══════════════════════════ POLL TRẠNG THÁI GAME ═══════════════════════════

    private DispatcherQueueTimer? _runningPollTimer;

    private void StartRunningPoll()
    {
        _runningPollTimer ??= DispatcherQueue.CreateTimer();
        _runningPollTimer.Interval = TimeSpan.FromSeconds(4);
        _runningPollTimer.IsRepeating = true;
        _runningPollTimer.Tick -= RunningPollTimer_Tick;
        _runningPollTimer.Tick += RunningPollTimer_Tick;
        _runningPollTimer.Start();
    }

    private void StopRunningPoll() => _runningPollTimer?.Stop();

    private void RunningPollTimer_Tick(DispatcherQueueTimer sender, object args) => Vm?.RefreshGameRunningState();

    // ═══════════════════════════ TƯƠNG TÁC ═══════════════════════════

    private void PinnedCharacter_Click(object sender, RoutedEventArgs e)
    {
        // Đọc mục từ Tag (như các thẻ mod) chứ không đọc DataContext: trong
        // ItemsRepeater, DataContext của phần tử mẫu không chắc là chính mục đó.
        if (sender is not Button { Tag: PinnedCharacterVm character })
            return;
        DiagnosticsLog.Append("PinnedCharacter_Click", character.Name);
        // Điều hướng TRƯỚC, cập nhật số liệu sau: nếu phần cập nhật lỗi thì vẫn
        // sang được tab Nhân vật.
        (App.MainWindow as MainWindow)?.GoToCharactersTab(character.Name);
        try
        {
            Vm.SelectPinnedCharacterCommand.Execute(character);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("PinnedCharacter_Click", ex);
        }
    }

    private async void SocialLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SocialLinkVm link })
        {
            await ShowSimpleDialogAsync("Lỗi icon mạng xã hội",
                "Không đọc được dữ liệu của icon mạng xã hội.");
            return;
        }
        if (!link.HasUrl)
        {
            await ShowSimpleDialogAsync("Chưa có đường liên kết",
                Loc.Tf("Icon \"{0}\" chưa được đặt URL. Bấm nút bánh răng cạnh nút Bắt đầu game để nhập link.", link.Tooltip));
            return;
        }
        var (success, error) = App.Services.GetRequiredService<ShellUtilityService>().OpenUrl(link.Url);
        if (!success)
        {
            await ShowSimpleDialogAsync(Loc.Tf("Không mở được \"{0}\"", link.Tooltip),
                $"URL: {link.Url}\n\n{error}");
        }
    }

    private async void CreateShortcut_Click(object sender, RoutedEventArgs e)
    {
        var exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            await ShowSimpleDialogAsync("Không tạo được lối tắt", "Không xác định được đường dẫn file .exe của launcher.");
            return;
        }
        var shell = App.Services.GetRequiredService<ShellUtilityService>();
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        var ok = shell.CreateDesktopShortcut(exePath, "HoYo Launcher Mods", iconPath);
        await ShowSimpleDialogAsync(
            ok ? "Đã tạo lối tắt" : "Không tạo được lối tắt",
            ok ? "Đã tạo lối tắt Launcher ra màn hình Desktop." : "Có lỗi xảy ra khi tạo lối tắt. Vui lòng thử lại.");
    }

    private async void OpenGameRoot_Click(object sender, RoutedEventArgs e)
    {
        var gameExe = Vm.IsGameLinked ? _state.Database.Settings.GameExe : null;
        var folder = string.IsNullOrWhiteSpace(gameExe) ? null : System.IO.Path.GetDirectoryName(gameExe);
        if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder))
        {
            await ShowSimpleDialogAsync("Chưa liên kết Game",
                "Chưa liên kết đường dẫn Game (hoặc thư mục không còn tồn tại). Vào Cài đặt để khai báo đường dẫn Game trước.");
            return;
        }
        App.Services.GetRequiredService<ShellUtilityService>().OpenFolder(folder);
    }

    private async void SocialSettings_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 8 };
        var fields = new Dictionary<string, TextBox>();
        foreach (var link in Vm.SocialLinks)
        {
            if (!link.Editable) continue;
            panel.Children.Add(new TextBlock
            {
                Text = link.Tooltip,
                Foreground = ThemeService.GetBrush("LgInkBrush"),
                FontSize = 12
            });
            var box = new TextBox { Text = link.Url, PlaceholderText = "https://...", Style = (Style)Application.Current.Resources["LgTextBox"] };
            fields[link.Key] = box;
            panel.Children.Add(box);
        }
        var scroll = new ScrollViewer { Content = panel, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var dialog = new ContentDialog
        {
            Title = "Thiết lập đường dẫn mạng xã hội",
            Content = scroll,
            PrimaryButtonText = "Lưu",
            CloseButtonText = "Huỷ",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        var values = new Dictionary<string, string>();
        foreach (var kv in fields) values[kv.Key] = kv.Value.Text ?? "";
        Vm.SaveSocialLinks(values);
    }

    private async Task ShowSimpleDialogAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "Đóng",
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private HoYoLabLoginWindow? _hoYoLabLoginWin;

    private void ShowHoYoLabLoginWindow()
    {
        if (_hoYoLabLoginWin is not null)
        {
            try { _hoYoLabLoginWin.Activate(); return; }
            catch { _hoYoLabLoginWin = null; }
        }
        try
        {
            var win = new HoYoLabLoginWindow(Vm.LoginWithCookieAsync);
            win.Closed += (_, _) => _hoYoLabLoginWin = null;
            _hoYoLabLoginWin = win;
            win.Activate();
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("Mở đăng nhập HoYoLAB", ex.Message);
            _ = ShowSimpleDialogAsync("Không mở được cửa sổ đăng nhập", ex.Message);
        }
    }

}
