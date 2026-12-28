// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Editor.UI;

// Paths are relative to one project object. The index receives the already
// validated ProjectTree order, including empty directories, without disk access.
internal sealed record BrowserItem(string Path,string Name,string Parent,string Kind,bool Folder,int Depth);
internal enum BrowserOrder { Default, Name, Path, Kind }
internal enum BrowserVerb { Open, Rename, Duplicate, Move, Delete, Navigate, Refresh }
internal readonly record struct BrowserRequest(object Project,long Generation,BrowserVerb Verb,string Path);
internal sealed record SceneCard(string Id,string Name,string File,int Line,bool Reachable,string[] Errors,double X,double Y);
internal sealed record SceneEdge(string From,string To,string Kind);
internal sealed record BrowserScenes(SceneCard[] Nodes,SceneEdge[] Edges,int Dynamic);

internal sealed class BrowserModel
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly HashSet<string> expanded = new(Paths);
    private Dictionary<string,BrowserItem> items = new(Paths);
    private BrowserItem[] all = [], matches = [];
    internal object Project { get; private set; } = null!;
    internal long Generation { get; private set; }
    internal string RootPath { get; private set; } = "";
    internal string Folder { get; private set; } = "";
    internal string Selected { get; private set; } = "";
    internal string Query { get; private set; } = "";
    internal int LongestName { get; private set; }
    internal int Count { get; private set; }
    internal BrowserItem[] Tree { get; private set; } = [];
    internal BrowserItem[] Files { get; private set; } = [];
    internal BrowserOrder Sort { get; private set; }
    internal bool Descending { get; private set; }
    internal bool Table { get; set; }
    internal bool Expanded(string path) => expanded.Contains(path);
    internal BrowserRequest Request(BrowserVerb verb,string path) => new(Project,Generation,verb,path);
    internal bool Current(BrowserRequest request) =>
        ReferenceEquals(Project,request.Project) && request.Generation == Generation;
    internal BrowserItem? Get(string path) => items.GetValueOrDefault(path);

    internal void Bind(object project,string root,BrowserItem[] snapshot)
    {
        if (!ReferenceEquals(Project,project))
        {
            Folder = Selected = Query = "";
            expanded.Clear();
        }
        Project = project;
        RootPath = root;
        all = snapshot;
        Count = all.Count(f => !f.Folder);
        items = all.ToDictionary(e => e.Path,Paths);
        expanded.RemoveWhere(path => Get(path)?.Folder != true);
        if (!items.ContainsKey(Selected)) Selected = "";
        while (Folder.Length > 0 && Get(Folder)?.Folder != true)
            Folder = Path.GetDirectoryName(Folder) ?? "";
        Filter(Query);
    }

    internal void Filter(string text)
    {
        Query = text.Trim().Replace('/',Path.DirectorySeparatorChar);
        if (Query.Length == 0) matches = all;
        else
        {
            // Children follow parents. Walk backwards once so a hit makes
            // every ancestor visible, including folders not matching by name.
            var found = new HashSet<string>(Paths);
            for (int i=all.Length-1;i>=0;i--)
            {
                var item = all[i];
                if (!found.Contains(item.Path) && !item.Path.Contains(Query,StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(item.Path);
                found.Add(item.Parent);
            }
            matches = all.Where(item => found.Contains(item.Path)).ToArray();
        }
        UpdateTree();
        UpdateFiles();
    }

    private void UpdateTree()
    {
        List<BrowserItem> result = [];
        int hidden = int.MaxValue;
        foreach (var item in matches)
        {
            if (item.Depth > hidden) continue;
            result.Add(item);
            hidden = item.Folder && !Expanded(item.Path) ? item.Depth : int.MaxValue;
        }
        Tree = result.ToArray();
    }

    private void UpdateFiles()
    {
        // Scrolling only slices this projection. No file enumeration or
        // sorting takes place on a wheel event or a hover.
        Generation++;
        var entries = matches.Where(f => Paths.Equals(f.Parent,Folder));
        if (Sort != BrowserOrder.Default)
        {
            string Key(BrowserItem f) => Sort switch
            {
                BrowserOrder.Kind => f.Kind, BrowserOrder.Path => f.Path, _ => f.Name
            };
            entries = Descending ? entries.OrderByDescending(Key,Paths) : entries.OrderBy(Key,Paths);
        }
        Files = entries.ToArray();
        LongestName = Files.Length == 0 ? 0 : Files.Max(f => f.Name.Length);
    }

    internal void Order(BrowserOrder column)
    {
        Descending = column == Sort && !Descending;
        Sort = column;
        UpdateFiles();
    }

    internal void Toggle(string path)
    {
        if (Get(path)?.Folder != true) return;
        if (!expanded.Remove(path)) expanded.Add(path);
        UpdateTree();
    }

    internal void Select(string path)
    {
        if (Get(path) is {} item) Selected = item.Path;
    }

    internal void Navigate(string folder,string? selected=null)
    {
        if (folder != "" && Get(folder)?.Folder != true) return;
        Folder = folder;
        Selected = selected != null && Get(selected) is {} entry && Paths.Equals(entry.Parent,folder)
            ? entry.Path : folder;
        for (string parent = folder; parent != ""; parent = items[parent].Parent)
            expanded.Add(parent);
        UpdateTree();
        UpdateFiles();
    }

    internal void Back()
    {
        if (Get(Folder) is {} directory) Navigate(directory.Parent,Folder);
    }
}
