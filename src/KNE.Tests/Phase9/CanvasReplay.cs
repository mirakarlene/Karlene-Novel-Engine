// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using SDL;
using static SDL.SDL3;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;
using Image=System.Windows.Controls.Image;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private static unsafe void PushCanvasEvent(SDL_Event e)
    {
        int count;
        var windows=SDL_GetWindows(&count);
        try
        {
            Assert.Equal(1,count);
            e.window.windowID=SDL_GetWindowID(windows[0]);
        }
        finally { SDL_free(windows); }
        Assert.True(SDL_PushEvent(&e));
    }

    private static void PushKey(SDL_Scancode code,bool control=false)
    {
        SDL_Event e=default;
        e.type=(uint)SDL_EventType.SDL_EVENT_KEY_DOWN;
        e.key.scancode=code;
        if (control) e.key.mod=SDL_Keymod.SDL_KMOD_CTRL;
        PushCanvasEvent(e);
    }

    private static void PushRightClick(double x,double y)
    {
        SDL_Event e=default;
        e.type=(uint)SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN;
        e.button.x=(float)x;
        e.button.y=(float)y;
        e.button.button=3;
        PushCanvasEvent(e);
        e.type=(uint)SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP;
        PushCanvasEvent(e);
    }

    private static byte[] ReplayEdits(ScriptEditor editor,FlowCanvas canvas,CanvasBinding binding,
        WindowEvents events,BlockLibraryView library,Image image,Action render,Func<string,byte[]> capture,
        string key,List<string> samples)
    {
        var doc=editor.Document!;
        int Depth()=>doc.History.UndoSnapshots.Count;
        int initial=Depth();
        ScriptNode Node(string id)=>doc.Graph!.Nodes.Single(n=>n.Id==id);
        double scale=canvas.View.Viewport.Dpi/96;
        void Point(WindowAction action,double x,double y,bool right=false) =>
            binding.Pointer(action,x*scale,y*scale,right);
        void Down(double x,double y)=>Point(WindowAction.Press,x,y);
        void Drag(double x,double y)=>Point(WindowAction.Move,x,y);
        void Up(double x,double y)=>Point(WindowAction.Release,x,y);
        void Shortcut(Key k)
        {
            Assert.True(binding.HandleKey(k,k!=Key.Delete));
            binding.Sync();
        }
        void Undo()=>Shortcut(Key.Z);
        void Routed(Key k,SDL_Scancode code)
        {
            if (binding.Panels!=null)
            {
                PushKey(code);
                events.Drain(binding.Native);
            }
            else
            {
                var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(image)!,
                    Environment.TickCount,k){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                image.RaiseEvent(e);
                Assert.True(e.Handled);
            }
            binding.Sync();
        }
        // Select two headers by marquee, drag for 120 samples and lose
        // capture immediately before release. Only the end creates history.
        Down(312,52); Drag(800,188); render();
        Up(800,188); binding.Sync();
        Assert.True(editor.SelectedBlockIds.SetEquals(["answer","line1"]));
        Down(360,58);
        var timer=Stopwatch.StartNew();
        for (int i=1;i<=120;i++)
        {
            Drag(360+i/2d,58+i/4d);
            render();
        }
        double preview=timer.Elapsed.TotalMicroseconds;
        Assert.Equal(330,Node("answer").X);
        Assert.Equal(390,canvas.Block(1).Box.X);
        Assert.Equal(initial,Depth());
        var moved=capture("");
        timer.Restart();
        binding.LoseCapture(); Up(420,88); binding.Sync();
        double commit=timer.Elapsed.TotalMicroseconds;
        Assert.Equal(390,Node("answer").X);
        Assert.Equal(730,Node("line1").X);
        Assert.Equal(initial+1,Depth());
        samples.Add(FormattableString.Invariant(
            $"{key},120,{preview:F1},{commit:F1},{doc.History.UndoSnapshots.Last().Length*2},{canvas.Index.Blocks.Length},{canvas.Index.Wires.Length}"));
        Undo();
        Assert.Equal(330,Node("answer").X);
        Shortcut(Key.Y);
        Assert.Equal(730,Node("line1").X);
        Undo();
        Down(538,83); Drag(578,83); Up(578,83); binding.Sync();
        Assert.Equal(250,Node("answer").Width);
        Undo();

        // Change a choice target via ports. A right-click at the minimum
        // count removes the connection but retains both answer rows.
        double y=canvas.Index.Blocks[1].Anchor(1,true);
        Down(540,y); Drag(590,210); capture("-wire"); Up(350,366); binding.Sync();
        Assert.Equal("line10",Node("answer").Options[1].Target);
        Point(WindowAction.Press,540,y,true); binding.LoseCapture();
        Point(WindowAction.Release,540,y,true);
        Assert.Equal(initial+1,Depth());
        // Exercise the editor-only native route without injecting global input.
        if (binding.Panels!=null)
        {
            PushRightClick(540*scale,y*scale);
            events.Drain(binding.Native);
        }
        else { Point(WindowAction.Press,540,y,true); Point(WindowAction.Release,540,y,true); }
        binding.Sync();
        Assert.Null(Node("answer").Options[1].Target);
        Assert.Equal(2,Node("answer").Options.Count);
        if (binding.Panels!=null)
        {
            PushKey(SDL_Scancode.SDL_SCANCODE_Z,true);
            events.Drain(binding.Native);
            binding.Sync();
        }
        else Undo();
        Assert.Equal("line10",Node("answer").Options[1].Target);
        Undo();
        Assert.Equal("line101",Node("answer").Options[1].Target);

        // Keyboard selection updates the real inspector, whose live text
        // edits must be visible before any apply button or selection change.
        Down(390,100); Up(390,100); binding.Sync();
        Routed(Key.Right,SDL_Scancode.SDL_SCANCODE_RIGHT);
        Routed(Key.Enter,SDL_Scancode.SDL_SCANCODE_RETURN);
        Assert.Equal("line1",Assert.Single(editor.SelectedBlockIds));
        Assert.Equal("Строка 1",editor.SceneTextInput.Text);
        editor.SceneTextInput.Text="Реплика 9.3б";
        render();
        Assert.Contains("Реплика 9.3б",canvas.Index.Blocks[2].Summary);
        Undo();
        Assert.Equal("Строка 1",Node("line1").Text);

        Down(312,52); Up(800,188); binding.Sync();
        Shortcut(Key.C); Shortcut(Key.V);
        Assert.Equal(205,doc.Graph!.Nodes.Count);
        var inserted=doc.Graph.Nodes.Where(n=>editor.SelectedBlockIds.Contains(n.Id)).ToArray();
        Assert.Equal(2,inserted.Length);
        Assert.Equal(inserted.Single(n=>n.Kind==ScriptNodeKind.Dialogue).Id,
            inserted.Single(n=>n.Kind==ScriptNodeKind.Choice).Options[0].Target);
        Shortcut(Key.Delete);
        Assert.Equal(203,doc.Graph.Nodes.Count);
        Undo(); Undo();
        Assert.Equal(203,doc.Graph.Nodes.Count);
        if (binding.Panels is {} panels)
        {
            Down(65,18); Up(65,18); capture("-library");
            Assert.Equal(CanvasPanel.Library,panels.Panel);
            panels.Text("Реплика");
            var item=panels.Frame.Nodes.Single(n=>n.Key=="result/narrative/Dialogue");
            double x=(item.Bounds.X+10)/scale,top=(item.Bounds.Y+10)/scale;
            Down(x,top); Up(x,top);
        }
        else
        {
            editor.AddBlockButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(library.IsVisible);
            var card=library.BlockCards.Children.OfType<Button>().Single(b=>Equals(b.Tag,ScriptNodeKind.Dialogue));
            card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,card));
        }
        binding.Sync();
        Assert.Equal(204,canvas.Index.Blocks.Length);
        Assert.Equal(ScriptNodeKind.Dialogue,Node(Assert.Single(editor.SelectedBlockIds)).Kind);
        Undo();

        Routed(Key.Tab,SDL_Scancode.SDL_SCANCODE_TAB);
        if (binding.Panels is {} search)
        {
            Assert.Equal(CanvasPanel.Search,search.Panel);
            search.Text("line200");
            capture("-search");
            Routed(Key.Enter,SDL_Scancode.SDL_SCANCODE_RETURN);
            Assert.Equal(CanvasPanel.None,search.Panel);
        }
        else
        {
            Assert.True(editor.QuickSearchOverlay.IsVisible);
            editor.QuickSearchInput.Text="line200";
            editor.QuickSearchInput.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(image)!,Environment.TickCount,Key.Enter)
                {RoutedEvent=Keyboard.PreviewKeyDownEvent});
            binding.Sync();
        }
        Assert.Equal("line200",Assert.Single(editor.SelectedBlockIds));
        Assert.Contains(canvas.Frame.Nodes,n=>n.Key=="Card/0/line200" && n.Semantics.Selected==true);
        Assert.Equal("Строка 200",editor.SceneTextInput.Text);
        if (binding.Gestures.Map is {} map)
        {
            var point=map.Projection.Map(canvas.Index.Blocks[0].Box);
            double x=point.X+point.Width/2, y0=point.Y+point.Height/2;
            Down(x,y0); Up(x,y0); render();
            Assert.Contains(canvas.Frame.Nodes,n=>n.Key=="Card/0/start");
        }
        else Assert.True(editor.GraphMinimap.IsVisible);
        binding.Wheel(10,10,1,true); binding.Sync();
        Assert.Equal(1.1,canvas.View.Camera.Scale,5);
        Assert.Equal(initial,Depth());
        return moved;
    }
}
#endif
