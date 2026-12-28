// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Text.Json;
using KNE.Editor.UI;
using KNE.Plugins.Sdk;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    internal EditorExtensionProfile? ExtensionProfile { get; init; }
    internal ExtensionSession? Extensions { get; private set; }
    internal Task PendingCommand => pending;
    private const string IndexId="v2-index";
    private sealed record ExtensionTab(Workspaces.WorkspaceTab<ScriptDocument> Scope,ExtensionPage Page);
    private readonly Dictionary<string,ExtensionTab> extensionTabs=[];
    private PluginHost? extensionOwner;
    private CancellationToken extensionProject;
    private CancellationTokenRegistration extensionClose;
    private Task draining=Task.CompletedTask;
    private Dictionary<string,Contribution> registrations=[];

    private async Task SyncExtensionsAsync()
    {
        if (ExtensionProfile==null || workspace.Session.Project is not {} project ||
            !ExtensionProfile.Matches(project.Path) || !EngineLaunch.PluginsEnabled) return;
        var token=workspace.Session.ProjectCancellation;
        if (extensionProject==token)
        {
            if (extensionTabs.TryGetValue(IndexId,out var tab) && tab.Page.Rows[0].Text!=TargetLabel())
                UpdateIndex(tab);
            return;
        }
        await draining;
        if (token.IsCancellationRequested || disposed) return;
        extensionProject=token;
        extensionClose=token.Register(StopExtensions);
        try
        {
            var owner=extensionOwner=workspace.CreateExtensionHost();
            var session=await ExtensionProfile.OpenAsync(owner,token);
            token.ThrowIfCancellationRequested();
            await workspace.BindExtensionThemesAsync(owner,session,token);
            token.ThrowIfCancellationRequested();
            if (disposed) return;
            registrations=session.EditorRegistrations.Where(c => c.Kind!=ExtensionKind.Theme)
                .ToDictionary(c => c.Kind+"/"+c.Id);
            Extensions=session;
            Host.Panel.ExtensionsEnabled=true;
        }
        catch (Exception error)
        {
            if (token.IsCancellationRequested || disposed) return;
            StopExtensions();
            workspace.OperationStatus.Text="SDK v2 · "+error.Message;
        }
    }

    private void StopExtensions()
    {
        extensionClose.Unregister();
        if (extensionOwner is not {} owner) return;
        extensionOwner=null;
        Extensions=null;
        // Unmount while the component can still release its resources. Project
        // close may already have removed the tab scopes before the callback.
        Host.Panel.ExtensionsEnabled=false;
        try
        {
            if (Host.Panel.Extension!=null) Host.Panel.ShowFiles();
        }
        catch (AggregateException error)
        {
            // UiRoot completes detachment before reporting component errors.
            EngineDiagnostics.Trace("Закрытие вкладки SDK v2",error.Message);
        }
        finally
        {
            foreach (var tab in extensionTabs.Values) workspace.Session.Close(tab.Scope);
            extensionTabs.Clear();
            registrations.Clear();
            workspace.UnbindExtensionThemes(owner);
            draining=owner.DisposeAsync().AsTask();
        }
    }

    private string TargetLabel() => workspace.ExtensionTarget?.Document is {} doc
        ? "Схема · "+Path.GetFileName(doc.FilePath) : "Схема не открыта";

    private ExtensionPage IndexPage()
    {
        bool graph=workspace.ExtensionTarget!=null;
        var rows=new List<ExtensionRow>{new("target",TargetLabel(),"text")};
        foreach (var (id,c) in registrations)
        {
            string label=c.Kind switch
            {
                ExtensionKind.EditorCommand => "Команда",
                ExtensionKind.Translation => "Перевод",
                ExtensionKind.Validator => "Проверка",
                _ => "Вкладка"
            };
            rows.Add(new(id,label+" · "+(c.Title ?? c.Id),Enabled:graph || c.Kind==ExtensionKind.EditorTab));
        }
        return new(IndexId,"Расширения",rows.ToArray());
    }

    private void UpdateIndex(ExtensionTab tab)
    {
        var page=IndexPage();
        page.First=tab.Page.First;
        extensionTabs[IndexId]=tab with {Page=page};
        if (Host.Panel.Extension==tab.Page) Host.Panel.PresentExtension(page);
    }

    private void Display(ExtensionPage page)
    {
        if (!extensionTabs.TryGetValue(page.Id,out var tab))
            tab=new(workspace.Session.OpenTool(Workspaces.TabKind.Plugin),page);
        extensionTabs[page.Id]=tab with {Page=page};
        Host.Panel.PresentExtension(page);
    }

    private async Task<ExtensionPage> ReadPageAsync(ExtensionSession session,Contribution c,CancellationToken token)
    {
        string id="v2-tab/"+c.Id,title=c.Title ?? c.Id;
        if (c.View==ViewMode.Lidara)
            return new(id,title,[],await session.ComponentAsync(c.Id,token));
        var items=await session.DescribeAsync(c.Id,token);
        return new(id,title,items.Select(i => new ExtensionRow(i.Id,i.Text,i.Kind switch
        {
            ViewItemKind.Input => "edit", ViewItemKind.Action => "button", _ => "text"
        },i.Enabled)).ToArray());
    }

    private async Task ExtensionActionAsync(string action,string? path)
    {
        if (Extensions is not {} session) return;
        var token=extensionProject;
        var panel=Host.Panel;
        var current=panel.Extension;
        long selection=workspace.Session.SelectionRevision;
        // Finish pointer dispatch before removing its source from the tree.
        await Task.Yield();
        if (disposed || token.IsCancellationRequested || current!=panel.Extension ||
            selection!=workspace.Session.SelectionRevision) return;
        try
        {
            if (action=="extensions") { Display(IndexPage()); return; }
            if (action=="document") { panel.PresentExtension(extensionTabs[path!].Page); return; }
            if (action is "dismiss" or "file.close")
            {
                if (extensionTabs.Remove(path ?? current!.Id,out var tab))
                {
                    if (tab.Page==current) panel.ShowFiles();
                    workspace.Session.Close(tab.Scope);
                }
                return;
            }
            if (current==null || path==null || !current.Rows.Any(r => r.Id==path && r.Role=="button" && r.Enabled)) return;
            if (current.Id!=IndexId)
            {
                string id=current.Id["v2-tab/".Length..];
                var values=current.Fields.ToDictionary(p => p.Key["extension/".Length..],p => p.Value.Value);
                await session.InvokeAsync(ExtensionKind.EditorTab,id,"invoke",
                    JsonSerializer.SerializeToElement(new {itemId=path,values}),token);
                var page=await ReadPageAsync(session,registrations[ExtensionKind.EditorTab+"/"+id],token);
                page.First=current.First;
                if (!disposed && !token.IsCancellationRequested && panel.Extension==current) Display(page);
                return;
            }
            var c=registrations[path];
            if (c.Kind==ExtensionKind.EditorTab)
            {
                var page=extensionTabs.GetValueOrDefault("v2-tab/"+c.Id)?.Page ?? await ReadPageAsync(session,c,token);
                if (!disposed && !token.IsCancellationRequested && panel.Extension==current) Display(page);
                return;
            }
            var issues=await workspace.ExecuteExtensionAsync(session,c.Kind,c.Id,token);
            workspace.OperationStatus.Text=issues.Length==0 ? (c.Title ?? c.Id)+" · готово" :
                $"Замечаний {issues.Length} · {issues[0].Message}";
        }
        catch (Exception error)
        {
            // A component may fail during its first layout. Do not retry
            // that tree on every subsequent paint of the surrounding shell.
            if (panel.Extension?.Component!=null && panel.Extension!=current)
            {
                if (extensionTabs.Remove(panel.Extension.Id,out var tab)) workspace.Session.Close(tab.Scope);
                panel.ShowFiles();
            }
            if (!disposed && !token.IsCancellationRequested)
                workspace.OperationStatus.Text="SDK v2 · "+error.Message;
        }
    }
}
#endif
