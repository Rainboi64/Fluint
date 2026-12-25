//
// MaterialImageSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.IO;
using System.Linq;
using System.Text;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Levels.Editor;
using Fluint.VirtualFileSystem.Base;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>The module that reads the images of materials is replaced while it reads. The lab checks that the old version leaves the memory.</summary>
public class MaterialImageSwapTests
{
    private const string Module = "Fluint.Levels.Rendering";

    [Fact]
    public void ImagesOutliveTheirModule_AndTheNextOneGoesOn()
    {
        var folder = Directory.CreateTempSubdirectory("fluint-images-").FullName;
        var workspace = new LevelWorkspace(folder);
        using var lab = new Lab(services =>
        {
            services.AddInstance(workspace);
            services.AddInstance<IImageReader>(new Reader());
            services.AddModule(typeof(FolderFileSystem));
            services.AddModule(typeof(Materials));
        });
        try
        {
            GrowingSwapTests.Load(lab, Module);
            var project = lab.Packet.GetSingleton<IVirtualFileSystem>();
            foreach (var name in Enumerable.Range(0, 20).Select(i => $"wall{i}"))
            {
                project.Write($"textures/{name}.png", [1]);
                project.Write($"materials/{name}.material", Encoding.UTF8.GetBytes("{\"fluint_material\": 1, \"surface\": {\"image\": \"textures/" + name + ".png\"}}"));
            }

            var before = Load("wall0");
            Assert.Equal(2, before.Width);
            for (var i = 1; i < 20; i++)
            {
                Images().Find($"wall{i}"); // Starts reading them, and does not wait.
            }

            GrowingSwapTests.Load(lab, Module, "2");
            Assert.Same(before, Load("wall0")); // Not read again.
            Assert.All(Enumerable.Range(1, 19), i => Assert.Equal(2, Load($"wall{i}").Width));
            GrowingSwapTests.Load(lab, Module, "3");
            Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);
        }
        finally
        {
            Directory.Delete(folder, true);
        }

        return;

        IMaterialImages Images()
        {
            return lab.Packet.GetSingleton<IMaterialImages>();
        }

        ImagePixels Load(string material)
        {
            var image = Images().Load(material);
            Assert.True(image?.Pixels != null, image?.Problem ?? "There is no image.");
            return image.Pixels;
        }
    }

    /// <summary>A slow disk, so that the module is replaced in the middle of it.</summary>
    private sealed class Reader : IImageReader
    {
        public bool CanRead(string name)
        {
            return true;
        }

        public ImagePixels Read(byte[] file, int most = int.MaxValue)
        {
            System.Threading.Thread.Sleep(30);
            return new ImagePixels(2, 2, new byte[16]);
        }

        public (int Width, int Height)? Measure(byte[] file)
        {
            return (2, 2);
        }
    }
}
