//
// Host.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;
using ImGuiNET;

namespace Fluint.Browser;

/// <summary>Does for the editor what only the page around it can: takes the files that somebody chooses or drops, keeps their work, and answers programs that try the page.</summary>
internal sealed class Host : IPuppet
{
    private readonly ILevelDocuments _documents;
    private readonly Keeper _keeper;
    private readonly ILogger _logger;
    private readonly OutsideFiles _outside;
    private readonly Projects _projects;
    private readonly ILevelRunner _runner;
    private readonly ILocalizationManager? _texts;
    private readonly LevelWorkspace _workspace;
    private bool _isConnected;
    private int _pictures;
    private (bool Types, bool Walks) _told;
    private IWindow? _window;

    public Host(ILevelRunner runner, ILevelDocuments documents, ILevelEditor editor, LevelWorkspace workspace, ILogger logger, IVirtualFileSystem files, IOutsideFiles outside,
        ILocalizationManager? texts = null)
    {
        (_runner, _documents, _workspace, _logger, _texts, _outside) = (runner, documents, workspace, logger, texts, (OutsideFiles)outside);
        _projects = new Projects(workspace, documents, editor, "/projects");
        _keeper = new Keeper(workspace, documents, files, Page.KeepProject);
    }

    public void SetPossessed(IWindow possessor)
    {
        _window = possessor;
    }

    public void PreUpdate(double delay)
    {
        if (!_isConnected)
        {
            Clipboard.Connect(_window!); // ImGui is there since the window was loaded, and that is after this.
            _isConnected = true;
        }

        foreach (var wish in Page.TakeWishes())
        {
            Do(wish.Split(':', 2));
        }

        var now = (ImGui.GetIO().WantTextInput, _workspace.Map.Walks.ContainsKey(_workspace.Map.ActiveView));
        if (now != _told)
        {
            _told = now;
            Page.Types(_told.Types);
            Page.Walks(_told.Walks);
        }

        if (_projects.IsOpen)
        {
            _keeper.Update(Stopwatch.GetElapsedTime(0));
        }
    }

    public void PreRender(double delay)
    {
        // The first one only measures the panels.
        if (_projects.IsOpen && ++_pictures == 3)
        {
            Page.FirstPicture();
        }
    }

    private void Do(string[] wish)
    {
        var level = _workspace.Current;
        switch (wish[0])
        {
            case "file":
                Arrived(wish[1], Page.TakeFile());
                break;
            case "run":
                Page.Result(Run.Measure(level!, _runner, double.Parse(wish[1], CultureInfo.InvariantCulture)));
                break;
            case "places":
                Page.Result(Run.Places(level!));
                break;
            case "level":
                Page.Result(Encoding.UTF8.GetString(_documents.ToBytes(level!)));
                break;
        }
    }

    private void Arrived(string name, byte[] content)
    {
        try
        {
            var open = _projects.Prepare(name, content);
            _outside.Arrive(() =>
            {
                foreach (var document in _workspace.Documents)
                {
                    _runner.Stop(document);
                }

                var opened = open();
                _keeper.Begin();
                Page.Opened(opened.Path ?? "");
            });
        }
        catch (LevelEditException exception)
        {
            Refuse($"{exception.Message} {exception.Hint}".Trim());
        }
        catch (Exception exception)
        {
            // Anything can be in a file that somebody drops here, and the level that was there goes on.
            _logger.Error(exception, "[{0}] {1} cannot be opened", "Page", name);
            Refuse((_texts?.Fetch("page.cannot_open", "\"{0}\" cannot be opened.") ?? "\"{0}\" cannot be opened.").Replace("{0}", name) + " " + exception.Message);
        }

        void Refuse(string why)
        {
            Page.Say(why, true);
            Page.Refused(name);
        }
    }
}
