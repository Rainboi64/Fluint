//
// MachinePanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>What moves in the level: Play, Pause, Stop and Keep, how many things are loose, all joints with what they do now, and what is wrong with them.</summary>
public sealed class MachinePanel(LevelWorkspace workspace, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelEditor? editor = null, ILocalizationManager? texts = null,
    ILevelScripts? scripts = null) : IEditorPanel
{
    // More often nobody can read a number, and looking for what is wrong takes a while in a large machine.
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(200);

    private readonly KeepHint _keep = new(scripts, texts);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _looked;
    private (LevelDocument, long, long, MotionState) _of;
    private MachineReport? _report;
    private LooseReport? _loose;
    private string? _problem;

    public string Id => "machine";

    public string Title => texts.Text("title", "Machine");

    public void Draw(IPanelUi ui)
    {
        if (machines == null || workspace.Current is not { } document)
        {
            ui.Text(machines == null ? texts.Text("no_engine", "The module that runs machines is not loaded.") : texts.Text("no_level", "No level is open."), ThemeColor.Muted);
            return;
        }

        var report = Look(document);
        DrawButtons(ui, document, report);
        if (_problem != null)
        {
            ui.Text(_problem, ThemeColor.Problem);
        }

        DrawLoose(ui, document);
        if (report.Joints.Count == 0)
        {
            if (_loose is not { Things: > 0 })
            {
                DrawTools(ui);
            }

            return;
        }

        foreach (var problem in report.Problems)
        {
            ui.Text(problem.Message, ThemeColor.Problem);
        }

        if (report.Problems.Count == 0)
        {
            ui.Text(report.Freedom == 1 ? texts.Text("one_way", "{0} moving parts. One movement moves all of them.", report.Parts)
                : texts.Text("ways", "{0} moving parts, {1} independent movements.", report.Parts, report.Freedom), ThemeColor.Muted);
        }

        if (report.Free > 0)
        {
            ui.Text(report.State == MotionState.Stopped ? texts.Text("free", "Free machines, which fall and roll as a whole: {0}", report.Free)
                : texts.Text("free.awake", "Free machines: {0}, still moving: {1}", report.Free, report.Awake), ThemeColor.Muted);
        }

        DrawJoints(ui, document, report);
    }

    // How one begins: the same tools as in the view.
    private void DrawTools(IPanelUi ui)
    {
        var tool = workspace.Map.Tool;
        var pictures = Enum.GetValues<MachineVerb>().Select(verb => new PanelPicture(verb.IdOf(), texts.TitleOf(verb), JointIcons.Of(verb), texts.AboutOf(verb)));
        if (ui.Pictures("tools", ref tool, [.. pictures], texts.Text("none", "Nothing moves yet. Take one and click a part."), 3))
        {
            workspace.Map.Tool = tool;
        }
    }

    private void DrawLoose(IPanelUi ui, LevelDocument document)
    {
        if (_loose is not { } things)
        {
            return;
        }

        foreach (var problem in things.Problems.Take(8))
        {
            ui.Text(problem.Message, ThemeColor.Problem);
        }

        if (things.Things > 0)
        {
            ui.Text(document.Motion.State == MotionState.Stopped ? texts.Text("loose.count", "Loose things: {0}", things.Things)
                : texts.Text("loose.awake", "Loose things: {0}, still moving: {1}", things.Things, things.Awake), ThemeColor.Muted);
        }
    }

    private void DrawButtons(IPanelUi ui, LevelDocument document, MachineReport report)
    {
        using (ui.Line())
        {
            var isPlaying = report.State == MotionState.Playing;
            var canKeep = _loose is { Things: > 0 } || report.Free > 0 || MachineOverlay.CanKeep(document, scripts);
            string? pressed = null;
            using (ui.Disabled(report.Joints.Count == 0 && !canKeep))
            {
                if (ui.Button("run", isPlaying ? texts.Text("pause", "Pause") : texts.Text("play", "Play"), !isPlaying))
                {
                    pressed = isPlaying ? "pause" : "play";
                }
            }

            using (ui.Disabled(report.State == MotionState.Stopped))
            {
                if (ui.Button("stop", texts.Text("stop", "Stop"), hint: texts.Text("stop.hint", "Stop, and put everything back")))
                {
                    pressed = "stop";
                }

                if (canKeep && ui.Button("keep", texts.Text("keep", "Keep"), hint: report.State == MotionState.Stopped ? null : _keep.For(document)))
                {
                    pressed = "keep";
                }
            }

            if (report.State != MotionState.Stopped)
            {
                ui.Text(string.Create(CultureInfo.InvariantCulture, $"{document.Motion.Time:0.0} s"), ThemeColor.Muted);
            }

            if (pressed != null)
            {
                _problem = null;
                MachineOverlay.Run(runner, scripts, document, editor == null ? null : json => editor.ExecuteJson(workspace.Map.SessionIn(document), json), pressed, message => _problem = message);
                _report = null;
            }
        }

        _problem = document.Motion.Message ?? (document.Motion.State == MotionState.Playing ? null : _problem);
    }

    private void DrawJoints(IPanelUi ui, LevelDocument document, MachineReport report)
    {
        var selected = workspace.Map.SessionIn(document).Selection.Objects;
        ui.List("joints", report.Joints.Count, index =>
        {
            var joint = report.Joints[index];
            var note = joint.On == null ? joint.Part : texts.Text("on", "{0} on {1}", joint.Part, joint.On);
            var isWrong = report.Problems.Any(problem => problem.Joints.Contains(joint.Id));
            var look = new RowLook(JointIcons.Of(joint.Kind), isWrong ? ThemeColor.Problem : ThemeColor.Muted)
            {
                Note = note,
                End = EndOf(joint)
            };
            if (ui.Row($"{joint.Id}", joint.Name, selected: selected.Contains(joint.Id), look: look) != RowAction.None)
            {
                workspace.Map.SessionIn(document).Selection = LevelSelection.Of(joint.Id);
            }
        });
    }

    // The whole of a joint is in its details. Here is what one compares: where it is, and what its motor gives or, without one, what it holds.
    private string? EndOf(JointReading joint)
    {
        var place = joint.Value is { } value ? Texts.ValueOf(joint.Kind, value) : null;
        var force = joint switch
        {
            { HasLetGo: true } => texts.Text("row.let_go", "motor has let go"),
            { MotorForce: { } motor, MostMotorForce: { } most } => texts.Text("row.motor", "motor {0}, most {1}", Texts.ForceOf(joint, motor), Texts.ForceOf(joint, most)),
            { Kind: JointKind.Cam, Gap: > 0 } => texts.Text("row.off", "has lifted off"),
            { Kind: JointKind.Cam, LoadInNewtons: { } push } => texts.Text("row.push", "pushed with {0}", Texts.LoadOf(push)),
            { LoadInNewtons: { } load } => texts.Text("row.load", "holds {0}", Texts.LoadOf(load)),
            _ => null
        };
        return place == null || force == null ? place ?? force : $"{force}   {place}";
    }

    private MachineReport Look(LevelDocument document)
    {
        var now = (document, document.Revision, document.Motion.PartsVersion, document.Motion.State);
        if (_report == null || _of != now || (document.Motion.State != MotionState.Stopped && _clock.Elapsed - _looked > LookEvery))
        {
            (_of, _looked, _report, _loose) = (now, _clock.Elapsed, machines!.Inspect(document), loose?.Inspect(document));
        }

        return _report;
    }
}
