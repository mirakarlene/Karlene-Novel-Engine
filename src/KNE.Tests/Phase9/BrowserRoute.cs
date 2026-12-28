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
    [InlineData(1100,700,96)]
    [InlineData(1500,950,144)]
    public Task BrowserRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var fixture = new TempProject();
            string root = fixture.ProjectPath;
            string main = fixture.Write("game/scenes/main.krl","function main() call_scene('chapter') end");
            var graph = VisualScript.Create();
            graph.FunctionName = "chapter";
            fixture.Write("chapter.knegraph",graph.Serialize());
            fixture.Write("broken.krl","function wrong() local a = ) end");
            const string note = "Заметка с длинным именем для проверки отображения в проводнике проекта.txt";
            fixture.Write("Архив/"+note,"Тест");
            fixture.Write("Архив/занято.txt","Другая запись");
            fixture.Write("Готово/пусто.txt","");
            fixture.Write("Данные/иконка.png","");
            var workspace = new MainWindow();
            try
            {
                Assert.True(await workspace.OpenBrowserProjectAsync(root));
                using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
                var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
                using var host = new BrowserHost(display,api,workspace,view);
                var binding = host.Binding;
                var panel = host.Panel;
                var model = binding.Model;
                var project = workspace.Session.Project!;
                host.Pump();
                UiNode Node(string key) => panel.Frame.Nodes.Single(n => n.Key == key);
                void Click(string key,bool twice=false,bool right=false)
                {
                    var r = Node(key).Visible;
                    Assert.False(r.IsEmpty,key);
                    double x = r.X+r.Width/2, y = r.Y+r.Height/2;
                    Assert.Equal(key,panel.Frame.Hit(x,y)?.Key);
                    host.Input(new(WindowAction.Press,X:x,Y:y){RightButton=right});
                    host.Input(new(WindowAction.Release,X:x,Y:y){RightButton=right,DoubleClick=twice});
                }
                void Key(WindowKey key,bool shift=false,bool alt=false) =>
                    host.Input(new(WindowAction.Key,key,Shift:shift){Alt=alt});
                async Task Capture(string stage)
                {
                    await host.Icons.UpdateAsync(binding);
                    Assert.True(host.Icons.Count <= panel.Icons.Count);
                    var pixels = host.Draw(true)!;
                    Assert.Equal(view.PixelWidth*view.PixelHeight*4,pixels.Length);
                    Save($"browser-{api}-{width}-{stage}",
                        BitmapSource.Create(view.PixelWidth,view.PixelHeight,dpi,dpi,PixelFormats.Bgra32,null,pixels,4*view.PixelWidth));
                }
                string[] Disk() => Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
                    .Order().Select(p => p+":"+Convert.ToBase64String(File.ReadAllBytes(p))).ToArray();

                // Use the real index builder on descriptors, without writing
                // 10,000 files or registering fake command targets on disk.
                var before = Disk();
                int original = project.Files.Count;
                for (int i=0;i<10000;i++)
                    project.Files.Add(new() { FilePath=Path.Combine(root,"Массив",$"Файл {i:D5}.txt") });
                await binding.BindAsync();
                Click("tiles");
                Click("tree/Массив");
                Assert.Equal(10000,model.Files.Length);
                Assert.True(model.Tree.Length >= 10000);
                Assert.True(panel.Frame.Nodes.Count < 500);
                Click(@"file/Массив\Файл 00000.txt");
                Key(WindowKey.End);
                const string last = @"Массив\Файл 09999.txt";
                Assert.Equal(last,model.Selected);
                Assert.False(Node("file/"+last).Visible.IsEmpty);
                Assert.True(panel.Icons.Count <= 60);
                await Capture("tiles");
                var handle = host.Handle;
                await Task.Run(() =>
                {
                    var rootElement = AutomationElement.FromHandle(handle);
                    AutomationElement Find(string key) => rootElement.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty,key));
                    var list = Find("files");
                    Assert.Equal(ControlType.List,list.Current.ControlType);
                    Assert.True(((ScrollPattern)list.GetCurrentPattern(ScrollPattern.Pattern)).Current.VerticallyScrollable);
                    var current = Assert.Single(((SelectionPattern)list.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().Cast<AutomationElement>());
                    Assert.Equal(ControlType.ListItem,current.Current.ControlType);
                    Assert.Contains(last,current.Current.Name);
                    Assert.True(((SelectionItemPattern)current.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected);
                });
                Click("table");
                Assert.Equal(last,model.Selected);
                Assert.True(panel.Frame.Nodes.Count < 500);
                Click("sort/Name");
                Click("sort/Name");
                Assert.Equal(last,model.Files[0].Path);
                Assert.True(Node("file/"+last).Semantics.Selected);
                await Capture("table");
                // Recycling the row must revoke the old pointer target even
                // if the list later returns to exactly the same position.
                var oldRow = Node("file/"+last).Id;
                var treeBox = Node("tree").Bounds;
                host.Input(new(WindowAction.Wheel,X:treeBox.X+20,Y:treeBox.Y+100,Steps:-14));
                Assert.DoesNotContain(panel.Frame.Nodes,n => n.Key == "tree/Массив");
                host.Input(new(WindowAction.Wheel,X:treeBox.X+20,Y:treeBox.Y+100,Steps:14));
                Click("file/"+last);
                Key(WindowKey.PageDown);
                Assert.NotEqual(last,model.Selected);
                host.Input(new(WindowAction.Wheel,X:500,Y:410,Steps:-7));
                Assert.DoesNotContain(panel.Frame.Nodes,n => n.Key == "file/"+last);
                Assert.False(panel.Root.Input.Invoke(oldRow));
                Click("search");
                host.Input(new(WindowAction.Text,Text:"Массив/Файл 09999"));
                Assert.Equal(last,Assert.Single(model.Files).Path);
                Assert.Equal(2,model.Tree.Length);
                Key(WindowKey.Tab);
                Assert.Equal("navigator",panel.Focused);
                Key(WindowKey.Tab,shift:true);
                Assert.Equal("search",panel.Focused);
                var provider = await Provider(host.Handle,"search");
                Assert.Equal("Массив/Файл 09999",await Task.Run(() => provider.Current.Value));
                await Capture("filter");
                host.Input(new(WindowAction.Key){Control=true,Shortcut='A'});
                Key(WindowKey.Backspace);
                Assert.Equal(10000,model.Files.Length);
                Click("back");
                Assert.Equal("Массив",model.Selected);
                Assert.Equal(before,Disk());

                while (project.Files.Count > original) project.Files.RemoveAt(project.Files.Count-1);
                await binding.BindAsync();
                Click("tiles");
                Click("tree/Данные");
                var slow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var late = host.Icons.UpdateAsync(binding,slow.Task);
                Click("tree/Архив");
                slow.SetResult();
                Assert.False(await late);
                await Capture("folder");
                var hovered = Node("file/Архив\\"+note).Visible;
                host.Input(new(WindowAction.Move,X:hovered.X+20,Y:hovered.Y+20));
                Assert.Contains(note,Node("tip").Semantics.Name);
                host.Input(new(WindowAction.Move,X:0,Y:0));
                Assert.DoesNotContain(panel.Frame.Nodes,n => n.Key == "tip");
                Assert.True(host.Icons.Count > 0);
                Assert.Equal(before,Disk());
                Click("file/Архив\\"+note,right:true);
                Assert.Equal("Архив\\"+note,panel.MenuPath);
                Key(WindowKey.Escape);
                Assert.Equal("files",panel.Focused);
                Key(WindowKey.Up,alt:true);
                Assert.Empty(model.Folder);

                // Open a tab and change its source without saving. The scene
                // navigator must use that draft and focus the original tab.
                Click("tree/game");
                Click(@"tree/game\scenes");
                Click(@"file/game\scenes\main.krl",twice:true);
                await binding.Pending;
                var document = workspace.Session.ActiveDocument;
                Assert.Equal(main,document?.FilePath);
                var code = workspace.BrowserEditor.CodeEditor;
                code.Text += "\nfunction draft() end";
                Click("navigator");
                await binding.Pending;
                var index = Assert.IsType<BrowserScenes>(panel.Scenes);
                var draft = Assert.Single(index.Nodes,n => n.Name == "draft");
                Assert.Contains(index.Nodes,n => n.Errors.Length > 0);
                Assert.Contains(index.Edges,e => index.Nodes.Any(n => n.Id == e.To && n.Name == "chapter"));
                await Capture("scenes");
                panel.Focus("map");
                Key(WindowKey.End);
                Assert.Single(panel.Frame.Nodes,n => n.Key.StartsWith("scene/") && n.Semantics.Selected == true);
                Key(WindowKey.Home);
                var region = panel.Map;
                var box = view.Projection.Map(region);
                host.Input(new(WindowAction.Wheel,X:box.X+100,Y:box.Y+80,Steps:1){Control=true});
                Assert.Equal(1.1,panel.Zoom);
                host.Input(new(WindowAction.Press,X:box.X+30,Y:box.Y+30){RightButton=true});
                double startX = panel.PanX;
                host.Input(new(WindowAction.Move,X:box.X+5,Y:box.Y+30));
                host.Input(new(WindowAction.Release,X:box.X+5,Y:box.Y+30){RightButton=true});
                Assert.NotEqual(startX,panel.PanX);
                Click("refresh");
                await binding.Pending;
                Click("scene/"+draft.Id,twice:true);
                await binding.Pending;
                Assert.Same(document,workspace.Session.ActiveDocument);
                Assert.Equal(2,code.Document.GetLineByOffset(code.CaretIndex).LineNumber);
                Assert.DoesNotContain("draft",File.ReadAllText(main));
                Click("close");
                Assert.Null(panel.Scenes);

                int prompts = 0;
                async Task Action(string path,BrowserVerb verb,string? result)
                {
                    binding.Prompt = () => { prompts++; return result == null ? null : new(result); };
                    Click((model.Table ? "actions/" : "file/")+path,right:!model.Table);
                    Assert.Equal(path,panel.MenuPath);
                    Click("menu/"+(int)verb);
                    await binding.Pending;
                    binding.Prompt = null;
                }
                await Action(@"game\scenes\main.krl",BrowserVerb.Delete,"да");
                Assert.Equal(0,prompts);
                Assert.Contains("Открытый сценарий",panel.Status);
                Click("tree/Архив");
                string initial = "Архив\\"+note;
                await Action(initial,BrowserVerb.Rename,null);
                Assert.Equal(1,prompts);
                Assert.True(File.Exists(Path.Combine(root,initial)));
                Click("table");
                await Action(initial,BrowserVerb.Rename,"занято.txt");
                Assert.Equal("Другая запись",File.ReadAllText(Path.Combine(root,"Архив","занято.txt")));
                Assert.True(File.Exists(Path.Combine(root,initial)));
                var old = model.Request(BrowserVerb.Delete,initial);
                await Action(initial,BrowserVerb.Rename,"текст.txt");
                Assert.Equal(@"Архив\текст.txt",model.Selected);
                Assert.False(model.Current(old));
                int accepted = prompts;
                binding.Prompt = () => { prompts++; return null; };
                binding.Dispatch(old);
                await binding.Pending;
                Assert.Equal(accepted,prompts);
                Assert.False(File.Exists(Path.Combine(root,initial)));
                await Action(model.Selected,BrowserVerb.Move,Path.Combine(root,"Готово","новый.txt"));
                Assert.Equal(@"Готово\новый.txt",model.Selected);
                var target = Path.Combine(root,model.Selected);
                Assert.Equal("Тест",File.ReadAllText(target));
                await Action(model.Selected,BrowserVerb.Delete,null);
                Assert.True(File.Exists(target));
                await Action(model.Selected,BrowserVerb.Delete,"да");
                Assert.False(File.Exists(target));
                Assert.Equal("Готово",model.Folder);
                Assert.Same(document,workspace.Session.FindDocument(main)!.Document);
                Assert.Contains("draft",code.Text);
                Assert.DoesNotContain("draft",File.ReadAllText(main));
                // The caller refers to the declared function, not the filename.
                // Reindex the renamed scene and verify the link and open draft.
                Click("back");
                await Action("chapter.knegraph",BrowserVerb.Rename,"chapter-renamed.knegraph");
                Assert.Equal("chapter-renamed.knegraph",model.Selected);
                Assert.Same(document,workspace.Session.FindDocument(main)!.Document);
                Click("navigator");
                await binding.Pending;
                Assert.Equal("chapter-renamed.knegraph",panel.Scenes!.Nodes.Single(n => n.Name == "chapter").File);
                Assert.Contains(panel.Scenes!.Edges,e => panel.Scenes.Nodes.Any(n => n.Id == e.To && n.Name == "chapter"));
                await Capture("renamed");
                await SendStale(provider);
                Assert.Empty(model.Query);
                var reopened = await fixture.LoadAsync();
                Assert.Contains(reopened.Files,f => f.FilePath == Path.Combine(root,"chapter-renamed.knegraph"));
                Assert.DoesNotContain(reopened.Files,f => f.FilePath == target || f.FilePath == Path.Combine(root,initial));
                Assert.Contains("chapter",File.ReadAllText(main));
                if (Inspection != 0)
                {
                    host.Dispose();
                    using var inspect = new BrowserHost(display,api,workspace,view,show:true);
                    await inspect.Binding.BindAsync();
                    var elapsed = System.Diagnostics.Stopwatch.StartNew();
                    Task icons = Task.CompletedTask;
                    while (!inspect.Closed && elapsed.Elapsed.TotalSeconds < Inspection)
                    {
                        inspect.Pump();
                        // Do not block SDL input on a slow Shell request.
                        if (icons.IsCompleted)
                        {
                            await icons;
                            icons = inspect.Icons.UpdateAsync(inspect.Binding);
                        }
                        if (!inspect.Closed) inspect.Draw();
                        await Task.Delay(16);
                    }
                    await Task.WhenAll(icons,inspect.Binding.Pending);
                }
            }
            finally { await WorkspaceTabsTests.Cleanup(workspace); }
        }
    },180);
}
#endif
