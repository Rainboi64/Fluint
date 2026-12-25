//
// Source.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Fluint.Layer.Localization;
using Fluint.Layer.Modularity;
using Fluint.Layer.Playing;

namespace Fluint.Flows.Panel;

/// <summary>The C# of a box, in the code editor of the person. When they save it, the module is built, tested and swapped in.</summary>
internal sealed class Source(IModuleWorkshop? workshop, ILocalizationManager? texts) : IDisposable
{
    private readonly Dictionary<string, IDisposable> _watched = new(StringComparer.Ordinal);

    // Written by another thread when a build is done.
    private volatile Report? _report;

    /// <summary>What came of the last time the code was saved, or null.</summary>
    public (string Text, bool IsProblem)? Last => _report is { } report ? (report.Text, report.IsProblem) : null;

    public void Dispose()
    {
        foreach (var watch in _watched.Values)
        {
            watch.Dispose();
        }

        _watched.Clear();
    }

    /// <summary>Opens the code of a box.</summary>
    /// <returns>What to tell the person.</returns>
    public (string Text, bool IsProblem) Open(string node, FlowNodeInfo? info)
    {
        if (info?.Module is not { } module)
        {
            return (texts.Text("code.missing", "Nobody knows \"{0}\" now, so its code cannot be found.", node), true);
        }

        if (FileOf(node, module) is not { } file)
        {
            return (texts.Text("code.none", "The code of \"{0}\" is not here. It is in the module {1}, which came as a finished program.", node, module), false);
        }

        try
        {
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            return (texts.Text("code.no_editor", "No program opens {0}. {1}", file, exception.Message), true);
        }

        if (!workshop!.Enabled)
        {
            return (texts.Text("code.open_only", "Its code is open. Modules cannot be changed while Fluint runs now, so what you save counts from the next start."), false);
        }

        if (!_watched.ContainsKey(module))
        {
            _watched.Add(module, workshop.Watch(module, report => _report = report.Succeeded
                ? new Report(texts.Text("code.swapped", "{0} was built again, and its boxes work with the new code.", module), false)
                : new Report(texts.Text("code.failed", "{0} still works with the old code: {1}", module, report), true)));
        }

        return (texts.Text("code.open", "Its code is open. When you save it, the box works with the new code."), false);
    }

    /// <summary>The file with the class of a box, or null when there is no source.</summary>
    internal string? FileOf(string node, string module)
    {
        if (workshop == null || !workshop.SourceModules.Contains(module))
        {
            return null;
        }

        var attribute = new Regex($@"\[(\w+\s*,\s*)?FlowNode(Attribute)?\(\s*""{Regex.Escape(node)}""");
        var file = workshop.ListFiles(module).Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).FirstOrDefault(file => attribute.IsMatch(workshop.ReadFile(module, file)));
        return file == null ? null : Path.Combine(workshop.SourceFolder, module, file);
    }

    private sealed record Report(string Text, bool IsProblem);
}
