// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Sdl;
using SkiaSharp;

namespace KNE.Tests.Phase9;

// One dispatcher owns both windows. The role keeps the profile lease and
// MainWindow owns the session, commands, monitors, plugins and draft editors.
internal sealed partial class WorkspaceHost(MainWindow workspace,bool interactive,bool useSettings=false,
    bool useProjectParameters=false,bool useSceneParameters=false,bool useCreation=false,TransferScreens transfers=TransferScreens.None,bool useHelp=false,bool useBreaks=false,bool? useCode=null) : IDisposable
{
    private readonly Dictionary<string,ScriptDocument> documents = [];
    private readonly Dictionary<string,SKImage> artwork = [];
    private long serial;
    private object? recentSource;
    private RecentItem[] recent = [];
    private bool switching,executing,returnRequested,disposed;
    private (Color Start,Color End)? logoColors;
    private bool refreshRequested;
    private Task pending = Task.CompletedTask;
    private Func<BrowserHost>? createSurface;
    private BrowserHost? host;
    internal BrowserHost Host => host!;
    internal bool Active { get; private set; }
    internal bool Enabled => Active && Modal==null && !disposed && !switching && !executing &&
        !workspace.ShellClosed && !workspace.ShellBusy && Host.Binding.Ready;
    internal string? PluginReason { get; private set; }
    internal string? Fallback { get; private set; }

    internal async Task StartAsync(Func<BrowserHost> create)
    {
        if (!interactive)
        {
            workspace.WindowStartupLocation = WindowStartupLocation.Manual;
            workspace.Left = workspace.Top = -32000;
            workspace.ShowActivated = workspace.ShowInTaskbar = false;
        }
        // Native WPF dialogs need an owner even if the user hasn't opened a document yet.
        new WindowInteropHelper(workspace).EnsureHandle();
        workspace.ExtensionProfile = ExtensionProfile;
        workspace.DeferSettingsStartup = useSettings;
        workspace.DeferProjectStartup = useCreation;
        try { await workspace.StartWorkspaceAsync(); }
        finally { workspace.DeferSettingsStartup = workspace.DeferProjectStartup = false; }
        if (workspace.ShellClosed) return;
        createSurface = create;
        workspace.FilesRequested += Return;
        returnRequested = true;
        await SyncAsync();
        // Startup compatibility questions need the same negotiated SDL
        // owner as a recent project. Plugin fallback keeps the WPF owner.
        if (useCreation && workspace.ShellHome && workspace.ShellProfile.Editor.Startup is not ("home" or "settings"))
        {
            executing=true;
            try { await workspace.ApplyStartupBehaviorAsync(); }
            finally { executing=false; }
            refreshRequested=true;
            await SyncAsync();
        }
        if (useSettings && workspace.ShellHome && workspace.ShellProfile.Editor.Startup == "settings")
        {
            if (Enabled)
            {
                Dispatch("general.settings",null);
                await SyncAsync();
            }
            else await workspace.ApplyStartupBehaviorAsync();
        }
    }

    private BrowserHost Surface()
    {
        if (CodeEnabled)
        {
            workspace.ShellNativeCode=true;
            workspace.ShellDebug=OpenDebugAsync;
            workspace.ShellDebugFailed=CloseDebugAsync;
        }
        if (host != null) return host;
        host = createSurface!();
        if(useBreaks) host.BeforePump=SyncBreak;
        host.Enabled = () => breakSheet!=null || Enabled || AcceptCancellation;
        host.ShellInput = Input;
        host.ShellImage = key => artwork.GetValueOrDefault(key);
        host.Panel.Command = Dispatch;
        return host;
    }

    private void Return() => returnRequested = true;

    private bool Input(WindowInput input)
    {
        if(breakSheet!=null) return input.Action==WindowAction.Close;
        if (Host.Panel.Running) return OperationInput(input);
        if (input.Action == WindowAction.Close) { Dispatch("exit",null); return true; }
        if (Host.Panel.Sheet != null) return false;
        if (input.Action != WindowAction.Key || Host.Panel.MenuPath != null) return false;
        if (Host.Panel.Code is {} code && input.Control && input.Shortcut=='S' && !input.Shift)
        {
            if (!input.Repeat && !Host.Panel.Root.Input.Composing) Dispatch("code.save",code.Id);
            return true;
        }
        var (key,modifiers) = Translate(input);
        if (key == Key.None || workspace.ShellShortcut(key,modifiers) is not {} action) return false;
        if (action is not ("general.help" or "general.settings" or "file.open") &&
            (workspace.ShellHome || action is not ("file.save_all" or "navigation.files" or "navigation.refresh"
            or "navigation.scenes" or "file.new" or "file.close" or "debug.analyze" or "debug.run" or "debug.build")))
            return false;
        if (!input.Repeat) Dispatch(action,null);
        return true;
    }

    private void Dispatch(string action,string? path)
    {
        if (action == "cancel" && AcceptCancellation) workspace.CancelOperation();
        else if (Enabled) pending = RunAsync(action,path);
    }

    private async Task RunAsync(string action,string? path)
    {
        refreshRequested = true;
        executing = true;
        try
        {
            if (CodeEnabled && await CodeActionAsync(action,path)) return;
            bool transfer=action switch
            {
                "translations"=>transfers.HasFlag(TransferScreens.Translation),
                "debug.build"=>transfers.HasFlag(TransferScreens.Release),
                "import"=>transfers.HasFlag(TransferScreens.Import),
                _=>false
            };
            if (transfer || useHelp && action=="general.help")
            {
                if(action=="debug.build") workspace.ShellRelease=ReviewReleaseAsync;
                workspace.ShellOperationError=OperationErrorAsync;
            }
            switch (action)
            {
                case "general.help" when useHelp:
                    await Task.Yield();
                    if(!disposed) await HelpAsync();
                    break;
                case "tutorial" when useHelp && tutorials!=null:
                    await Task.Yield();
                    if(!disposed) await TutorialActionAsync(path);
                    break;
                case "import" when transfer:
                    await workspace.ShellImportAsync(ImportAsync);
                    break;
                case "translations" when transfer:
                    await workspace.EditTranslationsAsync(TranslateAsync);
                    break;
                case "new" when useCreation:
                    await Task.Yield();
                    if (!disposed) await CreateAsync();
                    break;
                case "project" when useProjectParameters:
                case "scene" when useSceneParameters:
                    await Task.Yield();
                    if (!disposed) await workspace.EditParametersAsync(action=="scene",project=>ParametersAsync(project,action));
                    break;
                case "general.settings" when useSettings && workspace.ShellHome:
                    settings = new(workspace,id=>Dispatch("form",id),Host.Api.ToString())
                    {
                        PickPlugins=PickPlugins,NewPluginPath=NewPluginPath ?? ChoosePluginPath,ConfirmReload=ConfirmPluginsAsync
                    };
                    Host.Panel.PresentForm(settings.Sheet);
                    break;
                case "form" when settings != null && path != null:
                    await SettingsAsync(path,settings);
                    break;
                case "extensions" or "extension":
                case "document" or "dismiss" when path != null && extensionTabs.ContainsKey(path):
                case "file.close" when Host.Panel.Extension != null:
                    await ExtensionActionAsync(action,path);
                    break;
                case "debug.analyze": await AnalyzeAsync(); break;
                case "finding": await GoToAsync(path); break;
                case "document" or "dismiss" when Host.Panel.Analysis is {} page && path == page.Id:
                    if (action == "dismiss")
                    {
                        analysis = null;
                        Host.Panel.PresentAnalysis(null);
                    }
                    else Host.Panel.PresentAnalysis(page);
                    break;
                case "exit": workspace.Close(); break;
                case "document" or "dismiss":
                    if (path != null && documents.TryGetValue(path,out var doc))
                        await workspace.ShellDocumentAsync(doc,action == "dismiss");
                    break;
                case "file.close" when Host.Panel.ShowingAnalysis:
                    analysis = null;
                    Host.Panel.PresentAnalysis(null);
                    break;
                case "file.close": Host.Panel.ShowFiles(); break;
                case "navigation.files": Host.Panel.ShowFiles(); break;
                case "navigation.scenes": Host.Panel.Navigate(); break;
                default: await workspace.ShellCommandAsync(action,path); break;
            }
        }
        finally
        {
            if(transfers!=TransferScreens.None || useHelp)
            {
                workspace.ShellRelease=null;
                workspace.ShellOperationError=null;
            }
            // The pump can consume the initial refresh while a command awaits
            // its provider. Synchronize tabs and status once more on completion.
            refreshRequested = true;
            executing = false;
        }
    }

    internal async Task SyncAsync()
    {
        if (switching || disposed || workspace.ShellClosed) return;
        switching = true;
        try
        {
            await PumpOperationAsync();
            if(useBreaks && Active) SyncBreak();
            // The incompatible project's open operation owns the busy gate.
            // Start the replacement only once that operation has returned.
            if (replacement && Active && !disposed && !workspace.ShellClosed)
            {
                replacement=false;
                await CreateAsync();
                refreshRequested=true;
            }
            if (analysis?.Project.IsCancellationRequested == true)
            {
                analysis = null;
                host?.Panel.PresentAnalysis(null);
            }
            if (host != null) await host.Binding.Pending;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            // A watcher reload may also start during tree sorting or icon
            // decoding. Re-evaluate the owner for the new snapshot without
            // replaying the form command that triggered the write.
            while (!disposed && !workspace.ShellClosed)
            {
                // The import or report may have caused a deferred watcher reload.
                // Wait for that snapshot before deciding which shell owns the tab.
                while (!workspace.ShellClosed && !workspace.ProjectRefresh.IsCompleted)
                    await workspace.ProjectRefresh;
                if (disposed || workspace.ShellClosed || workspace.ShellBusy) return;
                var refresh = workspace.ProjectRefresh;
                // The v1 SDK always receives the prepared WPF owner. Negotiate
                // before creating any SDL surface, including on later project
                // changes. Never replay plugin registration on a fallback.
                if (CodeEnabled && debugProject!=null && !ValidDebug)
                    await ResetDebugAsync();
                bool browser = workspace.ShellFiles || workspace.ShellHome || CurrentCode;
                var choice = RoleShell<BrowserHost?>.Select(PluginRole.Editor,workspace.ShellRequirements,
                    () => null,browser && (Active || returnRequested || CurrentCode) ? Surface : null);
                PluginReason = choice.Reason;
                if (choice.Shell == PluginShell.LegacyWpf)
                {
                    returnRequested = refreshRequested = false;
                    if (PluginReason!=null && workspace.ShellNativeCode)
                    {
                        workspace.ShellLegacy();
                        await ResetDebugAsync();
                    }
                    if (!workspace.IsVisible)
                    {
                        workspace.Show();
                        await Dispatcher.Yield(DispatcherPriority.Loaded);
                    }
                    if (PluginReason != null) documents.Clear();
                    if (Active)
                    {
                        if (useCreation) workspace.ShellCompatibility=null;
                        Active = false;
                        Host.Panel.Cancel();
                        Host.Visible(false);
                    }
                    return;
                }
                if (workspace.Session.Project != null && !Host.Binding.Alive)
                    await Host.Binding.BindAsync();
                if (disposed || workspace.ShellClosed) return;
                if (refresh != workspace.ProjectRefresh) continue;
                if (!Host.Binding.Alive) return;
                var panel = Host.Panel;
                await SyncExtensionsAsync();
                if (disposed || workspace.ShellClosed) return;
                if (refresh != workspace.ProjectRefresh) continue;
                if (workspace.ShellHome) UpdateRecent();
                if (returnRequested) panel.ShowFiles();
                panel.Status = workspace.OperationStatus.Text;
                panel.Mount(new(workspace.ShellHome,workspace.ShellHome ? workspace.WelcomeGreeting.Text :
                    workspace.ProjectTitleTextBlock.Text,recent,Tabs()));
                if (CodeEnabled) SyncCode(panel);
                await Host.Icons.UpdateAsync(Host.Binding);
                if (disposed || workspace.ShellClosed) return;
                if (refresh != workspace.ProjectRefresh) continue;
                if (!Active)
                {
                    // Drain stale SDL events while input is gated. Don't hide the
                    // previous editor until the destination has presented a frame.
                    Host.Pump();
                    Host.Draw();
                    if (interactive) Host.Visible(true);
                    if (workspace.IsVisible) workspace.Hide();
                    Active = true;
                    if (useCreation) workspace.ShellCompatibility=CompatibilityAsync;
                }
                returnRequested = refreshRequested = false;
                break;
            }
        }
        catch (Exception error) when (error is OutputFault or DllNotFoundException or SdlFailure)
        {
            Fallback = error.Message;
            Dispose();
            if (!workspace.ShellClosed && !workspace.IsVisible) workspace.Show();
        }
        finally
        {
            switching = false;
            var opener = restoreAfterModal;
            restoreAfterModal = null;
            if (Active && !disposed && !workspace.ShellClosed)
            {
                Host.Refresh();
                if (opener!=null && (workspace.ShellFiles || workspace.ShellHome)) Host.Panel.Focus(opener);
            }
        }
    }

    private WorkspaceTab[] Tabs()
    {
        var open = workspace.ShellDocuments.ToArray();
        foreach (var id in documents.Keys.Where(k => !open.Any(d => d.Document == documents[k])).ToArray())
            documents.Remove(id);
        var tabs = open.Select(d =>
        {
            string id = documents.FirstOrDefault(p => p.Value == d.Document).Key ?? (++serial).ToString();
            documents[id] = d.Document;
            return new WorkspaceTab(id,d.Title);
        }).ToList();
        if (debugPage!=null) tabs.Insert(0,new(debugPage.Id,debugPage.Title));
        if (Host.Panel.Analysis is {} page) tabs.Insert(0,new(page.Id,"Анализ проекта"));
        tabs.InsertRange(0,extensionTabs.Select(pair => new WorkspaceTab(pair.Key,pair.Value.Page.Title)));
        return tabs.ToArray();
    }

    private void UpdateRecent()
    {
        var source = workspace.RecentProjectsList.ItemsSource;
        // Welcome refreshes its recent list periodically. Only re-rasterize
        // the WPF watercolor asset when the palette itself changes.
        var colors = (workspace.WelcomeLogo.StartColor,workspace.WelcomeLogo.EndColor);
        if (colors != logoColors)
        {
            var logo = new WatercolorLogo { Width=960, Height=125,
                StartColor=colors.StartColor,EndColor=colors.EndColor };
            logo.Measure(new(960,125));
            logo.Arrange(new(0,0,960,125));
            if (artwork.Remove("logo",out var old)) old.Dispose();
            artwork["logo"] = Raster(logo,960,125);
            logoColors = colors;
        }
        if (recentSource == source) return;
        foreach (var item in recent)
            if (item.Image != null && artwork.Remove(item.Image,out var icon)) icon.Dispose();
        recentSource = source;
        recent = (source?.Cast<StoredProject>() ?? []).Select(p =>
        {
            string? key = null;
            if (p.Icon is {} icon)
            {
                var visual = new DrawingVisual();
                using (var ctx = visual.RenderOpen()) ctx.DrawImage(icon,new(0,0,40,40));
                artwork[key = "project/"+p.Path] = Raster(visual,40,40);
            }
            return new RecentItem(p.Path,p.Label,p.LastOpenedLabel,p.IsAvailable,key);
        }).ToArray();
    }

    private static SKImage Raster(Visual visual,int w,int h)
    {
        var bitmap = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        byte[] bytes = new byte[w*h*4];
        bitmap.CopyPixels(bytes,w*4,0);
        return SKImage.FromPixelCopy(new(w,h,SKColorType.Bgra8888,SKAlphaType.Premul),bytes);
    }

    internal async Task InspectAsync(int seconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!disposed && !workspace.ShellClosed && clock.Elapsed.TotalSeconds < seconds)
        {
            host?.Pump();
            // The browser updates its own retained tree. Synchronize the
            // surrounding shell only when the owner or its state changes.
            if (returnRequested || !pending.IsCompletedSuccessfully || host?.Binding.Pending.IsCompletedSuccessfully == false ||
                Active && !Host.Binding.Alive || Active && (workspace.ShellHome
                    ? recentSource != workspace.RecentProjectsList.ItemsSource
                    : !workspace.ShellFiles && !CurrentCode) || !Active && CurrentCode && PluginReason==null || refreshRequested)
                await SyncAsync();
            else if (Active) await Host.Icons.UpdateAsync(Host.Binding);
            if (Active && !workspace.ShellClosed) Host.Draw();
            await Task.Delay(16);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Active = false;
        if (useCreation) workspace.ShellCompatibility=null;
        workspace.FilesRequested -= Return;
        if (CodeEnabled)
        {
            workspace.ShellDebug=null;
            workspace.ShellDebugFailed=null;
            if (!workspace.ShellClosed) workspace.ShellLegacy();
            _=ResetDebugAsync();
        }
        createSurface = null;
        StopExtensions();
        workspace.ExtensionProfile=null;
        host?.Dispose();
        foreach (var image in artwork.Values) image.Dispose();
        artwork.Clear();
    }
}
#endif
