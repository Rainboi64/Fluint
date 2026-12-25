using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.Runtime;
using Xunit;

namespace Fluint.Layer.Tests;

public sealed class ModuleNativeLibrariesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-native-").FullName;

    private static (string System, string Prefix, string Plain, string Versioned) Names =>
        OperatingSystem.IsWindows() ? ("win", "", "glfw.dll", "glfw.3.dll")
        : OperatingSystem.IsMacOS() ? ("osx", "lib", "libglfw.dylib", "libglfw.3.dylib")
        : ("linux", "lib", "libglfw.so", "libglfw.so.3");

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    private string Put(params string[] path)
    {
        var file = Path.Combine([_folder, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        return file;
    }

    [Fact]
    public void ALibraryWithItsVersionInTheName_IsFound()
    {
        var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var file = Put("runtimes", $"{Names.System}-{architecture}", "native", Names.Versioned);

        Assert.Equal([file], ModuleNativeLibraries.Candidates(_folder, "glfw"));
    }

    [Fact]
    public void ThePlainNameComesFirst_AndOtherFilesAreNotCandidates()
    {
        var versioned = Put(Names.Versioned);
        var plain = Put(Names.Plain);
        Put(Names.Prefix + "glfw.debug" + Path.GetExtension(Names.Plain));
        Put(Names.Prefix + "glfw.txt");

        Assert.Equal([plain, versioned], ModuleNativeLibraries.Candidates(_folder, "glfw").ToArray());
    }

    [Fact]
    public void AMissingFolder_GivesNoCandidates()
    {
        Assert.Empty(ModuleNativeLibraries.Candidates(Path.Combine(_folder, "missing"), "glfw"));
    }

    /// <summary>A part of the system is asked for by its place. The folder has nothing to say about that, and must not fail.</summary>
    [Fact]
    public void AWholePath_GivesNoCandidates()
    {
        Assert.Empty(ModuleNativeLibraries.Candidates(_folder, Path.Combine(Path.GetPathRoot(_folder)!, "usr", "lib", "libobjc.A.dylib")));
    }
}
