// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

// The window owns this optional composer. Its output replaces the dialogue
// at the original layer boundary, before flash, project shaders and overlays.
public interface ISceneDialogue
{
    // Local edits and hover can change the view between Lua publications.
    long LocalRevision => 0;

    DialogueSlice Compose(PresentedState state, SceneTheme theme, DialogueSpec spec, ITextMetrics fonts);
}

public sealed record DialogueSpec(Rect Panel, double Inset, Text? Speaker, Text Body, Alignment Alignment, double Dpi);

// Body is -1 only when scrolling has fully clipped the question.
public sealed record DialogueSlice(ImmutableArray<Draw> Commands, ImmutableArray<Answer> Answers,
    int Body, long Revision);

public readonly record struct PresentedDialogue(FrameId Id, long Revision, Projection Projection, long FirstFrame);
