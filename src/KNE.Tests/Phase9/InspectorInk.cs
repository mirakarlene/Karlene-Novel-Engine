// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Globalization;
using KNE.Editor.UI;
using SkiaSharp;

namespace KNE.Tests.Phase9;

internal sealed partial class InspectorHost
{
    private void PaintInspector(SKCanvas c)
    {
        renderer.Draw(c,Panel.Frame);
        Editor.Sdl.InspectorInk.Paint(c,Panel,face);
    }
}
#endif
