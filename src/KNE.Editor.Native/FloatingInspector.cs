// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.Sdl;
using KNE.Editor.UI;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;

namespace KNE;

internal sealed partial class Workspace
{
    private sealed class PropertyBinding(IUiTextMetrics metrics) : IEditorBinding
    {
        public BrowserPanel Panel { get; }=new(new(),metrics,_=>{}) { InspectorWindow=true };
        public bool Ready=>Panel.FloatingGraph!=null;
        public void Dispose()=>Panel.Dispose();
    }

    private EditorSurface<PropertyBinding,Artwork>? propertiesWindow;
    private long propertiesFrame=-1;

    private void DetachInspector(string? id)
    {
        if (Panel.Graph==null || Panel.Code?.Id!=id || propertiesWindow!=null) return;
        var dpi=Panel.View.Dpi;
        propertiesWindow=new(display,window.Api,metrics=>new(metrics),post,
            new((int)Math.Round(420*dpi/96),(int)Math.Round(580*dpi/96),dpi),
            title:"Свойства блока",minWidth:320,minHeight:320);
        propertiesWindow.Enabled=()=>!pending && !Done && window.Enabled?.Invoke()!=false &&
            propertiesWindow?.Panel.FloatingGraph is {} current && current==Panel.Graph && !Panel.Running && !Panel.Picking;
        propertiesWindow.ShellInput=e=>recording!=null && CaptureInput(e);
        UpdateProperties();
    }

    internal void UpdateProperties()
    {
        if (propertiesWindow is not {} child) return;
        var separate=child.Panel;
        var target=Panel.Graph as GraphSession;
        bool changed=target!=separate.FloatingGraph;
        if (changed)
        {
            // Detach the tree completely even when the new document happens
            // to have the same node keys and revision. Old UIA ids must die.
            var previous=separate.FloatingGraph as GraphSession;
            separate.FloatingGraph=null;
            separate.Cancel();
            separate.Layout();
            previous?.HostInspector(Panel);
            child.Pump(); // discard buffered input while no document owns it
            if (target==null) child.Visible(false);
            separate.FloatingGraph=target;
            target?.HostInspector(separate);
            separate.Layout();
        }
        child.Pump();
        if (child.Closed)
        {
            propertiesWindow=null;
            target?.HostInspector(Panel);
            child.Dispose();
            propertiesFrame=-1;
            return;
        }
        if (target==null) return;
        if (changed || child.Repaint || propertiesFrame!=separate.Frame.Revision)
        {
            child.Draw();
            propertiesFrame=separate.Frame.Revision;
        }
        if (changed) child.Visible(true);
    }
}
