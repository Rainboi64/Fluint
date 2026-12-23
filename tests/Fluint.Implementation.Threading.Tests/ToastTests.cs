using System.Numerics;
using System.Reflection;
using Fluint.Diagnostics.Base;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Localization;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Tasks.Base;
using Fluint.UI.Base;
using ImGuiNET;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>Runs real ImGui frames, without a window or a graphics card.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class ToastTests : IDisposable
{
    private readonly IntPtr _context = ImGui.CreateContext();
    private readonly NotificationProvider _provider = new();
    private readonly Toast _toast;

    public ToastTests()
    {
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.DisplaySize = new Vector2(1280, 720);
        io.DeltaTime = 1 / 60f;
        io.Fonts.AddFontDefault();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out _, out _);

        var modules = new ModuleCollection();
        modules.AddInstance<INotificationProvider>(_provider);
        // Not bound to a loop, so it runs what is posted at once.
        modules.AddInstance<IMainThreadDispatcher>(new MainThreadDispatcher());
        modules.AddInstance<ITheme>(DispatchProxy.Create<ITheme, DefaultTheme>());
        modules.AddInstance<ILocalizationManager>(DispatchProxy.Create<ILocalizationManager, Untranslated>());
        _toast = new Toast(modules.GenerateModulePacket(null));
        _toast.Begin("toast");
    }

    public void Dispose()
    {
        ImGui.DestroyContext(_context);
    }

    // One frame with the 3D view and the toasts. Returns whether the view would get the keyboard.
    private bool Frame()
    {
        ImGui.NewFrame();
        ImGui.Begin("3D view");
        var focused = ImGui.IsWindowFocused();
        ImGui.End();
        _toast.Tick();
        ImGui.Render();
        return focused;
    }

    [Fact]
    public void AToast_DoesNotTakeTheKeyboardFromTheViewport()
    {
        Frame();
        Assert.True(Frame());

        _provider.AddNotification(NotificationType.Information, "", "Session started");

        // The focus used to go to the toast on the frame after it appeared, and stay there.
        for (var i = 0; i < 10; i++)
        {
            Assert.True(Frame(), $"the viewport lost the focus on frame {i}");
        }
    }

    [Fact]
    public void Toasts_AreDrawn_AlsoWithoutATitleOrWithPercentSigns()
    {
        Frame();
        var before = ImGui.GetDrawData().TotalVtxCount;

        _provider.AddNotification(NotificationType.Warning, null, "100% of 50%s used");
        _provider.AddNotification(NotificationType.Error, "", "Could not open the file");
        Frame();

        Assert.True(ImGui.GetDrawData().TotalVtxCount > before);
    }

    public class Untranslated : DispatchProxy
    {
        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            return targetMethod.ReturnType == typeof(string) ? args.FirstOrDefault() ?? "" : null;
        }
    }

    public class DefaultTheme : DispatchProxy
    {
        private readonly ThemeValues _values = new();

        protected override object Invoke(MethodInfo method, object[] args)
        {
            return method!.ReturnType == typeof(ThemeValues) ? _values : null;
        }
    }
}
