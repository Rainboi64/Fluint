//
// ShelfDoor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Start;

/// <summary>In a page: the projects that the browser keeps, and the samples that it can fetch. Modules can bring more of those.</summary>
internal sealed class ShelfDoor(IProjectShelf shelf, IOutsideFiles outside, LevelWorkspace workspace, InstancedView<IReadOnlyList<Sample>> samples, SmallPictures pictures,
    ILocalizationManager? texts) : IStartDoor
{
    private (IReadOnlyList<ShelvedProject> Of, IReadOnlyList<StartEntry> Entries) _last = ([], []);
    private IReadOnlyList<StartEntry> _samples = [];

    public IReadOnlyList<StartEntry> Last
    {
        get
        {
            if (!ReferenceEquals(_last.Of, shelf.All))
            {
                _last = (shelf.All, [.. shelf.All.Select(project => new StartEntry($"last.{project.Id}", project.Name, false, project.Changed)
                {
                    Key = project, Problem = project.IsElsewhere ? texts.Text("start.elsewhere", "{0} is open in another window.", project.Name) : null
                })]);
            }

            return _last.Entries;
        }
    }

    public IReadOnlyList<StartEntry> Samples
    {
        get
        {
            // The list comes a moment after the first picture.
            var there = outside.Samples.Where(sample => sample.Place != null).Select(sample => (Place: sample.Place!.Value, sample.Id, sample.Title, Key: (object)sample.Id))
                .Concat(samples.Value.Select(sample => (sample.Place, sample.Id, sample.Title, Key: (object)sample))).OrderBy(sample => sample.Place).ToList();
            if (!there.Select(sample => $"sample.{sample.Id}").SequenceEqual(_samples.Select(entry => entry.Id)))
            {
                _samples = [.. there.Select(sample => new StartEntry($"sample.{sample.Id}", sample.Title, true) { Key = sample.Key })];
            }

            return _samples;
        }
    }

    public string? Problem => shelf.Problem;

    public TextureView? PictureOf(StartEntry entry)
    {
        return entry.Key switch
        {
            ShelvedProject project => shelf.PictureOf(project.Id),
            Sample sample => pictures.Of(entry.Id, sample.Picture),
            string id => outside.PictureOf(id),
            _ => null
        };
    }

    public void New()
    {
        // There is an empty project already while nobody has done anything, and one is enough.
        if (shelf.Current == null && workspace.Current is { Path: null, IsModified: false } level && !level.Objects().Any())
        {
            workspace.Start.Close();
            return;
        }

        shelf.New();
    }

    public void Choose()
    {
        outside.AskForFile();
    }

    public void Open(StartEntry entry)
    {
        switch (entry.Key)
        {
            case ShelvedProject project when project.Id == shelf.Current:
                workspace.Start.Close();
                break;
            case ShelvedProject project:
                shelf.Open(project.Id);
                break;
            case Sample sample:
                shelf.Begin(sample.Title, sample.Files());
                break;
            case string id:
                outside.AskForSample(id);
                break;
        }
    }

    public void Follow(bool isSeen)
    {
        // The shelf knows what is open and takes its pictures itself.
    }
}
