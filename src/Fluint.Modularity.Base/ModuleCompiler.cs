//
// ModuleCompiler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Fluint.Layer;
using Fluint.Layer.Modularity;
using Fluint.Layer.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Fluint.Modularity.Base;

/// <summary>
///     Compiles a module's source folder inside this process, with Roslyn (the C# compiler as a library).
/// </summary>
/// <remarks>
///     <para>
///         Why not <c>dotnet build</c>: that needs the .NET SDK (hundreds of megabytes) on the user's computer and
///         takes seconds for a small module, while Roslyn is already shipped with Fluint and takes a fraction of
///         that. Also, a project file can run any program during <c>dotnet build</c>; compiling this way runs no
///         code of the module at all.
///     </para>
///     <para>
///         The price: only the project settings below are understood, no NuGet package is downloaded, and no source
///         generators. Anything else in the project file that would change the result is reported as an error
///         instead of being ignored.
///     </para>
/// </remarks>
internal static class ModuleCompiler
{
    /// <summary>The subfolder for DLLs only this module needs. They are copied next to the built module.</summary>
    private const string LibraryFolder = "lib";

    private static readonly string[] ImplicitUsings =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading",
        "System.Threading.Tasks"
    ];

    // Reading the .NET libraries is the slow part of the first build, so they are kept.
    private static readonly Lazy<IReadOnlyList<MetadataReference>> PlatformReferences = new(FindPlatformReferences);

    // As Fluint itself. Whoever starts one that is not wants to go through the code with a debugger.
    private static readonly bool IsOptimised = typeof(IModule).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true;

    /// <param name="module">The assembly's name.</param>
    /// <param name="folder">Where the module is, for its libraries and for the paths in messages.</param>
    /// <param name="sources">
    ///     The C# files and the project file, by path. Their content and not only their names, so that what is compiled is
    ///     exactly what the caller keeps, whatever somebody writes into the folder meanwhile.
    /// </param>
    /// <param name="diagnostics">Errors and warnings are added here.</param>
    /// <param name="cancellation">Stops the build.</param>
    /// <returns>The built files by name, or null when there were errors.</returns>
    public static Dictionary<string, byte[]>? Compile(string module, string folder,
        IReadOnlyDictionary<string, byte[]> sources, List<BuildDiagnostic> diagnostics, CancellationToken cancellation)
    {
        var libraries = FindLibraries(folder);
        var project = ReadProject(module, sources, libraries, diagnostics);
        var code = sources.Where(source => IsCode(source.Key)).ToArray();

        if (code.Length == 0)
        {
            diagnostics.Add(new BuildDiagnostic(true, "", 0, 0, "FLUINT1003", "The module has no .cs files."));
        }

        if (diagnostics.Any(diagnostic => diagnostic.IsError))
        {
            return null;
        }

        var parseOptions = new CSharpParseOptions(project.Language, DocumentationMode.Parse, SourceCodeKind.Regular,
            ["TRACE"]);
        var trees = code.Select(source =>
        {
            var text = SourceText.From(new MemoryStream(source.Value), Encoding.UTF8, SourceHashAlgorithm.Sha256);
            return CSharpSyntaxTree.ParseText(text, parseOptions, Path.Combine(folder, source.Key), cancellation);
        }).ToList();

        if (project.ImplicitUsings)
        {
            trees.Add(CSharpSyntaxTree.ParseText(
                SourceText.From(string.Concat(ImplicitUsings.Select(name => $"global using global::{name};\n")),
                    Encoding.UTF8, SourceHashAlgorithm.Sha256), parseOptions, "ImplicitUsings.g.cs", cancellation));
        }

        // Deterministic: the same source gives the same bytes, which is how an unchanged module is recognised.
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: IsOptimised ? OptimizationLevel.Release : OptimizationLevel.Debug, allowUnsafe: project.AllowUnsafe, deterministic: true,
            nullableContextOptions: project.Nullable);

        var compilation = CSharpCompilation.Create(module, trees,
            PlatformReferences.Value.Concat(libraries.Where(IsAssembly).Concat(project.SharedLibraries)
                .Select(path => MetadataReference.CreateFromFile(path))), options);

        using var assembly = new MemoryStream();
        using var symbols = new MemoryStream();
        var result = compilation.Emit(assembly, symbols,
            options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb,
                pdbFilePath: module + ".pdb"),
            cancellationToken: cancellation);

        diagnostics.AddRange(result.Diagnostics
            .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning && !diagnostic.IsSuppressed)
            .Select(diagnostic => Convert(diagnostic, folder))
            .OrderBy(diagnostic => !diagnostic.IsError)
            .ThenBy(diagnostic => diagnostic.File, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.Line));

        if (!result.Success)
        {
            return null;
        }

        var files = libraries.ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes);
        files[module + ".dll"] = assembly.ToArray();
        files[module + ".pdb"] = symbols.ToArray();
        return files;
    }

    public static bool IsCode(string path)
    {
        return path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    private static Project ReadProject(string module, IReadOnlyDictionary<string, byte[]> sources, IReadOnlyList<string> libraries,
        List<BuildDiagnostic> diagnostics)
    {
        var name = module + ".csproj";
        var project = new Project(false, NullableContextOptions.Disable, false, LanguageVersion.Default, []);

        // Not required: a folder with C# files is enough.
        if (!sources.TryGetValue(name, out var content))
        {
            return project;
        }

        XDocument document;

        try
        {
            document = XDocument.Load(new MemoryStream(content), LoadOptions.SetLineInfo);
        }
        catch (XmlException exception)
        {
            diagnostics.Add(new BuildDiagnostic(true, name, exception.LineNumber, exception.LinePosition, "FLUINT1000",
                exception.Message));
            return project;
        }

        foreach (var element in document.Descendants())
        {
            var include = element.Attribute("Include")?.Value ?? "";

            switch (element.Name.LocalName)
            {
                // A library Fluint already ships is shared by all modules, so there is nothing to download.
                case "PackageReference" when FindShared(include) is { } shared:
                    project = project with { SharedLibraries = [.. project.SharedLibraries, shared] };
                    break;
                case "PackageReference":
                    Report("FLUINT1001",
                        $"Fluint does not ship {include}, and NuGet packages are not downloaded here. Put its DLL " +
                        $"into the {LibraryFolder} folder of the module.");
                    break;
                case "ProjectReference" when FileName(include) != "Fluint.Layer.csproj":
                    Report("FLUINT1002",
                        $"A module may only reference Fluint.Layer, not {FileName(include)}. Use an interface in " +
                        "Fluint.Layer to reach another module.");
                    break;
                case "Reference" when include != "Fluint.Layer"
                                      && !libraries.Any(library => Path.GetFileNameWithoutExtension(library) == include):
                    Report("FLUINT1002", $"{include} is not in the {LibraryFolder} folder of the module.");
                    break;
                case "ImplicitUsings":
                    project = project with { ImplicitUsings = IsOn(element) };
                    break;
                case "Nullable":
                    project = project with
                    {
                        Nullable = Enum.TryParse<NullableContextOptions>(element.Value.Trim(), true, out var nullable)
                            ? nullable
                            : NullableContextOptions.Disable
                    };
                    break;
                case "AllowUnsafeBlocks":
                    project = project with { AllowUnsafe = IsOn(element) };
                    break;
                case "LangVersion" when LanguageVersionFacts.TryParse(element.Value.Trim(), out var language):
                    project = project with { Language = language };
                    break;
            }

            void Report(string code, string message)
            {
                var line = (IXmlLineInfo)element;
                diagnostics.Add(new BuildDiagnostic(true, name, line.LineNumber, line.LinePosition, code, message));
            }
        }

        return project;

        static bool IsOn(XElement element) => element.Value.Trim().ToLowerInvariant() is "enable" or "true";
        static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
    }

    /// <summary>A library in the folder the modules came in. By package name, which nearly always is the DLL's name.</summary>
    private static string? FindShared(string package)
    {
        // The project file is just text somebody wrote; it must not be able to name a path.
        if (package.Length == 0 || Path.GetFileName(package) != package)
        {
            return null;
        }

        var path = Path.Combine(AppContext.BaseDirectory, InstanceManager.ModulesFolderName, package + ".dll");
        return File.Exists(path) ? path : null;
    }

    public static IReadOnlyList<string> FindLibraries(string folder)
    {
        var libraries = Path.Combine(folder, LibraryFolder);

        // Links are skipped: they could bring in a file from outside the module's folder.
        return Directory.Exists(libraries) && new DirectoryInfo(libraries).LinkTarget is null
            ? new DirectoryInfo(libraries).GetFiles()
                .Where(file => file.LinkTarget is null && !file.Name.StartsWith('.'))
                .Select(file => file.FullName)
                .Order(StringComparer.Ordinal)
                .ToArray()
            : [];
    }

    private static bool IsAssembly(string path)
    {
        if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        using var file = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(path));
        return file.HasMetadata;
    }

    /// <summary>The .NET libraries this process runs on, and Fluint.Layer. Nothing else of Fluint.</summary>
    private static IReadOnlyList<MetadataReference> FindPlatformReferences()
    {
        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => Path.GetDirectoryName(path) == framework)
            .Append(typeof(IModule).Assembly.Location)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();
    }

    private static BuildDiagnostic Convert(Diagnostic diagnostic, string folder)
    {
        var span = diagnostic.Location.GetMappedLineSpan();
        var hasPlace = diagnostic.Location.IsInSource;

        return new BuildDiagnostic(diagnostic.Severity == DiagnosticSeverity.Error,
            hasPlace ? Path.GetRelativePath(folder, span.Path).Replace('\\', '/') : "",
            hasPlace ? span.StartLinePosition.Line + 1 : 0,
            hasPlace ? span.StartLinePosition.Character + 1 : 0,
            diagnostic.Id, diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed record Project(
        bool ImplicitUsings,
        NullableContextOptions Nullable,
        bool AllowUnsafe,
        LanguageVersion Language,
        IReadOnlyList<string> SharedLibraries);
}
