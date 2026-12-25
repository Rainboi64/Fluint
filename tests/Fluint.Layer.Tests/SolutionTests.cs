using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Fluint.Layer.Tests;

/// <summary>
///     build.sh and run.sh build the two "With Modules Setup" configurations of Fluint.sln. They hold what the
///     program needs: everything in src, and neither the tests nor Game. Adding a project to the solution puts it
///     into every configuration, so a new module is built without further work, and a new test project is not
///     noticed by anyone but this test.
/// </summary>
public partial class SolutionTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Solution = File.ReadAllText(Path.Combine(Root, "Fluint.sln"));

    [GeneratedRegex("""^Project\("[^"]*"\) = "[^"]*", "(?<path>[^"]*\.csproj)", "(?<id>[^"]*)"\r?$""", RegexOptions.Multiline)]
    private static partial Regex Projects();

    [GeneratedRegex(@"^\s*(?<id>\{[^}]*\})\.(?<configuration>[^|]* With Modules Setup\|[^.]*)\.Build\.0 = ", RegexOptions.Multiline)]
    private static partial Regex Builds();

    [Fact]
    public void ModulesSetup_BuildsEveryProjectInSrc()
    {
        var paths = Paths();
        var built = Built();
        var configurations = built.Select(build => build.Configuration).Distinct().ToArray();
        Assert.Equal(6, configurations.Length); // Debug and Release, each for Any CPU, x64 and x86.

        var missing = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
            .SelectMany(path => configurations.Select(configuration => (Path: path, Configuration: configuration)))
            .Where(wanted => !built.Any(build => build.Configuration == wanted.Configuration
                                                 && paths.GetValueOrDefault(build.Id) == wanted.Path))
            .Select(wanted => $"{wanted.Path} ({wanted.Configuration})");

        Assert.True(!missing.Any(),
            "build.sh does not build these. Add them with \"dotnet sln add\":\n" + string.Join("\n", missing));
    }

    [Fact]
    public void ModulesSetup_BuildsNothingOutsideSrc()
    {
        var paths = Paths();
        var extra = Built()
            .Where(build => !paths[build.Id].StartsWith("src/", StringComparison.Ordinal))
            .Select(build => $"{paths[build.Id]}: {build.Id}.{build.Configuration}.Build.0");

        Assert.True(!extra.Any(),
            "The program does not need these, but build.sh builds them. Remove these lines from Fluint.sln:\n" + string.Join("\n", extra));
    }

    /// <summary>A test project that nothing builds is broken before anybody sees it.</summary>
    [Fact]
    public void EveryProjectInTests_IsInTheSolution()
    {
        var paths = Paths().Values.ToHashSet();
        var missing = Directory.EnumerateFiles(Path.Combine(Root, "tests"), "*.csproj", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
            .Where(path => !paths.Contains(path));

        Assert.True(!missing.Any(), "Nothing builds these. Add them to Fluint.sln:\n" + string.Join("\n", missing));
    }

    private static Dictionary<string, string> Paths() =>
        Projects().Matches(Solution).ToDictionary(match => match.Groups["id"].Value, match => match.Groups["path"].Value.Replace('\\', '/'));

    private static (string Id, string Configuration)[] Built() =>
        Builds().Matches(Solution).Select(match => (match.Groups["id"].Value, match.Groups["configuration"].Value)).ToArray();

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Fluint.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Fluint.sln was not found above " + AppContext.BaseDirectory);
    }
}
