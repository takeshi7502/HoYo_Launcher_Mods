using System;
using Microsoft.UI.Xaml;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Publishes the translation table into <see cref="Application.Resources"/> so that
/// XAML can use {StaticResource 'Vietnamese source text'} anywhere.
///
/// The dictionary is built at runtime from i18n/strings.json instead of generated
/// XAML files: the table stays the single source of truth, every key that the XAML
/// references is guaranteed to exist (missing translations fall back to Vietnamese),
/// and switching language is a single dictionary swap.
/// </summary>
public static class LocalizationResources
{
    private static ResourceDictionary? _active;
    private static bool _retryQueued;

    /// <summary>Dictionary currently merged into Application.Resources, if any.</summary>
    public static ResourceDictionary? Active => _active;

    /// <summary>
    /// Replaces the previously published dictionary with one for <paramref name="language"/>.
    /// Already-parsed pages keep their old strings; callers must reload the shell
    /// (see MainWindow.ReloadForLanguage) to re-parse the visual tree.
    ///
    /// Must be called on the UI thread once the XAML runtime is up. Touching
    /// Application.Resources too early (e.g. from the App constructor) throws
    /// COMException 0x8000FFFF, so a failure is retried once on the UI queue
    /// instead of leaving every {StaticResource} unresolved.
    /// </summary>
    public static void Apply(AppLanguage language)
    {
        var app = Application.Current;
        if (app is null) return;
        try
        {
            Publish(app, language);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Loc.Apply", ex);
            QueueRetry(app, language);
        }
    }

    private static void QueueRetry(Application app, AppLanguage language)
    {
        if (_retryQueued) return;
        try
        {
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            if (queue is null) return;
            _retryQueued = true;
            queue.TryEnqueue(() =>
            {
                _retryQueued = false;
                try
                {
                    Publish(app, language);
                }
                catch (Exception retryEx)
                {
                    DiagnosticsLog.Append("Loc.Apply(Retry)", retryEx);
                }
            });
        }
        catch (Exception ex)
        {
            _retryQueued = false;
            DiagnosticsLog.Append("Loc.Apply(QueueRetry)", ex);
        }
    }

    private static void Publish(Application app, AppLanguage language)
    {
        var merged = app.Resources.MergedDictionaries;
        if (_active is not null)
        {
            for (var i = merged.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(merged[i], _active)) merged.RemoveAt(i);
            }
            _active = null;
        }
        var dictionary = Build(language);
        if (dictionary.Count == 0)
        {
            DiagnosticsLog.Append("Loc.Apply", new InvalidOperationException(
                "Translation table is empty — i18n/strings.json could not be read. " +
                "XAML {StaticResource} lookups will fail."));
            return;
        }
        merged.Add(dictionary);
        _active = dictionary;
    }

    /// <summary>Builds a ResourceDictionary holding every key resolved for <paramref name="language"/>.</summary>
    public static ResourceDictionary Build(AppLanguage language)
    {
        var dictionary = new ResourceDictionary();
        foreach (var pair in Loc.AllStrings(language))
        {
            if (string.IsNullOrEmpty(pair.Key)) continue;
            if (dictionary.ContainsKey(pair.Key)) continue;
            dictionary.Add(pair.Key, pair.Value);
        }
        return dictionary;
    }
}
