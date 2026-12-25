//
// Limits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Multiplayer;

/// <summary>How much the other side may ask for. Far above what people need, far below what would hurt.</summary>
internal static class Limits
{
    public const int Guests = 15;

    // Before the code is checked, a stranger gets this much and no more.
    public const int HelloBytes = 1024;
    public const int HelloSeconds = 5;
    public const int StrangersAtOnce = 8;
    public const int StrangersPause = 50;
    public const int WrongCodes = 5;
    public const int WrongCodesSeconds = 60;

    public const int GuestMessageBytes = 4 << 20;
    public const int HostMessageBytes = 32 << 20;
    public const int SnapshotPartBytes = 1 << 20;

    // Read slower than this, a guest waits; TCP then makes their program wait too.
    public const int MessagesPerSecond = 300;
    public const int BytesPerSecond = 8 << 20;
    public const int WaitingBytes = 16 << 20;
    public const int WaitingMessages = 256;

    // Beyond this a guest who reads too slowly gets a new copy of the level instead of every change.
    public const int BehindBytes = 8 << 20;
    public const int BehindMessages = 2000;

    public const int SilentSeconds = 15;
    public const int PingSeconds = 3;

    /// <summary>How many requests a guest sends before it waits for answers.</summary>
    public const int Unanswered = 64;

    public const int Objects = 100_000;

    /// <summary>As many as are read in one level.</summary>
    public const int Prefabs = 1000;
    public const int ObjectsPerEdit = 10_000;
    public const long GrowthPerGuest = 128L << 20;
    public const int DragsPerGuest = 16;
    public const int HeldPerGuest = 10_000;
    public const int RefusedDragsRemembered = 1_000;
    public const int DeletedRemembered = 50_000;
    public const int NamesRemembered = 100_000;

    /// <summary>An agent that does nothing with what it holds loses it after this long.</summary>
    public const int AgentHoldSeconds = 30;

    /// <summary>In milliseconds per frame, for everything that guests ask for.</summary>
    public const int TimePerFrame = 4;

    /// <summary>Cameras, selections and pointers go out at most this often, however often they change or arrive.</summary>
    public const int PresenceMilliseconds = 100;

    /// <summary>In milliseconds. Nobody needs to know more exactly how long ago somebody pointed somewhere.</summary>
    public const long OldestPointer = 3_600_000;

    public const int NameLength = 100;
    public const int PersonLength = 30;
    public const int TextBytes = 64 << 10;
    public const int PartsPerObject = 40;
    public const int Properties = 256;
    public const int Vertices = 10_000;
    public const int Corners = 256;

    /// <summary>In a grid of the level.</summary>
    public const int Cells = 16_777_216;

    /// <summary>What a tile of cells is, as text.</summary>
    public const int CellsText = 1 << 20;

    /// <summary>
    ///     The sum over all faces of corners to the power of three. Cutting a face into triangles takes that long, and
    ///     everybody who draws the object has to do it.
    /// </summary>
    public const long Work = 100_000_000;
    public const int ElementId = 100_000_000;

    /// <summary>In metres: ten thousand kilometres.</summary>
    public const float Farthest = 1e7f;

    public const ulong Sequence = 1UL << 48;
}
