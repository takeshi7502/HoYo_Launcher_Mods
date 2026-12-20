using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Controls;

namespace HoYoLauncherModsWinUI.Services;

public interface ICachedPage
{
    void Activate(object? parameter);
    void Deactivate();
}

public sealed class PageCacheService
{
    private readonly Dictionary<string, Page> _pages = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();
    private readonly Dictionary<string, LinkedListNode<string>> _nodes = new(StringComparer.Ordinal);
    private int _capacity = 6;
    private string? _pinned;

    public int Capacity
    {
        get => _capacity;
        set
        {
            _capacity = Math.Max(1, value);
            Trim();
        }
    }

    public int Count => _pages.Count;

    public IEnumerable<Page> Pages => _pages.Values;

    public Page GetOrCreate(string key, Func<Page> factory)
    {
        if (_pages.TryGetValue(key, out var existing))
        {
            Touch(key);
            return existing;
        }
        var page = factory();
        _pages[key] = page;
        _nodes[key] = _order.AddLast(key);
        Trim();
        return page;
    }

    public bool Contains(string key) => _pages.ContainsKey(key);

    public bool TryGet(string key, out Page page)    {
        if (_pages.TryGetValue(key, out var found))
        {
            Touch(key);
            page = found;
            return true;
        }
        page = null!;
        return false;
    }

    public bool Remove(string key, out Page? page)
    {
        if (!_pages.Remove(key, out var removed))
        {
            page = null;
            return false;
        }
        if (_nodes.Remove(key, out var node)) _order.Remove(node);
        page = removed;
        return true;
    }

    public void Clear()
    {
        _pages.Clear();
        _nodes.Clear();
        _order.Clear();
    }

    public void Pin(string? key) => _pinned = key;

    /// <summary>Bắn khi một trang bị đẩy khỏi kho (hết chỗ) — để gỡ khỏi cây giao diện.</summary>
    public event Action<string, Page>? Evicted;

    private void Touch(string key)
    {
        if (!_nodes.TryGetValue(key, out var node)) return;
        _order.Remove(node);
        _nodes[key] = _order.AddLast(key);
    }

    private void Trim()
    {
        while (_pages.Count > _capacity && _order.First is { } first)
        {
            var key = first.Value;
            if (string.Equals(key, _pinned, StringComparison.Ordinal))
            {
                _order.RemoveFirst();
                _nodes[key] = _order.AddLast(key);
                continue;
            }
            _order.RemoveFirst();
            _nodes.Remove(key);
            if (!_pages.Remove(key, out var evicted)) continue;
            if (evicted is ICachedPage cached)
            {
                try { cached.Deactivate(); }
                catch (Exception ex) { DiagnosticsLog.Append("PageCache.Trim", ex); }
            }
            try { Evicted?.Invoke(key, evicted); }
            catch (Exception ex) { DiagnosticsLog.Append("PageCache.Trim", ex); }
        }
    }
}
