//
// MapLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;

namespace Fluint.Levels.Commands;

[Command("map-look", "How the views of the map editor on the screen draw the level: finished, as a sketch to build in, as lines, as a blueprint for mechanisms and so on. Lists all looks, and changes that of one view. " +
                     "Nobody can work in a view whose look is finished: it has no grid, handles or marks.",
    Access = CommandAccess.Write)]
public sealed class MapLook(ModulePacket packet, LevelWorkspace? workspace = null, IPanelLayout? layout = null) : MapViewCommand<MapLook.Arguments>(workspace, layout)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var map = Map;
        // Asked for now and not in the constructor: looks come and go with their modules.
        var looks = ViewLooks.Among(packet.GetInstances());
        if (arguments.Hidden is { } hidden)
        {
            Change(arguments.View, before => before with { ShowsHidden = hidden });
        }

        if (arguments.Quality is { } quality)
        {
            Change(arguments.View, before => before with { Quality = quality });
        }

        if (arguments.Exposure is { } exposure)
        {
            float? steps = exposure == "auto" ? null : float.TryParse(exposure, CultureInfo.InvariantCulture, out var number) && number is >= -10 and <= 10 ? number
                : throw new LevelEditException("wrong_exposure", $"\"{exposure}\" is no brightness.", "Use a number of steps from -10 to 10, or auto.");
            Change(arguments.View, before => before with { Exposure = steps });
        }

        if (arguments.Look is { } wanted)
        {
            var look = looks.FirstOrDefault(look => string.Equals(look.Name, wanted, StringComparison.OrdinalIgnoreCase))
                       ?? throw new LevelEditException("unknown_look", $"There is no look \"{wanted}\".", $"There are {string.Join(", ", looks.Select(look => look.Name))}.");
            map.ForgetLookOfLevel(Change(arguments.View, before => before with { Look = look.Name }));
        }

        var views = map.Views.Where(view => arguments.View == null || view.Key == FindView(arguments.View))
            .Select(view => new { View = view.Key, Direction = LevelViews.NameOf(view.Value.Direction), Look = map.LookOf(view.Key), IsFinished = IsFinished(map.LookOf(view.Key)), view.Value.ShowsHidden, view.Value.Quality, view.Value.Exposure }).ToList();
        var known = looks.Select(look => new
        {
            look.Name, look.About.Title, look.About.Description, look.About.IsFinished, Problem = map.LookProblems.GetValueOrDefault(look.Name)
        }).ToList();
        return Answer(new { Views = views, Looks = known },
            $"{string.Join(", ", views.Select(view => $"{view.View} {view.Direction}: {view.Look}{(view.ShowsHidden ? " with hidden lines" : "")}{(view.Quality == PictureQuality.Automatic ? "" : $", {view.Quality.ToString().ToLowerInvariant()} quality")}{(view.Exposure is { } steps ? FormattableString.Invariant($", {steps:+0.#;-0.#;0} steps brighter") : "")}"))}.\n"
            + string.Join('\n', known.Select(look => $"  {look.Name} ({look.Title}{(look.IsFinished ? ", finished" : "")}): {look.Description}{(look.Problem == null ? "" : $" It does not work: {look.Problem}")}")));

        bool IsFinished(string name)
        {
            return looks.Any(look => look.Name == name && look.About.IsFinished);
        }
    }

    public sealed class Arguments
    {
        [Parameter("Which view. When left out, a look goes to the one that the mouse was in last. " + ViewHelp)]
        public string? View
        {
            get;
            init;
        }

        [Parameter("true: looks that can do so, such as lines, show what is behind something else, thin and dashed. false: not any more. When left out, nothing changes.")]
        public bool? Hidden
        {
            get;
            init;
        }

        [Parameter("How finely a finished look is drawn: quick, balanced, best, or automatic, which finds out what the computer can do. When left out, nothing changes.")]
        public PictureQuality? Quality
        {
            get;
            init;
        }

        [Parameter("How bright a finished look is, in steps that are each twice as bright as the one before, such as 1 or -0.5. auto: as an eye would see it under a sky, and as it is without one. When left out, nothing changes.")]
        public string? Exposure
        {
            get;
            init;
        }

        [Parameter("The name of the look. When left out, nothing changes.")]
        public string? Look
        {
            get;
            init;
        }
    }
}
