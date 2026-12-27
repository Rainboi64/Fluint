//
// KeptWork.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Localization;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Keeping;

/// <inheritdoc cref="IKeptWork" />
/// <remarks>
///     Between two frames it only reads what has changed since the last time, in slices. The text and the file are made beside the picture. Without a place for the files, as
///     in a page, it does nothing.
/// </remarks>
public sealed class KeptWork(LevelWorkspace? workspace = null, ILevelDocuments? documents = null, IBackground? background = null, IKeptFiles? files = null, ILocalizationManager? texts = null,
    TimeProvider? clock = null) : IKeptWork, IDisposable
{
    // Of each frame, to read what has changed.
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(0.4);

    // How long a new version of this module waits for a file that the old one is writing.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // Only what can be made again from the level. It goes with the level, and everything that has to last is in the workspace.
    private readonly ConditionalWeakTable<LevelDocument, Following> _following = [];

    /// <summary>What is known of one open level.</summary>
    private sealed class Following(LevelDocument level)
    {
        public LevelFollower Follower { get; set; } = new(level, false);

        public ILevelDraft? Draft { get; set; }

        public KeepTimer Timer { get; } = new();

        public KeptState Seen { get; set; }

        public bool IsReading { get; set; }

        /// <summary>There is nothing to keep for now.</summary>
        public void Rest()
        {
            Timer.Begin();
            (IsReading, Seen) = (false, default);
        }

        public (IBackgroundWork Work, KeptCopy Copy)? Writing { get; set; }

        /// <summary>Whether the draft has all that the follower has given away.</summary>
        public bool IsTold { get; set; } = true;

        public bool HasFailed { get; set; }

        /// <summary>The module goes, so nothing new is begun.</summary>
        public volatile bool IsOver;
    }

    public IReadOnlyList<KeptOffer> Offers
    {
        get
        {
            if (workspace is { Kept.Offers: null })
            {
                Look();
            }

            return workspace?.Kept.Offers ?? [];
        }
    }

    public IReadOnlyList<KeptOffer> ThrownAway => workspace?.Kept.ThrownAway ?? [];

    public bool IsPutOff => workspace?.Kept.IsPutOff == true;

    public string? Problem => workspace?.Kept.Problem;

    public DateTime? KeptAt(LevelDocument level)
    {
        return workspace?.Kept.Copies.GetValueOrDefault(level)?.Written;
    }

    public void PutOff()
    {
        workspace?.Kept.IsPutOff = true;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Keeping
    // ---------------------------------------------------------------------------------------------------------

    public void Update()
    {
        if (workspace == null || documents == null || background == null || files == null)
        {
            return;
        }

        var levels = workspace.Documents;
        for (var i = 0; i < levels.Count; i++)
        {
            Follow(levels[i]);
        }

        LetGo();
    }

    // A level that is saved is as safe as it can be. What a guest sees belongs to the host.
    private static bool IsWorth(LevelDocument level)
    {
        return level.IsModified && (level.Sharing == null || level.Sharing.Me == LevelSharing.HostNumber);
    }

    private void Follow(LevelDocument level)
    {
        _following.TryGetValue(level, out var following);
        if (following != null && !HasEnded(level, following))
        {
            return;
        }

        var copies = workspace!.Kept.Copies;
        if (!IsWorth(level))
        {
            if (copies.Count > 0 && copies.ContainsKey(level))
            {
                Forget(level);
            }

            following?.Rest();
            return;
        }

        var copy = copies.GetValueOrDefault(level);
        var state = new KeptState(level.Revision, level.Path, level.FileFingerprint, workspace.ProjectFolder);
        if (copy?.State == state)
        {
            return;
        }

        var watch = clock ?? TimeProvider.System;
        var time = watch.GetElapsedTime(0);
        if (following == null)
        {
            _following.Add(level, following = new Following(level));
        }

        if (following.Seen != state)
        {
            following.Seen = state;
            following.Timer.Notice(time);
        }

        following.IsReading |= following.Timer.IsDue(time, following.HasFailed);

        // What is being dragged may still be put back.
        if (following.IsReading && level.Sessions.All(session => session.History.Transaction == null) && following.Follower.Read(Slice))
        {
            following.IsReading = false;
            following.Timer.Start(time);
            copy = copies[level] = copy ?? new KeptCopy(Guid.NewGuid().ToString("N"), default, null); // Known from the beginning, so that it is not forgotten when the level is closed meanwhile.
            var next = copy with { State = state, Written = watch.GetUtcNow().UtcDateTime };
            following.Writing = (Begin(following, next, level.IsPrefab), next);
        }
    }

    // Takes what came of the last one. False while it is still being written.
    private bool HasEnded(LevelDocument level, Following following)
    {
        if (following.Writing is { } writing)
        {
            if (!writing.Work.HasEnded)
            {
                return false;
            }

            following.Writing = null;
            End(level, following, writing.Work, writing.Copy);
        }

        return true;
    }

    // On another thread. Only this has the draft until it has ended.
    private IBackgroundWork Begin(Following following, KeptCopy copy, bool isPrefab)
    {
        var news = following.Follower.Take();
        if (following.Draft == null)
        {
            following.Draft = documents!.Draft(isPrefab);
        }

        following.IsTold = false;
        IEnumerator<object?>? taking = null;
        return background!.Start("keep unsaved work", () =>
        {
            taking ??= following.Draft.Taking(news).GetEnumerator();
            for (var pace = new Pace(); !following.IsTold;)
            {
                if (following.IsOver)
                {
                    return false;
                }

                following.IsTold = !taking.MoveNext();
                if (pace.IsOver)
                {
                    return true;
                }
            }

            files!.Write(copy.Name, stream =>
            {
                stream.Write(CopyFile.FirstLine(copy.State, isPrefab, following.Draft.Length));
                following.Draft.WriteTo(stream);
            });
            return false;
        });
    }

    private void End(LevelDocument level, Following following, IBackgroundWork work, KeptCopy copy)
    {
        try
        {
            work.Wait(TimeSpan.Zero);
            workspace!.Kept.Copies[level] = copy;
            (following.HasFailed, workspace.Kept.Problem) = (false, null);
        }
        catch (Exception exception)
        {
            following.HasFailed = true;
            following.Timer.Fail();
            if (!following.IsTold)
            {
                (following.Follower, following.Draft) = (new LevelFollower(level, false), null); // Nobody knows how far it came.
            }

            workspace!.Kept.Problem = IsFull(exception) ? texts.Text("full", "The disk is full, so unsaved work is not safe from a crash.")
                : texts.Text("failed", "Unsaved work is not safe from a crash, because no copy of it can be written. Save it often.");
        }
    }

    // Levels that are not open any more: they were closed, and somebody was asked.
    private void LetGo()
    {
        List<LevelDocument>? closed = null;
        foreach (var (level, _) in workspace!.Kept.Copies)
        {
            if (!workspace.Documents.Contains(level))
            {
                (closed ??= []).Add(level);
            }
        }

        if (closed == null)
        {
            return; // Mostly so, and this is asked on every frame.
        }

        foreach (var level in closed)
        {
            if (!_following.TryGetValue(level, out var following) || HasEnded(level, following))
            {
                Forget(level);
            }
        }
    }

    private void Forget(LevelDocument level)
    {
        if (workspace!.Kept.Copies.Remove(level, out var copy))
        {
            files!.Remove(copy.Name);
        }
    }

    private static bool IsFull(Exception exception)
    {
        // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL on Windows, ENOSPC and EDQUOT elsewhere.
        return exception is IOException && (OperatingSystem.IsWindows() ? (exception.HResult & 0xFFFF) is 0x70 or 0x27 : exception.HResult is 28 or 69 or 122);
    }

    /// <summary>The program ends, or another version of this module comes. What was saved or closed a moment ago leaves no copy behind.</summary>
    public void Dispose()
    {
        if (workspace == null || files == null)
        {
            return;
        }

        foreach (var level in workspace.Kept.Copies.Keys.ToList())
        {
            if (_following.TryGetValue(level, out var following) && following.Writing is { } writing)
            {
                following.IsOver = true;
                try
                {
                    if (writing.Work.Wait(Patience) && following.IsTold)
                    {
                        workspace.Kept.Copies[level] = writing.Copy;
                    }
                }
                catch (Exception)
                {
                    // The copy from before is still there.
                }
            }

            if (!IsWorth(level) || !workspace.Documents.Contains(level))
            {
                Forget(level);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Offering
    // ---------------------------------------------------------------------------------------------------------

    public void Open(KeptOffer offer)
    {
        if (workspace!.Documents.Any(level => level.IsModified))
        {
            throw new LevelEditException("not_saved", texts.Text("not_saved", "Something that is open is not saved."), texts.Text("not_saved.hint", "Save it first, or close it."));
        }

        var before = workspace.ProjectFolder;
        var opened = new List<(LevelDocument Level, KeptCopy Copy)>();
        string? reason = null;
        try
        {
            workspace.ProjectFolder = offer.Folder; // The prefabs in it are read from there.
            foreach (var kept in offer.Levels)
            {
                try
                {
                    var about = CopyFile.Look(files!, kept.Copy);
                    var level = about.Read(files!, documents!);
                    // From here on it is a copy of this program, like any other.
                    var name = Guid.NewGuid().ToString("N");
                    if (files!.TryTake(kept.Copy, name))
                    {
                        opened.Add((level, new KeptCopy(name, new KeptState(level.Revision, about.Path, about.Fingerprint, about.Folder), kept.Copy.Changed)));
                    }
                }
                catch (Exception exception) when (exception is InvalidDataException or LevelEditException)
                {
                    reason = SetAside(kept.Copy);
                }
                catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
                {
                    // Another program was quicker.
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    reason = exception.Message;
                }
            }
        }
        finally
        {
            workspace.ProjectFolder = opened.Count > 0 ? offer.Folder : before;
            Look();
        }

        if (opened.Count == 0)
        {
            throw Gone(reason);
        }

        foreach (var (level, copy) in opened)
        {
            workspace.Kept.Copies[level] = copy;
        }

        workspace.Documents.Clear();
        workspace.Documents.AddRange(opened.Select(one => one.Level));
        workspace.Current = opened[0].Level;
    }

    public void ThrowAway(KeptOffer offer)
    {
        Move(offer, file => files!.TryThrowAway(file));
    }

    public void BringBack(KeptOffer offer)
    {
        Move(offer, file => files!.TryBringBack(file));
    }

    private void Move(KeptOffer offer, Func<KeptFile, bool> move)
    {
        try
        {
            if (offer.Levels.Count(level => move(level.Copy)) == 0)
            {
                throw Gone(null);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Gone(exception.Message);
        }
        finally
        {
            Look();
        }
    }

    private LevelEditException Gone(string? reason)
    {
        return new LevelEditException("gone", texts.Text("gone", "This work is not there any more. Another Fluint may have opened it."), reason);
    }

    private void Look()
    {
        if (files == null)
        {
            return;
        }

        IReadOnlyList<KeptFile> left = [];
        try
        {
            left = files.FindLeft();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            workspace!.Kept.Problem = exception.Message;
        }

        (workspace!.Kept.Offers, workspace.Kept.ThrownAway) = (Grouped(left), Grouped(files.ThrownAway));
    }

    private List<KeptOffer> Grouped(IReadOnlyList<KeptFile> all)
    {
        var copies = new List<CopyFile>();
        foreach (var file in all)
        {
            try
            {
                copies.Add(CopyFile.Look(files!, file));
            }
            catch (InvalidDataException)
            {
                SetAside(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Somebody else has it by now, or nobody may read it.
            }
        }

        return
        [
            .. copies.GroupBy(copy => (copy.File.Program, copy.Folder)).Select(group =>
            {
                List<KeptLevel> levels = [.. group.OrderByDescending(copy => copy.File.Changed).Select(copy => new KeptLevel(copy.File, copy.Path, copy.IsPrefab))];
                return new KeptOffer($"{group.Key.Program}.{levels[0].Copy.Name}", group.Key.Folder, levels);
            }).OrderByDescending(offer => offer.Changed)
        ];
    }

    private string SetAside(KeptFile file)
    {
        try
        {
            return workspace!.Kept.Problem = texts.Text("unreadable", "A copy of unsaved work cannot be read. It was not deleted: {0}", files!.SetAside(file));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return workspace!.Kept.Problem = exception.Message;
        }
    }
}
