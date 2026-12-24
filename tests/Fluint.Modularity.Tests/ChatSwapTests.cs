//
// ChatSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Chat;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Storage;
using Fluint.Tasks.Base;
using Fluint.VirtualFileSystem.Base;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>An agent of the chat is replaced while it answers.</summary>
public sealed class ChatSwapTests : IDisposable
{
    private readonly LevelWorkspace _workspace = new(Directory.CreateTempSubdirectory("fluint-chat-swap-").FullName);

    public void Dispose()
    {
        Directory.Delete(_workspace.ProjectFolder, true);
    }

    [Fact]
    public void AnAgentThatStops_IsReplacedInTheMiddleOfAnAnswer_AndLeavesTheMemory()
    {
        using var lab = CreateLab();
        lab.Swap(Agent("answer.Write(\"old\"); await System.Threading.Tasks.Task.Delay(-1, stop);"));
        var (chat, first) = Ask(lab, "old");

        // Swap also checks that the old version has left the memory.
        lab.Swap(Agent("answer.Write(\"new\"); await System.Threading.Tasks.Task.Yield();"));

        lock (_workspace.Chats.Gate)
        {
            Assert.Equal("Agent was replaced while it answered. Send the message again.", _workspace.Chats.Get<Failed>(first)?.Reason);
            Assert.False(_workspace.Chats.Has<Answering>(first));
        }

        Ask(lab, "new", chat);
    }

    [Fact]
    public void AnAgentThatThrows_IsNotKeptInMemoryByItsError()
    {
        using var lab = CreateLab();
        lab.Swap(Agent("answer.Write(\"old\"); await System.Threading.Tasks.Task.Yield(); throw new Own();"));
        var (_, first) = Ask(lab, "old");
        Until(() => _workspace.Chats.Get<Failed>(first)?.Reason == "Agent failed: mine");
        lab.Swap(Agent("await System.Threading.Tasks.Task.Yield();"));
    }

    [Fact]
    public void AnAgentThatDoesNotStop_IsNotReplacedYet_AndTheChatGoesOn()
    {
        using var lab = CreateLab();
        lab.Swap(Agent("answer.Write(\"old\"); while (!ChatSwapTests.MayEnd) { Thread.Sleep(5); } await System.Threading.Tasks.Task.Yield();"));
        MayEnd = false;
        var (_, first) = Ask(lab, "old");

        var version = lab.Add(Agent("answer.Write(\"new\"); await System.Threading.Tasks.Task.Yield();"));
        var report = lab.Swapper.Swap(Lab.Module, version);
        Assert.False(report.Succeeded);
        Assert.Contains("still working", report.ToString());
        Until(() => !_workspace.Chats.Has<Answering>(first));

        MayEnd = true;
        for (var i = 0; !report.Succeeded && i < 100; i++)
        {
            Thread.Sleep(20);
            report = lab.Swapper.Swap(Lab.Module, version);
        }

        Assert.True(report.Succeeded, report.ToString());
        Ask(lab, "new");
    }

    public static volatile bool MayEnd;

    private Lab CreateLab()
    {
        return new Lab(services =>
        {
            services.AddInstance(_workspace);
            services.AddInstance<ILevelFileStore>(new LevelFileStore());
            services.AddInstance(DispatchProxy.Create<ICommandGateway, PanelSwapTests.Nothing>());
            services.AddModule(typeof(MainThreadDispatcher));
            services.AddModule(typeof(FolderFileSystem));
            services.AddModule(typeof(Chats));
        });
    }

    private static string Agent(string body)
    {
        return $$"""
                 public sealed class Own() : Exception("mine");
                 public sealed class TestAgent : Fluint.Layer.Chat.IChatAgent
                 {
                     public string Name => "Agent";
                     public async System.Threading.Tasks.Task Answer(Fluint.Layer.Chat.IAnswer answer, CancellationToken stop) { {{body}} }
                 }
                 """;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private (StableId Chat, StableId Answer) Ask(Lab lab, string expected, StableId? existing = null)
    {
        var chats = lab.Packet.GetSingleton<IChats>();
        var chat = existing ?? chats.Start("Agent");
        var answer = chats.Send(chat, "Hello");
        Until(() => _workspace.Chats.Get<Message>(answer)?.Text == expected);
        return (chat, answer);
    }

    private void Until(Func<bool> condition)
    {
        for (var i = 0; i < 1000; i++)
        {
            lock (_workspace.Chats.Gate)
            {
                if (condition())
                {
                    return;
                }
            }

            Thread.Sleep(5);
        }

        Assert.Fail("It did not happen in time.");
    }
}
