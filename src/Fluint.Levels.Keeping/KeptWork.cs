//
// KeptWork.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly long _began = (clock ?? TimeProvider.System).GetTimestamp();
    private readonly Dictionary<LevelDocument, Following> _following = [];
    private List<(KeptOffer Offer, IReadOnlyList<CopyFile> Files)>? _offers;
    private List<(KeptOffer Offer, IReadOnlyList<CopyFile> Files)> _thrown = [];
    private bool _isOver;

    /// <summary>What is known of one open level.</summary>
    private sealed class Following(LevelDocument level)
    {
        public LevelFollower Follower { get; set; } = new(level, false);

        public ILevelDraft? Draft { get; set; }

        public KeepTimer Timer { get; } = new();

        public KeptState Seen { get; set; }

        public bool IsReading { get; set; }

        public (IBackgroundWork Work, KeptCopy Copy)? Writing { get; set; }

        /// <summary>Whether the draft has all that the follower has given away.</summary>
        public bool IsTold { get; set; } = true;

        public bool HasFailed { get; set; }
    }

    public IReadOnlyList<KeptOffer> Offers
    {
        get
        {
            Look(false);
            return field;
        }
        private set;
    } = [];

    public IReadOnlyList<KeptOffer> ThrownAway
    {
        get
        {
            Look(false);
            return field;
        }
        private set;
    } = [];

    public bool IsPutOff => workspace?.Kept.IsPutOff == true;

    public string? Problem
    {
        get;
        private set;
    }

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
            var level = levels[i];
            if (level.IsModified || _following.Count > 0 || workspace.Kept.Copies.Count > 0)
            {
                Follow(level);
            }
        }

        if (_following.Count > 0 || workspace.Kept.Copies.Count > 0)
        {
            LetGo();
        }
    }

    // A level that is saved is as safe as it can be. What a guest sees belongs to the host.
    private static bool IsWorth(LevelDocument level)
    {
        return level.IsModified && (level.Sharing == null || level.Sharing.Me == LevelSharing.HostNumber);
    }

    private void Follow(LevelDocument level)
    {
        var following = _following.GetValueOrDefault(level);
        if (following?.Writing is { } writing)
        {
            if (!writing.Work.HasEnded)
            {
                return;
            }

            following.Writing = null;
            End(level, following, writing.Work, writing.Copy);
        }

        var copies = workspace!.Kept.Copies;
        var copy = copies.GetValueOrDefault(level);
        if (!IsWorth(level))
        {
            if (copy != null)
            {
                Forget(level, copy);
            }

            if (following != null)
            {
                following.Timer.Begin();
                (following.IsReading, following.Seen) = (false, default);
            }

            return;
        }

        var state = new KeptState(level.Revision, level.Path, level.FileFingerprint, workspace.ProjectFolder);
        if (copy?.State == state)
        {
            return;
        }

        var time = _clock.GetElapsedTime(_began);
        following ??= _following[level] = new Following(level);
        if (following.Seen != state)
        {
            following.Seen = state;
            following.Timer.Notice(time);
        }

        if (!following.IsReading && following.Timer.IsDue(time, following.HasFailed))
        {
            following.IsReading = true;
        }

        // What is being dragged may still be put back.
        if (following.IsReading && level.Sessions.All(session => session.History.Transaction == null) && following.Follower.Read(Slice))
        {
            following.IsReading = false;
            following.Timer.Start(time);
            var next = new KeptCopy(copy?.Name ?? Guid.NewGuid().ToString("N"), state, _clock.GetUtcNow().UtcDateTime);
            following.Writing = (Begin(following, next, level.IsPrefab), next);
        }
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
                if (_isOver)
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
            (following.HasFailed, Problem) = (false, null);
        }
        catch (Exception exception)
        {
            following.HasFailed = true;
            following.Timer.Fail();
            if (!following.IsTold)
            {
                (following.Follower, following.Draft) = (new LevelFollower(level, false), null); // Nobody knows how far it came.
            }

            Problem = IsFull(exception) ? texts.Text("full", "The disk is full, so unsaved work is not safe from a crash.")
                : texts.Text("failed", "Unsaved work is not safe from a crash, because no copy of it can be written. Save it often.");
        }
    }

    // Levels that are not open any more: they were closed, and somebody was asked.
    private void LetGo()
    {
        // Mostly there are none, and this is asked on every frame.
        var isAny = false;
        foreach (var (level, _) in _following)
        {
            isAny |= !workspace!.Documents.Contains(level);
        }

        foreach (var (level, _) in workspace!.Kept.Copies)
        {
            isAny |= !workspace.Documents.Contains(level);
        }

        if (!isAny)
        {
            return;
        }

        foreach (var level in _following.Keys.Concat(workspace.Kept.Copies.Keys).Where(level => !workspace.Documents.Contains(level)).Distinct().ToList())
        {
            if (_following.GetValueOrDefault(level)?.Writing is { } writing)
            {
                if (!writing.Work.HasEnded)
                {
                    continue;
                }

                files!.Remove(writing.Copy.Name);
            }

            _following.Remove(level);
            if (workspace.Kept.Copies.GetValueOrDefault(level) is { } copy)
            {
                Forget(level, copy);
            }
        }
    }

    private void Forget(LevelDocument level, KeptCopy copy)
    {
        files!.Remove(copy.Name);
        workspace!.Kept.Copies.Remove(level);
    }

    private static bool IsFull(Exception exception)
    {
        // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL on Windows, ENOSPC and EDQUOT elsewhere.
        return exception is IOException && (OperatingSystem.IsWindows() ? (exception.HResult & 0xFFFF) is 0x70 or 0x27 : exception.HResult is 28 or 69 or 122);
    }

    /// <summary>The program ends, or another version of this module comes. What was saved or closed a moment ago leaves no copy behind.</summary>
    public void Dispose()
    {
        _isOver = true;
        if (workspace == null || files == null)
        {
            return;
        }

        foreach (var (level, following) in _following)
        {
            if (following.Writing is not { } writing)
            {
                continue;
            }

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

        _following.Clear();
        foreach (var (level, copy) in workspace.Kept.Copies.Where(kept => !IsWorth(kept.Key) || !workspace.Documents.Contains(kept.Key)).ToList())
        {
            Forget(level, copy);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Offering
    // ---------------------------------------------------------------------------------------------------------

    public void Open(KeptOffer offer)
    {
        var copies = FilesOf(offer, false);
        if (workspace!.Documents.Any(level => level.IsModified))
        {
            throw new LevelEditException("not_saved", texts.Text("not_saved", "Something that is open is not saved."), texts.Text("not_saved.hint", "Save it first, or close it."));
        }

        var (before, problem) = (workspace.ProjectFolder, Problem);
        var opened = new List<(LevelDocument Level, KeptCopy Copy)>();
        try
        {
            workspace.ProjectFolder = offer.Folder; // The prefabs in it are read from there.
            foreach (var copy in copies)
            {
                if (Read(copy) is { } level)
                {
                    // From here on it is a copy of this program, like any other.
                    var name = Guid.NewGuid().ToString("N");
                    if (files!.TryTake(copy.File, name))
                    {
                        opened.Add((level, new KeptCopy(name, new KeptState(level.Revision, copy.Path, copy.Fingerprint, copy.Folder), copy.File.Changed)));
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Problem = exception.Message;
        }
        finally
        {
            workspace.ProjectFolder = opened.Count > 0 ? offer.Folder : before;
            Look(true);
        }

        if (opened.Count == 0)
        {
            throw Gone(Problem == problem ? null : Problem);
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
        Move(offer, false, copy => files!.TryThrowAway(copy.File));
    }

    public void BringBack(KeptOffer offer)
    {
        Move(offer, true, copy => files!.TryBringBack(copy.File));
    }

    private void Move(KeptOffer offer, bool isThrown, Func<CopyFile, bool> move)
    {
        try
        {
            if (FilesOf(offer, isThrown).Count(move) == 0)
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
            Look(true);
        }
    }

    private IReadOnlyList<CopyFile> FilesOf(KeptOffer offer, bool isThrown)
    {
        Look(false);
        return (isThrown ? _thrown : _offers!).FirstOrDefault(one => one.Offer.Id == offer.Id).Files ?? throw Gone(null);
    }

    private LevelEditException Gone(string? reason)
    {
        return new LevelEditException("gone", texts.Text("gone", "This work is not there any more. Another Fluint may have opened it."), reason);
    }

    private void Look(bool again)
    {
        if (files == null || (_offers != null && !again))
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
            Problem = exception.Message;
        }

        (_offers, _thrown) = (Grouped(left, true), Grouped(files.ThrownAway, false));
        (Offers, ThrownAway) = ([.. _offers.Select(one => one.Offer)], [.. _thrown.Select(one => one.Offer)]);
    }

    private List<(KeptOffer Offer, IReadOnlyList<CopyFile> Files)> Grouped(IReadOnlyList<KeptFile> all, bool isLeft)
    {
        var copies = new List<CopyFile>();
        foreach (var file in all)
        {
            try
            {
                copies.Add(CopyFile.Look(files!, file));
            }
            catch (InvalidDataException) when (isLeft)
            {
                SetAside(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Somebody else has it by now, or nobody may read it.
            }
        }

        return
        [
            .. copies.GroupBy(copy => (copy.File.Program, copy.Folder)).Select(group =>
            {
                List<CopyFile> sorted = [.. group.OrderByDescending(copy => copy.File.Changed)];
                return (new KeptOffer($"{group.Key.Program}.{sorted[0].File.Name}", group.Key.Folder, [.. sorted.Select(copy => new KeptLevel(copy.Path, copy.IsPrefab, copy.File.Changed, copy.File.Size))]),
                    (IReadOnlyList<CopyFile>)sorted);
            }).OrderByDescending(one => one.Item1.Changed)
        ];
    }

    private LevelDocument? Read(CopyFile copy)
    {
        try
        {
            return copy.Read(files!, documents!);
        }
        catch (Exception exception) when (exception is InvalidDataException or LevelEditException)
        {
            SetAside(copy.File);
            return null;
        }
        catch (FileNotFoundException)
        {
            return null; // Another program was quicker.
        }
    }

    private void SetAside(KeptFile file)
    {
        try
        {
            Problem = texts.Text("unreadable", "A copy of unsaved work cannot be read. It was not deleted: {0}", files!.SetAside(file));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Problem = exception.Message;
        }
    }
}
