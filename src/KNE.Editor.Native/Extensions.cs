// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Text.Json;
using KNE.Editor.UI;
using KNE.Plugins.Sdk;

namespace KNE;

internal sealed partial class Workspace
{
    private ExtensionSession? extensions;
    private Dictionary<string,(string Title,FormColors Colors)> extensionPalettes=[];
    private sealed record PaletteData(string Id,string Title,string Background,string Surface,string Text,string Muted,string Accent);

    private void ApplyPalette(string id) => Panel.Palette=id=="kne" ? null :
        extensionPalettes.TryGetValue(id,out var custom) ? custom.Colors : SettingsBinding.PaletteFor(id);

    private static async Task<Dictionary<string,(string Title,FormColors Colors)>> ReadThemes(
        ExtensionSession provider,CancellationToken token)
    {
        static uint Parse(string css) => css is {Length:7} && css[0]=='#' && uint.TryParse(css.AsSpan(1),
            System.Globalization.NumberStyles.AllowHexSpecifier,null,out var rgb)
            ? 0xff000000|rgb : throw new InvalidDataException("Для цвета темы нужен формат #RRGGBB.");
        var result=new Dictionary<string,(string,FormColors)>();
        foreach(var entry in provider.EditorRegistrations.Where(c=>c.Kind==ExtensionKind.Theme))
        {
            var value=await provider.InvokeAsync(entry.Kind,entry.Id,"theme",JsonElement.Parse("{}"),token);
            var p=value.Deserialize<PaletteData>(JsonSerializerOptions.Web);
            if (p?.Id!=entry.Id || string.IsNullOrWhiteSpace(p.Title) || EditorTheme.BuiltInThemes.Any(t=>t.Id==p.Id))
                throw new InvalidDataException("Некорректная регистрация темы "+entry.Id);
            result.Add(p.Id,(p.Title,new(Parse(p.Background),Parse(p.Surface),Parse(p.Text),
                Parse(p.Muted),Parse(p.Muted),Parse(p.Surface),Parse(p.Accent))));
        }
        return result;
    }
    private readonly Dictionary<string,ExtensionPage> pluginTabs = [];
    private readonly Dictionary<string,string> extensionBlocks=[];
    private Document? lastGraph;
    private const string ExtensionIndex = "v2-index";

    private void Approve(string root, params ExtensionCatalog[] roles)
    {
        if (roles.All(role => !role.Requests.Any())) { foreach (var role in roles) role.Accept(new Dictionary<string,string>()); return; }
        ExtensionCatalog.AuthorizeAsync(roles, new(Path.Combine(ProfileRoot,"sdk-v2"),root),
            (request,_) => Task.FromResult(Dialog(new NoticeSheet(new("Расширение SDK v2",request.Description,
                NoticeIcon.Question,NoticeButtons.YesNo,"no"),Colors,extension:true) { NextFocus="no" },
                520,300)=="yes"),false).GetAwaiter().GetResult();
    }

    private void GrantGame(ProcessStartInfo start)
    {
        var roles = new[] { ExtensionRole.Player, ExtensionRole.Worker }.Select(role =>
            ExtensionCatalog.Inspect(Root,role,preferences.PluginSandboxMode,b=>ScriptProtection.Decode(b))).ToArray();
        Approve(Root,roles);
        start.Environment["KNE_EDITOR_EXTENSIONS"] = JsonSerializer.Serialize(roles.Select(c=>c.Ticket()));
    }

    private void ConnectExtensions(string root,UserSettings settings)
    {
        var catalog=ExtensionCatalog.Inspect(root,ExtensionRole.Editor,settings.PluginSandboxMode,
            b=>ScriptProtection.Decode(b),settings.ActiveApplicationPlugins);
        Approve(root,catalog);
        var next=catalog.Entries.IsEmpty ? null : Run("Подключение расширений",ct=>catalog.StartAsync(ct));
        // Stage only plain color values. A malformed theme must not retire
        // the current project or retain the rejected assembly.
        Dictionary<string,(string Title,FormColors Colors)> colors;
        try { colors=next==null ? [] : Run("Темы расширений",ct=>ReadThemes(next,ct)); }
        catch { next?.DisposeAsync().AsTask().GetAwaiter().GetResult(); throw; }
        StopExtensions();
        extensions=next;
        extensionPalettes=colors;
        ApplyPalette(settings.Theme);
        foreach (var item in catalog.Entries.SelectMany(e=>e.Contributions).Where(c=>c.Kind==ExtensionKind.Block))
            extensionBlocks.Add(item.Id,item.Title??item.Id);
        Panel.ExtensionsEnabled=next!=null;
    }

    private void StopExtensions()
    {
        var prior=extensions;
        extensions=null;
        Panel.ExtensionsEnabled=false;
        if (Panel.Extension!=null) Panel.ShowFiles();
        pluginTabs.Clear();
        extensionBlocks.Clear();
        extensionPalettes=[];
        ApplyPalette(preferences.Theme);
        lastGraph=null;
        prior?.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private void ShowExtension(ExtensionPage page)
    {
        session.Select(null);
        pluginTabs[page.Id]=page;
        Mount();
        Panel.ShowFiles();
        Panel.PresentExtension(page);
    }

    private void ExtensionCommand(string? action)
    {
        if (extensions is not {} provider) return;
        var token=session.ProjectCancellation;
        var target=lastGraph is {} doc && session.FindDocument(doc.Path)?.Document==doc ? doc : null;
        var entries=provider.EditorRegistrations.Where(c=>c.Kind!=ExtensionKind.Theme).ToArray();
        if (action==null)
        {
            var rows=new List<ExtensionRow>{new("target",target?.Title ?? "Откройте блок-схему","text")};
            rows.AddRange(entries.Select(c=>new ExtensionRow(c.Kind+"/"+c.Id,c.Title??c.Id,
                Enabled:target!=null || c.Kind==ExtensionKind.EditorTab)));
            ShowExtension(new(ExtensionIndex,"Расширения",rows.ToArray()));
            return;
        }
        Contribution item;
        if (Panel.Extension is { } tab && tab.Id!=ExtensionIndex)
        {
            item=entries.Single(c=>c.Kind==ExtensionKind.EditorTab && "v2-tab/"+c.Id==tab.Id);
            var values=tab.Fields.ToDictionary(p=>p.Key["extension/".Length..],p=>p.Value.Value);
            Run("Команда расширения",ct=>provider.InvokeAsync(item.Kind,item.Id,"invoke",
                JsonSerializer.SerializeToElement(new {itemId=action,values}),ct));
        }
        else item=entries.Single(c=>c.Kind+"/"+c.Id==action);
        if (item.Kind==ExtensionKind.EditorTab)
        {
            string key="v2-tab/"+item.Id,title=item.Title??item.Id;
            if (item.View==ViewMode.Lidara)
                ShowExtension(new(key,title,[],provider.ComponentAsync(item.Id,token).GetAwaiter().GetResult()));
            else
            {
                var fields=Run("Вкладка расширения",ct=>provider.DescribeAsync(item.Id,ct));
                ShowExtension(new(key,title,fields.Select(i=>new ExtensionRow(i.Id,i.Text,i.Kind switch
                {
                    ViewItemKind.Input=>"edit", ViewItemKind.Action=>"button", _=>"text"
                },i.Enabled)).ToArray()));
            }
            return;
        }
        if (target?.Graph is not {} graph) throw new InvalidOperationException("Откройте блок-схему.");
        var before=target.Source;
        var revision=session.SelectionRevision;
        var data=GraphDocument.Parse(before);
        var payload=item.Kind==ExtensionKind.Translation ? JsonSerializer.SerializeToElement(PluginDialogues.Read(data)) : JsonElement.Parse(before);
        var result=Run("Команда схемы",ct=>provider.InvokeAsync(item.Kind,item.Id,item.Kind switch
        {
            ExtensionKind.Translation=>"translate", ExtensionKind.Validator=>"validate", _=>"execute"
        },payload,ct));
        // A callback must never write to a reopened tab or a newer draft.
        if (token.IsCancellationRequested || extensions!=provider || session.SelectionRevision!=revision ||
            session.FindDocument(target.Path)?.Document!=target || target.Source!=before) throw new OperationCanceledException();
        if (item.Kind==ExtensionKind.Validator)
        {
            var findings=result.Deserialize<Diagnostic[]>(JsonSerializerOptions.Web) ?? throw new InvalidDataException();
            if (findings.Length>1000 || findings.Any(f=>f==null || string.IsNullOrWhiteSpace(f.Message) ||
                f.NodeId!=null && !data.Nodes.Any(n=>n.Id==f.NodeId))) throw new InvalidDataException("Некорректная диагностика.");
            Panel.Status=findings.Length==0?"Ошибок нет.":string.Join("\n",findings.Select(f=>f.Message));
        }
        else graph.ApplyExtension(item.Kind==ExtensionKind.Translation
            ? PluginDialogues.Apply(data,result.Deserialize<PluginDialogue[]>(JsonSerializerOptions.Web) ?? throw new InvalidDataException())
            : GraphDocument.Parse(result.GetRawText()));
    }

    private sealed record Diagnostic(string Message,string? NodeId);
}

internal sealed partial class GraphSession
{
    internal void ApplyExtension(GraphDocument next)
    {
        if (next.Nodes.Count>Capacity) throw new InvalidDataException("Схема превышает лимит блоков.");
        if (next.IsShader!=graph.IsShader || next.IsVisualLua!=graph.IsVisualLua)
            throw new InvalidDataException("Расширение изменило тип схемы.");
        Change(()=>{graph=next;Function=new(graph.FunctionName,singleLine:true);},reset:true);
    }
}
