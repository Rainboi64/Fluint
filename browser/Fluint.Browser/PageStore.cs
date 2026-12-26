//
// PageStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;

namespace Fluint.Browser;

/// <summary>The database of the browser. The other half is <c>store.js</c>.</summary>
internal sealed partial class PageStore : IProjectStore
{
    private const string Module = "fluint.store";

    /// <summary>A page has one.</summary>
    public static readonly PageStore Only = new();

    private PageStore()
    {
    }

    public bool HasFolders => CanOpenFolders();

    public void Read(string id)
    {
        AskFor(id);
    }

    public void Release(string id)
    {
        LetGo(id);
    }

    public void Save(Saving what, byte[] content)
    {
        SaveProject(JsonSerializer.Serialize(what, JsonSerializerOptions.Web), content);
    }

    public void Rename(string id, string name)
    {
        RenameProject(id, name);
    }

    public void Copy(string id, string name)
    {
        CopyProject(id, name);
    }

    public void Delete(string id)
    {
        DeleteProject(id);
    }

    public void AskForFolder()
    {
        ChooseFolder();
    }

    public void TakePicture(string id, double x, double y, double width, double height)
    {
        PictureFrom(id, x, y, width, height);
    }

    public void ShowPicture(string id)
    {
        PictureOf(id);
    }

    [JSImport("hasFolders", Module)]
    private static partial bool CanOpenFolders();

    [JSImport("read", Module)]
    private static partial void AskFor(string id);

    [JSImport("release", Module)]
    private static partial void LetGo(string id);

    [JSImport("save", Module)]
    private static partial void SaveProject(string what, [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] content);

    [JSImport("rename", Module)]
    private static partial void RenameProject(string id, string name);

    [JSImport("copy", Module)]
    private static partial void CopyProject(string id, string name);

    [JSImport("remove", Module)]
    private static partial void DeleteProject(string id);

    [JSImport("chooseFolder", Module)]
    private static partial void ChooseFolder();

    [JSImport("takePicture", Module)]
    private static partial void PictureFrom(string id, double x, double y, double width, double height);

    [JSImport("showPicture", Module)]
    private static partial void PictureOf(string id);
}
