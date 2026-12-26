//
// MemoryStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Browser.Tests;

/// <summary>What <c>store.js</c> does, in memory. Several tabs share one <see cref="Database" />.</summary>
internal sealed class MemoryStore(MemoryStore.Database database) : IProjectStore
{
    internal sealed class Database
    {
        public readonly Dictionary<string, Entry> Projects = [];
        public readonly Dictionary<string, MemoryStore> Held = [];
        public long Limit = long.MaxValue;
        public string? Last;

        public long Used => Projects.Values.Sum(project => project.Files.Values.Sum(file => (long)file.Content.Length));
    }

    internal sealed class Entry(string name)
    {
        public readonly SortedDictionary<string, (double Changed, byte[] Content)> Files = new(StringComparer.Ordinal);
        public string Name = name;
        public int Version;
        public bool IsFolder;
        public double Changed;
    }

    private readonly Queue<Action<Shelf>> _answers = [];
    private double _clock;

    /// <summary>The paths of each save.</summary>
    public List<string[]> Saves
    {
        get;
    } = [];

    /// <summary>When not null, every save is answered so.</summary>
    public string? Refuses
    {
        get;
        set;
    }

    public bool HasFolders => false;

    /// <summary>Gives the shelf what has come since the last time.</summary>
    public void Answer(Shelf shelf)
    {
        while (_answers.TryDequeue(out var answer))
        {
            answer(shelf);
        }
    }

    public void List()
    {
        var list = new StoredList([.. database.Projects.Select(one => new StoredEntry(one.Key, one.Value.Name, one.Value.Changed, one.Value.Files.Values.Sum(file => file.Content.Length), one.Value.IsFolder,
            database.Held.TryGetValue(one.Key, out var holder) && holder != this))], new StoredRoom(database.Used, database.Limit, true), Last: database.Last);
        _answers.Enqueue(shelf => shelf.Listed(list));
    }

    /// <summary>The tab is gone, and what it was told since then with it.</summary>
    public void Close()
    {
        _answers.Clear();
        foreach (var id in database.Held.Where(one => one.Value == this).Select(one => one.Key).ToList())
        {
            database.Held.Remove(id);
        }
    }

    public void Read(string id)
    {
        StoredProject answer;
        byte[] content = [];
        if (!database.Projects.TryGetValue(id, out var entry))
        {
            answer = new StoredProject(id, "", 0, false, [], "gone");
        }
        else if (database.Held.TryGetValue(id, out var holder) && holder != this)
        {
            answer = new StoredProject(id, entry.Name, entry.Version, false, [], "elsewhere");
        }
        else
        {
            (database.Held[id], database.Last) = (this, id);
            answer = new StoredProject(id, entry.Name, entry.Version, entry.IsFolder, [.. entry.Files.Select(file => new StoredFile(file.Key, file.Value.Changed, file.Value.Content.Length))]);
            content = [.. entry.Files.Values.SelectMany(file => file.Content)];
        }

        _answers.Enqueue(shelf => shelf.Arrived(answer, content));
        List();
    }

    public void Release(string id)
    {
        if (database.Held.GetValueOrDefault(id) == this)
        {
            database.Held.Remove(id);
        }

        List();
    }

    public void Save(Saving what, byte[] content)
    {
        Saves.Add([.. what.Files.Select(file => file.Path)]);
        var result = Refuses ?? Write(what, content);
        _answers.Enqueue(shelf => shelf.Saved(new Saved(what.Id, result)));
        List();
    }

    private string Write(Saving what, byte[] content)
    {
        var before = database.Projects.GetValueOrDefault(what.Id);
        if (what.IsNew ? before != null : before?.Version != what.Version)
        {
            return "conflict";
        }

        if (database.Used + content.Length > database.Limit)
        {
            return "full";
        }

        var entry = before ?? new Entry(what.Name) { IsFolder = what.IsFolder };
        foreach (var path in what.Deleted)
        {
            entry.Files.Remove(path);
        }

        var at = 0;
        foreach (var file in what.Files)
        {
            entry.Files[file.Path] = (file.Changed, content[at..(at + file.Length)]);
            at += file.Length;
        }

        (entry.Version, entry.Changed) = (what.Version + 1, ++_clock);
        database.Projects[what.Id] = entry;
        database.Held[what.Id] = this;
        return "ok";
    }

    public void Rename(string id, string name)
    {
        database.Projects[id].Name = name;
        List();
    }

    public void Copy(string id, string name)
    {
        var copy = new Entry(name) { Version = 1 };
        foreach (var (path, file) in database.Projects[id].Files)
        {
            copy.Files[path] = file;
        }

        database.Projects[Guid.NewGuid().ToString("N")] = copy;
        List();
    }

    public void Delete(string id)
    {
        database.Projects.Remove(id);
        Release(id);
    }

    public void AskForFolder()
    {
    }

    public void TakePicture(string id, double x, double y, double width, double height)
    {
    }

    public void ShowPicture(string id)
    {
    }
}
