//
// Theme.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Fluint.Layer.Commands;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.UI;

namespace Fluint.Configuration.Base;

/// <summary>Keeps the theme, its undo history and its file in step.</summary>
/// <remarks>
///     A person may edit the file while the program runs. That counts as a change like any other: it shows at once and can be
///     undone. So the file is looked at a few times per second, when somebody reads the theme.
/// </remarks>
public sealed class Theme : ITheme
{
    private const int MaximumHistory = 100;
    private const string TheFile = "The theme file";

    // In milliseconds. A file is only read when it stayed the same between two looks, because an editor may still be writing.
    private readonly int _interval;

    private readonly ThemeFile _file;

    // Commands run on the main thread when there is a window, and on whatever thread asks when there is none.
    private readonly Lock _gate = new();
    private readonly List<(ThemeValues Before, string What)> _history = [];
    private readonly ILogger? _logger;

    // Reported after the lock is released, because a logger can call anything. See ConfigurationManager.
    private readonly List<(string Text, bool IsProblem)> _messages = [];

    private volatile ThemeValues _current;
    private volatile ThemeChange? _lastChange;
    private long _lookedAt;
    private string? _problem;
    private object? _readStamp;
    private object? _seenStamp;

    public Theme(ILogger? logger = null) : this(ConfigurationManager.DefaultRootDirectory, logger)
    {
    }

    /// <summary>For tests: any folder, and how often to look at the file.</summary>
    internal Theme(string root, ILogger? logger, int interval = 250)
    {
        (_file, _logger, _interval) = (new ThemeFile(Path.Combine(root, "UI", "ThemeConfiguration.json")), logger, interval);
        _current = new ThemeValues();
        try
        {
            _current = _file.Start(_current, 1, Warn);
        }
        catch (ThemeException exception)
        {
            _problem = exception.Message;
            Warn($"{exception.Message} The defaults are used, and the file is left as it is.");
        }

        _readStamp = _seenStamp = _file.Stamp();
        _lookedAt = Environment.TickCount64;
        Report();
    }

    public ThemeValues Current
    {
        get
        {
            if (Environment.TickCount64 - Interlocked.Read(ref _lookedAt) >= _interval)
            {
                lock (_gate)
                {
                    Interlocked.Exchange(ref _lookedAt, Environment.TickCount64);
                    var stamp = _file.Stamp();
                    if (Equals(stamp, _seenStamp))
                    {
                        Follow(stamp);
                    }

                    _seenStamp = stamp;
                }

                Report();
            }

            return _current;
        }
    }

    public ThemeChange? LastChange => _lastChange;

    public ThemeChange? Set(IEnumerable<KeyValuePair<string, string>> values, string by)
    {
        var changes = new Dictionary<ThemeRole, string>();
        foreach (var (name, text) in values)
        {
            if (!changes.TryAdd(RoleOf(name), text))
            {
                throw new ThemeException($"{RoleOf(name).Name} was given twice.");
            }
        }

        return Change(changes, what => $"{by} changed {what}.");
    }

    public ThemeChange? Reset(IReadOnlyCollection<string> roles, string by)
    {
        var changes = (roles.Count == 0 ? ThemeRole.All : roles.Select(RoleOf).Distinct()).ToDictionary(role => role, role => role.Default);
        return Change(changes, what => $"{by} reset {what}.");
    }

    public ThemeChange Undo(string by)
    {
        return Locked(() =>
        {
            if (_history.Count == 0)
            {
                throw new ThemeException("There is no change of the theme to take back.");
            }

            var (before, what) = _history[^1];
            var next = before.With([], _current.Version + 1);
            var roles = Differences(_current, next);
            Save(next, roles);
            _history.RemoveAt(_history.Count - 1);
            return Show(next, $"{by} took back the change of {what}.", roles, true);
        });
    }

    private ThemeChange? Change(IReadOnlyDictionary<ThemeRole, string> changes, Func<string, string> describe)
    {
        return Locked(() =>
        {
            var next = _current.With(changes, _current.Version + 1);
            var roles = Differences(_current, next);
            // Also when nothing differs: the file may have text for these roles that could not be read.
            Save(next, [.. changes.Keys]);
            return roles.Count == 0 ? null : Keep(next, roles, describe);
        });
    }

    private T Locked<T>(Func<T> change)
    {
        try
        {
            lock (_gate)
            {
                // What a person wrote a moment ago must not be lost by saving over it.
                Follow(_file.Stamp());
                return _problem == null
                    ? change()
                    : throw new ThemeException($"{_problem} Correct it or delete the file first, so that nothing in it is lost.");
            }
        }
        finally
        {
            Report();
        }
    }

    private void Follow(object? stamp)
    {
        if (Equals(stamp, _readStamp))
        {
            return;
        }

        (_readStamp, _problem) = (stamp, null);
        if (stamp == null)
        {
            return; // Deleted. It is written again with the next change.
        }

        try
        {
            var next = _file.Read(_current, _current.Version + 1, Warn);
            if (Differences(_current, next) is { Count: > 0 } roles)
            {
                Keep(next, roles, what => $"{TheFile} changed {what}.");
            }
        }
        catch (ThemeException exception)
        {
            _problem = exception.Message;
            Warn($"{exception.Message} The theme stays as it was.");
        }
    }

    private void Save(ThemeValues values, IReadOnlyCollection<ThemeRole> roles)
    {
        _file.Write(values, roles);
        _readStamp = _seenStamp = _file.Stamp();
    }

    private ThemeChange Keep(ThemeValues next, IReadOnlyList<ThemeRole> roles, Func<string, string> describe)
    {
        var what = roles switch
        {
            [var role] => $"{role.Name}, {_current[role]} to {next[role]}",
            _ when roles.Count <= 4 => string.Join(", ", roles.Select(role => role.Name)),
            _ => $"{roles.Count} parts of the theme"
        };
        _history.Add((_current, roles.Count == 1 ? roles[0].Name : what));
        if (_history.Count > MaximumHistory)
        {
            _history.RemoveAt(0);
        }

        return Show(next, describe(what), roles, false);
    }

    private ThemeChange Show(ThemeValues next, string text, IReadOnlyList<ThemeRole> roles, bool isUndo)
    {
        var change = new ThemeChange(text, [.. roles.Select(role => role.Name)], isUndo);
        // The change first: who sees the new version then also sees what it was.
        _lastChange = change;
        _current = next;
        _messages.Add((isUndo ? text : $"{text} The command theme-undo takes it back.", false));
        return change;
    }

    private void Warn(string text)
    {
        _messages.Add((text, true));
    }

    private void Report()
    {
        (string, bool)[] messages;
        lock (_gate)
        {
            messages = [.. _messages];
            _messages.Clear();
        }

        foreach (var (text, isProblem) in messages)
        {
            if (isProblem)
            {
                _logger?.Warning("[{0}] {1}", "Theme", text);
            }
            else
            {
                _logger?.Information("[{0}] {1}", "Theme", text);
            }
        }
    }

    private static ThemeRole RoleOf(string name)
    {
        return ThemeRole.Find(name) ?? throw new ThemeException(
            $"There is no \"{name}\" in the theme. There are: {string.Join(", ", ThemeRole.All.Select(role => CommandNaming.ToSnakeCase(role.Name)))}.");
    }

    private static IReadOnlyList<ThemeRole> Differences(ThemeValues before, ThemeValues after)
    {
        return [.. ThemeRole.All.Where(role => before[role] != after[role])];
    }
}
