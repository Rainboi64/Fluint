//
// ImGuiPuppetJob.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Jobs;
using Fluint.Layer.Windowing;

namespace Fluint.Graphics.API.GLCommon.UI;

/// <summary>
///     Attaches the ImGui renderer to the window as soon as the window exists.
/// </summary>
public class ImGuiPuppetJob : IJob
{
    public JobSchedule Schedule => JobSchedule.WindowReady;
    public int Priority => 0;

    public void Start(JobArgs args)
    {
        var window = args.Invoker as IWindow;
        window?.Puppet<ImGuiPuppet>();
    }
}
