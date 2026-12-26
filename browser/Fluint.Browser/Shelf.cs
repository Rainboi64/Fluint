//
// Shelf.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Browser;

/// <summary>The projects that this browser keeps, and the way from one to another.</summary>
/// <remarks>It exists before the modules do, because they get it from the container. <see cref="Connect" /> gives it what it needs of them.</remarks>
internal sealed class Shelf(IProjectStore store) : IProjectShelf
{
    /// <summary>What <see cref="Shelf" /> needs of the program around it.</summary>
    /// <param name="Arrive">Something can be shown, when the person has nothing against it. See <see cref="IOutsideFiles.TakeArrived" />.</param>
    /// <param name="Leave">What is open now is about to go.</param>
    /// <param name="Opened">With the path of the level that is shown.</param>
    /// <param name="Say">For the person, and whether it is a problem.</param>
    /// <param name="Give">A file for the person.</param>
    internal sealed record Surroundings(Action<Action> Arrive, Action Leave, Action<string> Opened, Action<string, bool> Say, Action<string, byte[]> Give);

    private readonly Dictionary<string, (ITexture? Picture, bool IsAsked)> _pictures = [];
    private LevelWorkspace _workspace = null!;
    private IBackground _background = null!;
    private IGraphicsFactory? _graphics;
    private Keeper _keeper = null!;
    private Projects _projects = null!;
    private Surroundings _around = null!;
    private ILocalizationManager? _texts;
    private bool _keepsNothing, _wasNearlyFull;
    private string? _refused;

    // What is shown as soon as the project before is kept, and what is let go of when that does not work.
    private (Action Show, string? Held)? _next;
    private (string Name, Steps<byte[]> Steps, IBackgroundWork Work)? _packing;

    private IReadOnlyList<ShelvedProject> _all = [];
    private string? _first, _last;

    public IReadOnlyList<ShelvedProject> All
    {
        get
        {
            // The open one is first, so that nothing moves away under the hand when it is saved. As long as none is open, it is the one to go on with.
            if (_first != (Current ?? _last))
            {
                _first = Current ?? _last;
                _all = Sorted(_all);
            }

            return _all;
        }
    }

    public string? Current => _projects is { IsOpen: true } && _keeper.IsStored ? _keeper.Id : null;

    public bool IsKept => _keeper?.IsKept != false;

    public ShelfRoom? Room
    {
        get;
        private set;
    }

    public string? Problem => _keepsNothing ? Text("nothing", "This browser keeps nothing here, perhaps because the window is private. Download the project before you close the page.")
        : _keeper?.Problem switch
        {
            null => _refused,
            "full" => Text("full", "There is no room left, so what you did last in {0} is not kept. Delete another project, or download this one.", _keeper.Title),
            "denied" => Text("denied", "The browser may not write into the folder of {0} any more. Open the folder again.", _keeper.Title),
            _ => Text("failed", "What you did last in {0} is not kept. Download it before you close the page.", _keeper.Title)
        };

    public bool HasFolders => store.HasFolders;

    public void Connect(LevelWorkspace workspace, Projects projects, Keeper keeper, IBackground background, IGraphicsFactory? graphics, ILocalizationManager? texts, Surroundings around)
    {
        (_workspace, _projects, _keeper, _background, _graphics, _texts, _around) = (workspace, projects, keeper, background, graphics, texts, around);
    }

    // ---------------------------------------------------------------------------------------------------------
    // What the person wants
    // ---------------------------------------------------------------------------------------------------------

    public void New(string? name = null)
    {
        var title = name == null ? Free(Text("new", "project")) : Checked(name);
        Next(_projects.PrepareNew(title), () => _keeper.Begin(NewId(), title, isWorth: true), null);
    }

    public void Begin(string name, IReadOnlyList<ProjectFile> files)
    {
        var title = Free(Checked(name, exceptFor: null, mayBeTaken: true));
        Next(_projects.Prepare(title, files), () => _keeper.Begin(NewId(), title), null);
    }

    /// <summary>When nothing is open yet: an empty project, which is only kept once somebody does something in it. So there always is one, also behind the start screen.</summary>
    /// <returns>Whether it was needed.</returns>
    public bool BeginEmpty()
    {
        if (_projects.IsOpen)
        {
            return false;
        }

        var title = Free(Text("new", "project"));
        _projects.PrepareNew(title)();
        _keeper.Begin(NewId(), title);
        return true;
    }

    public void Open(string id)
    {
        var project = Known(id);
        if (project.IsElsewhere)
        {
            throw Elsewhere(project.Name);
        }

        if (id != Current)
        {
            store.Read(id);
        }
    }

    public void OpenFolder()
    {
        if (!HasFolders)
        {
            throw new LevelEditException("no_folders", Text("no_folders", "This browser cannot open a folder of the computer."), Text("no_folders.hint", "Make a .zip file of it and open that."));
        }

        store.AskForFolder();
    }

    public void Rename(string id, string name)
    {
        var project = Known(id);
        if (project.IsElsewhere)
        {
            throw Elsewhere(project.Name);
        }

        if (name.Trim() == project.Name)
        {
            return;
        }

        name = Checked(name, id);
        if (id == Current)
        {
            _projects.Rename(name);
            _keeper.Title = name;
        }

        store.Rename(id, name);
    }

    public void Copy(string id)
    {
        store.Copy(id, Free(Known(id).Name));
    }

    public void Delete(string id)
    {
        var project = Known(id);
        if (project.IsElsewhere)
        {
            throw Elsewhere(project.Name);
        }

        if (id == Current)
        {
            var title = Free(Text("new", "project"));
            var show = _projects.PrepareNew(title);
            _next = null;
            Show(show, () => _keeper.Begin(NewId(), title));
        }

        store.Delete(id);
    }

    public void Give()
    {
        if (_packing != null)
        {
            return;
        }

        var steps = _projects.Pack();
        _packing = ($"{_projects.Title}.zip", steps, _background.Start("Zip", steps.Next));
    }

    public TextureView? PictureOf(string id)
    {
        if (!_pictures.TryGetValue(id, out var known))
        {
            _pictures[id] = known = (null, true);
            store.ShowPicture(id);
        }

        return known.Picture?.View;
    }

    // ---------------------------------------------------------------------------------------------------------
    // What the browser says
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>A file came: from the person, or a sample.</summary>
    /// <param name="name">Of the file.</param>
    /// <param name="content">What is in it.</param>
    /// <param name="isWorth">Whether it is something of the person, so that it is kept at once.</param>
    public void Bring(string name, byte[] content, bool isWorth)
    {
        string? title = null;
        var show = _projects.Prepare(name, content, wanted => title = Free(wanted));
        Next(show, () => _keeper.Begin(NewId(), title!, isWorth: isWorth), null);
    }

    public void Listed(StoredList list)
    {
        (_keepsNothing, _last) = (list.KeepsNothing, list.Last);
        _all = Sorted(list.Projects.Select(project => new ShelvedProject(project.Id, project.Name, DateTime.UnixEpoch.AddMilliseconds(project.Changed), (long)project.Size, project.IsFolder, project.IsElsewhere)));
        Room = list.Room is { } room ? new ShelfRoom((long)room.Used, (long)room.Limit, room.IsSafe) : null;
        foreach (var gone in _pictures.Keys.Where(id => All.All(project => project.Id != id) && id != _keeper.Id).ToList())
        {
            _pictures.Remove(gone, out var picture);
            picture.Picture?.Dispose();
        }

        // Once, and not with every change.
        var isNearlyFull = Room?.IsNearlyFull == true;
        if (isNearlyFull && !_wasNearlyFull)
        {
            _around.Say(Text("nearly_full", "There is little room left for projects in this browser: {0} MB. Download what matters, or delete what you do not need.", Math.Max(Room!.Limit - Room.Used, 0) / 1_000_000), true);
        }

        _wasNearlyFull = isNearlyFull;
    }

    /// <summary>A project was read, or not.</summary>
    /// <returns>Whether it can be opened. The person knows by then why not.</returns>
    public bool Arrived(StoredProject project, byte[] content)
    {
        _refused = project.Problem switch
        {
            null => null,
            "elsewhere" => Elsewhere(project.Name).Message,
            "gone" => Text("gone", "{0} is not there any more.", project.Name),
            "denied" => Text("denied.read", "The browser may not read the folder of {0}.", project.Name),
            "big" => Text("big", "{0} is too large for a page.", project.Name),
            var other => other
        };
        if (_refused != null)
        {
            _around.Say(_refused, true);
            return false;
        }

        try
        {
            var show = _projects.Prepare(project, content);
            Next(show, () => _keeper.Begin(project.Id, project.Name, project.Version, project.IsFolder,
                drafts: project.Files.Select(file => file.Path).Where(path => path.StartsWith(Keeper.Folder + "/", StringComparison.Ordinal))), project.Id);
            return true;
        }
        catch (Exception exception)
        {
            store.Release(project.Id);
            _around.Say(_refused = Text("damaged", "{0} cannot be opened. It stays where it is.", project.Name) + " " + exception.Message, true);
            return false;
        }
    }

    public void Saved(Saved saved)
    {
        if (saved.Result == "conflict" && saved.Id == _keeper.Id)
        {
            // Both are kept, and nobody has to decide anything now.
            var title = Free(_keeper.Title);
            _around.Say(Text("conflict", "{0} was changed in another window meanwhile. What you did here is kept as {1}.", _keeper.Title, title), true);
            store.Release(saved.Id);
            _projects.Rename(title);
            _keeper.BeginAgain(NewId(), title);
            return;
        }

        var before = _keeper.Problem;
        _keeper.Answer(saved);
        if (saved.Result == "ok")
        {
            if (saved.Id == _keeper.Id && _workspace.Map.FindView(nameof(LevelView.Perspective)) is { } view && _workspace.Map.Panes.TryGetValue(view, out var pane))
            {
                store.TakePicture(saved.Id, pane.Position.X, pane.Position.Y, pane.Size.X, pane.Size.Y);
            }
        }
        else if (_keeper.Problem != null && _keeper.Problem != before)
        {
            _around.Say(Problem!, true);
        }
    }

    /// <summary>A program on this computer has changed the folder that is open here.</summary>
    public void Changed(ChangedOutside changed, byte[] content)
    {
        if (changed.Id != _keeper.Id)
        {
            return;
        }

        var root = _workspace.ProjectFolder;
        var at = 0;
        foreach (var file in changed.Files)
        {
            if (_keeper.IsChanged(file.Path) && File.Exists(Path.Combine(root, file.Path)))
            {
                // Both have changed it. The one of the other program is on the disk already, and this one goes beside it.
                var mine = Beside(root, file.Path);
                File.Move(Path.Combine(root, file.Path), Path.Combine(root, mine));
                _around.Say(Text("both", "{0} was changed here and by another program. What was done here is in {1} now.", file.Path, mine), true);
            }

            Projects.Write(root, file, content.AsSpan(at, file.Length));
            _keeper.Knows(file.Path);
            at += file.Length;
        }

        foreach (var path in changed.Deleted.Where(path => !_keeper.IsChanged(path)))
        {
            File.Delete(Path.Combine(root, path));
            _keeper.Knows(path);
        }
    }

    public void Pictured(string id, int width, int height, byte[] pixels)
    {
        if (_graphics == null || width == 0)
        {
            return;
        }

        var texture = ToTexture(_graphics, width, height, pixels);
        if (_pictures.TryGetValue(id, out var before))
        {
            before.Picture?.Dispose();
        }

        _pictures[id] = (texture, true);
    }

    public static ITexture ToTexture(IGraphicsFactory graphics, int width, int height, byte[] pixels)
    {
        using var textures = graphics.CreateTextureFactory();
        var texture = textures.CreateTexture(width, height);
        texture.SetData(pixels);
        return texture;
    }

    /// <summary>Call it once per frame.</summary>
    /// <param name="time">Of any clock.</param>
    public void Update(TimeSpan time)
    {
        if (_packing is { Work.HasEnded: true } packed)
        {
            _packing = null;
            packed.Work.Wait(TimeSpan.Zero); // Says what went wrong, if something did.
            _around.Give(packed.Name, packed.Steps.Result);
            _around.Say(Text("given", "{0} is in your downloads.", packed.Name), false);
        }

        if (!_projects.IsOpen)
        {
            return;
        }

        _keeper.Update(time);
        if (_next is not { } next)
        {
            return;
        }

        // A browser that keeps nothing asks about unsaved work instead, as the program on a computer does.
        if (_keeper.IsKept || _keepsNothing)
        {
            _next = null;
            _around.Arrive(next.Show);
        }
        else if (_keeper.Problem != null)
        {
            _next = null;
            if (next.Held != null)
            {
                store.Release(next.Held);
            }

            _around.Say(Problem!, true);
        }
    }

    /// <summary>The page may be gone in a moment.</summary>
    public void KeepNow()
    {
        if (_projects.IsOpen)
        {
            _keeper.KeepNow();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // From one project to another
    // ---------------------------------------------------------------------------------------------------------

    private void Next(Func<LevelDocument> show, Action begin, string? held)
    {
        if (_next?.Held is { } waiting)
        {
            store.Release(waiting);
        }

        _next = (() => Show(show, begin), held);
        if (_projects.IsOpen)
        {
            _keeper.KeepNow();
        }
        else
        {
            _next = null;
            _around.Arrive(() => Show(show, begin)); // The first one.
        }
    }

    private void Show(Func<LevelDocument> show, Action begin)
    {
        _around.Leave();
        var before = _projects.IsOpen ? _keeper.Id : null;
        var level = show();
        begin();
        if (before != null && before != _keeper.Id)
        {
            store.Release(before);
        }

        _refused = null;
        _around.Opened(level.Path ?? "");
    }

    private ShelvedProject[] Sorted(IEnumerable<ShelvedProject> projects)
    {
        return [.. projects.OrderByDescending(project => project.Id == _first).ThenByDescending(project => project.Changed)];
    }

    private ShelvedProject Known(string id)
    {
        return All.FirstOrDefault(project => project.Id == id) ?? throw new LevelEditException("unknown_project", Text("unknown", "This project is not there any more."));
    }

    private LevelEditException Elsewhere(string name)
    {
        return new LevelEditException("elsewhere", Text("elsewhere", "{0} is open in another window, and only one can change it. Go on there, or open a copy.", name));
    }

    // Names are folders on a computer, where large and small letters are often the same.
    private bool IsTaken(string name, string? exceptFor = null)
    {
        return All.Any(project => project.Id != exceptFor && string.Equals(project.Name, name, StringComparison.OrdinalIgnoreCase))
               || (_projects.IsOpen && _keeper.Id != exceptFor && _keeper.IsStored && string.Equals(_keeper.Title, name, StringComparison.OrdinalIgnoreCase));
    }

    private string Checked(string name, string? exceptFor = null, bool mayBeTaken = false)
    {
        name = name.Trim();
        if (ProjectPaths.Split(name).Length != 1)
        {
            throw new LevelEditException("invalid_name", Text("slash", "The name of a project cannot have a / in it."));
        }

        return mayBeTaken || !IsTaken(name, exceptFor) ? name : throw new LevelEditException("name_taken", Text("taken", "There is a project called {0} already.", name));
    }

    private string Free(string wanted)
    {
        var name = wanted;
        for (var i = 2; IsTaken(name); i++)
        {
            name = $"{wanted} {i}";
        }

        return name;
    }

    private static string Beside(string root, string path)
    {
        var (start, ending) = (Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path)).Replace('\\', '/'), Path.GetExtension(path));
        for (var i = 1;; i++)
        {
            var name = $"{start} (from the browser{(i == 1 ? "" : $" {i}")}){ending}";
            if (!File.Exists(Path.Combine(root, name)))
            {
                return name;
            }
        }
    }

    private static string NewId()
    {
        return Guid.NewGuid().ToString("N");
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        var text = _texts?.Fetch($"shelf.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", string.Format(CultureInfo.InvariantCulture, "{0}", values[i]), StringComparison.Ordinal);
        }

        return text;
    }
}
