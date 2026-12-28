// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_HOST
using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using KNE.Plugins.Sdk;

namespace KNE;

// Supplied by the experimental shell, never read from a project or inferred
// from declarations. A grant cannot follow a copied manifest to another path.
internal sealed record EditorExtensionGrant(string Manifest, string Id, ImmutableHashSet<ExtensionPermission> Rights);

internal sealed class EditorExtensionProfile
{
    private readonly string root;
    private readonly Dictionary<string,string> paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,ImmutableHashSet<ExtensionPermission>> grants = new(StringComparer.Ordinal);
    private readonly List<string> globals = [];

    internal EditorExtensionProfile(string project, params EditorExtensionGrant[] entries)
    {
        root = PathSafety.NormalizeDirectory(project);
        string folder = Path.Combine(root, "plugins");
        foreach (var item in entries)
        {
            if (!Path.IsPathFullyQualified(item.Manifest) ||
                !item.Manifest.EndsWith(".kneplugin.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Укажите полный путь манифеста SDK v2.");
            string file = Path.GetFullPath(item.Manifest);
            paths.Add(file, item.Id);
            grants.Add(item.Id, item.Rights);
            if (!string.Equals(Path.GetDirectoryName(file), folder, StringComparison.OrdinalIgnoreCase))
                globals.Add(file);
        }
    }

    internal bool Matches(string path) => string.Equals(root, PathSafety.NormalizeDirectory(path), StringComparison.OrdinalIgnoreCase);

    internal Task<ExtensionSession> OpenAsync(PluginHost host, CancellationToken token)
    {
        if (!Matches(host.Api.ProjectDirectory) || !host.Api.IsEditor) throw new InvalidOperationException();
        return host.OpenV2Async(globals, (path, _, id) => paths.GetValueOrDefault(path) == id ? grants[id] : [],
            token: token, selected: paths);
    }
}

public partial class MainWindow
{
    internal EditorExtensionProfile? ExtensionProfile { get; set; }
    private WeakReference<ScriptDocument>? lastExtensionGraph;

    private ExtensionSession? boundEditorSession;

    internal PluginHost CreateExtensionHost() => windows.Plugins(Session.Project!.Path, this, settings);

    internal async Task BindExtensionThemesAsync(PluginHost host, ExtensionSession session, CancellationToken token)
    {
        foreach (var registration in session.EditorRegistrations.Where(c => c.Kind == ExtensionKind.Theme))
        {
            var data = await session.InvokeAsync(ExtensionKind.Theme, registration.Id, "theme", JsonElement.Parse("{}"), token);
            token.ThrowIfCancellationRequested();
            var palette = data.Deserialize<PluginPalette>(JsonSerializerOptions.Web);
            if (palette?.Id != registration.Id || string.IsNullOrWhiteSpace(palette.Title))
                throw new InvalidDataException("Палитра не соответствует регистрации.");
            host.Api.RegisterPalette(palette);
        }
        // Publish only validated data to the existing settings picker. The
        // plugin never receives PluginApi or a reference to the WPF window.
        token.ThrowIfCancellationRequested();
        boundEditorSession = session;
        if (host.Api.Palettes.Count == 0) return;
        PluginCatalog.Current = host.Api;
        RefreshThemeChoices();
    }

    internal void UnbindExtensionThemes(PluginHost host)
    {
        boundEditorSession = null;
        if (PluginCatalog.Current != host.Api) return;
        PluginCatalog.Current = null;
        if (!closed) RefreshThemeChoices();
    }

    internal ScriptEditor? ExtensionTarget
    {
        get
        {
            if (lastExtensionGraph == null || !lastExtensionGraph.TryGetTarget(out var doc) || doc.Graph == null ||
                Session.FindDocument(doc.FilePath) is not { } tab || tab.Document != doc ||
                !tabViews.TryGetValue(tab, out var view) || view.Tag is not ScriptEditor editor ||
                editor.Document != doc) return null;
            return editor;
        }
    }

    // SDL is showing the browser, so the active WPF tab can be null. Pin the
    // last graph by object identity and both history and selection generations.
    internal async Task<PluginDiagnostic[]> ExecuteExtensionAsync(ExtensionSession session, ExtensionKind kind,
        string id, CancellationToken cancellation)
    {
        Dispatcher.VerifyAccess();
        if (session != boundEditorSession) throw new OperationCanceledException("Сеанс расширений заменён.");
        if (kind is not (ExtensionKind.EditorCommand or ExtensionKind.Translation or ExtensionKind.Validator))
            throw new InvalidOperationException("Регистрация не принимает граф.");
        var editor = ExtensionTarget ?? throw new InvalidOperationException("Откройте блок-схему.");
        var doc = editor.Document!;
        var tab = Session.FindDocument(doc.FilePath)!;
        var project = Session.Project;
        var graph = editor.GetPluginGraph()!;
        string before = graph.Serialize();
        long selection = Session.SelectionRevision, revision = doc.History.Revision;
        long saved = doc.SavedRevision, inspector = editor.InspectorRevision;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(
            Session.ProjectCancellation, tab.Cancellation, cancellation);
        var payload = kind == ExtensionKind.Translation
            ? JsonSerializer.SerializeToElement(PluginDialogues.Read(graph)) : JsonElement.Parse(before);
        var result = await session.InvokeAsync(kind, id, kind switch
        {
            ExtensionKind.Validator => "validate", ExtensionKind.Translation => "translate", _ => "execute"
        }, payload, request.Token);
        request.Token.ThrowIfCancellationRequested();
        Dispatcher.VerifyAccess();
        if (closed || session != boundEditorSession || Session.Project != project || Session.SelectionRevision != selection ||
            ExtensionTarget != editor || editor.Document != doc || doc.History.Revision != revision ||
            doc.SavedRevision != saved || editor.InspectorRevision != inspector || doc.Graph?.Serialize() != before)
            throw new OperationCanceledException("Схема изменилась во время выполнения команды.");

        if (kind == ExtensionKind.Validator)
        {
            var issues = result.Deserialize<PluginDiagnostic[]>(JsonSerializerOptions.Web) ?? throw new InvalidDataException("Нет списка проверок.");
            var ids = graph.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
            if (issues.Length > 1000 || issues.Any(issue => issue == null || string.IsNullOrWhiteSpace(issue.Message)
                || issue.NodeId != null && !ids.Contains(issue.NodeId)))
                throw new InvalidDataException("Некорректная диагностика расширения.");
            return issues;
        }
        var changed = kind == ExtensionKind.Translation
            ? PluginDialogues.Apply(graph, result.Deserialize<PluginDialogue[]>(JsonSerializerOptions.Web) ?? throw new InvalidDataException("Нет перевода."))
            : VisualScript.Parse(result.GetRawText());
        // The normal commit path enforces the document kind and block limit,
        // records precisely one undo point and redraws the existing editor.
        if (changed.Serialize() != before) editor.ReplacePluginGraph(changed);
        return [];
    }
}
#endif
