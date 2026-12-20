using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class ModManagementPage : Page, ICachedPage
{
    public ModManagementViewModel Vm { get; private set; } = null!;
    private readonly PickerService _picker = App.Services.GetRequiredService<PickerService>();
    public ModManagementPage()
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
        string category;
        string? focusEntity = null;
        string? focusMod = null;
        if (parameter is ValueTuple<string, string, string> nav3)
        {
            category = nav3.Item1;
            focusEntity = nav3.Item2;
            focusMod = nav3.Item3;
        }
        else if (parameter is ValueTuple<string, string> nav)
        {
            category = nav.Item1;
            focusEntity = nav.Item2;
        }
        else
        {
            category = parameter as string ?? "characters";
        }
        if (Vm is null)
        {
            Vm = new ModManagementViewModel(
                App.Services.GetRequiredService<AppStateService>(),
                App.Services.GetRequiredService<JunctionService>(),
                App.Services.GetRequiredService<ModFileService>(),
                App.Services.GetRequiredService<ToastService>(),
                App.Services.GetRequiredService<ShellUtilityService>(),
                App.Services.GetRequiredService<ThumbnailService>(),
                App.Services.GetRequiredService<ModIndividualFixService>(),
                App.Services.GetRequiredService<ModFixerToolService>(),
                App.Services.GetRequiredService<EffectsDataService>(),
                category);
            Bindings.Update();
        }
        else
        {
            Vm.Attach();
            Vm.Refresh();
        }
        if (focusEntity != null)
        {
            foreach (var entity in Vm.Entities)
            {
                if (entity.Name == focusEntity) { Vm.SelectedEntity = entity; break; }
            }
            Bindings.Update();
        }
        if (focusMod != null) ScrollToModWhenReady(focusMod);
    }
    private string? _pendingScrollMod;
    private void ScrollToModWhenReady(string modName)
    {
        _pendingScrollMod = modName;
        if (ModList is null) return;
        if (ModList.IsLoaded) ScrollToPendingMod();
        else ModList.Loaded += (_, _) => ScrollToPendingMod();
    }
    private void ScrollToPendingMod()
    {
        if (_pendingScrollMod == null || ModList is null || Vm?.SelectedEntity is null) return;
        var target = Vm.SelectedEntity.Mods.FirstOrDefault(m => m.Name == _pendingScrollMod);
        _pendingScrollMod = null;
        if (target == null) return;
        try
        {
            ModList.ScrollIntoView(target, ScrollIntoViewAlignment.Leading);
            ModList.UpdateLayout();
        }
        catch
        {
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
    private void EntitySortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm == null) return;
        if (EntitySortCombo.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<EntitySortMode>(tag, out var mode))
        {
            Vm.SortMode = mode;
        }
    }
    private async void AddCharacterButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { PlaceholderText = Loc.T("Tên nhân vật / vũ khí / hiệu ứng...") };
        var iconPathText = new TextBlock { Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AppAccentBrush"], Margin = new Thickness(0, 6, 0, 0) };
        string? pickedIcon = null;
        var pickIconBtn = new Button { Content = Loc.T("🖼️ Chọn icon (tuỳ chọn)"), Margin = new Thickness(0, 6, 0, 0) };
        pickIconBtn.Click += async (_, _) =>
        {
            try
            {
                var path = await _picker.PickImageAsync(App.MainWindow);
                if (path != null) { pickedIcon = path; iconPathText.Text = path; }
            }
            catch (Exception ex) { Vm.StatusText = $"⚠️ {ex.Message}"; }
        };
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(nameBox);
        panel.Children.Add(pickIconBtn);
        panel.Children.Add(iconPathText);
        var dialog = new ContentDialog
        {
            Title = Loc.T("➕ Thêm mới"),
            Content = panel,
            PrimaryButtonText = Loc.T("Tạo"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            Vm.CreateEntity(nameBox.Text, pickedIcon);
        }
    }
    // ───────── Kéo thả file nén / thư mục mod vào thẻ DANH SÁCH MOD ─────────
    private void ModListCard_DragEnter(object sender, DragEventArgs e) => ModListCard_DragOver(sender, e);
    private void ModListCard_DragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            ModDropOverlay.Visibility = Visibility.Collapsed;
            return;
        }
        e.AcceptedOperation = DataPackageOperation.Copy;
        try
        {
            e.DragUIOverride.Caption = Loc.T("Thêm vào danh sách mod");
            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsGlyphVisible = true;
        }
        catch
        {
        }
        ModDropOverlay.Visibility = Visibility.Visible;
    }
    private void ModListCard_DragLeave(object sender, DragEventArgs e)
        => ModDropOverlay.Visibility = Visibility.Collapsed;
    private async void ModListCard_Drop(object sender, DragEventArgs e)
    {
        ModDropOverlay.Visibility = Visibility.Collapsed;
        try
        {
            if (Vm is null) return;
            if (Vm.SelectedEntity is null)
            {
                Vm.StatusText = Loc.T("Chọn một mục ở bên trái trước khi thả mod.");
                return;
            }
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var items = await e.DataView.GetStorageItemsAsync();
            if (items is null || items.Count == 0) return;
            var extractor = App.Services.GetRequiredService<ArchiveExtractService>();
            var added = 0;
            var skipped = 0;
            foreach (var item in items)
            {
                var path = item.Path;
                if (string.IsNullOrWhiteSpace(path)) continue;
                try
                {
                    if (System.IO.Directory.Exists(path))
                    {
                        await Vm.AddModToSelectedEntityAsync(path);
                        added++;
                    }
                    else if (ArchiveExtractService.IsArchive(path))
                    {
                        var extract = await Task.Run(() => extractor.Extract(path));
                        try { await Vm.AddModToSelectedEntityAsync(extract.ContentRoot); added++; }
                        finally { ArchiveExtractService.DeleteContainer(extract.TempContainer); }
                    }
                    else
                    {
                        skipped++;
                    }
                }
                catch (Exception ex)
                {
                    skipped++;
                    Vm.StatusText = Loc.Tf("⚠️ Không thêm được {0}: {1}",
                        System.IO.Path.GetFileName(path), ex.Message);
                }
            }
            if (added > 0)
            {
                Vm.StatusText = skipped == 0
                    ? Loc.Tf("✅ Đã thêm {0} mod.", added)
                    : Loc.Tf("⚠️ Đã thêm {0}/{1} mục (bỏ qua mục không phải file nén/thư mục).", added, added + skipped);
            }
            else if (skipped > 0)
            {
                Vm.StatusText = Loc.T("Chỉ nhận file nén (.zip, .rar, .7z…) hoặc thư mục mod.");
            }
        }
        catch (Exception ex)
        {
            Vm.StatusText = Loc.Tf("Lỗi khi thả mod: {0}", ex.Message);
        }
    }
    private async void AddModButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var fromArchive = await AskArchiveOrFolderAsync();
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
                        var extract = await Task.Run(() => extractor.Extract(archive));
                        try { await Vm.AddModToSelectedEntityAsync(extract.ContentRoot); added++; }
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
                await Vm.AddModToSelectedEntityAsync(folder);
            }
        }
        catch (Exception ex)
        {
            Vm.StatusText = Loc.Tf("Lỗi khi chọn/thêm mod: {0}", ex.Message);
        }
    }
    // ══════════════ THÊM HÀNG LOẠT MOD (chỉ tab Nhân vật) ══════════════
    /// <summary>
    /// Chọn một loạt file nén / thư mục mod, đọc các file .ini bên trong để biết mod
    /// thuộc nhân vật nào rồi tự xếp vào đúng thư mục nhân vật đó. Mod không khớp
    /// nhân vật nào sẽ hiện thành danh sách để người dùng chọn tay hoặc bỏ ra.
    /// </summary>
    private async void BulkAddModsButton_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        BulkModImportService? scanner = null;
        List<BulkModScanItem> items = new();
        try
        {
            var fromArchive = await AskArchiveOrFolderAsync();
            if (fromArchive is null) return;

            var archives = new List<string>();
            var folders = new List<string>();
            if (fromArchive == true)
            {
                archives = await _picker.PickFilesAsync(App.MainWindow, ArchiveExtractService.ArchiveExts);
                if (archives.Count == 0) return;
            }
            else
            {
                var folder = await _picker.PickFolderAsync(App.MainWindow);
                if (string.IsNullOrEmpty(folder)) return;
                folders.Add(folder);
            }

            Vm.StatusText = Loc.T("Đang giải nén và đọc file .ini của các mod...");
            scanner = new BulkModImportService();
            var entityNames = Vm.EntityNames;
            items = await Task.Run(() => scanner.Scan(archives, folders, entityNames));

            var broken = items.Where(i => i.Error is not null || string.IsNullOrWhiteSpace(i.SourceRoot)).ToList();
            var usable = items.Where(i => i.Error is null && !string.IsNullOrWhiteSpace(i.SourceRoot)).ToList();
            if (usable.Count == 0)
            {
                BulkModImportService.Cleanup(items);
                await ShowBulkMessageAsync(
                    Loc.T("⚠️ Không có mod nào được thêm"),
                    broken.Count == 0
                        ? Loc.T("Không tìm thấy mod nào trong mục bạn chọn.")
                        : Loc.Tf("Không đọc được {0} mục đã chọn:\n\n{1}",
                            broken.Count, string.Join("\n", broken.Take(12).Select(b => $"• {b.ModName}: {b.Error}"))));
                Vm.StatusText = Loc.T("Không có mod nào được thêm.");
                return;
            }

            var unmatched = usable.Where(i => !i.IsMatched).ToList();
            var assignments = new List<(BulkModScanItem Item, string EntityName)>();
            foreach (var item in usable.Where(i => i.IsMatched))
                assignments.Add((item, item.MatchedEntity!));

            if (unmatched.Count > 0)
            {
                var chosen = await AskUnmatchedTargetsAsync(unmatched, usable.Count - unmatched.Count);
                if (chosen is null)
                {
                    BulkModImportService.Cleanup(items);
                    Vm.StatusText = Loc.T("Đã huỷ thêm hàng loạt.");
                    return;
                }
                assignments.AddRange(chosen);
            }

            if (assignments.Count == 0)
            {
                BulkModImportService.Cleanup(items);
                Vm.StatusText = Loc.T("Không có mod nào được thêm.");
                return;
            }

            var summary = await Vm.AddModsBulkAsync(assignments);
            BulkModImportService.Cleanup(items);

            var detail = summary.Failures.Count == 0
                ? Loc.Tf("✅ Đã thêm {0} mod vào đúng nhân vật.", summary.Added)
                : Loc.Tf("Đã thêm {0} mod, {1} mod lỗi:\n\n{2}",
                    summary.Added, summary.Failures.Count,
                    string.Join("\n", summary.Failures.Take(12).Select(f => "• " + f)));
            App.Services.GetRequiredService<ToastService>().Show(
                summary.Failures.Count == 0
                    ? Loc.Tf("📥 Đã thêm {0} mod", summary.Added)
                    : Loc.Tf("⚠️ Thêm được {0} mod, lỗi {1}", summary.Added, summary.Failures.Count),
                isError: summary.Failures.Count > 0);
            if (summary.Failures.Count > 0)
                await ShowBulkMessageAsync(Loc.T("⚠️ Kết quả thêm hàng loạt"), detail);
        }
        catch (Exception ex)
        {
            BulkModImportService.Cleanup(items);
            Vm.StatusText = Loc.Tf("Lỗi thêm hàng loạt: {0}", ex.Message);
        }
        finally
        {
            _ = scanner; // giữ tham chiếu rõ ràng cho dễ đọc
        }
    }

    /// <summary>
    /// Bảng chọn nhân vật cho các mod không khớp. Trả về null nếu người dùng huỷ;
    /// ngược lại là danh sách mod kèm nhân vật đã chọn (mod bị bỏ qua không có mặt).
    /// </summary>
    private async Task<List<(BulkModScanItem Item, string EntityName)>?> AskUnmatchedTargetsAsync(
        List<BulkModScanItem> unmatched, int autoMatchedCount)
    {
        var entityNames = Vm.EntityNames;
        var rows = new List<(ComboBox Box, BulkModScanItem Item)>();
        var list = new StackPanel { Spacing = 6 };

        var header = new TextBlock
        {
            Text = autoMatchedCount > 0
                ? Loc.Tf("✅ Tự khớp được {0} mod.\n⚠️ {1} mod dưới đây không khớp nhân vật nào — chọn nhân vật cho từng mod, hoặc để \"Bỏ qua\" để không thêm.", autoMatchedCount, unmatched.Count)
                : Loc.Tf("⚠️ Không mod nào khớp nhân vật nào ({0} mod). Chọn nhân vật cho từng mod, hoặc để \"Bỏ qua\" để không thêm.", unmatched.Count),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4)
        };
        list.Children.Add(header);

        foreach (var item in unmatched)
        {
            var box = new ComboBox
            {
                MinWidth = 200,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            box.Items.Add(Loc.T("— Bỏ qua (không thêm) —"));
            foreach (var name in entityNames) box.Items.Add(name);
            box.SelectedIndex = 0;

            var nameText = new TextBlock
            {
                Text = item.ModName,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1
            };
            var hintText = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.DetectedName)
                    ? Loc.T("Không đọc được tên nhân vật từ file .ini")
                    : Loc.Tf("Đọc được: \"{0}\"", item.DetectedName),
                FontSize = 11,
                Opacity = 0.7,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1
            };
            var left = new StackPanel { Spacing = 1 };
            left.Children.Add(nameText);
            left.Children.Add(hintText);

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(box, 1);
            row.Children.Add(left);
            row.Children.Add(box);
            list.Children.Add(row);
            rows.Add((box, item));
        }

        var scroll = new ScrollViewer
        {
            Content = list,
            MaxHeight = 380,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Width = 620
        };

        var dialog = new ContentDialog
        {
            Title = Loc.T("📥 Thêm hàng loạt mod"),
            Content = scroll,
            PrimaryButtonText = Loc.Tf("Thêm {0} mod đã chọn", unmatched.Count),
            CloseButtonText = Loc.T("Huỷ"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;

        var result = new List<(BulkModScanItem Item, string EntityName)>();
        foreach (var (box, item) in rows)
        {
            if (box.SelectedIndex <= 0) continue;           // 0 = bỏ qua
            result.Add((item, entityNames[box.SelectedIndex - 1]));
        }
        return result;
    }

    private async Task ShowBulkMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer
            {
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                MaxHeight = 380,
                Width = 560,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            },
            CloseButtonText = Loc.T("Đóng"),
            XamlRoot = this.XamlRoot
        };
        await dialog.ShowAsync();
    }

    private async Task<bool?> AskArchiveOrFolderAsync()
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
        return await dialog.ShowAsync() switch
        {
            ContentDialogResult.Primary => true,
            ContentDialogResult.Secondary => false,
            _ => (bool?)null
        };
    }
    private void ModCard_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is Border { Tag: ModItemVm modVm })
        {
            modVm.IsEnabled = !modVm.IsEnabled;
            Vm.ToggleModCommand.Execute(modVm);
        }
    }
    private void EntityPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: EntityGroupVm entityVm })
            Vm.TogglePinEntityCommand.Execute(entityVm);
    }

    /// <summary>
    /// Bấm vào thẻ nhân vật/vũ khí/hiệu ứng để chọn mục đó.
    /// Danh sách dùng SelectionMode="None" vì ô chọn mặc định của GridView là một
    /// khung trắng xấu — nay việc chọn do quầng sáng của thẻ đảm nhiệm.
    /// </summary>
    private void EntityCard_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EntityGroupVm entityVm })
            Vm.SelectedEntity = entityVm;
    }
    private async void RenameSelectedEntity_Click(object sender, RoutedEventArgs e)
        => await ShowRenameEntityDialogAsync(Vm.SelectedEntity);
    private async void EntityRename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: EntityGroupVm entityVm }) return;
        Vm.SelectedEntity = entityVm;
        await ShowRenameEntityDialogAsync(entityVm);
    }
    private async Task ShowRenameEntityDialogAsync(EntityGroupVm? entityVm)
    {
        if (entityVm == null) return;
        var nameBox = new TextBox { Text = entityVm.Name, PlaceholderText = Loc.T("Tên mới...") };
        nameBox.SelectAll();
        var note = new TextBlock
        {
            Text = Loc.T("Thư mục mod trên đĩa, danh sách ghim và các nhóm chứa mục này sẽ được cập nhật theo tên mới."),
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AppAccentBrush"],
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(nameBox);
        panel.Children.Add(note);
        var dialog = new ContentDialog
        {
            Title = Loc.Tf("✏️ Sửa tên \"{0}\"", entityVm.Name),
            Content = panel,
            PrimaryButtonText = Loc.T("Lưu"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
            await Vm.RenameEntityAsync(entityVm, nameBox.Text);
    }
    private async void DeleteSelectedEntity_Click(object sender, RoutedEventArgs e)
        => await ShowDeleteEntityDialogAsync(Vm.SelectedEntity);
    private async void DownloadEffectsData_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null || Vm.IsDownloadingEffectsData) return;
        var target = EffectsDataService.ResolveEffectsPath(Vm.DataPath);
        var dialog = new ContentDialog
        {
            Title = Loc.T("Tải dữ liệu hiệu ứng mới nhất?"),
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = Loc.T("Launcher sẽ tải bộ dữ liệu hiệu ứng từ GitHub rồi ghi đè những file trùng tên trong:\n\n")
                       + target
                       + "\n\nMod bạn tự thêm (không nằm trong bộ dữ liệu) vẫn được giữ nguyên. "
                       + "Dùng nút này khi dữ liệu hiệu ứng bị hỏng, thiếu file, hoặc nhà phát hành vừa cập nhật bộ mới."
            },
            PrimaryButtonText = Loc.T("Tải và ghi đè"),
            CloseButtonText = Loc.T("Huỷ"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await Vm.DownloadEffectsDataAsync();
    }
    private async void EntityDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: EntityGroupVm entityVm }) return;
        Vm.SelectedEntity = entityVm;
        await ShowDeleteEntityDialogAsync(entityVm);
    }
    private async Task ShowDeleteEntityDialogAsync(EntityGroupVm? entityVm)
    {
        if (entityVm == null) return;
        var previewGrid = new Grid();
        if (entityVm.DisplayImage is { } entityImage)
        {
            previewGrid.Children.Add(new Image { Source = entityImage, Stretch = Stretch.UniformToFill });
        }
        else
        {
            previewGrid.Children.Add(new FontIcon
            {
                Glyph = "\uE77B",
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
            Text = entityVm.Name,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextPrimaryBrush"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        var messageBlock = new TextBlock
        {
            Text = Loc.Tf("Mục này có {0} mod. Toàn bộ mod sẽ bị tắt (nếu đang bật) và chuyển vào Thùng rác — có thể khôi phục từng mod sau trong tab Thùng rác.", entityVm.Mods.Count),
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
            Title = Loc.T("🗑️ Xoá mục này?"),
            Content = panel,
            PrimaryButtonText = Loc.T("Xác nhận"),
            PrimaryButtonStyle = confirmStyle,
            CloseButtonText = Loc.T("Suy nghĩ lại 🤔"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
            await Vm.DeleteEntityAsync(entityVm);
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
        await ShareModAsync(modVm);
    }
    private async Task ShareModAsync(ModItemVm modVm)
    {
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
    private async void EntityChangeIcon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: EntityGroupVm entityVm }) return;
        try
        {
            var path = await _picker.PickImageAsync(App.MainWindow);
            if (path != null) await Vm.ChangeEntityIconAsync(entityVm, path);
        }
        catch (Exception ex) { Vm.StatusText = $"⚠️ {ex.Message}"; }
    }
    private async void ModDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ModItemVm modVm }) return;
        var entityVm = Vm.SelectedEntity;
        var previewGrid = new Grid();
        if (entityVm?.DisplayImage is { } entityImage)
        {
            previewGrid.Children.Add(new Image { Source = entityImage, Stretch = Stretch.UniformToFill });
        }
        else
        {
            previewGrid.Children.Add(new FontIcon
            {
                Glyph = "\uE77B",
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
            Text = modVm.Name,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextPrimaryBrush"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        var messageBlock = new TextBlock
        {
            Text = Loc.Tf("Mod của \"{0}\" sẽ bị tắt (nếu đang bật) và chuyển vào Thùng rác — không xoá vĩnh viễn ngay, bạn có thể nhờ hỗ trợ khôi phục thủ công nếu bấm nhầm.", entityVm?.Name),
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
            Title = Loc.T("🗑️ Xoá mod?"),
            Content = panel,
            PrimaryButtonText = Loc.T("Xác nhận"),
            PrimaryButtonStyle = confirmStyle,
            CloseButtonText = Loc.T("Suy nghĩ lại 🤔"),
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
        await ShowKeyDialogAsync(modVm);
    }
    internal static async Task ShowKeyDialogAsync(
        Microsoft.UI.Xaml.XamlRoot xamlRoot, ModItemVm modVm,
        ModKeyService keyService, GlobalKeyboardHookService hook, IKeyStatusHost statusHost)
    {
        statusHost.StatusText = Loc.Tf("Đang quét key trong \"{0}\"...", modVm.Name);
        ModKeyScanResult scan;
        try
        {
            scan = await Task.Run(() => keyService.ScanMod(modVm.Folder));
        }
        catch (Exception ex)
        {
            var detail = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            statusHost.StatusText = Loc.Tf("Lỗi quét key của \"{0}\": {1}", modVm.Name, detail);
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.Tf("⚠️ Không quét được key của mod \"{0}\": {1}", modVm.Name, detail), isError: true);
            return;
        }
        statusHost.StatusText = scan.Keys.Count == 0
            ? Loc.Tf("Không tìm thấy key nào trong mod \"{0}\".", modVm.Name)
            : Loc.Tf("Tìm thấy {0} key trong mod \"{1}\" — sửa xong bấm \"Lưu thay đổi\".", scan.Keys.Count, modVm.Name);
        var dialog = new ModKeyDialog(modVm.Name, scan, hook) { XamlRoot = xamlRoot };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary || scan.Keys.Count == 0) return;
        dialog.CollectEdits();
        if (dialog.Edits.Count == 0)
        {
            statusHost.StatusText = Loc.Tf("Bạn chưa đổi key nào của \"{0}\".", modVm.Name);
            App.Services.GetRequiredService<ToastService>().Show("Bạn chưa đổi key nào.");
            return;
        }
        statusHost.StatusText = Loc.Tf("Đang lưu {0} thay đổi key vào file ini của \"{1}\"...", dialog.Edits.Count, modVm.Name);
        ModKeyApplySummary summary;
        try
        {
            var edits = dialog.Edits;
            var includeDuplicates = dialog.IncludeDuplicates;
            summary = await Task.Run(() => keyService.ApplyKeyChanges(modVm.Folder, edits, includeDuplicates));
        }
        catch (Exception ex)
        {
            var detail = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            statusHost.StatusText = Loc.Tf("Lỗi lưu key của \"{0}\": {1}", modVm.Name, detail);
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.Tf("⚠️ Không lưu được key của mod \"{0}\": {1}", modVm.Name, detail), isError: true);
            return;
        }
        foreach (var warning in dialog.Warnings) summary.Warnings.Add(warning);
        if (summary.ChangedFiles > 0)
        {
            App.Services.GetRequiredService<ShellUtilityService>().PressF10();
            statusHost.StatusText = Loc.Tf("Đã sửa {0} dòng key trong {1} file của \"{2}\".", summary.ChangedLines, summary.ChangedFiles, modVm.Name);
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.Tf("⌨️ Đã sửa {0} dòng key trong {1} file của \"{2}\"", summary.ChangedLines, summary.ChangedFiles, modVm.Name));
        }
        else
        {
            statusHost.StatusText = Loc.Tf("Không có dòng key nào được sửa trong \"{0}\".", modVm.Name);
        }
        foreach (var warning in summary.Warnings)
            App.Services.GetRequiredService<ToastService>().Show($"⚠️ {warning}", isError: true);
    }
    private Task ShowKeyDialogAsync(ModItemVm modVm)
        => ShowKeyDialogAsync(XamlRoot, modVm,
            App.Services.GetRequiredService<ModKeyService>(),
            App.Services.GetRequiredService<GlobalKeyboardHookService>(),
            Vm);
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
