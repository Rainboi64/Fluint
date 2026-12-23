//
// ModuleTemplate.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Microsoft.CodeAnalysis.CSharp;

namespace Fluint.Modularity.Base;

/// <summary>Fills in <c>templates/Fluint.TemplateModule</c> for a new module.</summary>
internal static partial class ModuleTemplate
{
    private const string TemplateName = "Fluint.TemplateModule";
    private const string ResourcePrefix = "template/";

    public static void Write(string module, string folder)
    {
        if (module.Split('.').FirstOrDefault(part => SyntaxFacts.GetKeywordKind(part) != SyntaxKind.None) is { } keyword)
        {
            throw new ModuleException($"\"{keyword}\" is a C# keyword, so it cannot be part of a module name.");
        }

        var shortName = module[(module.LastIndexOf('.') + 1)..];
        var className = char.ToUpperInvariant(shortName[0]) + shortName[1..];
        var commandName = WordStart().Replace(className, "-$1").Replace('_', '-').Trim('-').ToLowerInvariant();

        Directory.CreateDirectory(folder);
        var assembly = typeof(ModuleTemplate).Assembly;

        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var text = reader.ReadToEnd()
                .Replace("template-command", commandName)
                .Replace(TemplateName, module)
                .Replace("TemplateCommand", className + "Command");
            var name = resource[ResourcePrefix.Length..]
                .Replace(TemplateName, module)
                .Replace("TemplateCommand", className + "Command");

            // In the repository the template references the Fluint.Layer project. Elsewhere there is only the DLL.
            // This matters for an editor; the workshop's own compiler finds Fluint.Layer without it.
            text = LayerProject().Replace(text,
                $"<Reference Include=\"Fluint.Layer\" HintPath=\"{typeof(IModule).Assembly.Location}\" Private=\"false\"/>");
            File.WriteAllText(Path.Combine(folder, name), text);
        }
    }

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex WordStart();

    [GeneratedRegex("<ProjectReference[^>]*Fluint\\.Layer\\.csproj\"[^>]*/>")]
    private static partial Regex LayerProject();
}
