using System;
using System.Collections.Generic;
using System.IO;
using Windows.Media.Core;
using Windows.Media.Playback;
namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Quản lý trình phát video nền launcher.
/// Gom mọi MediaPlayer đang chạy vào một danh sách để khi launcher thu nhỏ
/// xuống khay / chạy ngầm thì dừng hết video lại, không tốn CPU và không phát
/// nhạc lúc người dùng không nhìn thấy.
/// </summary>
public sealed class VideoMediaService
{
    public static readonly string[] VideoExtensions =
    {
        ".mp4", ".webm", ".mov", ".m4v", ".avi", ".mkv", ".wmv", ".flv", ".mpeg", ".mpg", ".3gp", ".ogv"
    };

    private readonly List<Entry> _entries = new();
    private bool _suspended;

    private sealed class Entry
    {
        public WeakReference<MediaPlayer> Player = null!;
        public bool WantPlay = true;
    }

    /// <summary>True nếu đường dẫn trỏ tới một tệp video.</summary>
    public static bool IsVideoPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return false;
            return VideoExtensions.Contains(ext.ToLowerInvariant());
        }
        catch { return false; }
    }

    /// <summary>
    /// Tạo MediaPlayer phát video từ tệp, tự lặp, mặc định tắt tiếng (video nền
    /// là hình ảnh trang trí, không nên có tiếng).
    /// </summary>
    public MediaPlayer CreatePlayer(string path, bool muted = true, bool loop = true)
    {
        var player = new MediaPlayer
        {
            IsLoopingEnabled = loop,
            AutoPlay = true,
            IsMuted = muted,
            Volume = muted ? 0 : 0.6
        };
        try
        {
            player.Source = MediaSource.CreateFromUri(new Uri(path, UriKind.Absolute));
        }
        catch { }
        Register(player);
        return player;
    }

    public void Register(MediaPlayer player)
    {
        if (player == null) return;
        lock (_entries)
        {
            _entries.RemoveAll(e => !e.Player.TryGetTarget(out _));
            if (_entries.Any(e => e.Player.TryGetTarget(out var p) && ReferenceEquals(p, player))) return;
            _entries.Add(new Entry { Player = new WeakReference<MediaPlayer>(player) });
        }
        // Đang tạo video lúc launcher đã ẩn → phải đứng im ngay, không tự phát.
        if (_suspended)
        {
            try { player.Pause(); } catch { }
        }
    }

    public void Unregister(MediaPlayer? player)
    {
        if (player == null) return;
        lock (_entries)
        {
            _entries.RemoveAll(e => !e.Player.TryGetTarget(out var p) || ReferenceEquals(p, player));
        }
    }

    /// <summary>True nếu hiện tại đang tạm dừng toàn bộ video.</summary>
    public bool IsSuspended => _suspended;

    /// <summary>
    /// Tạm dừng / tiếp tục mọi video đang chạy. Dùng khi launcher thu nhỏ xuống
    /// khay hoặc chạy ngầm.
    /// </summary>
    public void SetSuspended(bool suspended)
    {
        var changed = _suspended != suspended;
        _suspended = suspended;
        if (changed)
            DiagnosticsLog.Append("Video", suspended ? "TẠM DỪNG toàn bộ video" : "tiếp tục phát video");

        // KHÔNG return sớm ở nhánh "tiếp tục phát". MediaPlayerElement tự gọi
        // Pause() khi cửa sổ bị minimize / ẩn, trong khi biến _suspended vẫn là
        // false (trình phát bị dừng ngoài tầm kiểm soát của service này). Vì thế
        // khi bật lại cửa sổ, SetSuspended(false) trước đây bị bỏ qua hoàn toàn
        // → video đứng im. Giờ mỗi lần "áp lại trạng thái" đều kiểm tra trạng
        // thái THẬT của từng player và gọi Play() nếu nó đang không phát.
        List<Entry> snapshot;
        lock (_entries) snapshot = new List<Entry>(_entries);
        foreach (var entry in snapshot)
        {
            if (!entry.Player.TryGetTarget(out var player)) continue;
            try
            {
                if (suspended)
                {
                    player.Pause();
                    continue;
                }
                if (!entry.WantPlay) continue;
                var state = player.PlaybackSession?.PlaybackState ?? MediaPlaybackState.None;
                if (state is MediaPlaybackState.Playing
                    or MediaPlaybackState.Buffering
                    or MediaPlaybackState.Opening) continue;
                player.Play();
            }
            catch { }
        }
    }

    /// <summary>Đóng và bỏ đăng ký một trình phát (khi đổi nguồn video).</summary>
    public void DisposePlayer(MediaPlayer? player)
    {
        if (player == null) return;
        Unregister(player);
        try { player.Source = null; } catch { }
    }
}
