// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using KNE.Editor.UI;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase8;
using Lidara.UI.Core;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    [CanvasTheory]
    [InlineData(1100,700,96)]
    [InlineData(1500,950,144)]
    public Task TransferRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var storage = new TempProject();
            string root=storage.ProjectPath;
            string export=Path.Combine(storage.Root,"translated.json");
            var options=new ProjectBuildSettings { GameId=Guid.NewGuid().ToString("N"),
                ReleasePath=Path.Combine(storage.Root,"release"),TestPath=Path.Combine(storage.Root,"test"),
                ReleaseMode="framework_dependent",SaveLocation="local" };
            await ProjectBuildSettingsStore.SaveAsync(root,options);
            string main=storage.Write("game/scenes/main.krl","function main()\n show_character('absent.png')\nend");
            string input=Path.Combine(storage.Root,"input.rpy");
            string target=Path.Combine(root,"game","scenes","input.krl");
            const string original="label example:\n    \"Hello\"\n    return";
            File.WriteAllText(input,original);
            string doc=Path.Combine(storage.Root,"sample.docx");
            File.WriteAllBytes(doc,PluginDialogues.Export([new("line","Speaker","Sample")],".docx"));
            string simple=Path.Combine(storage.Root,"note.txt");
            File.WriteAllText(simple,"Обычный файл");
            string folder=Path.Combine(storage.Root,"Collection");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"note.txt"),"Копия");
            string other=input;
            var store=new UserSettingsStore(Path.Combine(storage.Root,"profile","settings.json"));
            await store.SaveAsync(new UserSettings { ProjectsStoragePath=storage.Root, RecentProjects=[root],Theme=width==1500?"light":"kne",
                Editor=new() { Startup="project",StartupProject=root,AutosaveMinutes=0, BackupMinutes=0, Toasts=false } });
            var factory = new EditorWindowFactory { Settings=store };
            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var role = new EditorRole(factory);
            MainWindow workspace = null!;
            WorkspaceHost shell = null!;
            try
            {
                var starting=role.OpenShellAsync(w => workspace=w,_ => Assert.Fail(),w =>
                {
                    shell = new(w,false,transfers:TransferScreens.All) { MinimumDialog=width==1100,TransferFile=_=>export,
                        ImportSource=ext=>ext switch {".docx"=>doc,".txt"=>other,""=>folder,_=>input},ImportFolder=folder=>folder };
                    return shell.StartAsync(() => new(display,api,w,view));
                });
                Assert.True(await starting.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.Null(shell.Fallback);
                Assert.True(shell.Enabled);
                var host = shell.Host;
                void Click(string key,BrowserHost? target=null)
                {
                    target ??= host;
                    var r = Assert.Single(target.Panel.Frame.Nodes,n=>n.Key==key).Visible;
                    var view=target.Panel.View;
                    Assert.False(r.IsEmpty,key);
                    Assert.True(r.X>=0 && r.Y>=0 && r.X+r.Width<=view.PixelWidth+1 && r.Y+r.Height<=view.PixelHeight+1,key);
                    Assert.Equal(dpi,view.Dpi);
                    double x = r.X+r.Width/2, y = r.Y+r.Height/2;
                    Assert.Equal(key,target.Panel.Frame.Hit(x,y)?.Key);
                    target.Input(new(WindowAction.Press,X:x,Y:y));
                    target.Input(new(WindowAction.Release,X:x,Y:y));
                }
                void Capture(string stage,BrowserHost? target=null)
                {
                    target ??= host;
                    var v = target.Panel.View;
                    var pixels = target.Draw(true)!;
                    Save($"transfer-{api}-{width}-{stage}",BitmapSource.Create(v.PixelWidth,v.PixelHeight,
                        dpi,dpi,PixelFormats.Bgra32,null,pixels,4*v.PixelWidth));
                }
                Task pending=Task.CompletedTask;
                void Begin(string command)
                {
                    Assert.True(shell.Enabled,shell.Fallback);
                    Click(command);
                    pending=shell.SyncAsync();
                }
                async Task Until(Func<bool> done,string reason)
                {
                    for(int i=0;i<500 && !done() && !pending.IsCompleted;i++) await Task.Delay(10);
                    if(pending.IsCompleted) await pending;
                    Assert.True(done(),reason+" / "+shell.Modal?.Panel.Sheet?.Title+" / "+workspace.OperationStatus.Text);
                }
                async Task<BrowserHost> Page<T>(BrowserHost? previous=null) where T:CommandForm
                {
                    await Until(()=>shell.Modal!=previous && shell.Modal?.Panel.Sheet is T,typeof(T).Name);
                    Assert.False(shell.Enabled);
                    return shell.Modal!;
                }
                void Type(BrowserHost child,string key,string text)
                {
                    Click(key,child);
                    child.Input(new(WindowAction.Key){Control=true,Shortcut='A'});
                    child.Input(new(WindowAction.Text,Text:text));
                }
                async Task Finish() => await pending.WaitAsync(TimeSpan.FromSeconds(10));
                try
                {
                    foreach(var (buttons,expected) in new[] {
                        (NoticeButtons.OkCancel,"cancel"),(NoticeButtons.YesNo,"no"),(NoticeButtons.YesNoCancel,"cancel") })
                    {
                        var answer=shell.NoticeAsync(new("Подтверждение",string.Concat(Enumerable.Repeat("Проверить изменения проекта? ",80)),
                            NoticeIcon.Question,buttons,expected),"import");
                        pending=answer;
                        var question=await Page<NoticeSheet>();
                        Assert.Equal(expected,question.Panel.Focused);
                        question.Input(new(WindowAction.Key,WindowKey.End));
                        if(buttons==NoticeButtons.YesNoCancel) Capture("confirm",question);
                        question.Input(new(buttons==NoticeButtons.YesNo?WindowAction.Close:WindowAction.Key,WindowKey.Escape));
                        Assert.Equal(expected,await answer.WaitAsync(TimeSpan.FromSeconds(5)));
                    }
                    var yes=shell.NoticeAsync(new("Подтверждение","Продолжить?",NoticeIcon.Question,NoticeButtons.YesNo),"import");
                    pending=yes;
                    (await Page<NoticeSheet>()).Input(new(WindowAction.Key,WindowKey.Enter));
                    Assert.Equal("yes",await yes.WaitAsync(TimeSpan.FromSeconds(5)));
                    Begin("translations");
                    var child=await Page<TranslationSheet>();
                    var translations=(TranslationSheet)child.Panel.Sheet!;
                    Capture("translation",child);
                    async Task Accessible(BrowserHost target,string key,string title,bool enabled=true)
                    {
                        var handle=target.Handle;
                        await Task.Run(()=>
                        {
                            var element=AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                                new PropertyCondition(AutomationElement.AutomationIdProperty,key));
                            Assert.NotNull(element);
                            Assert.Equal(title,element.Current.Name);
                            Assert.Equal(enabled,element.Current.IsEnabled);
                        });
                    }
                    await Accessible(child,"language","Код языка перевода");
                    await Accessible(child,"target/2","Экспорт перевода .json");
                    Click("row/0",child);
                    for(int i=1;i<=8;i++)
                    {
                        child.Input(new(WindowAction.Key,WindowKey.Tab));
                        Assert.Equal("row/"+i,child.Panel.Focused);
                    }
                    for(int i=7;i>=0;i--)
                        child.Input(new(WindowAction.Key,WindowKey.Tab,Shift:true));
                    Assert.Equal("row/0",child.Panel.Focused);
                    Type(child,"row/0","Test");
                    Type(child,"language","ru");
                    Click("select",child);
                    await Until(()=>translations.Error.Contains("отличаться"),"invalid language");
                    Type(child,"language","pt-br");
                    Click("select",child);
                    await Until(()=>translations.Status.StartsWith("Строк") && translations.Language.Text=="pt-br" &&
                        child.Panel.Frame.Nodes.Any(n=>n.Key=="targetLanguage" && n.Semantics.Name!.Contains("pt-br")),"pt-br");
                    Type(child,"language","en");
                    Click("select",child);
                    await Until(()=>child.Panel.Frame.Nodes.Any(n=>n.Key=="targetLanguage" && n.Semantics.Name!.Contains("English")),"English");
                    Directory.CreateDirectory(export);
                    Click("target/2",child);
                    await Until(()=>translations.Error!="","write error");
                    Capture("retry",child);
                    Directory.Delete(export);
                    Click("target/2",child);
                    await Until(()=>translations.Status.StartsWith("Экспорт"),"export");
                    Assert.Equal("Test",PluginDialogues.Import(File.ReadAllBytes(export),".json")[0].Text);
                    Type(child,"row/0","New");
                    Click("import",child);
                    await Until(()=>translations.Status.StartsWith("Импортировано"),"import");
                    string collision=Path.Combine(root,"translations","en.json");
                    Directory.CreateDirectory(collision);
                    Click("save",child);
                    await Until(()=>translations.Error.Length>0,"save blocked");
                    Directory.Delete(collision);
                    Click("save",child);
                    await Until(()=>translations.Status.StartsWith("Сохранён"),"save");
                    Type(child,"row/0","Discard");
                    child.Input(new(WindowAction.Key,WindowKey.Escape));
                    await Finish();
                    Begin("translations");
                    child=await Page<TranslationSheet>();
                    Click("target/2",child);
                    await Until(()=>((TranslationSheet)child.Panel.Sheet!).Status.StartsWith("Экспорт"),"reopen");
                    Assert.Equal("Test",PluginDialogues.Import(File.ReadAllBytes(export),".json")[0].Text);
                    Click("cancel",child);
                    await Finish();

                    Begin("debug.build");
                    child=await Page<ReleaseSheet>();
                    Assert.False(((ReleaseSheet)child.Panel.Sheet!).CanBuild);
                    Assert.True(Assert.Single(child.Panel.Frame.Nodes,n=>n.Key=="continue").Semantics.Disabled);
                    Capture("release",child);
                    await Accessible(child,"continue","Проигнорировать и собрать релиз",false);
                    child.Input(new(WindowAction.Key,WindowKey.Escape));
                    await Finish();
                    Assert.Contains("ошибок",workspace.OperationStatus.Text);
                    File.WriteAllText(main,"function main()\n d(nil,'"+new string('я',510)+"')\nend");
                    Begin("debug.build");
                    child=await Page<ReleaseSheet>();
                    Assert.True(((ReleaseSheet)child.Panel.Sheet!).CanBuild);
                    Capture("warning",child);
                    Click("cancel",child);
                    await Finish();
                    Assert.False(Directory.Exists(options.ReleasePath));
                    Begin("debug.build");
                    child=await Page<ReleaseSheet>();
                    Click("continue",child);
                    await Until(()=>shell.Modal==null && Directory.Exists(options.ReleasePath) &&
                        Directory.EnumerateDirectories(options.ReleasePath,".kne-build-*").Any(),"export started");
                    Click("cancel");
                    await Finish();
                    Assert.Empty(Directory.GetFileSystemEntries(options.ReleasePath));

                    Begin("import");
                    child=await Page<ImportPicker>();
                    Capture("formats",child);
                    Click("format/15",child);
                    var info=await Page<CreationPrompt>();
                    Click("ok",info);
                    await Until(()=>shell.Modal==child,"return");
                    Click("format/1",child);
                    var error=await Page<NoticeSheet>();
                    Capture("error",error);
                    error.Input(new(WindowAction.Key,WindowKey.Escape));
                    await Finish();
                    Assert.False(File.Exists(target));
                    other=simple;
                    foreach(var (index,path,expected) in new[] { (1,"note.txt","Обычный файл"),(0,"Collection/note.txt","Копия") })
                    {
                        Begin("import");
                        Click("format/"+index,await Page<ImportPicker>());
                        Click("ok",await Page<CreationPrompt>());
                        await Finish();
                        Assert.Equal(expected,File.ReadAllText(Path.Combine(root,"game",path)));
                    }
                    Begin("import");
                    Click("format/4",await Page<ImportPicker>());
                    var word=await Page<ScriptReviewSheet>();
                    Assert.Contains("Sample",((ScriptReviewSheet)word.Panel.Sheet!).Code.Text);
                    Click("cancel",word);
                    await Finish();
                    Assert.False(File.Exists(Path.Combine(root,"game","scenes","sample.krl")));
                    Begin("import");
                    Click("format/7",await Page<ImportPicker>());
                    var review=await Page<ScriptReviewSheet>();
                    Capture("import",review);
                    await Accessible(review,"code","Адаптация KRL — можно редактировать");
                    var handle=Assert.Single(review.Panel.Frame.Nodes,n=>n.Key=="divider").Visible;
                    double x=handle.X+3,y=handle.Y+20;
                    review.Input(new(WindowAction.Press,X:x,Y:y));
                    review.Input(new(WindowAction.Release,X:x+60,Y:y));
                    Assert.True(Assert.Single(review.Panel.Frame.Nodes,n=>n.Key=="divider").Visible.X>x+30);
                    Type(review,"code"," ");
                    Click("save",review);
                    var sheet=(ScriptReviewSheet)review.Panel.Sheet!;
                    await Until(()=>sheet.Error.Contains("Добавьте"),"validation");
                    review.Input(new(WindowAction.Key,WindowKey.Escape));
                    await Finish();
                    Assert.False(File.Exists(target));

                    Begin("import");
                    Click("format/7",await Page<ImportPicker>());
                    review=await Page<ScriptReviewSheet>();
                    sheet=(ScriptReviewSheet)review.Panel.Sheet!;
                    var edited=sheet.Code.Text+"\n-- reviewed";
                    Type(review,"code",edited);
                    Assert.Equal(edited,sheet.Code.Text);
                    Click("save",review);
                    var prompt=await Page<CreationPrompt>();
                    Capture("name",prompt);
                    Type(prompt,"name","../invalid");
                    Click("ok",prompt);
                    error=await Page<NoticeSheet>();
                    Click("ok",error);
                    prompt=await Page<CreationPrompt>();
                    Type(prompt,"name","main");
                    Click("ok",prompt);
                    await Until(()=>shell.Modal==review && sheet.Error.Length>0,"conflict");
                    Assert.DoesNotContain("reviewed",File.ReadAllText(main));
                    Assert.Equal(edited,sheet.Code.Text);
                    Click("save",review);
                    Click("ok",await Page<CreationPrompt>());
                    await Finish();
                    Assert.Equal(edited,File.ReadAllText(target));
                    Assert.Equal(original,File.ReadAllText(input));
                    Assert.Equal(target,workspace.Session.ActiveDocument?.FilePath);
                    await workspace.ShellCommandAsync("navigation.files");
                    await shell.SyncAsync();
                    Assert.True(shell.Enabled);
                }
                finally
                {
                    for(int i=0;i<80 && !pending.IsCompleted;i++)
                    {
                        shell.Modal?.Input(new(WindowAction.Close));
                        await Task.Delay(15);
                    }
                    await Finish();
                }
            }
            finally
            {
                shell?.Dispose();
                if (workspace is { ShellClosed:false }) await WorkspaceTabsTests.Cleanup(workspace);
            }
        }
    });
}
#endif
