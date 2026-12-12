using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;

namespace DrakesReskinIt;

/// <summary>
/// Favourite looks and the most recently applied ones, kept on this PC like presets (not synced).
/// File: <c>BepInEx/config/DrakesReskinIt.favorites.txt</c>, lines <c>f&lt;TAB&gt;ref</c> and <c>r&lt;TAB&gt;ref</c>.
/// </summary>
internal static class ReskinFavorites
{
    const int MaxRecent = 24;
    static HashSet<string>? _favorites;
    static List<string>? _recent; // newest first

    static string FilePath => Path.Combine(Paths.ConfigPath, "DrakesReskinIt.favorites.txt");

    public static bool IsFavorite(string? sourceRef) => !string.IsNullOrEmpty(sourceRef) && Favorites.Contains(sourceRef!);

    /// <summary>Recent look refs, newest first.</summary>
    public static IReadOnlyList<string> Recent => _recent ?? Load().Recent;

    /// <summary>Flips the star; returns true when the look is now a favourite.</summary>
    public static bool Toggle(string sourceRef)
    {
        var set = Favorites;
        var now = set.Add(sourceRef);
        if (!now)
            set.Remove(sourceRef);
        Write();
        return now;
    }

    public static void AddRecent(string? sourceRef)
    {
        if (string.IsNullOrEmpty(sourceRef))
            return;
        var list = _recent ?? Load().Recent;
        list.RemoveAll(r => r == sourceRef);
        list.Insert(0, sourceRef!);
        if (list.Count > MaxRecent)
            list.RemoveRange(MaxRecent, list.Count - MaxRecent);
        Write();
    }

    /// <summary>Forget the recent list (used by tests to start clean).</summary>
    public static void ClearRecent()
    {
        (_recent ?? Load().Recent).Clear();
        Write();
    }

    static HashSet<string> Favorites => _favorites ?? Load().Fav;

    static (HashSet<string> Fav, List<string> Recent) Load()
    {
        _favorites = new HashSet<string>();
        _recent = new List<string>();
        try
        {
            if (File.Exists(FilePath))
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var f = line.Split('\t');
                    if (f.Length < 2 || f[1].Length == 0)
                        continue;
                    if (f[0] == "f") _favorites.Add(f[1]);
                    else if (f[0] == "r" && !_recent.Contains(f[1])) _recent.Add(f[1]);
                }
        }
        catch (Exception ex)
        {
            ReskinItPlugin.Log?.LogWarning($"Could not read favorites ({FilePath}): {ex.Message}");
        }
        return (_favorites, _recent);
    }

    static void Write()
    {
        try
        {
            var lines = Favorites.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Select(x => "f\t" + x)
                .Concat(Recent.Select(x => "r\t" + x));
            File.WriteAllLines(FilePath, lines);
        }
        catch (Exception ex)
        {
            ReskinItPlugin.Log?.LogWarning($"Could not save favorites ({FilePath}): {ex.Message}");
        }
    }
}
