// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using KNE.Editor.Sdl;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using Image=System.Windows.Controls.Image;
using Key=System.Windows.Input.Key;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private static async Task<byte[]> RunEdits(ScriptEditor editor,FlowCanvas canvas,UiViewport view,
        SceneWindow gpu,WindowEvents events,PreviewTexture? target,CanvasInk ink,Image image,
        Action draw,string key,List<string> samples,string projectRoot,SceneDisplay display,ProjectInfo? special)
    {
        bool embedded=target!=null;
        var host=Window.GetWindow(editor);
        var parent=(Grid)host.Content;
        int w=view.PixelWidth,h=view.PixelHeight;
        var initial=editor.Document!.Graph!.Serialize();
        string? clipboard=null;
        var read=editor.ReadGraphClipboard;
        var write=editor.WriteGraphClipboard;
        editor.ReadGraphClipboard=()=>clipboard;
        editor.WriteGraphClipboard=value=>clipboard=value;
        editor.ZoomSlider.Value=1;
        editor.PanGraph(-editor.CanvasPan.X,-editor.CanvasPan.Y);
        editor.SelectGraphBlocks([]);
        CanvasShaderPreview? shader=null;
        Task compilation=Task.CompletedTask;
        void Preview()
        {
            double scale=view.Projection.Scale;
            bool small=!Desktop && view.LogicalSize.Width<1000;
            var size=new UiViewport((int)((small ? 700 : 980)*scale),(int)((small ? 500 : 680)*scale),view.Dpi);
            if (shader==null || shader.Closed)
                shader=new(display,gpu.Api,special!,editor,ink,size,Desktop);
            compilation=shader.CompileAsync();
        }
        using var session=new CanvasBinding(editor,canvas,view,embedded,special==null ? null : Preview);
        var tabs=new TabControl();
        tabs.Items.Add(new TabItem {Tag=editor});
        tabs.SelectedIndex=0;
        var launcher=new EditorPreviewLauncher(tabs,w=>{ w.Owner=host; w.Show(); });
        async void Launch(object? sender,EventArgs args)
        {
            if (special==null || editor.Document?.Graph?.IsShader!=true) return;
            if (embedded) await launcher.OpenAsync(special,editor,false,"kne",()=>host.IsVisible,default);
            else Preview();
        }
        events.EditorInput=!embedded;
        gpu.Layer.CanvasContent=c=>ink.DrawEditing(c,session.Gestures,session.Panels,session.Modal);
        bool typing=false;
        void Render()
        {
            session.Sync();
            if (!embedded && typing!=session.Modal) gpu.TextInput(typing=session.Modal);
            draw();
        }
        byte[] Capture(string suffix)
        {
            byte[]? pixels=null;
            if (!embedded) gpu.Device.Capture=data=>pixels=data.ToArray();
            try { Render(); }
            finally { gpu.Device.Capture=null; }
            pixels ??=target!.ReadPixels();
            Save(key+suffix,BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4));
            return pixels;
        }

        // Match the existing WPF overlay. Its catalog and clipboard are
        // isolated from the user's profile and project files in this probe.
        var library=new BlockLibraryView(new BlockLibraryPreferenceStore(
            Path.Combine(Folder!,key+"-preferences.json")));
        var overlay=new ScrollViewer {Content=library,Background=Brushes.White,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
            Visibility=Visibility.Collapsed};
        void Open(object? sender,EventArgs args)
        {
            overlay.Visibility=Visibility.Visible;
            parent.UpdateLayout();
            library.Open(editor.CanAddBlock,editor.Document!.Graph!.IsVisualLua,editor.GetBlockUnavailableReason);
        }
        void Close()
        {
            overlay.Visibility=Visibility.Collapsed;
            editor.FocusAddBlock();
        }
        library.BlockSelected+=(_,entry)=>{ editor.AddBlock(entry); Close(); };
        library.CloseRequested+=(_,_)=>Close();
        parent.Children.Add(overlay);
        editor.BlockLibraryRequested+=Open;

        void KeyboardEvent(object sender,KeyEventArgs e)
        {
            if (overlay.IsVisible)
            {
                if (e.Key==Key.Escape) { Close(); e.Handled=true; }
                return;
            }
            if (!embedded || e.OriginalSource!=image && e.OriginalSource!=editor.GraphScroll) return;
            e.Handled=session.HandleKey(e.Key,Keyboard.Modifiers.HasFlag(ModifierKeys.Control),
                Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),e.IsRepeat);
        }

        // Intercept the tunnel before GraphScroll starts a second WPF
        // marquee or pan. The inspector and the minimap keep native input.
        void MouseButtonEvent(object sender,MouseButtonEventArgs e)
        {
            if (!embedded || e.OriginalSource!=image || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            bool press=e.ButtonState==MouseButtonState.Pressed;
            var p=e.GetPosition(image);
            if (press) image.Focus();
            session.Pointer(press ? WindowAction.Press : WindowAction.Release,
                p.X*w/image.ActualWidth,p.Y*h/image.ActualHeight,e.ChangedButton==MouseButton.Right,
                Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            if (press && session.Gestures.Captured && !image.CaptureMouse()) session.LoseCapture();
            if (!press && !session.Gestures.Captured && image.IsMouseCaptured) image.ReleaseMouseCapture();
            e.Handled=true;
        }
        image.MouseMove+=(_,e)=>
        {
            if (!image.IsMouseCaptured) return;
            var p=e.GetPosition(image);
            session.Pointer(WindowAction.Move,p.X*w/image.ActualWidth,p.Y*h/image.ActualHeight);
        };
        image.LostMouseCapture+=(_,_)=>{ if (session.Gestures.Captured) session.LoseCapture(); };
        host.PreviewMouseDown+=MouseButtonEvent;
        host.PreviewMouseUp+=MouseButtonEvent;
        host.PreviewKeyDown+=KeyboardEvent;
        editor.RunRequested+=Launch;
        editor.TestSceneRequested+=Launch;
        try
        {
            events.Drain(_=>{});
            canvas.Root.Input.Activate(true);
            Render();
            byte[] result=special==null ? ReplayEdits(editor,canvas,session,events,library,image,Render,Capture,key,samples) :
                await ReplaySpecial(editor,canvas,session,special,Capture,key,async ()=>
                {
                    await compilation;
                    return shader!;
                });
            Assert.Equal(initial,editor.Document.Graph!.Serialize());
            if (Inspection>0)
            {
                var timer=Stopwatch.StartNew();
                while (timer.Elapsed.TotalSeconds<Inspection && host.IsVisible)
                {
                    if (!embedded) events.Drain(session.Native);
                    if (shader is {Closed:false})
                    {
                        shader.Pump();
                        shader.Draw(timer.Elapsed);
                    }
                    Render();
                    await Task.Delay(16);
                }
                // Restore a fresh fixture before inspecting the next route.
                if (initial!=editor.Document.Graph!.Serialize())
                    await editor.OpenAsync(projectRoot,editor.Document.FilePath);
            }
            return result;
        }
        finally
        {
            editor.RunRequested-=Launch;
            editor.TestSceneRequested-=Launch;
            tabs.Items.Clear();
            if (shader is { Closed:false })
            {
                var resources=shader.Resources;
                shader.Dispose();
                Assert.Equal(0,resources.Stats.Owners);
                Assert.Equal(0,resources.Stats.Targets);
                Assert.Equal(0,resources.Stats.Textures);
            }
            host.PreviewMouseDown-=MouseButtonEvent;
            host.PreviewMouseUp-=MouseButtonEvent;
            host.PreviewKeyDown-=KeyboardEvent;
            if (image.IsMouseCaptured) image.ReleaseMouseCapture();
            editor.BlockLibraryRequested-=Open;
            parent.Children.Remove(overlay);
            editor.ReadGraphClipboard=read;
            editor.WriteGraphClipboard=write;
            if (typing) gpu.TextInput(false);
            events.EditorInput=false;
        }
    }
}
#endif
