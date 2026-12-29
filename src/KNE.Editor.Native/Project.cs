// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE.Editor.UI;
using KNE.Editing;

namespace KNE;

internal sealed record Project(string Root,string Name,BrowserItem[] Items)
{
    internal static Project Read(string path)
    {
        string root=PathSafety.NormalizeDirectory(path);
        PathSafety.RejectLinks(root);
        var config=PathSafety.ResolveRelative(root,"project.json");
        using var stream=File.OpenRead(config);
        if (stream.Length>8*1024*1024) throw new InvalidDataException("Слишком большой project.json.");
        var metadata=JsonSerializer.Deserialize<ProjectConfiguration>(stream,ProjectConfiguration.JsonOptions)
            ?? throw new InvalidDataException("Пустой project.json.");
        if (metadata.EngineFormatVersion>2) throw new InvalidDataException("Проект создан в более новой версии KNE.");
        var files=new List<ProjectFile>();
        var directories=new List<string>();
        // Skip links before recursion. A project directory must never cause the
        // file tree to enumerate another volume or a junction back to itself.
        var pending=new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var folder))
        {
            foreach(var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes&FileAttributes.ReparsePoint)!=0) continue;
                if (folder==root && entry.Name.ToLowerInvariant() is "saves" or ".kne-backups" or ".kne-vlua-layout") continue;
                if (entry is DirectoryInfo)
                {
                    directories.Add(entry.FullName);
                    pending.Push(entry.FullName);
                }
                else files.Add(new(){FilePath=entry.FullName});
            }
        }
        var items=new List<BrowserItem>();
        void Walk(IEnumerable<ProjectTreeNode> nodes,string parent,int depth)
        {
            foreach(var node in nodes)
            {
                items.Add(new(node.RelativePath,node.Name,parent,node.File?.FileType??"Папка",node.File==null,depth));
                if (node.File==null) Walk(node.Children,node.RelativePath,depth+1);
            }
        }
        Walk(ProjectTree.Build(root,files,directories:directories),"",0);
        return new(root,metadata.DisplayName(Path.GetFileName(root)),items.ToArray());
    }
}

internal sealed class Document : IDisposable
{
    private const int Limit=8*1024*1024;
    private const string SizeError="Документ больше 8 МиБ.";
    internal required ProjectDocumentFile File { get; init; }
    internal required string Path { get; init; }
    internal required CodeView View { get; init; }
    internal string Title=>System.IO.Path.GetFileName(Path);
    internal GraphSession? Graph { get; init; }
    internal string Source=>Graph?.PropertyError is {} error
        ? throw new InvalidDataException(Title+" · "+error) : Graph?.Source ?? View.Buffer.Text;
    public void Dispose()=>Graph?.Dispose();
    internal bool Dirty=>Graph?.PropertyError!=null || Source!=File.Saved.Content;
    internal CodeTab Tab=>new(Path,Title,View,!Path.EndsWith(".krl",StringComparison.OrdinalIgnoreCase) && Graph?.Script!=true,Graph==null,Graph,ScriptPaths.IsLuaPath(Path),true);

    internal static async Task<Document> Read(BrowserPanel panel,Project project,string path,CancellationToken token,EditorPreferences preferences)
    {
        var full=PathSafety.ResolveRelative(project.Root,path);
        var source=await ProjectDocumentFile.ReadSourceAsync(full,Limit,SizeError,token);
        var graph=ScriptPaths.IsGraphPath(path) ? new GraphSession(panel,path,source.Text,preferences,project.Root) : null;
        return new()
        {
            Path=path,Graph=graph,View=new(new CodeBuffer(graph==null ? source.Text : "")),
            File=new(project.Root,full,graph?.Source??source.Text,source.Fingerprint,Limit,SizeError,
                $"Файл «{path}» изменён на диске. Сохранение отменено.",source.Encoding)
        };
    }

    internal Task Save(CancellationToken token)=>Dirty ? File.SaveAsync(Source,token) : Task.CompletedTask;
}
