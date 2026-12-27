//
// OpenPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Fluint.Graphics.API.Common.MacOS;

/// <summary>The panel of macOS in which one chooses a folder. It is a window of its own beside those of the program, which goes on meanwhile.</summary>
/// <remarks>
///     macOS says what was chosen by calling a "block": a structure with a function in it. Its layout is part of the public binary interface of
///     Apple's compiler. This one is marked as global, so that nobody copies it, and has a handle to this object behind the usual fields.
/// </remarks>
internal sealed unsafe class OpenPanel
{
    private const int IsGlobal = 1 << 28;
    private const nint Chosen = 1; // NSModalResponseOK

    // One for as long as the program runs: there is one panel at a time, and macOS still looks at the block after it has called it.
    private static readonly Block* TheBlock = MakeBlock();

    private readonly Action<string?> _done;
    private nint _panel;

    private OpenPanel(Action<string?> done)
    {
        _done = done;
    }

    /// <summary>Only from the main thread, where the answer comes as well.</summary>
    public static OpenPanel Show(string message, string? from, Action<string?> done)
    {
        using var pool = ObjC.Pool();
        var shown = new OpenPanel(done);
        var panel = shown._panel = ObjC.Retain(ObjC.SendForPointer(ObjC.GetClass("NSOpenPanel"), ObjC.GetSelector("openPanel")));
        ObjC.Send(panel, ObjC.GetSelector("setCanChooseFiles:"), false);
        ObjC.Send(panel, ObjC.GetSelector("setCanChooseDirectories:"), true);
        ObjC.Send(panel, ObjC.GetSelector("setCanCreateDirectories:"), true);
        ObjC.Send(panel, ObjC.GetSelector("setMessage:"), ObjC.Text(message));
        if (from != null)
        {
            ObjC.Send(panel, ObjC.GetSelector("setDirectoryURL:"), ObjC.SendForPointer(ObjC.GetClass("NSURL"), ObjC.GetSelector("fileURLWithPath:"), ObjC.Text(from)));
        }

        TheBlock->Owner = GCHandle.ToIntPtr(GCHandle.Alloc(shown));
        ObjC.Send(panel, ObjC.GetSelector("beginWithCompletionHandler:"), (nint)TheBlock);
        return shown;
    }

    /// <summary>Brings it before the other windows.</summary>
    public void Raise()
    {
        ObjC.Send(_panel, ObjC.GetSelector("makeKeyAndOrderFront:"), 0);
    }

    /// <summary>As if the person had pressed Cancel.</summary>
    public void Cancel()
    {
        using var pool = ObjC.Pool();
        ObjC.Send(_panel, ObjC.GetSelector("cancel:"), 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Answer(Block* block, nint response)
    {
        var handle = GCHandle.FromIntPtr(block->Owner);
        var shown = (OpenPanel)handle.Target!;
        handle.Free();
        shown.End(response == Chosen);
    }

    private void End(bool isChosen)
    {
        // Nothing may leave through the code of macOS that has called this.
        string? folder = null;
        try
        {
            using var pool = ObjC.Pool();
            folder = isChosen ? ObjC.TextOf(ObjC.SendForPointer(ObjC.SendForPointer(_panel, ObjC.GetSelector("URL")), ObjC.GetSelector("path"))) : null;
            ObjC.Release(_panel);
        }
        finally
        {
            _done(folder);
        }
    }

    // The description of the block stands behind it, in the same piece of memory.
    private static Block* MakeBlock()
    {
        var block = (Block*)NativeMemory.AllocZeroed((nuint)(sizeof(Block) + sizeof(Description)));
        var description = (Description*)(block + 1);
        description->Size = (nuint)sizeof(Block);
        block->Class = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock");
        block->Flags = IsGlobal;
        block->Invoke = &Answer;
        block->Description = description;
        return block;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Block
    {
        public nint Class;
        public int Flags;
        public int Reserved;
        public delegate* unmanaged[Cdecl]<Block*, nint, void> Invoke;
        public Description* Description;
        public nint Owner;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Description
    {
        public nuint Reserved;
        public nuint Size;
    }
}
