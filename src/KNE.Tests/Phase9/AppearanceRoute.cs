// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Windows;
using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Phase8;
using Lidara.UI.Core;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    [CanvasTheory]
    [InlineData(960,600,96)]
    [InlineData(1280,800,144)]
    public Task AppearanceRoute(int width,int height,int dpi) => LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var fixture = new TempProject();
            var project = await fixture.LoadAsync();
            var doc = await AppearanceDocument.OpenAsync(project);
            var custom = doc.Layout.AddScreen("Галерея");
            await doc.SaveAsync();
            var editor = new AppearanceEditor();
            await editor.OpenAsync(project);
            var session = editor.Session;
            var bad = session.Document.Layout.Clone();
            bad.Screens.Last().Elements.Last().Type = "future";
            Assert.Throws<NotSupportedException>(() => AppearanceWindow.Check(bad));

            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var host = new AppearanceWindow(display,api,session,view);
            var form = host.Form;
            host.Pump();
            byte[] Capture(string stage,double seconds = 0)
            {
                var pixels = host.Draw(seconds,true)!;
                Assert.Equal(view.PixelWidth*view.PixelHeight*4,pixels.Length);
                Save($"appearance-{api}-{width}-{stage}",BitmapSource.Create(view.PixelWidth,view.PixelHeight,
                    dpi,dpi,PixelFormats.Bgra32,null,pixels,4*view.PixelWidth));
                return pixels;
            }
            UiNode Node(string key) => form.Frame.Nodes.Single(n => n.Key == key);
            void Key(WindowKey key) => host.Input(new(WindowAction.Key,key));
            void Click(string key)
            {
                form.Focus(key);
                var r = Node(key).Visible;
                Assert.False(r.IsEmpty,key);
                double x = r.X+r.Width/2, y = r.Y+r.Height/2;
                Assert.Equal(key,form.Frame.Hit(x,y)?.Key);
                host.Input(new(WindowAction.Press,X:x,Y:y));
                host.Input(new(WindowAction.Release,X:x,Y:y));
            }
            void Replace(string key,string value)
            {
                Click(key);
                host.Input(new(WindowAction.Key) { Control=true,Shortcut='A' });
                host.Input(new(WindowAction.Text,Text:value));
                Assert.Equal(value,session[key]);
            }
            void Pick(string key,string option)
            {
                Click(key);
                Click("option/" + option);
                Assert.Equal(option,session[key]);
            }
            void Pointer(WindowAction action,double x,double y)
            {
                var p = view.Projection.Map(form.Canvas.Map(new(x,y,1,1)));
                host.Input(new(action,X:p.X,Y:p.Y));
            }
            // Compare actual WPF placements, including the z order, rather
            // than comparing the two backends against each other's output.
            foreach (var screen in session.Document.Layout.Screens)
            {
                Click("screen/" + screen.Id);
                editor.Attach(session);
                var canvas = (Canvas)editor.FindName("DesignCanvas");
                var items = canvas.Children.OfType<FrameworkElement>().Where(v => v.Tag is ScreenElement).ToArray();
                var pieces = form.Frame.Nodes.Where(n => n.Key.StartsWith("piece/")).ToArray();
                Assert.Equal(items.Length,pieces.Length);
                var t = Node("canvas").Transform;
                Assert.Equal(16d/9,Node("canvas").Bounds.Width/Node("canvas").Bounds.Height,6);
                foreach (var (wpf,piece) in items.Zip(pieces))
                {
                    Assert.Equal("piece/" + ((ScreenElement)wpf.Tag).Id,piece.Key);
                    var pos = t.ToLocal(piece.Bounds.X,piece.Bounds.Y);
                    Assert.Equal(Canvas.GetLeft(wpf),pos.Item1,6);
                    Assert.Equal(Canvas.GetTop(wpf),pos.Item2,6);
                    Assert.Equal(wpf.Width,piece.Bounds.Width/t.Scale,6);
                    Assert.Equal(wpf.Height,piece.Bounds.Height/t.Scale,6);
                }
                host.Draw(0);
            }
            Click("screen/main_menu");
            form.Wheel(0,100);
            form.Wheel(view.PixelWidth-1,100);
            Capture("main");
            var before = session.Document.Layout.Serialize();
            foreach (string cancel in new[]{"escape","blur","lost-button"})
            {
                Pointer(WindowAction.Press,600,320);
                Pointer(WindowAction.Move,640,340);
                Assert.Equal("start",session.Selected?.Id);
                Assert.NotNull(session.Gesture);
                Assert.Equal(before,session.Document.Layout.Serialize());
                if (cancel == "blur")
                {
                    host.Input(new(WindowAction.Blur));
                    host.Input(new(WindowAction.Focus));
                }
                else if (cancel == "lost-button") host.Input(new(WindowAction.Move) { LeftPressed=false });
                else Key(WindowKey.Escape);
                Pointer(WindowAction.Release,640,340);
                Assert.Null(session.Gesture);
                Assert.Empty(session.Draft.UndoSnapshots);
                Assert.Equal(before,session.Document.Layout.Serialize());
            }
            Pointer(WindowAction.Press,600,320);
            Pointer(WindowAction.Move,635,320);
            Pointer(WindowAction.Release,640,320);
            Assert.Equal(490,session.Selected!.X,6);
            Assert.Single(session.Draft.UndoSnapshots);
            Click("undo");
            Assert.Equal(before,session.Document.Layout.Serialize());
            Click("redo");
            Assert.Equal(490,session.Selected!.X,6);
            Click("raise");
            Assert.Equal(4,session.Screen!.Elements.IndexOf(session.Selected));
            Replace("ElementText","Открыть галерею");
            Replace("MotionX","-80");
            Pick("ElementAction","navigate");
            Click("apply");
            Assert.Contains("перехода",session.Status);
            Assert.Equal("start",session.Selected!.Action);
            Pick("TargetScreen",custom.Id);
            form.Focus("apply");
            Key(WindowKey.Enter);
            Assert.Equal("navigate",session.Selected!.Action);
            Pick("PaletteChoice","ocean");
            Pick("PatternChoice","dots");
            Click("theme");
            Assert.Equal("ocean",session.Document.Layout.Theme!.Palette);
            Assert.Equal("dots",session.Document.Layout.Theme.PatternStyle);
            var left = Node("screen/main_menu").Bounds;
            host.Input(new(WindowAction.Wheel,X:view.PixelWidth-2,Steps:1));
            Assert.Equal(left,Node("screen/main_menu").Bounds);
            Capture("theme");
            // Exercise a project-relative bitmap, then undo it before
            // measuring motion so both API runs have the same baseline.
            const string image = "game/background.png";
            using (var stream = File.Create(Path.Combine(project.Path,image)))
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,
                    new byte[] { 70,40,120,255 },4)));
                png.Save(stream);
            }
            Replace("BackgroundPath",image);
            Click("theme");
            Assert.Equal(image,session.Document.Layout.Theme.BackgroundImage);
            var background = Capture("image");
            var area = Node("canvas").Bounds;
            int sample = 4*((int)(area.Y+10)*view.PixelWidth+(int)(area.X+10));
            Assert.Equal(new byte[]{70,40,120,255},background[sample..(sample+4)]);
            Click("undo");
            Assert.Null(session.Document.Layout.Theme!.BackgroundImage);
            var offset = AppearanceWindow.Offset(session.Selected!,0);
            Assert.Equal(1,offset);
            Click("preview");
            var first = Capture("motion",0);
            var startX = Node("piece/start").Bounds.X;
            var last = Capture("end",1);
            Assert.Equal(80*Node("canvas").Transform.Scale,Node("piece/start").Bounds.X-startX,5);
            Assert.False(first.AsSpan().SequenceEqual(last));
            Assert.Equal(490,session.Selected.X,6);
            var applied = session.Document.Layout.Serialize();
            Replace("ElementX","-1");
            Click("screen/pause");
            Assert.Equal("main_menu",session.Screen!.Id);
            Assert.Equal("-1",session["ElementX"]);
            Assert.Equal(applied,session.Document.Layout.Serialize());
            host.Input(new(WindowAction.Close));
            Assert.True(form.Confirming);
            Assert.Equal("yes",form.Focused);
            Assert.False(form.Root.Input.Allowed(Node("save").Id));
            Capture("cancel");
            host.Input(new(WindowAction.Key,WindowKey.Tab,Shift:true));
            Assert.Equal("cancel",form.Focused);
            Key(WindowKey.Space);
            Assert.False(form.Confirming);
            Assert.False(host.Closed);
            Assert.Equal("screen/main_menu",form.Focused);
            Capture("invalid");
            form.Focus("ElementX");
            Key(WindowKey.Tab);
            Assert.Equal("ElementY",form.Focused);
            host.Input(new(WindowAction.Key,WindowKey.Tab,Shift:true));
            Assert.Equal("ElementX",form.Focused);
            Replace("ElementX","490");
            Click("save");
            await host.Write;
            Assert.False(session.Dirty,session.Status);
            Assert.Equal(applied,(await AppearanceDocument.OpenAsync(project)).Layout.Serialize());
            Click("addScreen");
            Assert.Equal("ScreenName",form.Focused);
            host.Input(new(WindowAction.Text,Text:"Проверка экрана"));
            Click("rename");
            Assert.Equal("Проверка экрана",session.Screen!.Name);
            Click("NewType");
            Click("option/text");
            Click("addElement");
            Assert.Equal("text",session.Selected!.Type);
            Replace("ElementText","Первая");
            Key(WindowKey.Enter);
            host.Input(new(WindowAction.Text,Text:"Вторая"));
            Click("apply");
            Assert.Equal("Первая\nВторая",session.Selected.Text);
            Click("deleteElement");
            Click("deleteScreen");
            Assert.Equal(applied,session.Document.Layout.Serialize());
            Click("screen/main_menu");
            Click("layer/start");
            // The SDL view is gone before WPF resumes. A dirty field must
            // survive the handoff even if there is no chance to save it.
            Replace("ElementX","-1");
            int count = session.Draft.UndoSnapshots.Count;
            host.Dispose();
            editor.Attach(session);
            Assert.Equal("-1",((TextBox)editor.FindName("ElementX")).Text);
            Assert.Equal("start",((ScreenElement)((ListBox)editor.FindName("ElementsList")).SelectedItem).Id);
            Assert.Equal(applied,editor.Document!.Layout.Serialize());
            Assert.Equal(count,editor.Session.Draft.UndoSnapshots.Count);
            ((TextBox)editor.FindName("ElementX")).Text = "490";
            await editor.SaveAsync();
            Assert.False(editor.IsDirty);
            var loaded = await fixture.LoadAsync();
            Assert.Null(ReviewedGame.Identify(loaded,default));
            Assert.Equal(applied,(await AppearanceDocument.OpenAsync(loaded)).Layout.Serialize());
            var game = new GameWindow(loaded,new GameSaveStore(loaded.Path));
            try
            {
                game.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                while (!((Border)game.FindName("MenuOverlay")).IsEnabled) await Task.Delay(15,timeout.Token);
                var canvas = (Canvas)game.FindName("ScreenCanvas");
                var button = canvas.Children.OfType<Button>().Single(b => b.Tag is ScreenElement { Action:"navigate" });
                Assert.Equal(490,Canvas.GetLeft(button),6);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Contains(canvas.Children.OfType<TextBlock>(),t => t.Text == "Галерея");
            }
            finally { game.Close(); }
            if (Inspection != 0)
            {
                // Manual inspection is a new view after every assertion. It
                // can only edit this temporary project and its own history.
                using var inspect = new AppearanceWindow(display,api,session,view,show:true);
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                while (!inspect.Closed && elapsed.Elapsed.TotalSeconds < Inspection)
                {
                    inspect.Pump();
                    if (!inspect.Closed) inspect.Draw(elapsed.Elapsed.TotalSeconds);
                    await Task.Delay(16);
                }
                await inspect.Write;
            }
        }
    },180);
}
#endif
