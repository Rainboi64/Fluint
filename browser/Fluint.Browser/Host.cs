//
// Host.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;
using ImGuiNET;

namespace Fluint.Browser;

/// <summary>Does for the editor what only the page around it can: takes the files that somebody chooses or drops, keeps their work, and answers programs that try the page.</summary>
internal sealed class Host : IPuppet
{
    private readonly ILevelDocuments _documents;
    private readonly IGraphicsFactory _graphics;
    private readonly ILogger _logger;
    private readonly OutsideFiles _outside;
    private readonly Projects _projects;
    private readonly Shelf _shelf;
    private readonly ILevelRunner _runner;
    private readonly ILocalizationManager? _texts;
    private readonly LevelWorkspace _workspace;
    private bool _isConnected;
    private int _pictures;
    private (bool Types, bool Walks) _told;
    private IWindow? _window;

    public Host(ILevelRunner runner, ILevelDocuments documents, ILevelEditor editor, LevelWorkspace workspace, ILogger logger, IVirtualFileSystem files, IOutsideFiles outside,
        IProjectShelf shelf, IBackground background, ModulePacket packet, ILocalizationManager? texts = null)
    {
        (_runner, _documents, _workspace, _logger, _texts, _shelf, _outside) = (runner, documents, workspace, logger, texts, (Shelf)shelf, (OutsideFiles)outside);
        _graphics = packet.CreateScoped<IGraphicsFactory>();
        _projects = new Projects(workspace, documents, editor, "/projects");
        _shelf.Connect(workspace, _projects, new Keeper(workspace, documents, files, PageStore.Only), background, _graphics, texts,
            new Shelf.Surroundings(_outside.Arrive, StopRunning, Page.Opened, Page.Say, Page.Give));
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

        _shelf.Update(Stopwatch.GetElapsedTime(0));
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
            // Something of the person is kept at once, and a sample when they change it.
            case "file" or "sample":
                Arrived(wish[1], Page.TakeFile(), wish[0] == "file");
                break;
            case "shelf":
                _shelf.Listed(Read<StoredList>(wish[1]));
                if (_workspace.Start.IsOpen)
                {
                    Ask();
                }

                break;
            case "project":
                _shelf.Arrived(Read<StoredProject>(wish[1]), Page.TakeFile());
                break;
            case "nothing":
                Ask(); // What the address names is not there.
                break;
            case "samplepicture":
                var measure = wish[1].Split(':');
                _outside.Pictured(measure[0], Shelf.ToTexture(_graphics, int.Parse(measure[1], CultureInfo.InvariantCulture), int.Parse(measure[2], CultureInfo.InvariantCulture), Page.TakeFile()));
                break;
            case "saved":
                _shelf.Saved(Read<Saved>(wish[1]));
                break;
            case "outside":
                _shelf.Changed(Read<ChangedOutside>(wish[1]), Page.TakeFile());
                break;
            case "picture":
                var size = wish[1].Split(':');
                _shelf.Pictured(size[0], int.Parse(size[1], CultureInfo.InvariantCulture), int.Parse(size[2], CultureInfo.InvariantCulture), Page.TakeFile());
                break;
            case "keep":
                _shelf.KeepNow();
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

    private static T Read<T>(string text)
    {
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;
    }

    // The person says what to open, when nothing is.
    private void Ask()
    {
        if (_shelf.BeginEmpty())
        {
            _workspace.Start.Show(_workspace.Current);
        }
    }

    private void StopRunning()
    {
        foreach (var document in _workspace.Documents)
        {
            _runner.Stop(document);
        }
    }

    private void Arrived(string name, byte[] content, bool isWorth)
    {
        try
        {
            _shelf.Bring(name, content, isWorth);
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
            Ask();
        }
    }
}
