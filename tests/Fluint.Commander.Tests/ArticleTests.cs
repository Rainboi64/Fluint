//
// ArticleTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Finding;
using Xunit;

namespace Fluint.Commander.Tests;

public class ArticleTests
{
    private static string Root([CallerFilePath] string file = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
    }

    [Fact]
    public async Task TheSourceOfTheArticleIsFoundAndChosen()
    {
        using var program = new Program(false, services: services => services.AddModule(typeof(StageSource)));
        var finder = program.Packet.GetSingleton<IFinder>();
        var found = finder.FindAll("lihgthouse").Groups.Single(group => group.Title == "Stages").Items.Single();
        var outcome = await finder.Choose(found, new FoundChoice(CommandCaller.Console, new Dictionary<string, string>()));
        Assert.Equal("Lighthouse begins.", outcome.Text);

        var sample = File.ReadAllText(Path.Combine(Root(), "tests/Fluint.Commander.Tests/SampleSource.cs"));
        Assert.Contains(sample[sample.IndexOf("public sealed class", StringComparison.Ordinal)..].Trim(), File.ReadAllText(Path.Combine(Root(), "docs/articles/commander.md")));
    }

    [Fact]
    public void TheModuleReferencesOnlyTheLayer_AndHasNoStaticVariables()
    {
        var folder = Path.Combine(Root(), "src", "Fluint.Commander");
        var references = XDocument.Load(Path.Combine(folder, "Fluint.Commander.csproj")).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')));
        Assert.Equal(["Fluint.Layer"], references);
        Assert.All(Directory.GetFiles(folder, "*.cs"), file => Assert.DoesNotContain("GetSingleton<", File.ReadAllText(file)));

        using var program = new Program(false);
        var types = program.Packet.GetSingleton<IFinder>().GetType().Assembly.GetTypes().Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute)));
        Assert.All(types.SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)),
            field => Assert.True(field.IsLiteral || field.IsInitOnly, field.Name));
    }
}
