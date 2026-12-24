// 
// Toast.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Localization;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base;

/// <summary>
///     Short messages in the bottom right corner.
/// </summary>
/// <remarks>
///     They are painted on ImGui's foreground layer and are not ImGui windows. A window takes the keyboard focus
///     when it appears, and the 3D view only gets keys while it has the focus: the toast after pressing G used to
///     swallow every key that followed. The foreground layer is also always on top, whatever is clicked.
/// </remarks>
public class Toast : IToast
{
    // The newest ones; older messages stay in Window > Notifications.
    private const int MaxVisible = 4;
    private const float Width = 340;
    private const float ScreenMargin = 16;
    private const float Spacing = 8;
    private const float AccentWidth = 4;
    private const float LineSpacing = 4;
    private const float FadeSeconds = 0.4f;

    private static readonly Vector2 Padding = new(14, 10);

    private readonly List<ToastNotification> _notifications = [];
    private readonly INotificationProvider _provider;
    private readonly ModulePacket _packet;
    private readonly IMainThreadDispatcher _dispatcher;

    private ILocalizationManager _localizationManager;
    private ITheme _theme;

    public Toast(ModulePacket packet)
    {
        _packet = packet;
        _dispatcher = _packet.GetSingleton<IMainThreadDispatcher>();
        _provider = _packet.GetSingleton<INotificationProvider>();
        _provider.Subscribe(this);
    }
    
    ~Toast()
    {
        _provider.Unsubscribe(this);
    }
    
    public string Name
    {
        get;
        private set;
    }

    public void Begin(string name)
    {
        Name = name;
        _theme = _packet.GetSingleton<ITheme>();
        _localizationManager = _packet.GetSingleton<ILocalizationManager>();
    }

    public void Tick()
    {
        var delta = ImGui.GetIO().DeltaTime;
        _notifications.ForEach(notification => notification.SecondsLeft -= delta);
        _notifications.RemoveAll(notification => notification.SecondsLeft <= 0);

        var viewport = ImGui.GetMainViewport();
        var corner = viewport.Pos + viewport.Size - new Vector2(ScreenMargin, ScreenMargin);

        // The newest is at the bottom, where it does not push the others around while they are being read.
        foreach (var notification in _notifications.AsEnumerable().Reverse().Take(MaxVisible))
        {
            corner.Y -= Draw(notification, corner) + Spacing;
        }
    }

    /// <summary>Draws one toast with its bottom right at <paramref name="corner" /> and returns its height.</summary>
    private float Draw(ToastNotification notification, Vector2 corner)
    {
        // Fully visible for as long as it is meant to be read; it only fades on its way out.
        var opacity = Math.Clamp(notification.SecondsLeft / FadeSeconds, 0, 1);
        var theme = _theme.Current;
        var accent = ImGuiTheme.ColorOf(theme, AccentOf(notification.Type));

        var heading = _localizationManager.Fetch(notification.Type.ToString());
        if (!string.IsNullOrWhiteSpace(notification.Title))
        {
            heading += $": {notification.Title}";
        }

        if (notification.Count > 1)
        {
            heading += $"  (x{notification.Count})";
        }

        var wrap = Width - 2 * Padding.X;
        var headingSize = ImGui.CalcTextSize(heading, false, wrap);
        var textSize = ImGui.CalcTextSize(notification.Text, false, wrap);
        var height = 2 * Padding.Y + headingSize.Y + LineSpacing + textSize.Y;

        var start = corner - new Vector2(Width, height);
        var rounding = theme[ThemeSize.PopupRounding].X;
        var canvas = ImGui.GetForegroundDrawList(ImGui.GetMainViewport());
        canvas.AddRectFilled(start, corner, Colour(ImGuiTheme.ColorOf(theme, ThemeColor.Backdrop, 0.96f)), rounding);
        canvas.AddRect(start, corner, Colour(ImGuiTheme.ColorOf(theme, ThemeColor.Text, 0.10f)), rounding);
        canvas.AddRectFilled(start, new Vector2(start.X + AccentWidth, corner.Y), Colour(accent), rounding,
            ImDrawFlags.RoundCornersLeft);

        var font = ImGui.GetFont();
        var fontSize = ImGui.GetFontSize();
        canvas.AddText(font, fontSize, start + Padding, Colour(accent), heading, wrap);
        canvas.AddText(font, fontSize, start + Padding + new Vector2(0, headingSize.Y + LineSpacing),
            Colour(ImGuiTheme.ColorOf(theme, ThemeColor.Text)), notification.Text, wrap);

        return height;

        uint Colour(Vector4 colour) => ImGui.ColorConvertFloat4ToU32(colour with { W = colour.W * opacity });
    }

    private static ThemeColor AccentOf(NotificationType type)
    {
        return type switch
        {
            NotificationType.Success => ThemeColor.Success,
            NotificationType.Error => ThemeColor.Problem,
            NotificationType.Warning => ThemeColor.Warning,
            NotificationType.Information => ThemeColor.Information,
            NotificationType.Debug => ThemeColor.Debug,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
        };
    }

    public void AddNotification(Notification notification)
    {
        // Notifications come from the logger, which any thread may call, and Tick enumerates the list
        // every frame: add on the main thread, at the start of the next frame.
        _dispatcher.Post(() =>
        {
            // The same message again counts up instead of filling the screen.
            var same = _notifications.Find(shown =>
                shown.Type == notification.Type && shown.Title == notification.Title &&
                shown.Message == notification.Message);

            if (same is not null)
            {
                same.Repeat();
                return;
            }

            _notifications.Add(new ToastNotification(notification.Type, notification.Title, notification.Message));
        });
    }

    private sealed class ToastNotification : Notification
    {
        public ToastNotification(NotificationType type, string title, string message) : base(type, title, message)
        {
            Text = ShortenPaths(message ?? "");
            SecondsLeft = SecondsFor(type);
        }

        /// <summary>The message as shown: a long path is reduced to its last part, which is the part that tells.</summary>
        public string Text
        {
            get;
        }

        public int Count
        {
            get;
            private set;
        } = 1;

        public float SecondsLeft
        {
            get;
            set;
        }

        public void Repeat()
        {
            Count++;
            SecondsLeft = SecondsFor(Type);
        }

        // Problems stay longer: they have to be understood, not just noticed.
        private static float SecondsFor(NotificationType type)
        {
            return type switch
            {
                NotificationType.Error => 12,
                NotificationType.Warning => 8,
                _ => 4
            };
        }

        private static string ShortenPaths(string text)
        {
            return Regex.Replace(text, @"(?<![\w:/])(?:[A-Za-z]:)?(?:[/\\][^/\\\s""']+){4,}",
                match => "..." + match.Value[match.Value.LastIndexOfAny(['/', '\\'])..]);
        }
    }
}
