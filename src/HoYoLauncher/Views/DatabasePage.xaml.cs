using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class DatabasePage : Page, ICachedPage
{
    private const int InventoryGridColumns = 9;
    private readonly PaimonItemsService _paimon;
    private readonly HoYoLabInventoryService _inventory;
    private readonly HoYoLabBagService _bagSvc;
    private readonly AppStateService _state;
    private int _renderVersion;
    private bool _busy;
    private PaimonItemDatabase? _db;
    private string _dayFilter = "today";
    private HoYoLabInventory? _inv;
    private List<HoYoLabGameRole> _roles = new();
    private HoYoLabBag? _bag;
    private bool _fillingServers;
    private string _bagCategory = "";
    private bool _bagOwnedOnly = true;
    private Dictionary<string, string> _images = new(StringComparer.OrdinalIgnoreCase);
    private string _mode = "items";
    private bool _namesReady;
    private string _search = "";
    private static LauncherSettings Settings =>
        App.Services.GetRequiredService<AppStateService>().Database.Settings;
    private static string DataPath
    {
        get
        {
            var p = Settings.DataPath;
            return string.IsNullOrWhiteSpace(p) ? AppContext.BaseDirectory : p;
        }
    }
    public DatabasePage()
    {
        InitializeComponent();
        _paimon = App.Services.GetRequiredService<PaimonItemsService>();
        _inventory = App.Services.GetRequiredService<HoYoLabInventoryService>();
        _bagSvc = App.Services.GetRequiredService<HoYoLabBagService>();
        _state = App.Services.GetRequiredService<AppStateService>();
        LastUpdateText.Text = "";
        _namesReady = true;
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Activate(e.Parameter);
    }
    public void Activate(object? parameter)
    {
        ApplyModeChrome();
        _ = EnsureCurrentModeAsync();
    }
    public void Deactivate()
    {
    }
    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await ReloadAsync(force: true);
    private async void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        _mode = tag;
        if (!_namesReady) return;
        ApplyModeChrome();
        await EnsureCurrentModeAsync();
    }
    private async void Day_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag || _mode != "items") return;
        _dayFilter = tag;
        if (!_namesReady) return;
        await RenderItemsAsync();
    }
    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_namesReady) return;
        _search = SearchBox.Text?.Trim() ?? "";
        await RenderCurrentAsync();
    }
    private async void ServerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingServers || ServerCombo.SelectedItem is not HoYoLabGameRole role) return;
        var cfg = Settings.HoYoLabCheckIn ??= new HoYoLabCheckInSettings();
        cfg.InventoryRegion = role.Region;
        cfg.InventoryUid = role.Uid;
        _state.SaveDatabase();
        _bag = null;
        if (_busy) return;
        await LoadBagAsync();
    }
    private async void BagCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingServers) return;
        _bagCategory = BagCategoryCombo.SelectedItem as string ?? "";
        if (_bag is null) return;
        await RenderBagAsync();
    }
    private async void BagOwnedOnly_Changed(object sender, RoutedEventArgs e)
    {
        if (!_namesReady) return;
        if (BagOwnedOnly is not CheckBox cb) return;
        _bagOwnedOnly = cb.IsChecked == true;
        if (_bag is null) return;
        await RenderBagAsync();
    }
    private async void OpenPaimon_Click(object sender, RoutedEventArgs e)
        => await LaunchAsync(PaimonItemsService.SourceUrl);
    private async void OpenMap_Click(object sender, RoutedEventArgs e)
        => await LaunchAsync(HoYoLabInventoryService.MapUrl);
    private static async System.Threading.Tasks.Task LaunchAsync(string url)
    {
        try
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        }
        catch {   }
    }
    private void ApplyModeChrome()
    {
        if (!_namesReady) return;
        var isItems = _mode == "items";
        var isBag = _mode == "bag";
        DayCard.Visibility = isItems ? Visibility.Visible : Visibility.Collapsed;
        AccountCard.Visibility = isItems ? Visibility.Collapsed : Visibility.Visible;
        ServerRow.Visibility = isBag ? Visibility.Visible : Visibility.Collapsed;
        BagFilterCard.Visibility = isBag ? Visibility.Visible : Visibility.Collapsed;
        SubtitleText.Text = isItems
            ? "Nguyên liệu farm theo ngày — nhóm ngày → vật phẩm → nhân vật & vũ khí cần nó. Nguồn: paimon.moe/items"
            : isBag
                ? "Số lượng nguyên liệu / vật phẩm THẬT trong game — do HoYoLAB đồng bộ (độ trễ ~10 phút). Chọn máy chủ ở cột trái."
                : "Nhân vật & vũ khí trong tài khoản HoYoLAB của bạn — đọc bằng cookie đăng nhập của launcher.";
        SearchBox.PlaceholderText = isItems
            ? "🔍 Tìm vật phẩm / nhân vật / vũ khí..."
            : isBag
                ? "🔍 Tìm nguyên liệu / vật phẩm trong túi..."
                : "🔍 Tìm nhân vật / vũ khí...";
    }
    private async System.Threading.Tasks.Task EnsureCurrentModeAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_mode == "items")
            {
                if (_db is null || _db.FetchedLocal < PaimonItemsService.LastReset())
                    await LoadItemsAsync();
                else
                    await RenderItemsAsync();
            }
            else if (_mode == "bag")
            {
                await EnsureRolesAsync();
                if (_bag is null || DateTime.Now - _bag.FetchedLocal >= DevSettingsService.Instance.BagRefreshInterval())
                    await LoadBagAsync();
                else
                    await RenderBagAsync();
            }
            else
            {
                if (_inv is null || DateTime.Now - _inv.FetchedLocal >= DevSettingsService.Instance.InventoryRefreshInterval())
                    await LoadInventoryAsync();
                else
                    await RenderInventoryAsync();
            }
        }
        finally
        {
            _busy = false;
        }
    }
    private async System.Threading.Tasks.Task ReloadAsync(bool force)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_mode == "items") await LoadItemsAsync(force);
            else if (_mode == "bag")
            {
                await EnsureRolesAsync(force);
                await LoadBagAsync(force);
            }
            else await LoadInventoryAsync(force);
        }
        finally
        {
            _busy = false;
        }
    }
    private async System.Threading.Tasks.Task LoadItemsAsync(bool force = false)
    {
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = force ? Loc.T("⏳ Đang tải bảng Item List mới từ paimon.moe...") : Loc.T("⏳ Đang đọc dữ liệu...");
        if (!force && _db is { } cached && cached.FetchedLocal >= PaimonItemsService.LastReset())
        {
            _db = cached;
        }
        else
        {
            try
            {
                _db = await _paimon.FetchAsync(DataPath);
            }
            catch (Exception ex)
            {
                _db ??= _paimon.LoadCache(DataPath);
                StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
                StatusText.Text = Loc.Tf("⚠️ Không tải được bản mới ({0}). Đang dùng dữ liệu đã cache.", ex.Message);
            }
        }
        if (_db is null || _db.Materials.Count == 0)
        {
            ContentPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
            StatusText.Text = Loc.T("❌ Chưa có dữ liệu. Bấm 🔄 Làm mới khi có mạng để tải bảng Item List.");
            return;
        }
        await RenderItemsAsync();
    }
    private async System.Threading.Tasks.Task LoadInventoryAsync(bool force = false)
    {
        var cookie = Settings.HoYoLabCheckIn?.Cookie;
        var loggedIn = !string.IsNullOrWhiteSpace(cookie) && HoYoLabCheckInService.HasCredentials(cookie);
        if (!loggedIn)
        {
            _inv = null;
            ContentPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
            StatusText.Text = Loc.T("❌ Chưa đăng nhập HoYoLAB. Hãy vào tab «Admin [ Quản trị viên ]» và dán cookie để xem nhân vật / vũ khí.");
            return;
        }
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = force ? Loc.T("⏳ Đang tải dữ liệu từ HoYoLAB...") : Loc.T("⏳ Đang đọc dữ liệu...");
        if (!force && _inv is { } cached &&
            DateTime.Now - cached.FetchedLocal < DevSettingsService.Instance.InventoryRefreshInterval())
        {
            _inv = cached;
        }
        else
        {
            try
            {
                _inv = await _inventory.FetchAsync(cookie, DataPath);
            }
            catch (Exception ex)
            {
                _inv ??= _inventory.LoadCache(DataPath);
                StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
                StatusText.Text = Loc.Tf("⚠️ Không tải được dữ liệu ({0}). Đang dùng dữ liệu đã cache.", ex.Message);
            }
        }
        if (_inv is null || (_inv.Avatars.Count == 0 && _inv.Weapons.Count == 0))
        {
            ContentPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Visible;
            return;
        }
        await RenderInventoryAsync();
    }
    private async System.Threading.Tasks.Task RenderCurrentAsync()
    {
        if (_mode == "items") await RenderItemsAsync();
        else if (_mode == "bag") await RenderBagAsync();
        else await RenderInventoryAsync();
    }
    private string HoYoLabCookie() => Settings.HoYoLabCheckIn?.Cookie ?? "";
    private async System.Threading.Tasks.Task EnsureRolesAsync(bool force = false)
    {
        if (_roles.Count > 0 && !force) return;
        var cookie = HoYoLabCookie();
        if (string.IsNullOrWhiteSpace(cookie) || !HoYoLabCheckInService.HasCredentials(cookie))
        {
            _roles = _bagSvc.LoadRolesCache(DataPath);
            PopulateServerCombo();
            return;
        }
        try
        {
            _roles = await _bagSvc.FetchRolesAsync(cookie, DataPath);
        }
        catch
        {
            var cache = _bagSvc.LoadRolesCache(DataPath);
            if (cache.Count > 0) _roles = cache;
        }
        PopulateServerCombo();
    }
    private void PopulateServerCombo()
    {
        if (ServerCombo is null) return;
        if (_roles.Count == 0)
        {
            _fillingServers = true;
            try { ServerCombo.Items.Clear(); }
            finally { _fillingServers = false; }
            ServerHintText.Text =
                "Chưa có máy chủ nào. Hãy đăng nhập HoYoLAB trong tab Admin và liên kết tài khoản game, rồi bấm 🔄 Làm mới.";
            return;
        }
        _fillingServers = true;
        try
        {
            ServerCombo.Items.Clear();
            foreach (var r in _roles) ServerCombo.Items.Add(r);
            var cfg = Settings.HoYoLabCheckIn;
            var saved = _roles.FirstOrDefault(r =>
                r.Region == cfg?.InventoryRegion && r.Uid == cfg?.InventoryUid);
            ServerCombo.SelectedIndex = saved is not null ? _roles.IndexOf(saved) : 0;
        }
        finally
        {
            _fillingServers = false;
        }
        ServerHintText.Text = Loc.T("Chọn máy chủ để xem Túi Đồ. Lựa chọn được lưu lại.");
    }
    private HoYoLabGameRole? SelectedRole =>
        ServerCombo?.SelectedItem as HoYoLabGameRole ?? (_roles.Count > 0 ? _roles[0] : null);
    private async System.Threading.Tasks.Task LoadBagAsync(bool force = false)
    {
        var role = SelectedRole;
        if (role is null)
        {
            _bag = null;
            ContentPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
            StatusText.Text = Loc.T("❌ Chưa chọn máy chủ — hãy đăng nhập HoYoLAB và liên kết tài khoản game.");
            return;
        }
        if (!force)
        {
            var cached = _bagSvc.LoadCache(DataPath, role.Region, role.Uid);
            if (cached is not null &&
                DateTime.Now - cached.FetchedLocal < DevSettingsService.Instance.BagRefreshInterval())
            {
                _bag = cached;
                await RenderBagAsync();
                return;
            }
        }
        StatusText.Foreground = ThemeService.GetBrush("AppTextSecondaryBrush");
        StatusText.Text = Loc.T("⏳ Đang tải Túi Đồ từ HoYoLAB...");
        var cookie = HoYoLabCookie();
        try
        {
            _bag = await _bagSvc.FetchAsync(cookie, role.Region, role.Uid, DataPath, force);
        }
        catch (Exception ex)
        {
            _bag ??= _bagSvc.LoadCache(DataPath, role.Region, role.Uid);
            StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
            StatusText.Text = Loc.Tf("⚠️ Không tải được Túi Đồ ({0}). Đang dùng dữ liệu đã cache.", ex.Message);
        }
        if (_bag is null || _bag.Items.Count == 0)
        {
            ContentPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
            StatusText.Text = Loc.T("❌ Chưa có dữ liệu Túi Đồ. Chọn máy chủ và bấm 🔄 Làm mới khi có mạng.");
            return;
        }
        await RenderBagAsync();
    }
    private async System.Threading.Tasks.Task RenderItemsAsync()
    {
        if (_db is null || _mode != "items") return;
        var version = ++_renderVersion;
        var mats = FilterMaterials();
        SectionTitleText.Text = string.IsNullOrEmpty(_search) ? "VẬT PHẨM" : "KẾT QUẢ TÌM KIẾM";
        CountText.Text = Loc.Tf("({0} vật phẩm)", mats.Count);
        LastUpdateText.Text = $"{_db.FetchedLocal:dd/MM/yyyy HH:mm}";
        AccountInfoText.Text =
            Loc.Tf("{0} vật phẩm • {1} nhân vật & vũ khí\n", _db.Materials.Count, _db.Materials.Sum(m => m.Entities.Count)) +
            Loc.Tf("Cập nhật: {0:dd/MM/yyyy HH:mm}", _db.FetchedLocal);
        if (mats.Count == 0)
        {
            ContentPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Text = "";
            return;
        }
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = Loc.T("⏳ Đang tải ảnh vật phẩm...");
        _images = await _paimon.PrefetchImagesAsync(mats, DataPath);
        if (version != _renderVersion) return;
        ContentPanel.Children.Clear();
        EmptyText.Visibility = Visibility.Collapsed;
        foreach (var m in mats)
            ContentPanel.Children.Add(BuildMaterialCard(m));
        StatusText.Text = _db.FetchedLocal >= PaimonItemsService.LastReset()
            ? ""
            : "⚠️ Dữ liệu chưa tải lại từ 05:00 — bấm 🔄 Làm mới để lấy bảng mới nhất.";
    }
    private List<PaimonMaterial> FilterMaterials()
    {
        var all = _db?.Materials ?? new List<PaimonMaterial>();
        IEnumerable<PaimonMaterial> q = all;
        if (_search.Length > 0)
        {
            var s = _search;
            q = q.Where(m => m.Name.Contains(s, StringComparison.OrdinalIgnoreCase)
                             || m.DayKey.Contains(s, StringComparison.OrdinalIgnoreCase)
                             || PaimonItemsService.DayLabel(m.DayKey).Contains(s, StringComparison.OrdinalIgnoreCase)
                             || m.Entities.Any(e2 => e2.Name.Contains(s, StringComparison.OrdinalIgnoreCase)));
        }
        else
        {
            switch (_dayFilter)
            {
                case "today":
                {
                    var today = PaimonItemsService.TodayKey();
                    if (today.Length > 0) q = q.Where(m => m.DayKey == today);
                    break;
                }
                case "all":
                    break;
                default:
                    q = q.Where(m => m.DayKey == _dayFilter);
                    break;
            }
        }
        return q.ToList();
    }
    private Border BuildMaterialCard(PaimonMaterial m)
    {
        var root = new StackPanel { Spacing = 10 };
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new Rectangle
        {
            Width = 48,
            Height = 48,
            RadiusX = 8,
            RadiusY = 8,
            Fill = MakeBrush(Resolve(m.ImageUrl))
        };
        Grid.SetColumn(icon, 0);
        header.Children.Add(icon);
        var info = new StackPanel { Spacing = 4 };
        Grid.SetColumn(info, 1);
        info.Children.Add(new TextBlock
        {
            Text = m.Name,
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("AppTextPrimaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        metaRow.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = ThemeService.GetBrush("AppAccentSoftBrush"),
            Padding = new Thickness(8, 2, 8, 2),
            Child = new TextBlock
            {
                Text = PaimonItemsService.DayLabel(m.DayKey),
                FontSize = 11,
                Foreground = ThemeService.GetBrush("AppAccentBrush")
            }
        });
        metaRow.Children.Add(new TextBlock
        {
            Text = Loc.Tf("{0} nhân vật • {1} vũ khí", m.Entities.Count(e2 => e2.Kind == "characters"), m.Entities.Count(e2 => e2.Kind == "weapons")),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ThemeService.GetBrush("AppTextTertiaryBrush")
        });
        info.Children.Add(metaRow);
        header.Children.Add(info);
        root.Children.Add(header);
        if (m.Entities.Count > 0)
        {
            var cols = Math.Clamp(m.Entities.Count, 1, 6);
            var rows = (m.Entities.Count + cols - 1) / cols;
            var grid = new Grid { ColumnSpacing = 10, RowSpacing = 12 };
            for (var c = 0; c < cols; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var r = 0; r < rows; r++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < m.Entities.Count; i++)
            {
                var ent = m.Entities[i];
                var tile = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
                tile.Children.Add(new Rectangle
                {
                    Width = 40,
                    Height = 40,
                    RadiusX = 6,
                    RadiusY = 6,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Fill = MakeBrush(Resolve(ent.ImageUrl))
                });
                tile.Children.Add(new TextBlock
                {
                    Text = ent.Name,
                    FontSize = 10,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = ThemeService.GetBrush("AppTextSecondaryBrush")
                });
                Grid.SetColumn(tile, i % cols);
                Grid.SetRow(tile, i / cols);
                grid.Children.Add(tile);
            }
            root.Children.Add(grid);
        }
        return new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = ThemeService.GetBrush("AppGlassBrush"),
            BorderBrush = ThemeService.GetBrush("AppGlassBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            Child = root
        };
    }
    private async System.Threading.Tasks.Task RenderInventoryAsync()
    {
        if (_inv is null || _mode == "items") return;
        var version = ++_renderVersion;
        var all = _mode == "weapon" ? _inv.Weapons : _inv.Avatars;
        var items = FilterInventory(all);
        SectionTitleText.Text = _mode == "weapon" ? "VŨ KHÍ" : Loc.T("NHÂN VẬT");
        CountText.Text = Loc.Tf("({0} nhân vật • {1} vũ khí)", _inv.Avatars.Count, _inv.Weapons.Count);
        LastUpdateText.Text = $"{_inv.FetchedLocal:dd/MM/yyyy HH:mm}";
        AccountInfoText.Text =
            Loc.Tf("Nhân vật: {0}\n", _inv.Avatars.Count) +
            Loc.Tf("Vũ khí: {0}\n", _inv.Weapons.Count) +
            Loc.Tf("Cập nhật: {0:dd/MM/yyyy HH:mm}", _inv.FetchedLocal);
        SyncText.Text =
            Loc.Tf("Đồng bộ từ game:\n") +
            Loc.Tf("Nhân vật: {0}\n", (_inv.AvatarSynced == default ? "—" : $"{_inv.AvatarSynced:dd/MM/yyyy HH:mm}")) +
            Loc.Tf("Vũ khí: {0}", (_inv.WeaponSynced == default ? "—" : $"{_inv.WeaponSynced:dd/MM/yyyy HH:mm}"));
        if (items.Count == 0)
        {
            ContentPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Text = "";
            return;
        }
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = Loc.T("⏳ Đang tải ảnh...");
        _images = await _inventory.PrefetchImagesAsync(items, DataPath);
        if (version != _renderVersion) return;
        ContentPanel.Children.Clear();
        EmptyText.Visibility = Visibility.Collapsed;
        ContentPanel.Children.Add(BuildInventoryGrid(items));
        StatusText.Text = "";
    }
    private List<HoYoLabInventoryItem> FilterInventory(List<HoYoLabInventoryItem> all)
    {
        IEnumerable<HoYoLabInventoryItem> q = all;
        if (_search.Length > 0)
            q = q.Where(i => i.Name.Contains(_search, StringComparison.OrdinalIgnoreCase));
        return q.OrderBy(i => i, HoYoLabInventoryService.Sorter).ToList();
    }
    private Grid BuildInventoryGrid(List<HoYoLabInventoryItem> items)
    {
        var rows = (items.Count + InventoryGridColumns - 1) / InventoryGridColumns;
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 14 };
        for (var c = 0; c < InventoryGridColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < items.Count; i++)
        {
            var tile = BuildInventoryTile(items[i]);
            Grid.SetColumn(tile, i % InventoryGridColumns);
            Grid.SetRow(tile, i / InventoryGridColumns);
            grid.Children.Add(tile);
        }
        return grid;
    }
    private StackPanel BuildInventoryTile(HoYoLabInventoryItem it)
    {
        var tile = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        tile.Children.Add(new Rectangle
        {
            Width = 76,
            Height = 76,
            RadiusX = 8,
            RadiusY = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Fill = MakeBrush(Resolve(it.IconUrl))
        });
        tile.Children.Add(new TextBlock
        {
            Text = it.Name,
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = ThemeService.GetBrush("AppTextPrimaryBrush")
        });
        if (it.Stars is >= 1 and <= 6)
        {
            tile.Children.Add(new TextBlock
            {
                Text = new string('★', it.Stars),
                FontSize = 10,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = ThemeService.GetBrush(it.Stars >= 5 ? "AppAccentBrush" : "AppTextSecondaryBrush")
            });
        }
        var badge = it.Kind == "weapon"
            ? HoYoLabInventoryService.WeaponTypeName(it.Attr)
            : HoYoLabInventoryService.ElementName(it.Attr);
        if (badge.Length > 0)
        {
            var colorHex = it.Kind == "weapon" ? "#8E9BEA" : HoYoLabInventoryService.ElementColor(it.Attr);
            tile.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(ParseColor(colorHex)),
                Padding = new Thickness(6, 1, 6, 1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = badge,
                    FontSize = 9,
                    Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255))
                }
            });
        }
        return tile;
    }
    private async System.Threading.Tasks.Task RenderBagAsync()
    {
        if (_bag is null || _mode != "bag") return;
        var version = ++_renderVersion;
        var cats = _bag.Categories;
        if (BagCategoryCombo is not null && !cats.SequenceEqual(BagCategoryCombo.Items.Cast<string>()))
        {
            _fillingServers = true;
            try
            {
                BagCategoryCombo.Items.Clear();
                foreach (var c in cats) BagCategoryCombo.Items.Add(c);
                BagCategoryCombo.SelectedIndex =
                    _bagCategory.Length > 0 && cats.Contains(_bagCategory)
                        ? cats.IndexOf(_bagCategory)
                        : -1;
            }
            finally { _fillingServers = false; }
        }
        var items = FilterBag(_bag.Items);
        SectionTitleText.Text = Loc.T("TÚI ĐỒ");
        CountText.Text = Loc.Tf("({0}/{1} mục)", items.Count, _bag.Items.Count);
        LastUpdateText.Text = $"{_bag.FetchedLocal:dd/MM/yyyy HH:mm}";
        var role = SelectedRole;
        AccountInfoText.Text =
            Loc.Tf("Máy chủ: {0}\n", role?.RegionName ?? _bag.Region) +
            $"UID: {(string.IsNullOrEmpty(_bag.Uid) ? "—" : _bag.Uid)}\n" +
            Loc.Tf("Nhân vật: {0} (Lv.{1})", role?.Nickname ?? "—", role?.Level ?? 0);
        SyncText.Text =
            Loc.Tf("Đồng bộ từ game: {0:dd/MM/yyyy HH:mm}\n", _bag.FetchedLocal) +
            Loc.Tf("Số mục trong túi: {0:N0}", _bag.Items.Count);
        if (items.Count == 0)
        {
            ContentPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
            StatusText.Text = Loc.T("Không có mục nào khớp bộ lọc — thử bỏ bớt bộ lọc danh mục / từ khóa.");
            return;
        }
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = Loc.T("⏳ Đang tải ảnh...");
        _images = await _bagSvc.PrefetchImagesAsync(items, DataPath);
        if (version != _renderVersion) return;
        ContentPanel.Children.Clear();
        EmptyText.Visibility = Visibility.Collapsed;
        var order = _bag.Categories;
        var groups = items
            .GroupBy(i => i.Category)
            .OrderBy(g => order.IndexOf(g.Key));
        foreach (var group in groups)
        {
            ContentPanel.Children.Add(new TextBlock
            {
                Text = $"{group.Key}  ({group.Count()})",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 6),
                Foreground = ThemeService.GetBrush("AppTextSecondaryBrush")
            });
            ContentPanel.Children.Add(BuildBagGrid(group.ToList()));
        }
        StatusText.Text = "";
    }
    private List<HoYoLabBagItem> FilterBag(List<HoYoLabBagItem> all)
    {
        IEnumerable<HoYoLabBagItem> q = all;
        if (_bagCategory.Length > 0)
            q = q.Where(i => string.Equals(i.Category, _bagCategory, StringComparison.OrdinalIgnoreCase));
        if (_bagOwnedOnly)
            q = q.Where(i => i.Count > 0);
        if (_search.Length > 0)
            q = q.Where(i =>
                i.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) ||
                i.Category.Contains(_search, StringComparison.OrdinalIgnoreCase));
        return q.OrderBy(i => i, HoYoLabBagService.Sorter).ToList();
    }
    private Grid BuildBagGrid(List<HoYoLabBagItem> items)
    {
        var rows = (items.Count + InventoryGridColumns - 1) / InventoryGridColumns;
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 14 };
        for (var c = 0; c < InventoryGridColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < items.Count; i++)
        {
            var tile = BuildBagTile(items[i]);
            Grid.SetColumn(tile, i % InventoryGridColumns);
            Grid.SetRow(tile, i / InventoryGridColumns);
            grid.Children.Add(tile);
        }
        return grid;
    }
    private StackPanel BuildBagTile(HoYoLabBagItem it)
    {
        var tile = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        tile.Children.Add(new Rectangle
        {
            Width = 60,
            Height = 60,
            RadiusX = 8,
            RadiusY = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Fill = MakeBrush(Resolve(it.IconUrl))
        });
        tile.Children.Add(new TextBlock
        {
            Text = it.Name,
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = ThemeService.GetBrush("AppTextPrimaryBrush")
        });
        tile.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = ThemeService.GetBrush(it.Count > 0 ? "AppAccentBrush" : "AppPanelBrush"),
            Padding = new Thickness(6, 1, 6, 1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = Loc.Tf("×{0:N0}", it.Count),
                FontSize = 10,
                FontWeight = it.Count > 0 ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = new SolidColorBrush(
                    it.Count > 0
                        ? Windows.UI.Color.FromArgb(255, 255, 255, 255)
                        : ParseColor("#9AA0B0"))
            }
        });
        return tile;
    }
    private static Windows.UI.Color ParseColor(string hex) =>
        DevSettingsService.TryParseColor(hex, out var c) ? c : Windows.UI.Color.FromArgb(255, 128, 128, 128);
    private string Resolve(string url) =>
        string.IsNullOrEmpty(url) ? "" : (_images.TryGetValue(url, out var p) ? p : url);
    private static Brush MakeBrush(string path)
    {
        if (string.IsNullOrEmpty(path)) return ThemeService.GetBrush("AppPanelBrush");
        try
        {
            var bmp = new BitmapImage { UriSource = new Uri(path) };
            return new ImageBrush
            {
                ImageSource = bmp,
                Stretch = Stretch.UniformToFill,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center
            };
        }
        catch
        {
            return ThemeService.GetBrush("AppPanelBrush");
        }
    }
}
