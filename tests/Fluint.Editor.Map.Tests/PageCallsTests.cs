//
// PageCallsTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using ImGuiNET;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Calls that work on a computer and end the program in a browser.</summary>
public class PageCallsTests
{
    // Dear ImGui's functions with "..." at the end. ImGui.NET keeps the name of what is before that.
    private static bool TakesAnyNumber(MethodBase method)
    {
        return method.GetParameters().Any(parameter => parameter.Name == "fmt");
    }

    /// <summary>WebAssembly has to know what a call hands over. With a C function that takes any number of things it does not, and the page ends without a word.</summary>
    [Fact]
    public void NoModuleCallsDearImGuiWithAnyNumberOfArguments()
    {
        Assert.True(TakesAnyNumber(typeof(ImGui).GetMethod(nameof(ImGui.Text), [typeof(string)])!));
        foreach (var assembly in new[] { typeof(MapController).Assembly, Assembly.Load("Fluint.UI.Base") })
        {
            var called = CalledBy(assembly);
            Assert.True(called.Count > 20, $"Only {called.Count} calls were found in {assembly.GetName().Name}, so this looks in the wrong place.");
            Assert.Empty(called.Where(TakesAnyNumber).Select(method => $"{assembly.GetName().Name} calls {method.Name}. Use PanelDrawing or TextUnformatted."));
        }
    }

    private static unsafe List<MethodBase> CalledBy(Assembly assembly)
    {
        Assert.True(assembly.TryGetRawMetadata(out var start, out var length));
        var reader = new MetadataReader(start, length);
        return
        [
            .. from handle in reader.MemberReferences
            let reference = reader.GetMemberReference(handle)
            where reference.GetKind() == MemberReferenceKind.Method && reference.Parent.Kind == HandleKind.TypeReference
            let type = reader.GetTypeReference((TypeReferenceHandle)reference.Parent)
            where reader.GetString(type.Namespace) == "ImGuiNET"
            select assembly.ManifestModule.ResolveMethod(MetadataTokens.GetToken(handle))!
        ];
    }
}
