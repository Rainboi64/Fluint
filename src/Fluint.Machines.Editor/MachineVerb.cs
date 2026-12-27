//
// MachineVerb.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;

namespace Fluint.Machines.Editor;

/// <summary>What a tool does to a part. There is a tool for each.</summary>
internal enum MachineVerb
{
    Motor,
    Hinge,
    Slider,
    Spring,
    Loose,
    Cable,
    Gears,
    Cam,
    Fixed
}

internal static class MachineVerbs
{
    private const string Group = "machine";

    public static string IdOf(this MachineVerb verb)
    {
        return verb switch
        {
            MachineVerb.Motor => MotorTool.ToolId,
            MachineVerb.Hinge => HingeTool.ToolId,
            MachineVerb.Slider => SliderTool.ToolId,
            MachineVerb.Spring => SpringTool.ToolId,
            MachineVerb.Loose => LooseTool.ToolId,
            MachineVerb.Cable => CableTool.ToolId,
            MachineVerb.Gears => GearsTool.ToolId,
            MachineVerb.Cam => CamTool.ToolId,
            _ => FixedTool.ToolId
        };
    }

    /// <summary>Whether one of the tools for machines has this id.</summary>
    public static bool IsTool(string id)
    {
        return id is MotorTool.ToolId or HingeTool.ToolId or SliderTool.ToolId or SpringTool.ToolId or LooseTool.ToolId or CableTool.ToolId or GearsTool.ToolId or CamTool.ToolId or FixedTool.ToolId;
    }

    public static ToolGroup GroupOf(ILocalizationManager? texts)
    {
        return new ToolGroup(Group, texts.Text("title", "Machine"), Key.J);
    }

    public static string TitleOf(this ILocalizationManager? texts, MachineVerb verb)
    {
        return verb switch
        {
            MachineVerb.Motor => texts.Text("tool.motor", "Motor"),
            MachineVerb.Hinge => texts.Text("tool.hinge", "Hinge"),
            MachineVerb.Slider => texts.Text("tool.slider", "Slider"),
            MachineVerb.Spring => texts.Text("tool.spring", "Spring"),
            MachineVerb.Loose => texts.Text("tool.loose", "Loose"),
            MachineVerb.Cable => texts.Text("tool.cable", "Cable"),
            MachineVerb.Gears => texts.Text("tool.gears", "Gears"),
            MachineVerb.Cam => texts.Text("tool.cam", "Cam"),
            _ => texts.Text("tool.fixed", "Fixed")
        };
    }

    /// <summary>What else somebody might call it, for the search.</summary>
    public static string WordsFor(this ILocalizationManager? texts, MachineVerb verb)
    {
        return verb switch
        {
            MachineVerb.Motor => texts.Text("words.motor", "engine rotor drive spin"),
            MachineVerb.Hinge => texts.Text("words.hinge", "wheel axle bearing pivot door"),
            MachineVerb.Slider => texts.Text("words.slider", "piston rail lift track"),
            MachineVerb.Spring => texts.Text("words.spring", "suspension bounce elastic"),
            MachineVerb.Loose => texts.Text("words.loose", "fall gravity physics dynamic"),
            MachineVerb.Cable => texts.Text("words.cable", "rope chain string wire"),
            MachineVerb.Gears => texts.Text("words.gears", "cog teeth transmission"),
            MachineVerb.Cam => texts.Text("words.cam", "follower lever"),
            _ => texts.Text("words.fixed", "glue weld attach stick")
        };
    }

    public static string AboutOf(this ILocalizationManager? texts, MachineVerb verb)
    {
        return verb switch
        {
            MachineVerb.Motor => texts.Text("about.motor", "Makes it turn or slide by itself. Click a wheel, a bar or a box."),
            MachineVerb.Hinge => texts.Text("about.hinge", "Lets it turn freely. Click a wheel or a bar."),
            MachineVerb.Slider => texts.Text("about.slider", "Lets it slide freely. Click a box."),
            MachineVerb.Spring => texts.Text("about.spring", "Pulls it back to where it is. Click a box or a bar."),
            MachineVerb.Loose => texts.Text("about.loose", "Lets it fall. Click anything."),
            MachineVerb.Cable => texts.Text("about.cable", "Ties two things together. Click one end, then the other."),
            MachineVerb.Gears => texts.Text("about.gears", "Makes two wheels turn each other. Click one, then the other."),
            MachineVerb.Cam => texts.Text("about.cam", "Lets it ride on the edge of something that turns. Click what rides, then what pushes it."),
            _ => texts.Text("about.fixed", "Holds one thing to another. Click the part, then what holds it.")
        };
    }
}
