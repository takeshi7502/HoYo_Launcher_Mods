using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class LaunchViewModel : ObservableObject
{
    private const double AvatarSize = 56;
    private const double SocialIconSize = 44;
    private const int RecentModsShown = 20;
    public static BitmapImage? CreateSizedBitmap(string path, double logicalWidth, double logicalHeight)
    {
        try
        {
            var bmp = new BitmapImage { DecodePixelType = DecodePixelType.Logical };
            if (logicalWidth > 0) bmp.DecodePixelWidth = (int)Math.Ceiling(logicalWidth);
            if (logicalHeight > 0) bmp.DecodePixelHeight = (int)Math.Ceiling(logicalHeight);
            // Nạp bằng stream (FileShare.ReadWrite) thay vì UriSource vì:
            // - path chứa '#'/'%' bị new Uri() cắt thành fragment → nạp hỏng, icon biến mất;
            // - file đang mở bởi tiến trình khác (thumb đang ghi lại, explorer xem ảnh)
            //   vẫn đọc được nhờ FileShare.ReadWrite.
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            bmp.SetSource(fs.AsRandomAccessStream());
            return bmp;
        }
        catch { return null; }
    }
    private readonly AppStateService _state;
    private readonly LaunchService _launch;
    private readonly Services.Plugins.PluginService _plugins;
    private readonly WindowsToastService _winToast;
    private readonly HoYoLabCheckInService _hoYoLab;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue? _queue;
    public ObservableCollection<PinnedCharacterVm> PinnedCharacters { get; } = new();
    public ObservableCollection<RecentModVm> RecentMods { get; } = new();
    /// <summary>RecentMods ghép cặp cho lưới 2 cột ở tab Hệ thống.</summary>
    public ObservableCollection<RecentModRowVm> RecentModRows { get; } = new();
    public bool NoRecentMods => RecentMods.Count == 0;
    public bool NoPinnedCharacters => PinnedCharacters.Count == 0;
    public bool HasRecentMods => RecentMods.Count > 0;
    public bool HasPinnedCharacters => PinnedCharacters.Count > 0;
    /// <summary>Số nhân vật đang ghim, hiện ở góc thẻ để thấy ngay còn bao nhiêu mục.</summary>
    public string PinnedCountText => PinnedCharacters.Count == 0 ? "" : $"{PinnedCharacters.Count} mục";
    public ObservableCollection<string> LogLines { get; } = new();
    private string? _statAvatarPath;
    private string? _statsPanelImagePath;
    [ObservableProperty] private int activeModCount;
    [ObservableProperty] private string activeModCountText = "0 / 0";
    /// <summary>Dung lượng TỔNG của thư mục Data Mods, hiện cạnh số mod ở thẻ Khởi chạy.</summary>
    [ObservableProperty] private string dataFolderSizeText = "📁 Data Mods · …";
    [ObservableProperty] private string activeModFolderText = Loc.T("Không có");
    [ObservableProperty] private string statActiveName = "Chưa chọn nhân vật";
    [ObservableProperty] private string lastChangedModText = Loc.T("Chưa có");
    [ObservableProperty] private string characterCountText = "0";
    [ObservableProperty] private string weaponCountText = "0";
    [ObservableProperty] private string effectCountText = "0";
    [ObservableProperty] private string pluginCountText = "0 / 0";
    [ObservableProperty] private bool isLaunching;
    private void ShowLaunchToast(string title, string message) => _winToast.Show(title, message);
    [ObservableProperty] private bool canLaunch = true;
    [ObservableProperty] private bool isGameRunning;
    private const string SupportUrl = "https://discord.gg/Xgvhrjj32y";
    public static readonly IReadOnlyList<(string Key, string IconKind, string IconValue, string Label, bool Editable)> SocialLinkDefinitions = new[]
    {
        ("tiktok", "path", SocialIconAssets.TikTok, "TikTok", true),
        ("teyvatmap", "glyph", SocialIconAssets.GlyphMapPin, "Bản đồ Teyvat", true),
        ("hoyolab", "glyph", SocialIconAssets.GlyphRobot, "HoYoLAB", true),
        ("facebook", "path", SocialIconAssets.Facebook, "Facebook", true),
        ("youtube", "path", SocialIconAssets.YouTube, "YouTube", true),
        ("home", "glyph", SocialIconAssets.GlyphHome, "Trang chủ", true),
        ("discord", "path", SocialIconAssets.Discord, "Discord", true),
        ("messenger", "path", SocialIconAssets.Messenger, "Messenger", true),
        ("support", "glyph", SocialIconAssets.GlyphHeadset, "Hỗ trợ", false),
    };
    public ObservableCollection<SocialLinkVm> SocialLinks { get; } = new();
    /// <summary>SocialLinks ghép cặp cho lưới 2 cột ở tab Hệ thống.</summary>
    public ObservableCollection<SocialLinkRowVm> SocialLinkRows { get; } = new();
    private void LoadSocialLinks(LauncherSettings s)
    {
        SocialLinks.Clear();
        foreach (var (key, iconKind, iconValue, label, editable) in SocialLinkDefinitions)
        {
            var url = key == "support" ? SupportUrl : (s.SocialLinks.TryGetValue(key, out var u) ? u : "");
            SocialLinks.Add(new SocialLinkVm(key, iconKind, iconValue, Loc.T(label), url, editable));
        }
        foreach (var s2 in SocialLinks) s2.IconSize = SocialIconSize;
        RebuildSocialLinkRows();
    }
    private void RebuildSocialLinkRows()
    {
        SocialLinkRows.Clear();
        for (var i = 0; i < SocialLinks.Count; i += 2)
            SocialLinkRows.Add(new SocialLinkRowVm(
                SocialLinks[i], i + 1 < SocialLinks.Count ? SocialLinks[i + 1] : null));
    }
    public void SaveSocialLinks(Dictionary<string, string> values)
    {
        var s = _state.Database.Settings;
        foreach (var (key, _, _, _, editable) in SocialLinkDefinitions)
        {
            if (!editable) continue;
            var url = values.TryGetValue(key, out var u) ? (u ?? "").Trim() : "";
            s.SocialLinks[key] = url;
            var item = SocialLinks.FirstOrDefault(x => x.Key == key);
            item?.UpdateUrl(url);
        }
        _state.SaveDatabase();
    }
    public ImageSource? StatsPanelImageSource
    {
        get
        {
            if (string.IsNullOrEmpty(_statsPanelImagePath) || !File.Exists(_statsPanelImagePath)) return null;
            return CreateSizedBitmap(_statsPanelImagePath, 400, 0);
        }
    }
    public bool HasStatsPanelImage => StatsPanelImageSource is not null;
    public string HeroStatusText => !IsGameLinked
        ? "● CHƯA LIÊN KẾT GAME — chọn đường dẫn GenshinImpact.exe trong Cài đặt"
        : IsGameRunning
            ? Loc.Tf("● GAME ĐANG CHẠY · MODS: {0} BẬT", ActiveModCountText)
            : Loc.Tf("● SẴN SÀNG — 3DMIGOTO LOADER OK · MODS: {0} BẬT", ActiveModCountText);
    public Brush HeroStatusBrush => !IsGameLinked
        ? new SolidColorBrush(Color.FromArgb(255, 251, 191, 36))
        : new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
    partial void OnIsGameRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(HeroStatusText));
        OnPropertyChanged(nameof(HeroStatusBrush));
        OnPropertyChanged(nameof(PlayButtonText));
        OnPropertyChanged(nameof(PlayButtonLabel));
        OnPropertyChanged(nameof(PlayButtonGlyph));
        OnPropertyChanged(nameof(GameStatusText));
        OnPropertyChanged(nameof(HeroCardBorderBrush));
        OnPropertyChanged(nameof(PlayButtonTextBrush));
        RefreshLogLines();
    }
    private static Brush RunningAccentBrush() => new SolidColorBrush(Color.FromArgb(255, 91, 141, 239));
    private Brush? CustomBorderBrush(string key)
    {
        var layout = _state.Database.Settings.UiLayout;
        if (layout.TryGetValue(key, out var l) && l is not null && l.IsCurrent &&
            !string.IsNullOrWhiteSpace(l.BorderColorHex))
            return new SolidColorBrush(ColorHexUtil.Parse(l.BorderColorHex));
        return null;
    }
    private Brush CardBorderBrush(string key, string defaultBrushKey) =>
        CustomBorderBrush(key) ?? ThemeService.GetBrush(defaultBrushKey);
    public Brush HeroCardBorderBrush =>
        CustomBorderBrush("hero")
        ?? (IsGameRunning ? RunningAccentBrush() : ThemeService.GetBrush("AppGlassBorderStrongBrush"));
    public Brush PinnedCardBorderBrush => CardBorderBrush("pinned", "AppGlassBorderBrush");
    public Brush SocialCardBorderBrush => CardBorderBrush("social", "AppGlassBorderBrush");
    public Brush RecentCardBorderBrush => CardBorderBrush("recent", "AppGlassBorderBrush");
    public Brush LogCardBorderBrush => CardBorderBrush("log", "AppGlassBorderBrush");
    public Brush ErrorsCardBorderBrush => CardBorderBrush("errors", "AppGlassBorderBrush");
    public Brush HoYoLabCardBorderBrush => CardBorderBrush("hoyolab", "AppGlassBorderBrush");
    public Brush RedeemCardBorderBrush => CardBorderBrush("redeem", "AppGlassBorderBrush");
    public Brush PaneCardBorderBrush => CardBorderBrush("pane", "AppGlassBorderBrush");
    public void RefreshCardBorders()
    {
        OnPropertyChanged(nameof(HeroCardBorderBrush));
        OnPropertyChanged(nameof(PinnedCardBorderBrush));
        OnPropertyChanged(nameof(SocialCardBorderBrush));
        OnPropertyChanged(nameof(RecentCardBorderBrush));
        OnPropertyChanged(nameof(LogCardBorderBrush));
        OnPropertyChanged(nameof(ErrorsCardBorderBrush));
        OnPropertyChanged(nameof(HoYoLabCardBorderBrush));
        OnPropertyChanged(nameof(RedeemCardBorderBrush));
        OnPropertyChanged(nameof(PaneCardBorderBrush));
    }
    public Brush PlayButtonTextBrush => IsGameRunning
        ? RunningAccentBrush()
        : new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
    partial void OnActiveModCountTextChanged(string value) => OnPropertyChanged(nameof(HeroStatusText));
    public string GameStatusText => IsGameRunning ? Loc.T("ĐANG CHẠY") : Loc.T("KHÔNG CHẠY");
    public bool IsGameLinked
    {
        get
        {
            var exe = _state.Database.Settings.GameExe;
            return !string.IsNullOrWhiteSpace(exe) && File.Exists(exe);
        }
    }
    public string PlayButtonText
    {
        get
        {
            if (IsLaunching) return Loc.T("⏳ Đang khởi chạy...");
            if (!IsGameLinked) return Loc.T("🗂 Chọn đường dẫn Game");
            if (IsGameRunning) return Loc.T("⛔ Kết thúc Game");
            return Loc.T("▶ Bắt đầu Game");
        }
    }
    /// <summary>
    /// Nhãn hiển thị trên nút "Bắt đầu game" — bỏ cụm emoji ở đầu chuỗi vì nút đã có
    /// icon vector riêng (PlayButtonGlyph) theo đúng bản thiết kế.
    /// Dùng vòng lặp bỏ ký tự không phải chữ/số thay vì TrimStart: emoji 🗂 nằm ngoài
    /// BMP nên không viết được dưới dạng ký tự char trong C#.
    /// </summary>
    public string PlayButtonLabel
    {
        get
        {
            var text = PlayButtonText;
            var i = 0;
            while (i < text.Length && !char.IsLetterOrDigit(text[i])) i++;
            return i >= text.Length ? text : text[i..];
        }
    }
    /// <summary>Segoe Fluent Icons: play / clock / folder / stop.</summary>
    public string PlayButtonGlyph
    {
        get
        {
            if (IsLaunching) return "\uE823";
            if (!IsGameLinked) return "\uE8B7";
            if (IsGameRunning) return "\uE71A";
            return "\uE768";
        }
    }
    partial void OnIsLaunchingChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayButtonText));
        OnPropertyChanged(nameof(PlayButtonLabel));
        OnPropertyChanged(nameof(PlayButtonGlyph));
    }
    private readonly EventHandler _onDatabaseChanged;
    private readonly HoYoLabNoteService _hoYoLabNote;
    private readonly HoYoLabBagService _hoYoLabBag;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _noteTimer;
    private int _noteBusy;
    public LaunchViewModel(AppStateService state, LaunchService launch, Services.Plugins.PluginService plugins,
        WindowsToastService winToast, HoYoLabCheckInService hoYoLab, RedeemCodeService redeem,
        HoYoLabNoteService hoYoLabNote, HoYoLabBagService hoYoLabBag)
    {
        _state = state;
        _launch = launch;
        _plugins = plugins;
        _winToast = winToast;
        _hoYoLab = hoYoLab;
        _redeem = redeem;
        _hoYoLabNote = hoYoLabNote;
        _hoYoLabBag = hoYoLabBag;
        _queue = App.MainWindow?.DispatcherQueue;
        _onDatabaseChanged = (_, _) => RebuildFromDatabase();
        Attach();
        RefreshRecentErrors();
        RebuildFromDatabase();
        _ = RefreshHoYoLabStatusFromApiAsync();
        RefreshRedeemSummary();
        _ = RefreshRedeemCodesIfStaleAsync();
        StartNoteTimer();
        _ = RefreshNoteFromApiAsync();
    }
    public void Detach()
    {
        _state.DatabaseChanged -= _onDatabaseChanged;
        RecentErrorLog.Changed -= OnRecentErrorsChanged;
        _noteTimer?.Stop();
    }
    /// <summary>Nghe lại sự kiện (dùng khi vào lại tab) — không nhân đôi đăng ký.</summary>
    public void Attach()
    {
        _state.DatabaseChanged -= _onDatabaseChanged;
        _state.DatabaseChanged += _onDatabaseChanged;
        RecentErrorLog.Changed -= OnRecentErrorsChanged;
        RecentErrorLog.Changed += OnRecentErrorsChanged;
        StartNoteTimer();
    }
    /// <summary>
    /// Làm mới dữ liệu khi vào lại tab. KHÔNG tạo lại ViewModel ⇒ các danh sách
    /// đang hiển thị không bị dựng lại ⇒ chuyển tab tức thì.
    /// </summary>
    public void RefreshOnActivate()
    {
        RefreshRecentErrors();
        RebuildFromDatabase();
        _ = RefreshHoYoLabStatusFromApiAsync();
        RefreshRedeemSummary();
        _ = RefreshRedeemCodesIfStaleAsync();
        _ = RefreshNoteFromApiAsync();
    }
    private void StartNoteTimer()
    {
        if (_noteTimer is not null || _queue is null) return;
        _noteTimer = _queue.CreateTimer();
        _noteTimer.Interval = TimeSpan.FromMinutes(10);
        _noteTimer.IsRepeating = true;
        _noteTimer.Tick += (_, _) => _ = RefreshNoteFromApiAsync();
        _noteTimer.Start();
    }
    public void RebuildFromDatabase()
    {
        var db = _state.Database;
        _statsPanelImagePath = db.Settings.StatsPanelImage;
        OnPropertyChanged(nameof(StatsPanelImageSource));
        OnPropertyChanged(nameof(HasStatsPanelImage));
        RefreshCardBorders();
        LoadSocialLinks(db.Settings);
        PinnedCharacters.Clear();
        var pinnedNames = db.Pinned.Characters;
        var list = pinnedNames.Where(n => db.Characters.ContainsKey(n)).ToList();
        if (list.Count == 0) list = db.Characters.Keys.Take(10).ToList();
        foreach (var name in list)
        {
            var info = db.Characters[name];
            var img = ThumbnailService.DisplayPath(info.Thumb, info.Icon);
            var hasEnabledMods = info.Mods.Any(m => m.Enabled);
            PinnedCharacters.Add(new PinnedCharacterVm(name, string.IsNullOrWhiteSpace(img) ? null : img, hasEnabledMods));
        }
        OnPropertyChanged(nameof(NoPinnedCharacters));
        OnPropertyChanged(nameof(HasPinnedCharacters));
        OnPropertyChanged(nameof(PinnedCountText));
        UpdateStats(list.Count > 0 ? list[0] : null);
        CanLaunch = !IsLaunching;
        OnPropertyChanged(nameof(IsGameLinked));
        OnPropertyChanged(nameof(PlayButtonText));
        OnPropertyChanged(nameof(HeroStatusText));
        OnPropertyChanged(nameof(HeroStatusBrush));
        OnPropertyChanged(nameof(PlayButtonTextBrush));
        RefreshGameRunningState();
        RefreshHoYoLabState();
        RefreshDataFolderSize();
    }

    private CancellationTokenSource? _dataSizeCts;
    private string? _dataSizePath;
    private DateTime _dataSizeMeasuredAt = DateTime.MinValue;
    private static readonly TimeSpan DataSizeCacheTtl = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Đếm dung lượng TOÀN BỘ thư mục Data Mods (mọi tệp, kể cả cache/ảnh).
    /// Chạy trên luồng nền — thư mục có thể có hàng chục nghìn tệp, quét trên
    /// UI thread sẽ làm đơ launcher. Kết quả được cache vài phút; đổi đường dẫn
    /// trong Cài đặt thì quét lại ngay.
    /// </summary>
    public void RefreshDataFolderSize()
    {
        var path = _state.Database.Settings.DataPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            DataFolderSizeText = "📁 Data Mods · —";
            _dataSizePath = null;
            return;
        }
        if (string.Equals(path, _dataSizePath, StringComparison.OrdinalIgnoreCase)
            && DateTime.UtcNow - _dataSizeMeasuredAt < DataSizeCacheTtl) return;

        _dataSizeCts?.Cancel();
        var cts = new CancellationTokenSource();
        _dataSizeCts = cts;
        DataFolderSizeText = "📁 Data Mods · …";
        _ = Task.Run(() =>
        {
            long bytes = 0;
            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = 0
                };
                foreach (var file in Directory.EnumerateFiles(path, "*", options))
                {
                    cts.Token.ThrowIfCancellationRequested();
                    try { bytes += new FileInfo(file).Length; }
                    catch { }
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                DiagnosticsLog.Append("DataModsSize", ex);
            }

            var text = $"📁 Data Mods · {FormatBytes(bytes)}";
            _queue?.TryEnqueue(() =>
            {
                if (cts.IsCancellationRequested) return;
                _dataSizePath = path;
                _dataSizeMeasuredAt = DateTime.UtcNow;
                DataFolderSizeText = text;
            });
        });
    }

    private static string FormatBytes(long bytes)
    {
        // Chỉ số PHẢI khớp số lần đã chia: 1 lần → KB, 2 → MB, 3 → GB.
        // Mảng trước đây bắt đầu ở "KB" nhưng lại tăng i NGAY SAU khi chia,
        // nên 31,6 GB bị ghi nhầm thành 31,6 TB.
        string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
        double value = bytes;
        var i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return $"{value:0.#} {units[i]}";
    }

    private static List<string> GetPinnedCharacterNames(LauncherDatabase db) => db.Pinned.Characters;
    private void UpdateStats(string? activeName)
    {
        var db = _state.Database;
        var (enabledCount, totalCount) = ComputeModCounts(db);
        ActiveModCount = enabledCount;
        ActiveModCountText = $"{enabledCount} / {totalCount}";
        ActiveModFolderText = ComputeActiveModFolderText(db);
        StatActiveName = activeName ?? "Chưa chọn nhân vật";
        _statAvatarPath = null;
        if (activeName != null && db.Characters.TryGetValue(activeName, out var info))
            _statAvatarPath = ThumbnailService.DisplayPath(info.Thumb, info.Icon);
        OnPropertyChanged(nameof(StatAvatarImageSource));
        OnPropertyChanged(nameof(HasStatAvatar));
        RecentMods.Clear();
        foreach (var r in db.RecentMods.Take(RecentModsShown))
            RecentMods.Add(new RecentModVm(r, ResolveModEnabled(db, r.Name)));
        RecentModRows.Clear();
        for (var i = 0; i < RecentMods.Count; i += 2)
            RecentModRows.Add(new RecentModRowVm(
                RecentMods[i], i + 1 < RecentMods.Count ? RecentMods[i + 1] : null));
        OnPropertyChanged(nameof(NoRecentMods));
        OnPropertyChanged(nameof(HasRecentMods));
        var lastMod = db.RecentMods.Count > 0 ? db.RecentMods[0].Name : null;
        LastChangedModText = string.IsNullOrWhiteSpace(lastMod)
            ? "Chưa có"
            : (lastMod.Length > 20 ? lastMod[..20] + "…" : lastMod);
        CharacterCountText = db.Characters.Count.ToString();
        WeaponCountText = db.Weapons.Count.ToString();
        EffectCountText = db.Effects.Count.ToString();
    }
    private static string ComputeActiveModFolderText(LauncherDatabase db)
    {
        var active = db.ModFolders
            .Where(f => f.Mods.Count > 0 && f.Mods.All(e => ModFolderService.Resolve(db, e)?.Enabled == true))
            .Select(f => f.Name)
            .ToList();
        return active.Count > 0 ? string.Join(", ", active) : Loc.T("Không có");
    }
    private static (int Enabled, int Total) ComputeModCounts(LauncherDatabase db)
    {
        int enabled = 0, total = 0;
        foreach (var g in db.Characters.Values) { enabled += g.Mods.Count(m => m.Enabled); total += g.Mods.Count; }
        foreach (var g in db.Weapons.Values) { enabled += g.Mods.Count(m => m.Enabled); total += g.Mods.Count; }
        foreach (var g in db.Effects.Values) { enabled += g.Mods.Count(m => m.Enabled); total += g.Mods.Count; }
        enabled += db.Unsorted.Count(m => m.Enabled);
        total += db.Unsorted.Count;
        return (enabled, total);
    }
    private static bool? ResolveModEnabled(LauncherDatabase db, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        foreach (var group in db.Characters.Values.Concat(db.Weapons.Values).Concat(db.Effects.Values))
            foreach (var mod in group.Mods)
                if (string.Equals(mod.Name, name, StringComparison.Ordinal)) return mod.Enabled;
        foreach (var mod in db.Unsorted)
            if (string.Equals(mod.Name, name, StringComparison.Ordinal)) return mod.Enabled;
        return null;
    }
    public ObservableCollection<LaunchErrorVm> RecentErrorList { get; } = new();
    public bool NoRecentErrors => RecentErrorList.Count == 0;
    public bool HasRecentErrors => RecentErrorList.Count > 0;
    private void RefreshRecentErrors()
    {
        RecentErrorList.Clear();
        foreach (var e in RecentErrorLog.Snapshot().Take(20))
            RecentErrorList.Add(new LaunchErrorVm(e.Time, e.Source, Loc.TDynamic(e.Message)));
        OnPropertyChanged(nameof(NoRecentErrors));
        OnPropertyChanged(nameof(HasRecentErrors));
    }
    private void OnRecentErrorsChanged()
    {
        if (_queue is not null) _queue.TryEnqueue(RefreshRecentErrors);
        else RefreshRecentErrors();
    }
    private void RefreshLogLines()
    {
        var s = _state.Database.Settings;
        var gameDir = string.IsNullOrWhiteSpace(s.GameExe) ? null : Path.GetDirectoryName(s.GameExe);
        var line1 = string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir)
            ? "[..] Chưa liên kết GenshinImpact.exe — vào Cài đặt để chọn đường dẫn"
            : $"[OK] d3dx.ini → target = {gameDir}";
        var line2 = Loc.Tf("[OK] Mod: {0} đang bật · Nhân vật: {1} · Vũ khí: {2}", ActiveModCountText, CharacterCountText, WeaponCountText);
        var line3 = Loc.Tf("[OK] Plugin: {0} đang bật · Nhân vật ghim: {1}", PluginCountText, PinnedCharacters.Count);
        var line4 = IsGameRunning
            ? "[OK] Game: ĐANG CHẠY — mod đang được nạp bởi 3DMigoto"
            : "[..] Game: chưa khởi động — bấm Bắt đầu Game";
        SetLogLine(0, line1);
        SetLogLine(1, line2);
        SetLogLine(2, line3);
        SetLogLine(3, line4);
    }
    private void SetLogLine(int index, string text)
    {
        while (LogLines.Count <= index) LogLines.Add("");
        if (!string.Equals(LogLines[index], text, StringComparison.Ordinal))
            LogLines[index] = text;
    }
    [RelayCommand]
    private void SelectPinnedCharacter(PinnedCharacterVm? character)
    {
        if (character == null) return;
        UpdateStats(character.Name);
        NavigateToCharacterRequested?.Invoke("characters", character.Name);
    }    public event Action<string, string>? NavigateToCharacterRequested;
    public event Action? RequestNavigateToSettings;
    public ImageSource? StatAvatarImageSource
    {
        get
        {
            if (string.IsNullOrEmpty(_statAvatarPath) || !File.Exists(_statAvatarPath)) return null;
            return CreateSizedBitmap(_statAvatarPath, 160, 160);
        }
    }
    public bool HasStatAvatar => StatAvatarImageSource is not null;
    [RelayCommand]
    private async Task PlayButtonPressedAsync()
    {
        if (IsLaunching) return;
        if (!IsGameLinked)
        {
            RequestNavigateToSettings?.Invoke();
            return;
        }
        if (IsGameRunning)
        {
            ShowLaunchToast(Loc.T("⛔ Đang đóng game"), Loc.T("Đang gửi yêu cầu đóng game..."));
            var closed = _launch.CloseGame(_state.Database.Settings);
            if (!closed)
                RecentErrorLog.Add("Đóng game", "Không gửi được yêu cầu đóng game (có thể đã tự thoát trước đó).");
            ShowLaunchToast(
                closed ? "✅ Đã gửi yêu cầu đóng game" : "⚠️ Không đóng được game",
                closed ? "Game sẽ tự lưu tiến trình rồi thoát." : "Không thể đóng game (có thể đã tự thoát trước đó).");
            RefreshGameRunningState();
            return;
        }
        await StartLaunchAsync();
    }
    private async Task StartLaunchAsync()
    {
        if (IsLaunching) return;
        IsLaunching = true;
        CanLaunch = false;
        ShowLaunchToast(Loc.T("🚀 Đang khởi chạy game"), Loc.T("Đang khởi động 3DMigoto Loader..."));
        _state.SaveDatabase();
        var progress = new Progress<LaunchService.LaunchStatus>(HandleLaunchStatus);
        var (success, error) = await _launch.LaunchAsync(_state.Database.Settings, progress);
        if (!success && error != "timeout")
        {
            RecentErrorLog.Add("Khởi chạy game", error ?? "Không rõ lý do (không có thông báo lỗi).");
            IsLaunching = false;
            CanLaunch = true;
        }
    }
    private async void HandleLaunchStatus(LaunchService.LaunchStatus status)
    {
        if (status.Stage == "loader" && status.Message.StartsWith("Đang chờ", StringComparison.Ordinal))
            ShowLaunchToast(Loc.T("⏳ Đang chờ 3DMigoto Loader"), status.Message);
        if (status.Stage is "error" or "timeout")
        {
            RecentErrorLog.Add("Khởi chạy game", status.Message);
            ShowLaunchToast(Loc.T("⚠️ Không khởi chạy được game"), status.Message);
            IsLaunching = false;
            CanLaunch = true;
        }
        if (status.Stage == "done")
        {
            var cleanInject = !status.Message.StartsWith("⚠️", StringComparison.Ordinal);
            ShowLaunchToast(cleanInject ? Loc.T("✅ Đã vào game!") : Loc.T("⚠️ Đã vào game nhưng mod chưa chắc được nạp"), status.Message);
            await FinishLaunchAsync();
        }
    }
    private async Task FinishLaunchAsync()
    {
        _state.SaveDatabase();
        await Task.Delay(1000);
        _plugins.NotifyGameLaunched();
        RequestPostLaunchAction?.Invoke(_state.Database.Settings.MinimizeToTray);
        IsLaunching = false;
        CanLaunch = true;
        RefreshGameRunningState();
    }
    public event Action<bool>? RequestPostLaunchAction;
    public void RefreshGameRunningState()
    {
        UpdatePluginCountText();
        if (!IsLaunching)
        {
            var running = IsGameLinked && _launch.IsGameRunning(_state.Database.Settings);
            if (running != IsGameRunning) IsGameRunning = running;
        }
        RefreshLogLines();
        OnPropertyChanged(nameof(GameStatusText));
    }
    private void UpdatePluginCountText()
    {
        var text = $"{_plugins.Plugins.Count(p => p.Enabled)} / {_plugins.Plugins.Count}";
        if (text != PluginCountText) PluginCountText = text;
    }
    private static Brush MakeBrush(byte r, byte g, byte b) => new SolidColorBrush(Color.FromArgb(255, r, g, b));
    [ObservableProperty] private bool hoYoLabLoggedIn;
    [ObservableProperty] private string hoYoLabAccountText = Loc.T("Chưa đăng nhập HoYoLAB");
    [ObservableProperty] private string hoYoLabStatusText = Loc.T("Đăng nhập HoYoLAB để tự động điểm danh nhận thưởng hằng ngày.");
    // Màu "chưa đăng nhập" bám theo bảng ink chung (không phải xám cứng) để khi
    // chọn "Luôn chữ đậm" dòng trạng thái HoYoLAB cũng chuyển sang chữ đen.
    [ObservableProperty] private Brush hoYoLabStatusBrush = ThemeService.GetBrush("LgMutedInkBrush");
    [ObservableProperty] private string hoYoLabLastCheckText = Loc.T("Chưa có lần điểm danh nào.");
    [ObservableProperty] private bool hoYoLabManualEnabled;
    [ObservableProperty] private string hoYoLabManualText = Loc.T("📅 Điểm danh ngay");
    [ObservableProperty] private string hoYoLabLoginButtonText = Loc.T("🔐 Đăng nhập");
    [ObservableProperty] private bool hoYoLabAutoEnabled;
    [ObservableProperty] private bool hoYoLabBusy;
    private readonly RedeemCodeService _redeem;
    [ObservableProperty] private string redeemSummaryText = Loc.T("Chưa tải danh sách mã quà.");
    [ObservableProperty] private string redeemResultText = "";
    [ObservableProperty] private bool redeemBusy;
    [ObservableProperty] private int redeemServerIndex = 2;
    public IReadOnlyList<string> RedeemServers => RedeemCodeService.Servers;
    partial void OnRedeemServerIndexChanged(int value)
    {
        var list = RedeemCodeService.Servers;
        if (value < 0 || value >= list.Count) return;
        var s = EnsureHoYoLabSettings();
        if (s.RedeemServer == list[value]) return;
        s.RedeemServer = list[value];
        _state.SaveDatabase();
    }
    public event Action? RequestHoYoLabRedeem;
    [RelayCommand]
    private void HoYoLabRedeemCodes() => RequestHoYoLabRedeem?.Invoke();
    [RelayCommand]
    private async Task HoYoLabRedeemRefreshAsync()
    {
        if (RedeemBusy) return;
        RedeemBusy = true;
        try
        {
            var path = RedeemDataPath;
            var events = await _redeem.FetchAsync(path);
            var st = _redeem.LoadState(path);
            st.LastFetchUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _redeem.SaveState(path, st);
            NotifyNewCodes(events, st);
        }
        catch (Exception ex)
        {
            _winToast.Show("⚠️ Không tải được danh sách mã", ex.Message);
        }
        finally
        {
            RedeemBusy = false;
            RefreshRedeemSummary();
        }
    }
    public void RefreshRedeemSummary()
    {
        var path = RedeemDataPath;
        var events = _redeem.LoadCache(path);
        var st = _redeem.LoadState(path);
        var servers = RedeemCodeService.Servers;
        var idx = servers.ToList().FindIndex(x =>
            string.Equals(x, EnsureHoYoLabSettings().RedeemServer, StringComparison.OrdinalIgnoreCase));
        RedeemServerIndex = idx < 0 ? 2 : idx;
        RedeemResultText = Loc.TDynamic(st.LastResult);
        if (events is null)
        {
            RedeemSummaryText = Loc.T("Chưa có danh sách mã — bấm 🔄 để tải.");
            return;
        }
        var pending = RedeemCodeService.PendingInternational(events, st).Sum(e => e.Codes.Count);
        var aliveIntl = events.Where(e => !e.IsExpired)
                              .SelectMany(e => e.Codes)
                              .Count(RedeemCodeEvent.IsInternationalCode);
        RedeemSummaryText = pending > 0
            ? Loc.Tf("🎁 Còn {0} mã quốc tế chờ nhập (tổng {1} mã còn hạn).", pending, aliveIntl)
            : Loc.T("🎁 Không còn mã quốc tế nào chờ nhập.");
    }
    private async Task RefreshRedeemCodesIfStaleAsync()
    {
        try
        {
            var path = RedeemDataPath;
            var st = _redeem.LoadState(path);
            var age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - st.LastFetchUtc;
            if (st.LastFetchUtc > 0 && age < 6 * 3600) return;
            await _redeem.FetchAsync(path);
            st.LastFetchUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _redeem.SaveState(path, st);
            NotifyNewCodes(_redeem.LoadCache(path) ?? new List<RedeemCodeEvent>(), st);
            _queue?.TryEnqueue(() => RefreshRedeemSummary());
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("RedeemCodes", ex);
        }
    }
    private string RedeemDataPath
    {
        get
        {
            var p = _state.Database.Settings.DataPath;
            return string.IsNullOrWhiteSpace(p) ? AppContext.BaseDirectory : p;
        }
    }
    private void NotifyNewCodes(List<RedeemCodeEvent> events, RedeemCodeState state)
    {
        var notices = _redeem.CollectNewNotices(events, state);
        if (notices.Count == 0) return;
        _redeem.SaveState(RedeemDataPath, state);
        foreach (var n in notices)
        {
            var body = string.IsNullOrEmpty(n.Rewards) ? n.Title : $"{n.Title} — {n.Rewards}";
            _winToast.Show("🎁 Mã quà mới: " + n.Code, body);
        }
    }
    private bool _suppressHoYoLabAutoSave;
    partial void OnHoYoLabAutoEnabledChanged(bool value)
    {
        if (_suppressHoYoLabAutoSave) return;
        var s = EnsureHoYoLabSettings();
        if (s.AutoCheckInEnabled == value) return;
        s.AutoCheckInEnabled = value;
        _state.SaveDatabase();
    }
    private HoYoLabCheckInSettings EnsureHoYoLabSettings()
    {
        var s = _state.Database.Settings;
        return s.HoYoLabCheckIn ??= new HoYoLabCheckInSettings();
    }
    private void RefreshHoYoLabState()
    {
        var s = _state.Database.Settings.HoYoLabCheckIn;
        var loggedIn = s is not null && HoYoLabCheckInService.HasCredentials(s.Cookie);
        HoYoLabLoggedIn = loggedIn;
        _suppressHoYoLabAutoSave = true;
        HoYoLabAutoEnabled = s?.AutoCheckInEnabled == true;
        _suppressHoYoLabAutoSave = false;
        if (!loggedIn)
        {
            HoYoLabAccountText = Loc.T("Chưa đăng nhập HoYoLAB");
            HoYoLabStatusText = Loc.T("Đăng nhập HoYoLAB để tự động điểm danh nhận thưởng hằng ngày.");
            HoYoLabStatusBrush = ThemeService.GetBrush("LgMutedInkBrush");
            HoYoLabLastCheckText = Loc.T("Chưa có lần điểm danh nào.");
            HoYoLabManualEnabled = false;
            HoYoLabManualText = Loc.T("📅 Điểm danh ngay");
            HoYoLabLoginButtonText = Loc.T("🔐 Đăng nhập");
            return;
        }
        if (HoYoLabCheckInService.TryExtractCredentials(s!.Cookie, out var ltuid, out _, out var isV2))
            HoYoLabAccountText = isV2 ? Loc.Tf("Tài khoản UID {0}", ltuid) : Loc.Tf("Tài khoản UID {0} · cookie cũ", ltuid);
        else
            HoYoLabAccountText = Loc.T("Đã đăng nhập HoYoLAB");
        var lastUtc = s.LastCheckInUtc;
        var checkedToday = HoYoLabCheckInService.IsCheckedToday(lastUtc);
        if (!checkedToday)
        {
            HoYoLabStatusText = Loc.T("Chưa điểm danh hôm nay — bấm \"Điểm danh ngay\" hoặc chờ tự động.");
            HoYoLabStatusBrush = MakeBrush(251, 191, 36);
        }
        else if (s.LastSuccess)
        {
            HoYoLabStatusText = "✅ " + (string.IsNullOrWhiteSpace(s.LastResult) ? Loc.T("Đã điểm danh hôm nay.") : Loc.TDynamic(s.LastResult));
            HoYoLabStatusBrush = MakeBrush(74, 222, 128);
        }
        else
        {
            HoYoLabStatusText = "⚠️ " + (string.IsNullOrWhiteSpace(s.LastResult) ? Loc.T("Lần điểm danh gần nhất lỗi.") : Loc.TDynamic(s.LastResult));
            HoYoLabStatusBrush = MakeBrush(248, 113, 113);
        }
        HoYoLabLastCheckText = HoYoLabCheckInService.DescribeLastCheckIn(lastUtc);
        HoYoLabManualEnabled = !HoYoLabBusy;
        HoYoLabManualText = checkedToday && s.LastSuccess ? Loc.T("📅 Đã điểm hôm nay") : Loc.T("📅 Điểm danh ngay");
        HoYoLabLoginButtonText = Loc.T("🔐 Đổi tài khoản");
        if (!loggedIn)
        {
            HoYoLabNoteVisible = false;
        }
        else
        {
            ApplyNoteCache(s!);
        }
    }
    private void ApplyNoteCache(HoYoLabCheckInSettings s)
    {
        if (s.NoteLastFetchUtc <= 0 || s.NoteCurrentResin < 0) return;
        HoYoLabNoteVisible = true;
        HoYoLabNoteResinValueText = $"{s.NoteCurrentResin}/{s.NoteMaxResin}";
        HoYoLabNoteResinTimeText = FormatRemainingText(s.NoteResinFullUtc);
        HoYoLabNoteCoinValueText = $"{s.NoteCurrentHomeCoin}/{s.NoteMaxHomeCoin}";
        HoYoLabNoteCoinTimeText = FormatRemainingText(s.NoteHomeCoinFullUtc);
        HoYoLabNoteUpdatedText = Loc.Tf("Cập nhật {0:HH:mm} · làm mới tự động mỗi 10 phút", DateTimeOffset.FromUnixTimeSeconds(s.NoteLastFetchUtc).ToLocalTime()) +
                                 (string.IsNullOrWhiteSpace(s.NoteRegion) ? "" : $" · {s.NoteRegion}");
    }
    private static string FormatRemainingText(long fullUtc)
    {
        if (fullUtc <= 0) return "";
        var secs = fullUtc - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (secs <= 0) return Loc.T("Đầy");
        var h = (int)(secs / 3600);
        var m = (int)(secs % 3600) / 60;
        return $"{h}h {m}m";
    }
    [ObservableProperty] private bool hoYoLabNoteVisible;
    [ObservableProperty] private string hoYoLabNoteResinValueText = "";
    [ObservableProperty] private string hoYoLabNoteResinTimeText = "";
    [ObservableProperty] private string hoYoLabNoteCoinValueText = "";
    [ObservableProperty] private string hoYoLabNoteCoinTimeText = "";
    [ObservableProperty] private string hoYoLabNoteUpdatedText = "";
    public async Task RefreshNoteFromApiAsync()
    {
        var settings = _state.Database.Settings;
        var s = settings.HoYoLabCheckIn;
        if (s is null || !HoYoLabCheckInService.HasCredentials(s.Cookie))
        {
            HoYoLabNoteVisible = false;
            return;
        }
        if (Interlocked.Exchange(ref _noteBusy, 1) == 1) return;
        try
        {
            var result = await _hoYoLabNote.GetNoteAsync(settings, settings.DataPath, _hoYoLabBag);
            if (result is not { Success: true })
            {
                var msg = result?.Message ?? "không rõ";
                void SetError() => HoYoLabNoteUpdatedText = Loc.Tf("Lỗi làm mới: {0}", msg);
                if (_queue is not null) _queue.TryEnqueue(SetError);
                else SetError();
                return;
            }
            ApplyNoteResult(s, result!);
            _state.SaveDatabase();
        }
        catch (Exception ex)
        {
            HoYoLabNoteUpdatedText = Loc.Tf("Lỗi làm mới: {0}", ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _noteBusy, 0);
        }
    }
    private void ApplyNoteResult(HoYoLabCheckInSettings s, HoYoLabNoteResult n)
    {
        void Apply()
        {
            HoYoLabNoteVisible = true;
            HoYoLabNoteResinValueText = $"{n.CurrentResin}/{n.MaxResin}";
            HoYoLabNoteResinTimeText = FormatRemainingText(n.ResinFullUtc);
            HoYoLabNoteCoinValueText = $"{n.CurrentHomeCoin}/{n.MaxHomeCoin}";
            HoYoLabNoteCoinTimeText = FormatRemainingText(n.HomeCoinFullUtc);
            HoYoLabNoteUpdatedText = Loc.Tf("Cập nhật {0:HH:mm}", DateTime.Now) + (s.NoteRegion.Length > 0 ? $" · {s.NoteRegion}" : "");
        }
        if (_queue is not null) _queue.TryEnqueue(Apply);
        else Apply();
        CheckNoteThresholds(s, n);
    }
    private void CheckNoteThresholds(HoYoLabCheckInSettings s, HoYoLabNoteResult n)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var changed = false;
        long Resolve(long flagUtc, bool active, string title, string body)
        {
            if (!active)
            {
                if (flagUtc != 0) changed = true;
                return 0;
            }
            if (flagUtc != 0) return flagUtc;
            _winToast.Show(title, body);
            changed = true;
            return now;
        }
        var resinAlmost = n.CurrentResin >= Math.Max(0, n.MaxResin - 10) && n.CurrentResin < n.MaxResin;
        var resinFull = n.MaxResin > 0 && n.CurrentResin >= n.MaxResin;
        var coinAlmost = n.CurrentHomeCoin >= Math.Max(0, n.MaxHomeCoin - 200) && n.CurrentHomeCoin < n.MaxHomeCoin;
        var coinFull = n.MaxHomeCoin > 0 && n.CurrentHomeCoin >= n.MaxHomeCoin;
        s.NotifiedResin190Utc = Resolve(s.NotifiedResin190Utc, resinAlmost,
            "💧 Nhựa nguyên chất gần đầy",
            Loc.Tf("Nhựa đang ở {0}/{1} — sắp hồi đầy, đừng để lãng phí.", n.CurrentResin, n.MaxResin));
        s.NotifiedResin200Utc = Resolve(s.NotifiedResin200Utc, resinFull,
            "💧 Nhựa nguyên chất đã đầy",
            Loc.Tf("Nhựa đã đầy {0}/{1} — dùng sớm để không tràn.", n.CurrentResin, n.MaxResin));
        s.NotifiedCoin2200Utc = Resolve(s.NotifiedCoin2200Utc, coinAlmost,
            "🏺 Xu Chén Âm Trấn Ca gần đầy",
            Loc.Tf("Chén Âm Trấn Ca đang có {0}/{1} xu — sắp tràn kho.", n.CurrentHomeCoin, n.MaxHomeCoin));
        s.NotifiedCoin2400Utc = Resolve(s.NotifiedCoin2400Utc, coinFull,
            "🏺 Xu Chén Âm Trấn Ca đã đầy",
            Loc.Tf("Chén Âm Trấn Ca đã đầy {0}/{1} xu — không tích thêm được nữa.", n.CurrentHomeCoin, n.MaxHomeCoin));
        if (changed) _state.SaveDatabase();
    }
    public event Action? RequestHoYoLabLogin;
    [RelayCommand]
    private void HoYoLabLogin() => RequestHoYoLabLogin?.Invoke();
    [RelayCommand]
    private async Task HoYoLabManualCheckAsync()
    {
        if (HoYoLabBusy) return;
        if (!HoYoLabLoggedIn) { RequestHoYoLabLogin?.Invoke(); return; }
        HoYoLabBusy = true;
        HoYoLabManualEnabled = false;
        HoYoLabManualText = Loc.T("⏳ Đang điểm danh...");
        try
        {
            var settings = _state.Database.Settings;
            var result = await _hoYoLab.CheckInAllAsync(settings);
            _state.SaveDatabase();
            _winToast.Show(
                result.Success
                    ? (result.AlreadySigned ? Loc.T("ℹ️ Đã điểm danh hôm nay") : Loc.T("✅ Điểm danh HoYoLAB thành công"))
                    : Loc.T("⚠️ Điểm danh HoYoLAB thất bại"),
                result.Message);
            if (!result.Success) RecentErrorLog.Add("Điểm danh HoYoLAB", result.Message);
        }
        finally
        {
            HoYoLabBusy = false;
            RefreshHoYoLabState();
        }
    }
    [RelayCommand]
    private void HoYoLabLogout()
    {
        var settings = _state.Database.Settings;
        var s = EnsureHoYoLabSettings();
        var main = HoYoLabAccounts.MainAccount(settings);
        if (main is not null)
        {
            // Chỉ đăng xuất tài khoản chính — các tài khoản phụ vẫn được điểm danh ngầm.
            main.Cookie = "";
            main.LastCheckInUtc = 0;
            main.LastResult = "";
            main.LastSuccess = false;
            HoYoLabAccounts.ApplyMainToLegacy(settings);
        }
        else
        {
            s.Cookie = "";
            s.LastCheckInUtc = 0;
            s.LastResult = "";
            s.LastSuccess = false;
        }
        if (!HoYoLabAccounts.List(settings).Any(a => HoYoLabCheckInService.HasCredentials(a.Cookie)))
            s.AutoCheckInEnabled = false;
        _state.SaveDatabase();
        RefreshHoYoLabState();
    }
    public async Task<(bool Ok, string Message)> LoginWithCookieAsync(string cookie)
    {
        if (!HoYoLabCheckInService.HasCredentials(cookie))
            return (false, Loc.T("Cookie chưa chứa đủ token ltoken_v2 và ltuid_v2 — hãy sao chép đúng theo hướng dẫn trong hộp thoại."));
        var settings = _state.Database.Settings;
        var cfg = HoYoLabAccounts.EnsureSettings(settings);
        // Xác minh trước khi ghi: cookie hỏng mà vẫn lưu sẽ chỉ lộ ra ở lần điểm danh sau.
        var probe = await _hoYoLab.ProbeAsync(cookie, cfg.ActId);
        if (probe.State == HoYoLabProbeState.InvalidCookie)
            return (false, Loc.Tf("Cookie này không đăng nhập được: {0} Hãy đăng xuất trong khung trình duyệt rồi đăng nhập lại.", probe.Message));
        if (probe.State == HoYoLabProbeState.Unknown)
            return (false, Loc.Tf("HoYoLAB từ chối cookie: {0}", probe.Message));
        var main = HoYoLabAccounts.MainAccount(settings);
        if (main is null)
        {
            // Chưa có tài khoản nào — tạo tài khoản đầu tiên và cho làm tài khoản chính.
            if (HoYoLabAccounts.Add(settings, cookie) is null)
                return (false, Loc.Tf("Đã đủ {0} tài khoản — hãy xoá bớt trước khi thêm.", HoYoLabAccounts.MaxAccounts));
        }
        else
        {
            main.Cookie = cookie.Trim();
            main.AuthInvalid = false;
            HoYoLabAccounts.ApplyMainToLegacy(settings);
        }
        _state.SaveDatabase();
        var status = probe.Status;
        RefreshHoYoLabState();
        return (true, status is null
            ? "Đã lưu cookie nhưng chưa kiểm tra được trạng thái (có thể do mạng) — thử bấm \"Điểm danh ngay\"."
            : status.IsSignedToday
                ? "Đăng nhập thành công — hôm nay bạn đã điểm danh."
                : "Đăng nhập thành công — sẵn sàng điểm danh.");
    }
    public async Task RefreshHoYoLabStatusFromApiAsync()
    {
        var settings = _state.Database.Settings;
        var s = settings.HoYoLabCheckIn;
        if (s is null || !HoYoLabCheckInService.HasCredentials(s.Cookie)) return;
        var status = await _hoYoLab.GetStatusAsync(settings);
        if (status is null || !status.IsSignedToday) return;
        var changed = false;
        var last = s.LastCheckInUtc;
        if (last <= 0 || DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(last)
                         >= DevSettingsService.Instance.CheckInInterval())
        {
            s.LastCheckInUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            changed = true;
        }
        if (!s.LastSuccess)
        {
            s.LastSuccess = true;
            s.LastResult = "Hôm nay đã điểm danh trên HoYoLAB.";
            changed = true;
        }
        if (changed) _state.SaveDatabase();
        RefreshHoYoLabState();
    }
}
