// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Editor.UI;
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
    [InlineData(860,510,96,320,320)]
    [InlineData(960,600,96,320,320)]
    [InlineData(1280,800,144,420,580)]
    public Task InspectorRoute(int width,int height,int dpi,int detachedWidth,int detachedHeight) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        foreach (bool timed in new[]{ false,true })
        {
            using var fixture = new TempProject();
            var scene = VisualScript.Create();
            scene.FunctionName = "choose";
            var choice = scene.Nodes[1];
            choice.Kind = timed ? ScriptNodeKind.TimedChoice : ScriptNodeKind.Choice;
            choice.Next = null;
            choice.Text = "Куда отправимся?";
            choice.Options = [new(){ Text="К лесу",Target="end" },new(){ Text="К лесу",Target="end" }];
            scene.Nodes.Add(new ScriptNode { Id="shore",Kind=ScriptNodeKind.Dialogue, Text="Берег", X=620,Y=290,Next="end" });
            var path = fixture.Write("game/scenes/choose.knegraph",scene.Serialize());
            fixture.Write("game/scenes/main.krl","function main() call(choose) end");
            var editor = new ScriptEditor();
            await editor.OpenAsync(fixture.ProjectPath,path);
            editor.UseExternalCanvas(true);
            editor.GraphMode.IsChecked = true;
            editor.SelectGraphBlocks([choice.Id]);
            editor.ZoomSlider.Value = 1;
            editor.PanGraph(-editor.CanvasPan.X,-editor.CanvasPan.Y);
            editor.ApplyChoicePresentation(timed,timed);
            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            var separate = new UiViewport(detachedWidth*dpi/96,detachedHeight*dpi/96,dpi);
            using var host = new InspectorHost(display,api,editor,view,separate);
            host.Pump();
            var binding = host.Binding;
            var panel = host.Panel;
            var input = panel.Root.Input;
            ScriptNode Current() => editor.InspectedNode!;
            string Key(string name) => binding.Key(name);
            string Row(int i) => binding.Answer(i);
            UiNode Node(string key) => panel.Frame.Nodes.Single(n => n.Key == key);
            void Send(WindowInput value) => host.Input(value,host.Detached);
            void Press(WindowKey key,bool shift=false,bool alt=false) =>
                Send(new(WindowAction.Key,key,Shift:shift) { Alt=alt });
            void Control(char key) => Send(new(WindowAction.Key) { Control=true,Shortcut=key });
            void Capture(string stage)
            {
                var pixels = host.Draw(true)!;
                var v = panel.View;
                var area = v.Projection.Map(panel.Area);
                var children = panel.Frame.Nodes.Where(n => n.Parent >= 0).ToArray();
                for (int i=0;i<children.Length;i++)
                {
                    // Vertical scrolling can clip controls. Horizontal clipping
                    // and overlapping neighbours are never intentional here.
                    var box = children[i].Bounds;
                    Assert.True(box.X >= area.X-.01 && box.X+box.Width <= area.X+area.Width+.01,children[i].Key);
                    for (int j=0;j<i;j++)
                        Assert.True(box.Intersect(children[j].Bounds).IsEmpty,children[i].Key+" / "+children[j].Key);
                }
                Assert.Equal(v.PixelWidth*v.PixelHeight*4,pixels.Length);
                Save($"inspector-{api}-{width}-{choice.Kind}-{stage}",
                    BitmapSource.Create(v.PixelWidth,v.PixelHeight,dpi,dpi,PixelFormats.Bgra32,null,pixels,4*v.PixelWidth));
            }
            (double X,double Y) Center(string key)
            {
                var box = Node(key).Visible;
                Assert.False(box.IsEmpty,key);
                return (box.X+box.Width/2,box.Y+box.Height/2);
            }
            void Click(string key)
            {
                panel.Focus(key);
                var (x,y) = Center(key);
                Send(new(WindowAction.Move,X:x,Y:y));
                Assert.Equal(key,panel.Frame.Hit(x,y)?.Key);
                Send(new(WindowAction.Press,X:x,Y:y));
                Send(new(WindowAction.Release,X:x,Y:y));
            }
            void Replace(string key,string value)
            {
                Click(key);
                Control('A');
                if (value.Length == 0) Press(WindowKey.Backspace);
                else Send(new(WindowAction.Text,Text:value));
                Assert.Equal(value,panel.Editor(key).Value);
            }
            string Named(string label) => panel.Fields.Single(f => f.Name == label && f.Kind != InspectorKind.Caption).Key;
            void Pick(string key,int option)
            {
                Click(key);
                Click("option/"+option+"/"+key);
            }

            Assert.Equal(210,panel.Area.Width);
            Assert.True(Node("remove/"+Row(0)).Semantics.Disabled);
            Assert.True(Node("wrap/"+Row(0)).Semantics.Disabled);
            Click(Key("AddChoiceOptionButton"));
            Assert.Equal(3,Current().Options.Count);
            var third = Row(2);
            Assert.Equal(third,panel.Focused);
            Assert.Empty(Current().Options[2].Text);
            Send(new(WindowAction.Text,Text:"К морю"));
            Assert.True(editor.ConnectGraphPorts(choice.Id,2,"shore",null));
            host.Refresh();
            Assert.Equal("К морю",Current().Options[2].Text);
            Assert.Equal(third,Row(2));
            if (timed)
            {
                Replace(Key("ChoiceSeconds"),"3.5");
                Replace(Key("ChoiceDefaultOption"),"3");
                Assert.Equal(3,Current().ChoiceSettings!.DefaultOption);
            }
            Click("settings/"+third);
            Click(Named("Блокировать при выполнении условия"));
            Replace(Named("Переменная для проверки"),"coins");
            Pick(Named("Второй операнд"),1);
            Assert.Equal(new[]{"==","!="},panel.Fields.Single(f => f.Key == Named("Оператор сравнения")).Options);
            Pick(Named("Оператор сравнения"),1);
            Replace(Named("Вторая переменная"),"price");
            Pick(Named("Вид блокировки"),1);
            Click(Named("Показать пояснение при наведении"));
            Replace(Named("Пояснение"),"Нужны монеты");
            var condition = Current().Options[2].Lock!;
            Assert.Equal("coins",condition.Variable);
            Assert.Equal("price",condition.CompareVariable);
            Assert.Equal("strike",condition.Effect);
            Assert.Equal("Нужны монеты",condition.Hint);
            Assert.Equal(ScriptComparison.NotEqual,condition.Operator);
            panel.Focus(third);
            Capture("lock");
            Click("settings/"+third);
            Click(third);
            Press(WindowKey.End);
            Press(WindowKey.Left,shift:true);
            var field = panel.Editor(third);
            var selection = (field.Anchor,field.Caret);
            Assert.NotEqual(selection.Anchor,selection.Caret);
            long identity = Node(third).Id;
            int history = editor.Document!.History.UndoSnapshots.Count;
            var from = Center("badge/"+third);
            var to = Center("badge/"+Row(0));
            Send(new(WindowAction.Press,X:from.X,Y:from.Y));
            Send(new(WindowAction.Move,X:to.X,Y:to.Y));
            Send(new(WindowAction.Release,X:to.X,Y:to.Y));
            Assert.Equal(history+1,editor.Document.History.UndoSnapshots.Count);
            Assert.Equal(third,Row(0));
            Assert.Same(field,panel.Editor(third));
            Assert.Equal(identity,input.Focused);
            Assert.Equal(selection,(field.Anchor,field.Caret));
            Assert.Equal(condition,Current().Options[0].Lock);
            Assert.Equal("shore",Current().Options[0].Target);
            Assert.Equal("К морю",host.Canvas.Index.Blocks.Single(b => b.Id == choice.Id).Outputs[0].Label);
            if (timed) Assert.Equal(1,Current().ChoiceSettings!.DefaultOption);
            Press(WindowKey.Down,alt:true);
            Assert.Equal(third,Row(1));
            Press(WindowKey.Up,alt:true);
            Assert.Equal(third,Row(0));
            Assert.Equal(selection,(field.Anchor,field.Caret));
            Assert.Equal(identity,input.Focused);
            Capture("moved");
            Replace(Row(1),"");
            await editor.SaveAsync();
            var saved = VisualScript.Parse(File.ReadAllText(path));
            Assert.Equal("",saved.Nodes[1].Options[1].Text);
            Assert.Equal(condition,saved.Nodes[1].Options[0].Lock);
            // The extended choice stores a JSON request inside a quoted Lua
            // literal. Compare the whole command, including the empty branch.
            var expected = new ChoiceRequest
            {
                Prompt = "Куда отправимся?",
                Options = [new("К морю",condition),new(""),new("К лесу")],
                Timer = timed ? new ChoiceSettings { Seconds=3.5,DefaultOption=1 } : null,
                Placement = Current().ChoicePlacement, TextAlignment = Current().ChoiceTextAlignment
            };
            string json = System.Text.Json.JsonSerializer.Serialize(expected,
                new System.Text.Json.JsonSerializerOptions
                    { WriteIndented=true,PropertyNamingPolicy=System.Text.Json.JsonNamingPolicy.SnakeCaseLower });
            Assert.Contains("kne_choice("+VisualScript.Quote(json)+")",saved.Compile());
            var issue = Assert.Single((await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath)).Findings,
                f => f.Code == "KNE309");
            Assert.Equal((choice.Id,ProjectDiagnosticSeverity.Information),(issue.BlockId,issue.Severity));

            // Save refreshes the frame catalogue and replaces the inspector.
            // Detachment, in contrast, must keep this new field in place.
            host.Refresh();
            Assert.False(input.SetValue(identity,"Старая ревизия"));
            third = Row(0);
            field = panel.Editor(third);
            identity = Node(third).Id;
            Click("detach");
            host.Pump();
            Assert.True(host.Detached);
            Assert.Equal(detachedWidth,panel.Area.Width);
            Assert.Same(field,panel.Editor(third));
            Click(third);
            Press(WindowKey.Tab);
            Assert.Equal("settings/"+third,panel.Focused);
            Press(WindowKey.Tab,shift:true);
            Assert.Equal(third,panel.Focused);
            Capture("detached");
            var hwnd = host.InspectorHandle;
            var stale = await Provider(hwnd,third);
            Assert.Equal("К морю",await Task.Run(() => stale.Current.Value));
            void Unplug()
            {
                var block = host.Canvas.Index.Blocks.Single(b => b.Id == choice.Id);
                var surface = host.Canvas.View;
                var p = surface.Viewport.Projection.Map(surface.Camera.Map(
                    new(block.Box.X+block.Box.Width,block.Anchor(0,true),1,1)));
                host.Input(new(WindowAction.Press,X:p.X,Y:p.Y){ RightButton=true });
                host.Input(new(WindowAction.Release,X:p.X,Y:p.Y){ RightButton=true });
            }
            Unplug();
            Assert.Equal(2,Current().Options.Count);
            Assert.False(input.SetValue(identity,"Поздний ввод"));
            Control('Z');
            Assert.Equal(3,Current().Options.Count);
            Assert.NotEqual(identity,Node(Row(0)).Id);
            Assert.Equal(condition,Current().Options[0].Lock);
            Assert.Equal("shore",Current().Options[0].Target);
            await SendStale(stale);
            Assert.Equal("К морю",Current().Options[0].Text);
            Control('Y');
            Assert.Equal(2,Current().Options.Count);
            Assert.Equal("",Current().Options[0].Text);
            Unplug();
            Assert.Equal(2,Current().Options.Count);
            Assert.Null(Current().Options[0].Target);
            Control('Z');
            Assert.Equal("end",Current().Options[0].Target);
            var second = Row(1);
            Replace(second,"Эта реплика длиннее доступной ширины поля ответа в инспекторе и переносится целиком");
            Click("wrap/"+second);
            Assert.True(panel.Wrapped(second));
            Capture("long");
            Send(new(WindowAction.Close));
            host.Pump();
            Assert.False(host.Detached);
            Assert.True(panel.Wrapped(second));
            Assert.Equal(2,Current().Options.Count);
            Click(Key("AddChoiceOptionButton"));
            var removed = Node(Row(2)).Id;
            Click("remove/"+Row(2));
            Assert.Equal(2,Current().Options.Count);
            Assert.False(input.SetValue(removed,"Старая строка"));
            Assert.Equal(Row(1),panel.Focused);
            Control('Z');
            Assert.Equal(3,Current().Options.Count);
            Assert.Empty(Current().Options[2].Text);
            Click(Row(2));
            Send(new(WindowAction.Text,Text:"раз"));
            Send(new(WindowAction.Text,Text:" два"));
            Assert.Equal("раз два",Current().Options[2].Text);
            Control('Z');
            Assert.Empty(Current().Options[2].Text);
            await VerifyInspectorFields(editor,host);
            var previous = Key("SceneTextInput");
            Click(previous);
            var old = await Provider(host.InspectorHandle,previous);
            await Task.Run(() => old.SetValue("Проверка UI Automation"));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.Equal("Проверка UI Automation",Current().Text);
            editor.SelectGraphBlocks(["end"]);
            await SendStale(old);
            host.Refresh();
            Assert.Equal("end",Current().Id);
            editor.SelectGraphBlocks([choice.Id]);
            host.Refresh();
            Click(Key("SceneTextInput"));
            var oldDocument = await Provider(host.InspectorHandle,Key("SceneTextInput"));
            using var next = new TempProject();
            var nextPath = next.Write("copy.knegraph",VisualScript.Create().Serialize());
            await editor.OpenAsync(next.ProjectPath,nextPath);
            editor.SelectGraphBlocks(["dialogue"]);
            await SendStale(oldDocument);
            host.Refresh();
            Assert.True(host.Closed);
            Assert.Equal("Добро пожаловать!",editor.InspectedNode!.Text);
            host.Dispose();
            await SendStale(oldDocument);
            Assert.Equal("Добро пожаловать!",editor.InspectedNode!.Text);
            var closedPanel = ReleasedInspector(editor);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(closedPanel.IsAlive);
            GC.KeepAlive(editor);
            if (Inspection != 0 && timed)
            {
                await editor.OpenAsync(fixture.ProjectPath,path);
                editor.GraphMode.IsChecked = true;
                editor.SelectGraphBlocks([choice.Id]);
                using var inspect = new InspectorHost(display,api,editor,view,separate,show:true);
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                while (!inspect.Closed && elapsed.Elapsed.TotalSeconds < Inspection)
                {
                    inspect.Pump();
                    if (!inspect.Closed) inspect.Draw();
                    await Task.Delay(16);
                }
            }
            editor.Clear();
        }
    },180);

    // The WPF document remains open. Its event must not keep the previous
    // inspector alive. Isolate the locals from the collecting test frame.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference ReleasedInspector(ScriptEditor editor)
    {
        using var metrics = new Lidara.UI.Skia.SkiaReceiver(() => null);
        using var binding = new InspectorBinding(editor,metrics,() => {});
        binding.Resize(new(420,580,96),true);
        return new WeakReference(binding.Panel);
    }

    private static Task<ValuePattern> Provider(nint hwnd,string id) => Task.Run(() =>
    {
        var item = AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty,id));
        Assert.NotNull(item);
        Assert.Equal(ControlType.Edit,item.Current.ControlType);
        Assert.False(string.IsNullOrEmpty(item.Current.Name));
        return (ValuePattern)item.GetCurrentPattern(ValuePattern.Pattern);
    });

    private static async Task SendStale(ValuePattern provider)
    {
        await Task.Run(() =>
        {
            try { provider.SetValue("Устаревший ввод"); }
            catch (ElementNotAvailableException) { }
        });
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
}
#endif
