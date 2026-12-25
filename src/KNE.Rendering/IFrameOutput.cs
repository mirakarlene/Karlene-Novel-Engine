// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

public interface IFrameOutput : IDrawingTarget, IDisposable
{
    OutputMode Api { get; }
    GameViewport View { get; }
    bool RefreshPending { get; }
    void Rebuild(GameViewport view, OutputLoss loss);
    void Verify(CancellationToken token);
}
