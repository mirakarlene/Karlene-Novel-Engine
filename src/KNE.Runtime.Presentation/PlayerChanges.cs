// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Uniform logical canvas inside a client rectangle measured in DIPs.</summary>
public readonly record struct GameViewport(double Width, double Height, double DpiX, double DpiY,
    double LogicalWidth = 1280, double LogicalHeight = 720)
{
    public double Scale => Width > 0 && Height > 0 ? Math.Min(Width / LogicalWidth, Height / LogicalHeight) : 1;
    public double Left => (Width - LogicalWidth * Scale) / 2;
    public double Top => (Height - LogicalHeight * Scale) / 2;
    public double RasterScale => Scale * DpiX;

    public (double X, double Y) ToLogical(double xDip, double yDip) =>
        ((xDip - Left) / Scale, (yDip - Top) / Scale);

    public (double X, double Y) ToPixels(double x, double y) =>
        ((Left + x * Scale) * DpiX, (Top + y * Scale) * DpiY);

    // Events routed to a child of the Viewbox have already lost the letterbox margins.
    // Normalize against that child's actual bounds exactly once.
    public static (double X, double Y) FromStage(double x, double y, double width, double height) =>
        (width > 0 ? x * 1280 / width : x, height > 0 ? y * 720 / height : y);
}

/// <summary>Differences from the last applied scene. Suspended and menu publications do not count as painted.</summary>
public readonly record struct PlayerChanges(bool Menu, bool Window, bool Dialogue, bool Background,
    bool Character, bool Screen, bool Music, bool Sound)
{
    public static PlayerChanges Calculate(PresentedState state, RuntimeWindowSettings? window,
        StorySnapshot? previous, SceneSnapshot? scene, bool preview, bool restoreImages, bool refreshScreen)
    {
        var story = state.Snapshot.Story;
        var next = state.Snapshot.Visuals;
        if (!preview && story.EndAction == "menu") return new() { Menu = true };

        // Explicit channels take priority over the two legacy tracks. Version changes,
        // not repaints or resizes, are the requests to open or stop a track.
        return new(false, window != state.Snapshot.Window,
            previous == null || story.Kind != previous.Kind || story.Speaker != previous.Speaker ||
                story.Text != previous.Text || !story.Options.SequenceEqual(previous.Options),
            restoreImages || scene?.Background != next.Background,
            restoreImages || scene?.Character != next.Character,
            refreshScreen || scene?.ScreenVersion != next.ScreenVersion || scene.OverlayScreen != next.OverlayScreen,
            scene?.MusicVersion != next.MusicVersion && !HasChannel(next, "music"),
            next.Sound != null && scene?.SoundVersion != next.SoundVersion && !HasChannel(next, "sfx"));
    }

    private static bool HasChannel(SceneSnapshot scene, string name)
    {
        foreach (var channel in scene.AudioChannels)
            if (channel.Channel == name) return true;
        return false;
    }
}
