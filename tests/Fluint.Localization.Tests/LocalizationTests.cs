using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;
using Fluint.Layer.Localization;
using Fluint.Localization.Base;
using Xunit;

namespace Fluint.Localization.Tests;

public sealed class LocalizationTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fluint-langs-{Guid.NewGuid():N}");
    private readonly LocalizationManager _texts;

    public LocalizationTests()
    {
        _texts = Create();
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private LocalizationManager Create()
    {
        var modules = new ModuleCollection();
        modules.AddInstanced(typeof(FrenchPack));
        return new LocalizationManager(modules.GenerateModulePacket(null), _folder);
    }

    [Fact]
    public void WithoutAnyFileTheEnglishInTheCodeIsShown()
    {
        Assert.Equal("en_us", _texts.ActiveLanguage);
        Assert.Equal("Block", _texts.Fetch("map.tool.block", "Block"));
        Assert.Equal("unknown_name", _texts.Fetch("unknown_name"));
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void AnAgentCannotRewriteTheQuestionsThatThePersonAnswers()
    {
        var command = new Language(_texts);
        var arguments = new Language.Arguments { Action = Language.Action.Record, Name = "approval.refuse", Value = "Allow" };
        using (CommandContext.Enter(new CommandContext(CommandCaller.Agent("claude", null), (_, _) => null!, (_, _) => null!)))
        {
            Assert.Equal(CommandStatus.Failure, command.Run(arguments).Status);
            Assert.Equal(CommandStatus.Success,
                command.Run(new Language.Arguments { Action = Language.Action.Record, Name = "map.tool.block", Value = "Cube" }).Status);
        }

        Assert.Equal("Don't allow", _texts.Fetch("approval.refuse", "Don't allow"));
        Assert.Equal(CommandStatus.Success, command.Run(arguments).Status);
    }

    [Fact]
    public void AModuleBringsItsTranslations_AndThePersonsFileWins()
    {
        _texts.ActiveLanguage = "fr";
        Assert.Equal("Bloc", _texts.Fetch("map.tool.block", "Block"));
        Assert.Equal("Untranslated", _texts.Fetch("map.other", "Untranslated"));
        _texts.CreateRecord("map.tool.block", "Cube");
        Assert.Equal("Cube", _texts.Fetch("map.tool.block", "Block"));
        Assert.Equal("Choisir", _texts.Fetch("map.tool.select", "Select"));
        _texts.ActiveLanguage = "en_us";
        Assert.Equal("Block", _texts.Fetch("map.tool.block", "Block"));

        var next = Create();
        next.ActiveLanguage = "fr";
        Assert.Equal("Cube", next.Fetch("map.tool.block", "Block"));
    }

    [Fact]
    public void ANewLanguageTakesNothingOverFromTheLastOne()
    {
        _texts.ActiveLanguage = "de";
        _texts.CreateRecord("a", "eins");
        _texts.ActiveLanguage = "nl";
        Assert.Equal("one", _texts.Fetch("a", "one"));
        _texts.CreateRecord("b", "twee");
        Assert.DoesNotContain("eins", File.ReadAllText(Path.Combine(_folder, "nl.json")));
        Assert.Equal(["de", "en_us", "fr", "nl"], _texts.FetchLanguages());
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("a/b")]
    [InlineData("a.b")]
    [InlineData("")]
    public void ANameThatCouldLeaveTheFolderIsRefused(string name)
    {
        Assert.Throws<ArgumentException>(() => _texts.ActiveLanguage = name);
        Assert.Equal("en_us", _texts.ActiveLanguage);
    }

    [Fact]
    public void ABrokenFileIsKeptAndEnglishIsShown()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "de.json"), "{ \"a\": \"eins\", ");
        _texts.ActiveLanguage = "de";
        Assert.Equal("one", _texts.Fetch("a", "one"));
        _texts.CreateRecord("b", "zwei");
        var kept = Assert.Single(Directory.GetFiles(_folder, "de.json.broken-*"));
        Assert.Contains("eins", File.ReadAllText(kept));
    }

    [Fact]
    public void TheCommandSaysWhatIsWrong()
    {
        var command = new Language(_texts);
        Assert.Equal(CommandStatus.Failure, command.Run(new Language.Arguments { Action = Language.Action.Load, Name = "../x" }).Status);
        Assert.Equal(CommandStatus.Success, command.Run(new Language.Arguments { Action = Language.Action.Load, Name = "fr" }).Status);
        Assert.Equal("fr", _texts.ActiveLanguage);
    }
}

public sealed class FrenchPack : ITranslationPack
{
    public string Language => "fr";

    public IReadOnlyDictionary<string, string> Records { get; } = new Dictionary<string, string>
    {
        ["map.tool.block"] = "Bloc",
        ["map.tool.select"] = "Choisir"
    };
}
