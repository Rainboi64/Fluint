//
// ModuleHistoryTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Storage;
using Xunit;

namespace Fluint.Storage.Tests;

public class ModuleHistoryTests
{
    private const string Folder = "/modules";
    private const string Notifications = "Fluint.Layer.Diagnostics.INotificationProvider";

    /// <summary>The schema as it was before module versions were stored.</summary>
    private static readonly DatabaseSchema OldSchema = new(ApplicationDatabase.ApplicationId,
        ApplicationDatabase.Schema.Migrations.TakeWhile(migration => !migration.Name.Contains("module versions"))
            .ToArray());

    [Fact]
    public void ADatabaseOfAnOlderFluint_IsUpgraded_AndGetsTheNotificationChoice()
    {
        using var temp = new TempDirectory();
        SqliteDatabase.Open(temp.File("app.db"), OldSchema).Dispose();

        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        Assert.Equal("Fluint.Diagnostics.Base.NotificationProvider",
            storage.ModuleOverrides.GetPreferredImplementation(Notifications));
        Assert.Equal(1, storage.ModuleHistory.AddVersion(Folder, "A", "sha"));
    }

    [Fact]
    public void AChoiceTheUserAlreadyMade_IsNotReplacedByTheUpgrade()
    {
        using var temp = new TempDirectory();
        using (var old = SqliteDatabase.Open(temp.File("app.db"), OldSchema))
        {
            new SqliteModuleOverrides(old).SetPreferredImplementation(Notifications, "Mine");
        }

        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        Assert.Equal("Mine", storage.ModuleOverrides.GetPreferredImplementation(Notifications));
    }

    [Fact]
    public void Versions_AreNumberedPerModuleAndFolder()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var history = storage.ModuleHistory;

        Assert.Equal(1, history.AddVersion(Folder, "A", "one"));
        Assert.Equal(2, history.AddVersion(Folder, "A", "two"));
        Assert.Equal(1, history.AddVersion(Folder, "B", "one"));
        Assert.Equal(1, history.AddVersion("/other", "A", "one"));
        history.SetTested(Folder, "A", 2, true);

        Assert.Equal([null, true], history.GetVersions(Folder, "A").Select(version => version.Tested));
    }

    [Fact]
    public void TheActiveSet_BecomesGood_OnlyWhenTheSessionEnds()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));
        var history = storage.ModuleHistory;

        Assert.False(history.BeginSession(Folder).Recovered);
        history.SetActive(Folder, "A", 1);
        history.EndSession(Folder);

        Assert.Equal(1, history.BeginSession(Folder).Active["A"]);
        history.SetActive(Folder, "A", 2);
        history.SetActive(Folder, "B", 1);
        // No EndSession: the program crashed.

        var session = history.BeginSession(Folder);
        Assert.True(session.Recovered);
        Assert.Equal([("A", 1)], session.Active.Select(entry => (entry.Key, entry.Value)));
    }

    [Fact]
    public void Overrides_ASingleClassCanBeSwitchedOff()
    {
        using var temp = new TempDirectory();
        using var storage = ApplicationDatabase.Open(temp.File("app.db"));

        storage.ModuleOverrides.SetImplementationDisabled("My.Job", true);
        Assert.Equal(["My.Job"], storage.ModuleOverrides.Snapshot().DisabledImplementations);

        storage.ModuleOverrides.SetImplementationDisabled("My.Job", false);
        Assert.Empty(storage.ModuleOverrides.Snapshot().DisabledImplementations);
    }
}
