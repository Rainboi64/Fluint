//
// ApprovalPromptTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Numerics;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Approvals;
using Fluint.Layer.Input;
using Fluint.Layer.UI;
using ImGuiNET;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>The question in real ImGui frames, without a window: what the person sees, and which clicks count.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed unsafe class ApprovalPromptTests : IDisposable
{
    private static readonly Vector2 Screen = new(1200, 900);

    private readonly Questions _approvals = new();
    private readonly IntPtr _context = ImGui.CreateContext();
    private readonly MapDriver _map = new();
    private readonly Theme _theme = new(new ThemeValues());
    private readonly ApprovalPrompt _prompt;

    public ApprovalPromptTests()
    {
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.DisplaySize = Screen;
        io.DeltaTime = 1 / 60f;
        io.Fonts.AddFontDefault();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out _, out _);
        // After the prompt was made: it does not show what was there before it.
        _prompt = new ApprovalPrompt(_map.Map, _theme, _approvals, null);
        Ask(3);
    }

    public void Dispose()
    {
        _prompt.Dispose();
        ImGui.DestroyContext(_context);
        _map.Dispose();
    }

    [Fact]
    public void ThePersonOpensIt_WaitsAMoment_AndAllows()
    {
        Open();
        Frame(40);
        Click(AllowButton());

        Assert.Equal(1, _approvals.Allowed);
    }

    [Fact]
    public void AnAgent_CannotOpenIt()
    {
        _approvals.CanAnswer = false;
        Click(MenuButton());
        Assert.False(_prompt.IsOpen);

        _approvals.CanAnswer = true;
        Click(MenuButton());
        Assert.True(_prompt.IsOpen);
    }

    [Fact]
    public void WhileAnAgentHasTheMouse_NothingInItReacts()
    {
        Open();
        Frame(40);
        _approvals.CanAnswer = false;
        Frame(2);
        var before = Dialog();
        var allow = AllowButton();

        Click(FileHeader());
        ImGui.GetIO().AddMouseWheelEvent(0, -3);
        Frame(5);
        Click(ReasonField());
        ImGui.GetIO().AddInputCharactersUTF8("yes please");
        Frame(5);
        Click(allow);
        _map.Input.Press(Key.Escape);
        Frame();
        _map.Input.NextFrame();
        _map.Input.Release(Key.Escape);
        Click(new Vector2(1, 1));

        Assert.True(_prompt.IsOpen);
        Assert.Equal((0, 0), (_approvals.Allowed, _approvals.Refused));
        Assert.Equal(before, Dialog());

        // The same clicks work for the person, so the test did hit something.
        _approvals.CanAnswer = true;
        Frame(2);
        before = Dialog();
        Click(FileHeader());
        Assert.NotEqual(before, Dialog());
        Click(ReasonField());
        ImGui.GetIO().AddInputCharactersUTF8("no");
        Frame(5);
        _approvals.CanAnswer = false;
        Frame();

        // The person has the mouse again. What the agent did just before does not help it: the wait begins now.
        _approvals.CanAnswer = true;
        Click(allow);
        Assert.Equal(0, _approvals.Allowed);
        Frame(40);
        Click(allow);
        Assert.Equal(1, _approvals.Allowed);
    }

    [Fact]
    public void AClickThatWasUnderWay_DoesNotAllow()
    {
        Open();
        var allow = AllowButton();

        // Too early.
        Click(allow);
        Assert.Equal(0, _approvals.Allowed);

        // It went down too early, and comes up when the wait is over.
        var io = ImGui.GetIO();
        io.AddMouseButtonEvent(0, true);
        Frame(60);
        io.AddMouseButtonEvent(0, false);
        Frame(3);
        Assert.Equal(0, _approvals.Allowed);

        // It went down somewhere else.
        Move(new Vector2(5, 500));
        io.AddMouseButtonEvent(0, true);
        Frame(3);
        Move(allow);
        io.AddMouseButtonEvent(0, false);
        Frame(3);
        Assert.Equal(0, _approvals.Allowed);

        Click(allow);
        Assert.Equal(1, _approvals.Allowed);
    }

    [Fact]
    public void AButtonThatWasDownBeforeItOpened_DoesNotAllow()
    {
        Open();
        var allow = AllowButton();
        Frame(40);
        _map.Input.Press(Key.Escape);
        Frame();
        _map.Input.NextFrame();
        _map.Input.Release(Key.Escape);
        Frame();
        Assert.False(_prompt.IsOpen);

        Ask(3);
        Open(() =>
        {
            Move(allow);
            ImGui.GetIO().AddMouseButtonEvent(0, true);
        });
        Frame(60);
        ImGui.GetIO().AddMouseButtonEvent(0, false);
        Frame(3);
        Assert.True(_prompt.IsOpen);
        Assert.Equal(0, _approvals.Allowed);
    }

    [Theory]
    [InlineData(4000, 1)]
    [InlineData(4001, 0)]
    public void WhatCannotBeShownInFull_CannotBeAllowed(int lines, int allowed)
    {
        Ask(lines);
        Open();
        Frame(40);
        Click(AllowButton());

        Assert.Equal(allowed, _approvals.Allowed);
    }

    // Any theme an agent could set, and worse: every colour the same, and every size as large as it can be.
    [Theory]
    [InlineData(ApprovalState.Waiting)]
    [InlineData(ApprovalState.Failed)]
    [InlineData(ApprovalState.Done)]
    public void TheThemeCannotChangeHowItLooks(ApprovalState state)
    {
        Open();
        _approvals.Set(state);
        Frame(40);
        var before = Dialog();
        var values = new ThemeValues().With(ThemeRole.All.Select(role => new KeyValuePair<ThemeRole, string>(role,
            role.IsColor ? "#333333" : role.Default.Contains(' ') ? "30 30" : role.Name.Contains("Border") ? "4" : "30")), 1);
        _theme.Update(values);
        var style = ImGui.GetStyle();
        for (var i = 0; i < (int)ImGuiCol.COUNT; i++)
        {
            style.Colors[i] = new Vector4(0.15f, 0.16f, 0.2f, 1);
        }

        style.WindowPadding = style.FramePadding = style.ItemSpacing = style.ItemInnerSpacing = new Vector2(30, 30);
        style.WindowRounding = style.ChildRounding = style.PopupRounding = style.FrameRounding = style.ScrollbarRounding = style.GrabRounding = 30;
        style.WindowBorderSize = style.PopupBorderSize = 4;
        style.IndentSpacing = style.ScrollbarSize = style.GrabMinSize = style.TabRounding = 30;
        Frame(3);

        Assert.NotEmpty(before);
        Assert.Equal(before, Dialog());
        // And the theme of everything else is as it was.
        Assert.Equal(30, style.ScrollbarSize);
        Assert.Equal(new Vector2(30, 30), style.WindowPadding);
        Assert.Equal(new Vector4(0.15f, 0.16f, 0.2f, 1), style.Colors[(int)ImGuiCol.Text]);
    }

    private void Ask(int lines)
    {
        _approvals.Ask(new ApprovalQuestion
        {
            Kind = "module", Subject = "My.Stairs", AskedBy = "agent", Facts = "New.", Words = "Stairs", Warning = "This is real code.",
            Changes = [new ApprovalChange("Stairs.cs", [.. Enumerable.Range(0, lines).Select(i => new ApprovalLine(ApprovalMark.Added, $"line {i}"))], lines, 0)]
        }, () => new ApprovalOutcome(true, ""));
    }

    private void Open(Action? then = null)
    {
        var at = MenuButton();
        Move(at);
        ImGui.GetIO().AddMouseButtonEvent(0, true);
        Frame();
        ImGui.GetIO().AddMouseButtonEvent(0, false);
        Frame();
        then?.Invoke();
        Frame(2);
        Assert.True(_prompt.IsOpen);
    }

    private void Frame(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(Vector2.Zero);
            ImGui.SetNextWindowSize(Screen);
            ImGui.Begin("Map", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBringToFrontOnFocus);
            ImGui.Dummy(Vector2.Zero);
            _prompt.DrawButton();
            _prompt.Draw(_map.Input);
            ImGui.End();
            ImGui.Render();
        }
    }

    private void Move(Vector2 to)
    {
        ImGui.GetIO().AddMousePosEvent(to.X, to.Y);
        Frame(2);
    }

    private void Click(Vector2 at)
    {
        Move(at);
        ImGui.GetIO().AddMouseButtonEvent(0, true);
        Frame();
        ImGui.GetIO().AddMouseButtonEvent(0, false);
        Frame(2);
    }

    private Vector2 MenuButton()
    {
        Frame(2);
        return CenterOf("Map", new ThemeValues()[ThemeColor.Accent]);
    }

    private static Vector2 RefuseButton()
    {
        return CenterOf("###approval", new ThemeValues()[ThemeColor.AccentFill]);
    }

    private static Vector2 AllowButton()
    {
        // In the same row as the other one, because the scroll bar above has the same colour.
        return CenterOf("###approval", new ThemeValues()[ThemeColor.Hover], RefuseButton().Y - 16);
    }

    private static Vector2 ReasonField()
    {
        return RefuseButton() - new Vector2(0, 40);
    }

    private static Vector2 FileHeader()
    {
        return CenterOf("changes", new ThemeValues()[ThemeColor.Raised]);
    }

    // Everything the dialog consists of, as the graphics card gets it.
    private static byte[] Dialog()
    {
        var result = new List<byte>();
        foreach (var list in Lists("###approval"))
        {
            // Without the last four corners of the dialog: ImGui puts the shade over the rest of the window there.
            var count = OwnerOf(list).Contains("changes") ? list.VtxBuffer.Size : list.VtxBuffer.Size - 4;
            result.AddRange(new ReadOnlySpan<byte>((void*)list.VtxBuffer.Data, count * sizeof(ImDrawVert)));
        }

        return [.. result];
    }

    private static List<ImDrawListPtr> Lists(string window)
    {
        var data = ImGui.GetDrawData();
        return
        [
            .. Enumerable.Range(0, data.CmdListsCount).Select(i => data.CmdLists[i])
                .Where(list => Marshal.PtrToStringUTF8((IntPtr)list.NativePtr->_OwnerName)?.Contains(window) == true)
        ];
    }

    // The buttons are found by the colour they are filled with.
    private static Vector2 CenterOf(string window, uint rgb, float below = 0)
    {
        var (low, high) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        var wanted = Theme.Color(rgb) & 0xFFFFFF;
        foreach (var list in Lists(window).Where(list => OwnerOf(list).Contains("changes") == (window == "changes")))
        {
            for (var i = 0; i < list.VtxBuffer.Size; i++)
            {
                var vertex = list.VtxBuffer[i];
                if ((vertex.col & 0xFFFFFF) == wanted && vertex.pos.Y > below)
                {
                    (low, high) = (Vector2.Min(low, vertex.pos), Vector2.Max(high, vertex.pos));
                }
            }
        }

        Assert.True(low.X < high.X, $"Nothing in {window} has the colour {rgb:X6}.");
        return (low + high) / 2;
    }

    private static string OwnerOf(ImDrawListPtr list)
    {
        return Marshal.PtrToStringUTF8((IntPtr)list.NativePtr->_OwnerName) ?? "";
    }

    internal sealed class Questions : IApprovalRequests
    {
        private readonly List<ApprovalRequest> _requests = [];

        public int Allowed { get; private set; }

        public int Refused { get; private set; }

        public bool CanAsk => true;

        public bool CanAnswer { get; set; } = true;

        public IReadOnlyList<ApprovalRequest> Requests => [.. _requests];

        public ApprovalRequest Ask(ApprovalQuestion question, Func<ApprovalOutcome> run)
        {
            if (_requests is [.., { State: ApprovalState.Waiting }])
            {
                _requests[^1] = _requests[^1] with { State = ApprovalState.Withdrawn };
            }

            _requests.Add(new ApprovalRequest(_requests.Count + 1, question, ApprovalState.Waiting));
            return _requests[^1];
        }

        public ApprovalRequest? Find(int id)
        {
            return _requests.Find(request => request.Id == id);
        }

        public IDisposable ShowQuestions()
        {
            return new MemoryStream();
        }

        // Counts what the prompt asks for, so it says yes to everything: the prompt has to hold back by itself.
        public bool Allow(int id)
        {
            Allowed++;
            return true;
        }

        public bool Refuse(int id, string? reason = null)
        {
            Refused++;
            Set(ApprovalState.Refused);
            return true;
        }

        public bool Undo(int id)
        {
            return true;
        }

        public void Set(ApprovalState state)
        {
            _requests[^1] = _requests[^1] with { State = state, Text = "It went like this.", CanUndo = state == ApprovalState.Done };
        }
    }
}
