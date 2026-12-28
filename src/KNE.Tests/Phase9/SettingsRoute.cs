// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using KNE.Editor.UI;
using System.Windows;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
    public Task SettingsRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var storage = new TempProject();
            using var fixture = new CompatibilityProject("D");
            string root = Path.Combine(storage.Root,"D");
            foreach (string file in Directory.EnumerateFiles(fixture.Root,"*",SearchOption.AllDirectories))
            {
                string target = Path.Combine(root,Path.GetRelativePath(fixture.Root,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file,target);
            }
            var store = new UserSettingsStore(Path.Combine(storage.Root,"profile","settings.json"));
            string plugin = Path.Combine(storage.Root,"sample.lua");
            PluginTemplates.Create(plugin,"Lidara");
            var profile = new UserSettings { ProjectsStoragePath=storage.Root,UserName="Анна",
                ApplicationPlugins=[plugin],DisabledApplicationPlugins=[plugin],
                Editor=new() { Startup=width==1100 ? "settings" : "home",AutosaveMinutes=0,BackupMinutes=0,Toasts=false },Hotkeys=new() { ["file.save_all"]="Ctrl+Shift+S",["navigation.files"]="Ctrl+L" } };
            await store.SaveAsync(profile);
            int workspaces = 0,plugins = 0;
            var basis = new EditorWindowFactory();
            var factory = new EditorWindowFactory { Settings=store,
                CreateWorkspace=() => { workspaces++; return new(); },
                Plugins=(path,window,settings) => { plugins++; return basis.Plugins(path,window,settings); } };
            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var role = new EditorRole(factory);
            MainWindow workspace = null!;
            WorkspaceHost shell = null!;
            try
            {
                Assert.True(await role.OpenShellAsync(w => workspace=w,_ => Assert.Fail(),w =>
                {
                    shell = new(w,false,useSettings:true) { MinimumDialog=width==1100,PickSnapshotProject=()=>Task.FromResult<string?>(root) };
                    return shell.StartAsync(() => new(display,api,w,view));
                }));
                Assert.Null(shell.Fallback);
                Assert.True(shell.Enabled);
                var host = shell.Host;
                var panel = host.Panel;
                void Click(string key,BrowserHost? target=null)
                {
                    target ??= host;
                    var r = Assert.Single(target.Panel.Frame.Nodes,n=>n.Key==key).Visible;
                    Assert.False(r.IsEmpty,key);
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
                    Save($"settings-{api}-{width}-{stage}",BitmapSource.Create(v.PixelWidth,v.PixelHeight,
                        dpi,dpi,PixelFormats.Bgra32,null,pixels,4*v.PixelWidth));
                }
                async Task Command(string name)
                {
                    Click(name);
                    await shell.SyncAsync();
                    Assert.True(shell.Enabled,shell.Fallback);
                }
                async Task Shortcuts(bool accept)
                {
                    Click("keysOpen");
                    var task = shell.SyncAsync();
                    for (int i=0;i<200 && shell.Modal == null && !task.IsCompleted;i++) await Task.Delay(10);
                    if (task.IsCompleted) await task;
                    var child = Assert.IsType<BrowserHost>(shell.Modal);
                    try
                    {
                        Assert.False(shell.Enabled);
                        var sheet = Assert.IsType<HotkeySheet>(child.Panel.Sheet);
                        Click("filter",child);
                        child.Input(new(WindowAction.Text,Text:"Сохранить текущий"));
                        Assert.Single(sheet.Draft.Visible);
                        Assert.Throws<InvalidDataException>(()=>sheet.Draft.Import(new() { ["unknown"] = "Ctrl+K" }));
                        Assert.Equal("file.save",sheet.Draft.Visible[0].Id);
                        Click("filter",child);
                        child.Input(new(WindowAction.Key){Control=true,Shortcut='A'});
                        child.Input(new(WindowAction.Key,WindowKey.Backspace));
                        Assert.True(sheet.Draft.Visible.Length>1);
                        Click("bind/file.save",child);
                        child.Input(new(WindowAction.Key){ ScanCode=22,Control=true,Shift=true });
                        Click("confirm",child);
                        Assert.Contains("уже назначено",sheet.Draft.Status);
                        child.Input(new(WindowAction.Key){ ScanCode=14,Control=true });
                        Click("confirm",child);
                        Assert.Equal("Ctrl+K",sheet.Draft.Snapshot()["file.save"]);
                        Capture("keys",child);
                        Click(accept ? "accept" : "reject",child);
                    }
                    finally
                    {
                        if (shell.Modal != null) child.Input(new(WindowAction.Close));
                        await task;
                    }
                    Assert.Null(shell.Modal);
                    Assert.Equal("keysOpen",panel.Focused);
                    Assert.False((await store.LoadAsync()).Hotkeys.ContainsKey("file.save"));
                }

                if (width!=1100) await Command("general.settings");
                var form = Assert.IsType<SettingsSheet>(panel.Sheet);
                Capture("1");
                var handle = host.Handle;
                await Task.Run(() =>
                {
                    var window = AutomationElement.FromHandle(handle);
                    var item = window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"history"));
                    Assert.Equal("Сохранять историю изменений",item.Current.Name);
                    Assert.Equal(ControlType.CheckBox,item.Current.ControlType);
                    Assert.True(item.TryGetCurrentPattern(TogglePattern.Pattern,out _));
                });
                Click("frequency");
                host.Input(new(WindowAction.Key,WindowKey.Home));
                host.Input(new(WindowAction.Key,WindowKey.Escape));
                Assert.Equal("frequency",panel.Focused);
                host.Input(new(WindowAction.Wheel,X:180,Y:300,Steps:-5));
                Capture("graph");
                host.Input(new(WindowAction.Wheel,X:180,Y:300,Steps:5));
                string sample = Path.Combine(root,"game","scenes","revision.krl");
                File.WriteAllText(sample,"function revision() end");
                var snapshot = await workspace.ShellHistory.CreateAsync(root,"history",3,[sample]);
                Assert.NotNull(snapshot);
                File.WriteAllText(sample,"-- working copy");
                Click("versionsOpen");
                var historyTask = shell.SyncAsync();
                async Task<BrowserHost> WaitFor<T>()
                {
                    for (int i=0;i<300 && !historyTask.IsCompleted;i++)
                    {
                        if (shell.Modal?.Panel.Sheet is T) return shell.Modal;
                        await Task.Delay(10);
                    }
                    if (historyTask.IsCompleted) await historyTask;
                    throw new InvalidOperationException($"{typeof(T).Name} {shell.Fallback} {form.Status}");
                }
                try
                {
                    var history = await WaitFor<HistorySheet>();
                    Click("versions/0",history);
                    Capture("history",history);
                    Click("restore",history);
                    var question = await WaitFor<ConfirmRestoreSheet>();
                    Assert.Equal("no",question.Panel.Focused);
                    Capture("confirm",question);
                    question.Input(new(WindowAction.Key,WindowKey.Escape));
                    Assert.Same(history,await WaitFor<HistorySheet>());
                    Assert.Equal("-- working copy",File.ReadAllText(sample));
                    Assert.Equal("restore",history.Panel.Focused);
                    using (File.Open(snapshot.Archive,FileMode.Open,FileAccess.Read,FileShare.None))
                    {
                        Click("restore",history);
                        Click("yes",await WaitFor<ConfirmRestoreSheet>());
                        var failed = Assert.IsType<HistorySheet>((await WaitFor<HistorySheet>()).Panel.Sheet);
                        for (int i=0;i<200 && failed.Status.Length==0;i++) await Task.Delay(10);
                        Assert.StartsWith("Откат не выполнен",failed.Status);
                        Assert.Equal("-- working copy",File.ReadAllText(sample));
                        Assert.Equal(0,failed.Selected);
                    }
                    Click("restore",history);
                    Click("yes",await WaitFor<ConfirmRestoreSheet>());
                    await historyTask.WaitAsync(TimeSpan.FromSeconds(6));
                    Assert.Equal("function revision() end",File.ReadAllText(sample));
                }
                finally
                {
                    for (int i=0;i<50 && !historyTask.IsCompleted;i++)
                    {
                        shell.Modal?.Input(new(WindowAction.Close));
                        await Task.Delay(10);
                    }
                    await historyTask.WaitAsync(TimeSpan.FromSeconds(4));
                }
                Assert.Equal("versionsOpen",panel.Focused);
                await Shortcuts(false);
                await Shortcuts(true);
                Click("next");
                Assert.Equal(1,form.Page);
                host.Input(new(WindowAction.Wheel,X:180,Y:300,Steps:-6));
                if (!form.Field<FlagValue>("break").Checked) Click("break");
                Click("breakType");
                Click("option/1");
                Assert.True(form.Field<ChoiceValue>("duration").Enabled);
                Capture("break");
                Click("break");
                Assert.False(form.Field<ChoiceValue>("duration").Enabled);
                host.Input(new(WindowAction.Wheel,X:180,Y:300,Steps:6));
                Capture("2");
                if (!form.Field<FlagValue>("soundEnabled").Checked) Click("soundEnabled");
                Click("sound");
                Click("option/3");
                Assert.True(form.Field<TextValue>("soundFile").Enabled);
                Click("soundEnabled");
                Assert.False(form.Field<TextValue>("soundFile").Enabled);
                Click("startup");
                Click("option/2");
                Assert.True(form.Field<TextValue>("startupProject").Enabled);
                Click("startup");
                Click("option/0");
                Assert.False(form.Field<TextValue>("startupProject").Enabled);
                Click("next");
                Capture("3");
                Click("limit");
                Assert.Equal(form.Field<FlagValue>("limit").Checked,form.Field<ChoiceValue>("cache").Enabled);
                Click("mode/"+BlockAccessibility.Modes[1].Id);
                Assert.Equal("normal",workspace.ShellProfile.AccessibilityMode);
                Click("theme");
                Click("option/1");
                Capture("light");
                Assert.Equal("kne",workspace.ShellProfile.Theme);
                Click("next");
                Capture("4");
                await Command("plugin/0");
                await Command("toggle");
                Assert.Equal("Отключить",form.Plugins!.Toggle);
                Assert.Contains(plugin,workspace.ShellProfile.DisabledApplicationPlugins);
                await Command("removeCard");
                Assert.Empty(form.Plugins.Rows);
                Assert.True(File.Exists(plugin));
                Click("createPlugin");
                var picker = shell.SyncAsync();
                for (int i=0;i<200 && shell.Modal == null && !picker.IsCompleted;i++) await Task.Delay(10);
                if (picker.IsCompleted) await picker;
                Assert.True(shell.Modal != null,$"{shell.Fallback} {form.Status} {panel.Focused}");
                var language = Assert.IsType<BrowserHost>(shell.Modal);
                try
                {
                    Capture("language",language);
                    language.Input(new(WindowAction.Key,WindowKey.Escape));
                }
                finally
                {
                    if (shell.Modal != null) language.Input(new(WindowAction.Close));
                    await picker;
                }
                Assert.Equal("createPlugin",panel.Focused);
                await Command("back");
                Assert.Null(panel.Sheet);
                Assert.Equal("kne",workspace.ShellProfile.Theme);
                Assert.Equal("general.settings",panel.Focused);
                await Command("general.settings");
                await Shortcuts(true);
                form = Assert.IsType<SettingsSheet>(panel.Sheet);
                Click("next");
                Click("next");
                Click("name");
                host.Input(new(WindowAction.Key){Control=true,Shortcut='A'});
                host.Input(new(WindowAction.Text,Text:"Мира"));
                Assert.Equal("Мира",form.Field<TextValue>("name").Text);
                form.Field<TextValue>("editor").Replace("not an exe");
                await Command("save");
                Assert.Contains(".exe",form.Status);
                form.Field<TextValue>("editor").Replace("");
                using (File.Open(store.SettingsPath,FileMode.Open,FileAccess.Read,FileShare.None))
                    await Command("save");
                Assert.Equal("Анна",workspace.ShellProfile.UserName);
                Assert.Equal("Мира",form.Field<TextValue>("name").Text);
                Click("theme");
                Click("option/1");
                Click("next");
                await Command("save");
                var saved = await store.LoadAsync();
                Assert.Contains(plugin,saved.DisabledApplicationPlugins);
                Assert.Equal("Мира",saved.UserName);
                Assert.Equal("light",saved.Theme);
                Assert.Equal("Ctrl+K",saved.Hotkeys["file.save"]);
                await Command("back");
                await Command("general.settings");
                Assert.Equal("Мира",Assert.IsType<SettingsSheet>(panel.Sheet).Field<TextValue>("name").Text);
                await Command("back");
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
