// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using SkiaSharp;

namespace KNE.Tests.Phase9;

// WPF owns the reference workspace only. The real window, input, accessible
// provider and presentation code are shared with the shipping editor.
internal sealed class BrowserHost : Editor.Sdl.EditorSurface<BrowserBinding,BrowserIcons>
{
    private readonly SceneDisplay display;
    private readonly MainWindow workspace;
    internal BrowserHost OpenModal(FormSheet sheet,UiViewport view,int minWidth,int minHeight) =>
        new(display,Api,workspace,view,false,sheet.Title,minWidth,minHeight,this,sheet);

    internal BrowserHost(SceneDisplay display,OutputMode api,MainWindow workspace,UiViewport view,bool show=false,
        string title="Проект",int minWidth=1100,int minHeight=700,BrowserHost? parent=null,FormSheet? initial=null)
        : base(display,api,metrics=>new(workspace,metrics),a=>workspace.Dispatcher.BeginInvoke(a),
            view,show,title,minWidth,minHeight,parent,initial)
    {
        this.display=display;
        this.workspace=workspace;
    }
}
#endif
