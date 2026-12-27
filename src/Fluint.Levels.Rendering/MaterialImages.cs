//
// MaterialImages.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Rendering;

/// <summary>The images that the files of materials name, read from the project.</summary>
/// <param name="workspace">Keeps what was read.</param>
/// <param name="background">Where it is read.</param>
/// <param name="materials">Says which file. Null when no loaded module does: then no material has an image.</param>
/// <param name="project">Where the files are.</param>
/// <param name="reader">Turns them into pixels.</param>
public sealed class MaterialImages(LevelWorkspace workspace, IBackground background, IMaterials? materials = null, IVirtualFileSystem? project = null, IImageReader? reader = null) : IMaterialImages, IDisposable
{
    /// <summary>The longer side in pixels. A wall on the screen rarely shows more, and one such image needs 16 MB.</summary>
    public const int Most = 2048;

    // Nothing is made smaller than this to save memory, so with very many images the limit below is not kept exactly.
    private const int Least = 128;

    // Of all pixels together. The graphics card needs a third more for the smaller versions it draws from afar.
    private const long MostBytes = 256L << 20;

    private const long LargestFile = 64L << 20;
    private const long LargestImage = 8192L * 8192;

    // Files read at the same time for a view. Who waits for an image does not queue.
    private const int Readers = 2;

    // After this time without being asked for, an image makes room for others, or is given up.
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Forgotten = TimeSpan.FromSeconds(30);

    // Two writes within one tick of the disk's clock look the same from outside.
    private static readonly TimeSpan CoarsestClock = TimeSpan.FromSeconds(2);

    private MaterialImageLibrary Library => workspace.MaterialImages;

    // The files may have changed what they say, or be there at last: asking is what looks.
    public long Version
    {
        get
        {
            lock (Library.Gate)
            {
                Sweep();
                foreach (var (path, entry) in Library.Images)
                {
                    Follow(path, entry, false);
                }

                return Library.Version;
            }
        }
    }

    public MaterialImage? Find(string material, MaterialImageKind kind = MaterialImageKind.Color)
    {
        if (SurfaceOf(material) is not { } surface || PathOf(surface, kind) is not { } path)
        {
            return null;
        }

        lock (Library.Gate)
        {
            var known = Look(path, false);
            return new MaterialImage(path, surface.Width, surface.Height, known.Pixels, known.Problem);
        }
    }

    public MaterialImage? Load(string material, MaterialImageKind kind = MaterialImageKind.Color)
    {
        if (SurfaceOf(material) is not { } surface || PathOf(surface, kind) is not { } path)
        {
            return null;
        }

        var (pixels, problem, _) = Wait(path);
        return new MaterialImage(path, surface.Width, surface.Height, pixels, problem);
    }

    public MaterialImage FindPicture(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (Library.Gate)
        {
            var known = Look(path, false);
            return new MaterialImage(path, 1, 1, known.Pixels, known.Problem);
        }
    }

    public MaterialImage LoadPicture(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var (pixels, problem, _) = Wait(path);
        return new MaterialImage(path, 1, 1, pixels, problem);
    }

    public MaterialImageFile? FileOf(string material, MaterialImageKind kind = MaterialImageKind.Color)
    {
        if (SurfaceOf(material) is not { } surface || PathOf(surface, kind) is not { } path || Wait(path) is not { Pixels: not null } known)
        {
            return null;
        }

        try
        {
            var bytes = project!.Read(path);
            var name = Path.GetFileNameWithoutExtension(path);
            var ending = bytes is [0x89, (byte)'P', (byte)'N', (byte)'G', ..] ? ".png" : bytes is [0xFF, 0xD8, 0xFF, ..] ? ".jpg" : null;
            if (ending != null && known.IsSolid)
            {
                return new MaterialImageFile(name, ending, bytes);
            }

            var image = Solid(reader!.Read(bytes)).Image;
            return new MaterialImageFile(name, ".png", PngWriter.Write(image.Width, image.Height, image.Data));
        }
        catch (Exception exception) when (exception is LevelEditException or InvalidDataException)
        {
            return null; // It was lost since.
        }
    }

    public IReadOnlyList<string> ProblemsIn(LevelDocument document, bool waits = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        return
        [
            .. MaterialFiles.NamesIn(document).SelectMany(name => Enum.GetValues<MaterialImageKind>().Select(kind => (Name: name, Kind: kind)))
                .Where(image => materials?.Find(image.Name) is { } material && PathOf(material.Surface, image.Kind) is { } path && !material.Problems.Any(problem => problem.Contains(path)))
                .Select(image => (waits ? Load(image.Name, image.Kind) : Find(image.Name, image.Kind))?.Problem).OfType<string>().Distinct()
        ];
    }

    public void Dispose()
    {
        // Reading runs code of this module, which can only be unloaded once it has ended.
        IBackgroundWork[] reading;
        lock (Library.Gate)
        {
            reading = [.. Library.Images.Values.Select(entry => entry.Reading).OfType<IBackgroundWork>()];
        }

        foreach (var work in reading)
        {
            work.Wait(TimeSpan.MaxValue);
        }
    }

    private MaterialSurface? SurfaceOf(string material)
    {
        ArgumentNullException.ThrowIfNull(material);
        return materials?.Find(material)?.Surface;
    }

    private static string? PathOf(MaterialSurface surface, MaterialImageKind kind)
    {
        return kind == MaterialImageKind.Normal ? surface.Normal : surface.Image;
    }

    private (ImagePixels? Pixels, string? Problem, bool IsSolid) Wait(string path)
    {
        while (true)
        {
            IBackgroundWork? reading;
            lock (Library.Gate)
            {
                var known = Look(path, true);
                reading = known.Reading;
                if (reading == null)
                {
                    return (known.Pixels, known.Problem, known.IsSolid);
                }
            }

            reading.Wait(TimeSpan.MaxValue);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Following the files. Everything below is called with the lock held, except Read.
    // ---------------------------------------------------------------------------------------------------------

    private KnownImage Look(string path, bool isUrgent)
    {
        Sweep();
        if (!Library.Images.TryGetValue(path, out var entry))
        {
            Library.Images.Add(path, entry = new KnownImage());
        }

        entry.Used = Environment.TickCount64;
        Follow(path, entry, isUrgent);
        return entry;
    }

    private void Follow(string path, KnownImage entry, bool isUrgent)
    {
        if (entry.Reading != null)
        {
            return;
        }

        // Asked for before the file is looked at: what changes meanwhile is seen the next time.
        var revision = project?.Revision ?? 0;
        var hasRoom = entry.FullSize > 0 && OthersThan(entry) + entry.FullSize <= MostBytes;
        if (entry.Seen == revision && !hasRoom)
        {
            return;
        }

        var (file, problem) = FileAt(path);
        if (file == null)
        {
            (entry.Seen, entry.File, entry.Fingerprint, entry.FullSize) = (revision, null, "", 0);
            Show(entry, null, problem);
            return;
        }

        if (!hasRoom && file == entry.File && entry.ReadAt - file.Changed > CoarsestClock)
        {
            entry.Seen = revision;
            return;
        }

        if (!isUrgent && Library.Images.Values.Count(other => other.Reading != null) >= Readers)
        {
            return; // Its turn comes: it still counts as not looked at.
        }

        if (entry.File == null)
        {
            Show(entry, null, null); // It was missing and is there now, so nobody has to hear about it any more.
        }

        entry.Seen = revision;
        var known = hasRoom ? "" : entry.Fingerprint;
        entry.Reading = background.Start("Picture", () =>
        {
            Read(path, entry, file, known);
            return false;
        });
    }

    private (FileEntry? File, string? Problem) FileAt(string path)
    {
        if (project == null || reader == null)
        {
            return (null, $"\"{path}\" cannot be shown, because no loaded module reads pictures.");
        }

        try
        {
            return project.Find(path) switch
            {
                null => (null, $"There is no file \"{path}\" in the project. The colour is shown instead."),
                { IsFolder: true } => (null, $"\"{path}\" is a folder and not a picture. The colour is shown instead."),
                { Size: > LargestFile } file => (null, $"\"{path}\" has {file.Size >> 20} MB. Pictures up to {LargestFile >> 20} MB are shown, so the colour is shown instead."),
                var file => (file, null)
            };
        }
        catch (LevelEditException exception)
        {
            return (null, exception.Message);
        }
    }

    private void Read(string path, KnownImage entry, FileEntry file, string known)
    {
        var (fingerprint, isSolid, reserved, fullSize) = ("", true, 0L, 0L);
        ImagePixels? pixels = null;
        string? problem = null;
        var now = DateTime.UtcNow;
        try
        {
            var bytes = project!.Read(path);
            fingerprint = Convert.ToHexString(SHA256.HashData(bytes));
            if (fingerprint == known)
            {
                lock (Library.Gate)
                {
                    (entry.File, entry.ReadAt, entry.Reading) = (file, now, null);
                }

                return;
            }

            if (reader!.Measure(bytes) is not var (width, height))
            {
                throw new InvalidDataException();
            }

            if ((long)width * height > LargestImage)
            {
                problem = $"\"{path}\" has {width} x {height} pixels, which is too large. The colour is shown instead.";
            }
            else
            {
                int most;
                lock (Library.Gate)
                {
                    most = LimitFor(entry, width, height);
                    entry.Reserved = reserved = SizeOf(width, height, most);
                }

                (pixels, isSolid) = Solid(reader.Read(bytes, most));
                _ = pixels.Average; // Here nobody waits for it.
                if (most < Math.Max(width, height))
                {
                    var full = SizeOf(width, height, Most);
                    fullSize = full > reserved ? full : 0;
                    problem = fullSize > 0
                        ? $"The project has so many large pictures that \"{path}\" is shown smaller, with {pixels.Width} x {pixels.Height} pixels."
                        : $"\"{path}\" has {width} x {height} pixels and is shown with {pixels.Width} x {pixels.Height}. Exports get all of it.";
                }
            }
        }
        catch (LevelEditException exception)
        {
            problem = $"{exception.Message} The colour is shown instead.";
        }
        catch (Exception)
        {
            // Whatever it is, on this thread nobody else would hear of it.
            problem = $"\"{path}\" is damaged, far too large or not a picture. The colour is shown instead.";
        }

        lock (Library.Gate)
        {
            (entry.File, entry.ReadAt, entry.Fingerprint, entry.IsSolid) = (file, now, fingerprint, isSolid);
            (entry.Reserved, entry.FullSize, entry.Reading) = (0, fullSize, null);
            Show(entry, pixels, problem);
        }
    }

    private void Show(KnownImage entry, ImagePixels? pixels, string? problem)
    {
        if (entry.Pixels != pixels || entry.Problem != problem)
        {
            (entry.Pixels, entry.Problem) = (pixels, problem);
            Library.Version++;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Keeping the memory small
    // ---------------------------------------------------------------------------------------------------------

    private int LimitFor(KnownImage entry, int width, int height)
    {
        var free = MostBytes - OthersThan(entry);
        var full = SizeOf(width, height, Most);
        if (full > free)
        {
            free += GiveUp(Environment.TickCount64 - (long)Idle.TotalMilliseconds, full - free);
        }

        var most = Most;
        while (most > Least && SizeOf(width, height, most) > free)
        {
            most /= 2;
        }

        return most;
    }

    private void Sweep()
    {
        var now = Environment.TickCount64;
        if (now - Library.Swept > 1000)
        {
            Library.Swept = now;
            GiveUp(now - (long)Forgotten.TotalMilliseconds, long.MaxValue);
        }
    }

    /// <summary>Forgets what nobody asked for since a time, the oldest first, until enough is free.</summary>
    private long GiveUp(long before, long wanted)
    {
        long given = 0;
        foreach (var (path, entry) in Library.Images.Where(pair => pair.Value.Reading == null && pair.Value.Used < before).OrderBy(pair => pair.Value.Used).ToList())
        {
            if (given >= wanted)
            {
                break;
            }

            given += entry.Pixels?.Data.Length ?? 0;
            Library.Images.Remove(path);
        }

        return given;
    }

    private long OthersThan(KnownImage entry)
    {
        return Library.Images.Values.Where(other => other != entry).Sum(other => Math.Max(other.Reserved, other.Pixels?.Data.Length ?? 0));
    }

    private static long SizeOf(int width, int height, int most)
    {
        var smaller = Math.Min((double)most / Math.Max(width, height), 1);
        return (long)(width * smaller) * (long)(height * smaller) * 4;
    }

    // A wall is solid: what can be seen through in a picture is painted white.
    private static (ImagePixels Image, bool WasSolid) Solid(ImagePixels image)
    {
        var data = image.Data;
        var wasSolid = true;
        for (var at = 0; at < data.Length; at += 4)
        {
            var alpha = data[at + 3];
            if (alpha == 255)
            {
                continue;
            }

            wasSolid = false;
            for (var channel = at; channel < at + 3; channel++)
            {
                data[channel] = (byte)((data[channel] * alpha + 255 * (255 - alpha) + 127) / 255);
            }

            data[at + 3] = 255;
        }

        return (image, wasSolid);
    }
}
