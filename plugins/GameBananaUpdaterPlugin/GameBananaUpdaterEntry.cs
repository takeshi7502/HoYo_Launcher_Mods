using HoYoLauncherModsWinUI.Models.Plugins;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GameBananaUpdaterPlugin;

public sealed class GameBananaUpdaterEntry : ILauncherPlugin
{
    private IPluginHost? _host;
    private UpdaterSettings _settings = new();
    private string _settingsPath = "";
    private DispatcherQueue? _uiQueue;
    private Timer? _timer;
    private bool _busy;

    private ListView? _list;
    private TextBlock? _status;
    private TextBox? _nameBox;
    private TextBox? _urlBox;
    private ComboBox? _categoryCombo;
    private ComboBox? _entityCombo;
    private ComboBox? _modCombo;
    private TextBlock? _filterCountText;
    private TextBlock? _selectedFolderText;
    private IReadOnlyList<LauncherModChoice> _launcherMods = Array.Empty<LauncherModChoice>();
    private LauncherModChoice? _selectedMod;
    private string _categoryFilter = "";
    private string _entityFilter = "";
    private bool _suppressFilterEvents;
    private Button? _checkButton;
    private Button? _addButton;

    private sealed class FilterOption
    {
        public string Key { get; }
        private string Label { get; }
        public FilterOption(string key, string label) { Key = key; Label = label; }
        public override string ToString() => Label;
    }

    private static long NowUtc => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public void OnLoad(IPluginHost host)
    {
        _host = host;
        _settingsPath = Path.Combine(host.PluginDataPath, "settings.json");
        var dataPath = LauncherModCatalog.FindDataPath(host.PluginDataPath);
        var defaultSettingsPath = Path.Combine(host.PluginDataPath, "settings.default.json");
        _settings = SettingsStore.Load(_settingsPath, dataPath, defaultSettingsPath);
        _uiQueue = DispatcherQueue.GetForCurrentThread();

        host.RegisterTab("Cập nhật Mod", BuildPage());

        // Chạy lần đầu sau 1 phút, sau đó mỗi 24h. Không check ngay lúc nạp plugin
        // để tránh tranh tài nguyên với lúc launcher dựng sẵn các tab.
        _timer = new Timer(_ => _ = AutoTickAsync(), null,
            TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
    }

    public void OnUnload()
    {
        _timer?.Dispose();
        _timer = null;
        SettingsStore.Save(_settingsPath, _settings);
    }

    private UIElement BuildPage()
    {
        var scroll = new ScrollViewer
        {
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            Padding = new Thickness(18)
        };
        // Phòng khi plugin được nạp từ thread không phải UI: lấy DispatcherQueue
        // ngay khi tab lần đầu được dựng, để timer 24h vẫn chạy đúng luồng.
        scroll.Loaded += (_, _) => _uiQueue ??= DispatcherQueue.GetForCurrentThread();
        var root = new StackPanel { Spacing = 14 };
        scroll.Content = root;

        root.Children.Add(NewText("Tự động cập nhật mod GameBanana", 20, true));
        root.Children.Add(NewText(
            "Thêm các mod bạn muốn theo dõi. Plugin hỏi GameBanana mỗi 24h; nếu file mới hơn (khác File ID) "
            + "thì tự tải, backup thư mục mod cũ rồi thay nội dung. Nhấn F10 trong game để 3DMigoto nạp lại mod.",
            13));

        var autoBox = new CheckBox
        {
            Content = "Bật kiểm tra & cập nhật tự động mỗi 24h",
            IsChecked = _settings.AutoCheck
        };
        autoBox.Click += (_, _) =>
        {
            _settings.AutoCheck = autoBox.IsChecked == true;
            Save();
        };
        root.Children.Add(autoBox);

        root.Children.Add(BuildAddForm());

        var checkRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8
        };
        _checkButton = new Button { Content = "Kiểm tra cập nhật" };
        _checkButton.Click += async (_, _) => await CheckAllAsync(autoUpdate: false);
        checkRow.Children.Add(_checkButton);
        checkRow.Children.Add(NewText("Chỉ kiểm tra; tự động cập nhật được thực hiện bởi timer 24h.", 12));
        root.Children.Add(checkRow);

        root.Children.Add(NewText("Danh sách mod theo dõi", 16, true));

        _list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            MinHeight = 180
        };
        root.Children.Add(_list);

        _status = NewText("", 13);
        root.Children.Add(_status);

        RefreshList();
        var modCount = RefreshLauncherMods();
        SetStatus(modCount > 0
            ? $"Sẵn sàng. Đã tìm thấy {modCount} mod có sẵn trong launcher."
            : "Sẵn sàng. Không tìm thấy mod trong datalauncher.json — hãy thêm mod vào launcher trước.");
        return scroll;
    }

    private UIElement BuildAddForm()
    {
        var panel = new Border
        {
            Padding = new Thickness(12),
            Child = new StackPanel { Spacing = 8 }
        };
        var inner = (StackPanel)panel.Child;

        inner.Children.Add(NewText("Chọn mod có sẵn trong launcher", 14, true));

        var filterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _categoryCombo = new ComboBox
        {
            PlaceholderText = "Phân loại",
            MinWidth = 180
        };
        _categoryCombo.SelectionChanged += CategoryCombo_SelectionChanged;

        _entityCombo = new ComboBox
        {
            PlaceholderText = "Nhân vật / vũ khí / hiệu ứng",
            MinWidth = 240
        };
        _entityCombo.SelectionChanged += EntityCombo_SelectionChanged;

        filterRow.Children.Add(_categoryCombo);
        filterRow.Children.Add(_entityCombo);
        inner.Children.Add(filterRow);

        _filterCountText = NewText("", 12);

        _modCombo = new ComboBox
        {
            PlaceholderText = "Chọn mod trong danh sách đã lọc",
            MinWidth = 360,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _modCombo.SelectionChanged += ModCombo_SelectionChanged;

        _selectedFolderText = NewText("Chưa chọn mod.", 12);

        var modRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var refreshMods = new Button { Content = "🔄 Làm mới danh sách mod" };
        refreshMods.Click += (_, _) =>
        {
            var count = RefreshLauncherMods();
            SetStatus(count > 0
                ? $"Đã làm mới: {count} mod có sẵn trong launcher."
                : "Không tìm thấy mod trong datalauncher.json.");
        };
        modRow.Children.Add(refreshMods);

        _nameBox = new TextBox { PlaceholderText = "Tên hiển thị (tự điền khi chọn mod, có thể sửa)", MinWidth = 320 };
        _urlBox = new TextBox
        {
            PlaceholderText = "Link GameBanana, ví dụ: https://gamebanana.com/mods/download/434773#FileInfo_1876199",
            MinWidth = 320
        };

        _addButton = new Button { Content = "Thêm mod theo dõi" };
        _addButton.Click += (_, _) => AddEntry();

        inner.Children.Add(_filterCountText);
        inner.Children.Add(_modCombo);
        inner.Children.Add(_selectedFolderText);
        inner.Children.Add(modRow);
        inner.Children.Add(_nameBox);
        inner.Children.Add(_urlBox);
        inner.Children.Add(_addButton);
        return panel;
    }

    private FrameworkElement CreateEntryRow(TrackedMod entry)
    {
        var grid = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var auto = new CheckBox
        {
            Content = "Tự",
            IsChecked = entry.AutoUpdate
        };
        ToolTipService.SetToolTip(auto, "Tự động cập nhật mod này trong lần kiểm tra hằng ngày");
        auto.Click += (_, _) =>
        {
            entry.AutoUpdate = auto.IsChecked == true;
            Save();
        };
        Grid.SetColumn(auto, 0);
        grid.Children.Add(auto);

        var info = new StackPanel { Spacing = 2 };
        info.Children.Add(NewText(entry.Name, 14, true));
        info.Children.Add(NewText(
            $"Hiện tại: {entry.TrackedVersion ?? "?"}  •  Mới nhất: {entry.LatestVersion ?? "?"}", 12));
        info.Children.Add(NewText(entry.Status, 12));
        info.Children.Add(NewText(entry.TargetFolder, 11));
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var check = new Button { Content = "Kiểm tra" };
        check.Click += async (_, _) => await CheckOneAsync(entry);
        var update = new Button { Content = "Cập nhật ngay" };
        update.Click += async (_, _) => await UpdateOneWithBusyAsync(entry);
        var remove = new Button { Content = "Xoá" };
        remove.Click += (_, _) =>
        {
            _settings.Entries.Remove(entry);
            Save();
            RefreshList();
        };
        buttons.Children.Add(check);
        buttons.Children.Add(update);
        buttons.Children.Add(remove);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);
        return grid;
    }

    private int RefreshLauncherMods()
    {
        var previousCategory = _categoryFilter;
        var previousEntity = _entityFilter;
        var previousFolder = _selectedMod?.Folder;

        _launcherMods = _host is null
            ? Array.Empty<LauncherModChoice>()
            : LauncherModCatalog.Load(_host.PluginDataPath);

        RefreshCategoryOptions(previousCategory);
        RefreshEntityOptions(previousEntity);
        RefreshModOptions(previousFolder);
        return _launcherMods.Count;
    }

    private void RefreshCategoryOptions(string? preferredKey)
    {
        if (_categoryCombo is null) return;

        var options = new List<FilterOption>
        {
            new("", $"Tất cả ({_launcherMods.Count})")
        };
        AddCategoryOption(options, "characters", "Nhân vật");
        AddCategoryOption(options, "weapons", "Vũ khí");
        AddCategoryOption(options, "effects", "Hiệu ứng");
        AddCategoryOption(options, "unsorted", "Chưa phân loại");

        _suppressFilterEvents = true;
        try
        {
            _categoryCombo.ItemsSource = options;
            var key = options.Any(o => o.Key == preferredKey) ? preferredKey ?? "" : "";
            _categoryCombo.SelectedItem = options.First(o => o.Key == key);
            _categoryFilter = key;
        }
        finally { _suppressFilterEvents = false; }
    }

    private void AddCategoryOption(List<FilterOption> options, string key, string label)
    {
        var count = _launcherMods.Count(m => m.Category == key);
        if (count > 0) options.Add(new FilterOption(key, $"{label} ({count})"));
    }

    private void RefreshEntityOptions(string? preferredKey)
    {
        if (_entityCombo is null) return;

        var entities = _launcherMods
            .Where(m => string.IsNullOrWhiteSpace(_categoryFilter) || m.Category == _categoryFilter)
            .Select(m => m.Entity)
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(e => e, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var options = new List<FilterOption> { new("", $"Tất cả ({entities.Count})") };
        foreach (var entity in entities)
        {
            var count = _launcherMods.Count(m =>
                string.Equals(m.Entity, entity, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(_categoryFilter) || m.Category == _categoryFilter));
            options.Add(new FilterOption(entity, $"{entity} ({count})"));
        }

        _suppressFilterEvents = true;
        try
        {
            _entityCombo.ItemsSource = options;
            var key = options.Any(o => o.Key == preferredKey) ? preferredKey ?? "" : "";
            _entityCombo.SelectedItem = options.First(o => o.Key == key);
            _entityFilter = key;
        }
        finally { _suppressFilterEvents = false; }
    }

    private void RefreshModOptions(string? preferredFolder)
    {
        if (_modCombo is null) return;

        var filtered = _launcherMods
            .Where(m => string.IsNullOrWhiteSpace(_categoryFilter) || m.Category == _categoryFilter)
            .Where(m => string.IsNullOrWhiteSpace(_entityFilter) ||
                        string.Equals(m.Entity, _entityFilter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => CategoryLabel(m.Category), StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Entity, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _suppressFilterEvents = true;
        try
        {
            _modCombo.ItemsSource = null;
            _modCombo.ItemsSource = filtered;
            _selectedMod = null;

            if (!string.IsNullOrWhiteSpace(preferredFolder))
            {
                _selectedMod = filtered.FirstOrDefault(m =>
                    string.Equals(m.Folder, preferredFolder, StringComparison.OrdinalIgnoreCase));
            }
            _modCombo.SelectedItem = _selectedMod;
        }
        finally { _suppressFilterEvents = false; }

        if (_filterCountText is not null)
        {
            var scope = string.IsNullOrWhiteSpace(_entityFilter)
                ? CategoryLabel(_categoryFilter)
                : _entityFilter;
            _filterCountText.Text = $"Đang xem: {scope} — {filtered.Count} mod.";
        }
        UpdateSelectedFolderText();
    }

    private static string CategoryLabel(string category) => category switch
    {
        "characters" => "Nhân vật",
        "weapons" => "Vũ khí",
        "effects" => "Hiệu ứng",
        "unsorted" => "Chưa phân loại",
        _ => "Tất cả"
    };

    private void CategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilterEvents || _categoryCombo?.SelectedItem is not FilterOption option) return;
        _categoryFilter = option.Key;
        _entityFilter = "";
        RefreshEntityOptions("");
        RefreshModOptions(null);
    }

    private void EntityCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilterEvents || _entityCombo?.SelectedItem is not FilterOption option) return;
        _entityFilter = option.Key;
        RefreshModOptions(null);
    }

    private void ModCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilterEvents) return;
        _selectedMod = _modCombo?.SelectedItem as LauncherModChoice;
        if (_selectedMod is not null && _nameBox is not null &&
            string.IsNullOrWhiteSpace(_nameBox.Text))
        {
            _nameBox.Text = _selectedMod.Name;
        }
        UpdateSelectedFolderText();
    }

    private void UpdateSelectedFolderText()
    {
        if (_selectedFolderText is null) return;
        _selectedFolderText.Text = _selectedMod is null
            ? "Chưa chọn mod."
            : $"📁 {_selectedMod.Folder}";
    }

    private void AddEntry()
    {
        var url = _urlBox?.Text.Trim() ?? "";
        var folder = _selectedMod?.Folder ?? "";
        if (!GameBananaClient.TryParseModId(url, out var modId, out var fileId))
        {
            SetStatus("Link không hợp lệ. Cần dạng https://gamebanana.com/mods/download/<id>.");
            return;
        }
        if (_selectedMod is null || !Directory.Exists(folder))
        {
            SetStatus("Hãy chọn một mod có sẵn trong launcher. Nếu danh sách cũ, bấm 'Làm mới danh sách mod'.");
            return;
        }
        if (_settings.Entries.Any(e => string.Equals(e.TargetFolder, folder, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus("Mod này đã có trong danh sách theo dõi.");
            return;
        }

        var name = _nameBox?.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = _selectedMod.Name;

        _settings.Entries.Add(new TrackedMod
        {
            Name = name,
            Url = url,
            TargetFolder = folder,
            TrackedFileId = fileId,
            Status = fileId is null ? "Chưa có File ID — lần check đầu sẽ ghi nhận bản hiện tại" : "Chưa kiểm tra"
        });
        Save();
        if (_nameBox is not null) _nameBox.Text = "";
        if (_urlBox is not null) _urlBox.Text = "";
        if (_modCombo is not null) _modCombo.SelectedItem = null;
        _selectedMod = null;
        UpdateSelectedFolderText();
        RefreshList();
        SetStatus($"Đã thêm «{name}» vào danh sách theo dõi.");
        _host?.ShowToast($"Đã thêm mod «{name}» vào danh sách cập nhật.");
    }

    private async Task CheckOneAsync(TrackedMod entry)
    {
        if (_busy) return;
        _busy = true;
        SetUiBusy(true);
        try
        {
            await CheckEntryAsync(entry, autoUpdate: false);
            _host?.ShowToast($"Đã kiểm tra xong «{entry.Name}».");
        }
        finally
        {
            _busy = false;
            SetUiBusy(false);
            RefreshList();
        }
    }

    private async Task CheckAllAsync(bool autoUpdate)
    {
        if (_busy) return;
        _busy = true;
        SetUiBusy(true);
        try
        {
            foreach (var entry in _settings.Entries.Where(e => !autoUpdate || e.AutoUpdate).ToList())
                await CheckEntryAsync(entry, autoUpdate);

            if (autoUpdate)
            {
                _settings.LastAutoCheckUtc = NowUtc;
                Save();
            }
            _host?.ShowToast("Đã kiểm tra cập nhật mod GameBanana.");
        }
        finally
        {
            _busy = false;
            SetUiBusy(false);
            RefreshList();
        }
    }

    private async Task CheckEntryAsync(TrackedMod entry, bool autoUpdate)
    {
        try
        {
            if (!Directory.Exists(entry.TargetFolder))
            {
                entry.Status = "Chưa có thư mục mod — bỏ qua. Hãy thêm mod này vào launcher trước.";
                entry.LastCheckUtc = NowUtc;
                Save();
                RefreshList();
                return;
            }

            entry.Status = "Đang kiểm tra...";
            RefreshList();
            var info = await GameBananaClient.GetInfoAsync(entry.Url);
            var latest = info.Latest ?? throw new InvalidOperationException("Không có file nào để cập nhật.");

            entry.LatestFileId = latest.Id;
            entry.LatestVersion = latest.Version;

            if (string.IsNullOrWhiteSpace(entry.TrackedFileId))
            {
                entry.TrackedFileId = latest.Id;
                entry.TrackedVersion = latest.Version;
                entry.Status = $"Đã ghi nhận bản hiện tại: {latest.Version}";
            }
            else if (!string.Equals(entry.TrackedFileId, latest.Id, StringComparison.Ordinal))
            {
                entry.Status = $"Có bản mới: {latest.Version}";
                if (autoUpdate) await UpdateCoreAsync(entry, info);
            }
            else
            {
                entry.Status = $"Đang dùng bản mới nhất ({latest.Version})";
            }
        }
        catch (Exception ex)
        {
            entry.Status = "Lỗi: " + ex.Message;
        }
        entry.LastCheckUtc = NowUtc;
        Save();
        RefreshList();
    }

    private async Task UpdateOneWithBusyAsync(TrackedMod entry)
    {
        if (_busy) return;
        _busy = true;
        SetUiBusy(true);
        try
        {
            await UpdateCoreAsync(entry, null);
            _host?.ShowToast($"Đã cập nhật «{entry.Name}» lên {entry.TrackedVersion}.");
        }
        catch (Exception ex)
        {
            entry.Status = "Lỗi cập nhật: " + ex.Message;
            Save();
            _host?.ShowToast($"Cập nhật «{entry.Name}» thất bại: {ex.Message}");
        }
        finally
        {
            _busy = false;
            SetUiBusy(false);
            RefreshList();
        }
    }

    private async Task UpdateCoreAsync(TrackedMod entry, GameBananaInfo? info)
    {
        if (!Directory.Exists(entry.TargetFolder))
            throw new InvalidOperationException("Thư mục mod không còn tồn tại: " + entry.TargetFolder);

        info ??= await GameBananaClient.GetInfoAsync(entry.Url);
        var latest = info.Latest ?? throw new InvalidOperationException("Không có file mới để tải.");

        var tempRoot = Path.Combine(_host?.PluginDataPath ?? Path.GetTempPath(),
            "Temp", Guid.NewGuid().ToString("N"));
        try
        {
            entry.Status = "Đang tải bản mới...";
            RefreshList();
            var zip = await GameBananaClient.DownloadAsync(latest, tempRoot);

            entry.Status = "Đang backup mod cũ...";
            RefreshList();
            var backup = ModFolderUpdater.Backup(entry.TargetFolder,
                Path.Combine(_host?.PluginDataPath ?? tempRoot, "Backups"));

            entry.Status = "Đang giải nén và thay thế...";
            RefreshList();
            var contentRoot = ModFolderUpdater.ExtractArchive(zip, Path.Combine(tempRoot, "extract"));
            ModFolderUpdater.ReplaceContents(entry.TargetFolder, contentRoot);

            entry.TrackedFileId = latest.Id;
            entry.TrackedVersion = latest.Version;
            entry.LatestFileId = latest.Id;
            entry.LatestVersion = latest.Version;
            entry.LastUpdateUtc = NowUtc;
            entry.Status = $"Đã cập nhật lên {latest.Version} • backup: {Path.GetFileName(backup)}";
            Save();
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private void StartTimer()
    {
        _timer = new Timer(_ => _ = AutoTickAsync(), null,
            TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
    }

    private async Task AutoTickAsync()
    {
        try
        {
            if (!_settings.AutoCheck) return;
            var now = NowUtc;
            if (_settings.LastAutoCheckUtc > 0 && now - _settings.LastAutoCheckUtc < 23 * 3600) return;

            // UI controls chỉ được đụng từ UI thread. Nếu plugin không lấy được
            // DispatcherQueue lúc nạp thì bỏ tick này thay vì gọi sai thread.
            if (_uiQueue is null) return;

            var tcs = new TaskCompletionSource();
            _uiQueue.TryEnqueue(async () =>
            {
                try { await CheckAllAsync(autoUpdate: true); tcs.TrySetResult(); }
                catch (Exception ex) { tcs.TrySetException(ex); }
            });
            await tcs.Task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _host?.Log("Auto check GameBanana lỗi: " + ex.Message);
        }
    }

    private void RefreshList()
    {
        if (_list is null) return;
        _list.Items.Clear();
        foreach (var entry in _settings.Entries) _list.Items.Add(CreateEntryRow(entry));
    }

    private void SetUiBusy(bool busy)
    {
        if (_checkButton is not null) _checkButton.IsEnabled = !busy;
        if (_addButton is not null) _addButton.IsEnabled = !busy;
    }

    private void SetStatus(string text)
    {
        if (_status is not null) _status.Text = text;
    }

    private void Save() => SettingsStore.Save(_settingsPath, _settings);

    private static TextBlock NewText(string text, double size, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap
    };
}
