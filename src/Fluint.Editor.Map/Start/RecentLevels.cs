//
// RecentLevels.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;
using Fluint.Layer.Windowing;

namespace Fluint.Editor.Map.Start;

/// <summary>The levels that were open last in this program, in any folder, each with a small picture of its 3D view.</summary>
/// <remarks>
///     They are only remembered: where a level is and what is in it, the folder of its project says. The picture is taken from the window a moment after a
///     level was opened and after it was saved, so nothing has to be drawn for it.
/// </remarks>
internal sealed class RecentLevels(LevelWorkspace workspace, IStateStore states, IWindowCapture? capture, ILevelViewRenderer? renderer, IBackground background)
{
    private const string Scope = "editor.start", Key = "levels", PictureKey = "picture.";
    private const int Most = 12;

    /// <summary>Of the small picture, in pixels.</summary>
    private const int Width = 320, Height = 200;

    /// <summary>Until a level that was just opened is there, with its textures.</summary>
    internal static readonly TimeSpan Settling = TimeSpan.FromSeconds(2);

    private IReadOnlyList<RecentLevel>? _all;
    private (LevelDocument? Level, string? Path, long Saved) _seen;
    private RecentLevel? _wanted;
    private DateTime _due;
    private (RecentLevel Level, MapPane Pane, Task<WindowImage> Image)? _taking;
    private (RecentLevel Level, IBackgroundWork Work)? _writing;
    private volatile byte[]? _written;

    /// <summary>Newest first. Those whose file is gone are left out.</summary>
    public IReadOnlyList<RecentLevel> All => _all ??= [.. Stored().Where(level => File.Exists(level.File))];

    /// <summary>Another picture is there for this one.</summary>
    public Action<RecentLevel>? Pictured
    {
        get;
        set;
    }

    /// <summary>Whether nothing in the folder is the work of the person yet, so that nobody would look for it.</summary>
    public Func<string, bool>? IsNothing
    {
        get;
        set;
    }

    /// <summary>The content of a <c>.png</c> file, or null.</summary>
    public byte[]? PictureOf(RecentLevel level)
    {
        return states.TryGet<byte[]>(Scope, PictureKey + level.File, out var png) ? png : null;
    }

    /// <summary>Looks again whether the files are there.</summary>
    public void Refresh()
    {
        _all = null;
    }

    /// <summary>Once per frame.</summary>
    /// <param name="isSeen">Whether the level can be seen now, with nothing over it.</param>
    /// <param name="now">The time.</param>
    public void Follow(bool isSeen, DateTime now)
    {
        var level = workspace.Current;
        var state = (level, level?.Path, level?.SavedRevision ?? 0);
        if (state != _seen)
        {
            _seen = state;
            _wanted = null; // Nothing is over yet that began with another level.
            if (level is { Path: { } path, IsPrefab: false, Sharing: null } && IsNothing?.Invoke(workspace.ProjectFolder) != true)
            {
                _wanted = Remember(new RecentLevel(workspace.ProjectFolder, path, now));
                _due = now + Settling;
            }
        }

        if (_wanted is { } wanted && isSeen && now >= _due && _taking == null && _writing == null)
        {
            _wanted = null;
            if (capture != null && renderer != null && workspace.Map.FindView(nameof(LevelView.Perspective)) is { } view && workspace.Map.Panes.TryGetValue(view, out var pane))
            {
                _taking = (wanted, pane, capture.CaptureAsync());
            }
        }

        FollowPicture();
    }

    private void FollowPicture()
    {
        if (_taking is { Image.IsCompleted: true } taken)
        {
            _taking = null;
            if (taken.Image.IsCompletedSuccessfully)
            {
                var (image, pane) = (taken.Image.Result, taken.Pane);
                _writing = (taken.Level, background.Start("Small picture", () =>
                {
                    _written = renderer!.ToPng(Shrink(image, pane));
                    return false;
                }));
            }
        }

        if (_writing is { Work.HasEnded: true } written)
        {
            _writing = null;
            if (_written is { } png)
            {
                _written = null;
                states.Set(Scope, PictureKey + written.Level.File, png);
                Pictured?.Invoke(written.Level);
            }
        }
    }

    /// <summary>The middle of a part of the window, in the shape of the small picture. Each of its pixels is the average of those it stands for.</summary>
    internal static LevelImage Shrink(WindowImage window, MapPane pane)
    {
        var (left, top) = (pane.Position.X * window.Scale.X, pane.Position.Y * window.Scale.Y);
        var (width, height) = (pane.Size.X * window.Scale.X, pane.Size.Y * window.Scale.Y);
        var step = Math.Min(width / Width, height / Height);
        (left, top) = (left + (width - step * Width) / 2, top + (height - step * Height) / 2);
        var pixels = new byte[Width * Height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var (fromX, toX) = Span(left, x, step, window.Width);
                var (fromY, toY) = Span(top, y, step, window.Height);
                var (red, green, blue) = (0, 0, 0);
                for (var row = fromY; row < toY; row++)
                {
                    for (var column = fromX; column < toX; column++)
                    {
                        var at = (row * window.Width + column) * 4;
                        (red, green, blue) = (red + window.Pixels[at], green + window.Pixels[at + 1], blue + window.Pixels[at + 2]);
                    }
                }

                var (count, to) = ((toX - fromX) * (toY - fromY), (y * Width + x) * 4);
                (pixels[to], pixels[to + 1], pixels[to + 2], pixels[to + 3]) = ((byte)(red / count), (byte)(green / count), (byte)(blue / count), 255);
            }
        }

        return new LevelImage(Width, Height, pixels, []);

        static (int From, int To) Span(float start, int number, float step, int size)
        {
            var from = Math.Clamp((int)(start + number * step), 0, size - 1);
            return (from, Math.Clamp((int)(start + (number + 1) * step), from + 1, size));
        }
    }

    private RecentLevel Remember(RecentLevel level)
    {
        // What is gone now may be on a disk that comes back, so it keeps its place in the list.
        var before = Stored();
        List<RecentLevel> all = [level, .. before.Where(other => other.File != level.File)];
        foreach (var old in all.Skip(Most))
        {
            states.Remove(Scope, PictureKey + old.File);
        }

        states.Set(Scope, Key, all.Take(Most).ToList());
        _all = null;
        return level;
    }

    private List<RecentLevel> Stored()
    {
        return states.TryGet<List<RecentLevel>>(Scope, Key, out var stored) ? [.. stored.Where(level => level is { Folder: not null, Path: not null })] : [];
    }
}

/// <param name="Folder">Of the project.</param>
/// <param name="Path">Of the level in it.</param>
/// <param name="Opened">When, in universal time.</param>
internal sealed record RecentLevel(string Folder, string Path, DateTime Opened)
{
    /// <summary>The whole path of the level.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string File => System.IO.Path.Combine(Folder, Path);
}
