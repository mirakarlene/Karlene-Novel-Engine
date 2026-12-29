// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Diagnostics;
using KNE.Editor.UI;
using SkiaSharp;

namespace KNE;

internal sealed partial class GraphSession
{
    public bool OpenNested(string id)
    {
        if (Selected is not {} node || node.Id!=id ||
            node.Kind is not (ScriptNodeKind.Subsystem or ScriptNodeKind.ShaderContainer or ScriptNodeKind.CallVisualLua)) return false;
        panel.Command?.Invoke("graph.nested",id);
        return true;
    }

    internal GraphNode? ResourceTarget(string id)=>Selected is {} node && node.Id==id &&
        (properties.Commands.ContainsKey("browseResource") || properties.Commands.ContainsKey("browseTexture"))?node:null;

    internal void ApplyResource(GraphNode target,string path)
    {
        if (ResourceTarget(target.Id)!=target) return;
        // Reuse the text field's binding, draft validation and graph history.
        // Selection should be undone in one step even after manual typing.
        Edit(properties.Edits.ContainsKey("uiTexture")?"uiTexture":"path",path);
    }
}

internal sealed partial class Workspace
{
    private void BrowseResource(string id,string command)
    {
        if (session.ActiveDocument is not {Graph:{} graph} document || graph.ResourceTarget(id) is not {} node) return;
        bool texture=node.Kind is ScriptNodeKind.ConfigureButton or ScriptNodeKind.ConfigureDialogue;
        string root=Root;
        bool script=command=="graph.script" && node.Kind==ScriptNodeKind.Script;
        bool shader=node.Kind==ScriptNodeKind.ShaderContainer;
        bool nested=node.Kind==ScriptNodeKind.Subsystem || shader;
        bool module=node.Kind==ScriptNodeKind.CallVisualLua;
        if ((command=="graph.nested" || script) && !string.IsNullOrWhiteSpace(node.Path))
        {
            string path=PathSafety.ResolveRelative(root,node.Path);
            if (module) Open(ResourceSelection.ModulePath(node.Path));
            else if (script) OpenScript(document,graph,node,path);
            else if (nested) OpenContainer(document,graph,node,path);
            return;
        }
        var title=script?"Создать или открыть скрипт проекта":shader?"Создать или открыть контейнер шейдера":
            nested?"Создать или открыть подсистему":texture?"Загрузить текстуру":module?
            "Выберите модуль Visual Lua":"Выберите ресурс внутри проекта";
        string initial=shader?ProjectShaderPaths.Directory(root):root;
        if (script)
        {
            initial=PathSafety.ResolveRelative(root,"game/scripts");
            Directory.CreateDirectory(initial);
        }
        var sheet=new ResourceSheet(title,root,texture?Directory.GetLogicalDrives():[],Colors)
        {
            Loading=true,SuggestedName=script?"script-"+node.Id[..Math.Min(8,node.Id.Length)]+".lua":
                shader?"subsystem.kneshader":nested?"subsystem.knegraph":""
        };
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(session.ProjectCancellation);
        var token=lifetime.Token;
        Task<ResourceSelection>? reading=Read(root,initial,false);
        string retryFocus="location";
        string? selected=null;

        // Only a completed snapshot reaches the UI thread. Closing the window
        // during enumeration cannot import a texture or change a graph.
        try
        {
            Dialog(sheet,820,540,640,420,(action,_)=>
            {
                if (action=="ready")
                {
                    var completed=reading!;
                    reading=null;
                    sheet.Loading=false;
                    // A failed read leaves the typed path in place for correction.
                    // On success Present replaces this focus with the first row.
                    sheet.NextFocus=retryFocus;
                    var result=completed.GetAwaiter().GetResult();
                    if (result.Listing is {} listing) sheet.Present(listing);
                    else { selected=result.FullPath; return true; }
                }
                else if (reading==null)
                {
                    retryFocus=action=="open"?"name":"location";
                    reading=Read(sheet.Listing.Directory,sheet.Requested,action=="open");
                    sheet.Loading=true;
                }
                return false;
            },response:()=>reading?.IsCompleted==true?"ready":null);
        }
        finally { lifetime.Cancel(); }

        if (selected==null || session.ActiveDocument!=document || graph.ResourceTarget(id)!=node) return;
        if (script) { OpenScript(document,graph,node,selected); return; }
        if (nested) { OpenContainer(document,graph,node,selected); return; }
        string relative;
        if (texture)
        {
            relative=Run("Загрузка текстуры…",ct=>ProjectScriptFiles.ImportTextureAsync(root,selected,ct));
            if (session.ActiveDocument!=document || graph.ResourceTarget(id)!=node) return;
        }
        else relative=Path.GetRelativePath(root,PathSafety.EnsureInside(root,selected)).Replace('\\','/');
        if (module && command=="graph.nested") Open(relative);
        graph.ApplyResource(node,relative);
        if (texture && !string.Equals(selected,Path.GetFullPath(relative,root),StringComparison.OrdinalIgnoreCase))
            RefreshFiles();

        Task<ResourceSelection> Read(string current,string request,bool allowFile)=>
            Task.Run(()=>ResourceSelection.Read(root,current,request,texture,allowFile,token,script||nested||module?node.Kind:null),token);
    }

    private void OpenScript(Document document,GraphSession graph,GraphNode node,string path)
    {
        string root=Root;
        var relative=Run("Открытие скрипта…",token=>ProjectScriptFiles.EnsureAsync(root,path,token));
        if (session.ActiveDocument!=document || graph.ResourceTarget(node.Id)!=node) return;
        graph.ApplyResource(node,relative);
        if (graph.PropertyError is {} error) throw new InvalidDataException(error);
        SaveDocuments([document]);
        RefreshFiles();
        Process.Start(EditorLauncher.CreateStartInfo(preferences.EditorPath,PathSafety.ResolveRelative(root,relative)))?.Dispose();
        Panel.Status="Скрипт открыт во внешнем редакторе: "+relative;
    }

    private void OpenContainer(Document document,GraphSession graph,GraphNode node,string path)
    {
        var root=Root;
        bool shader=node.Kind==ScriptNodeKind.ShaderContainer;
        path=ResourceSelection.ContainerPath(root,path,shader);
        var relative=Path.GetRelativePath(root,path).Replace('\\','/');
        if (!File.Exists(path))
        {
            var project=Current();
            var content=Run(shader?"Создание шейдера…":"Создание подсистемы…",async token=>
            {
                var source=await ProjectCreator.NewGraphAsync(root,path,token);
                if (shader) return source;
                var scene=GraphDocument.Parse(source);
                foreach (var end in scene.Nodes.Where(n=>n.Kind==ScriptNodeKind.End))
                    end.EndAction=ScriptEndAction.Return;
                return scene.Serialize();
            });
            if (session.ActiveDocument!=document || graph.ResourceTarget(node.Id)!=node) return;
            Directory.CreateDirectory(Path.GetDirectoryName(PathSafety.EnsureInside(root,path))!);
            // CreateNew protects an existing graph even when it appeared
            // while we were looking up available scene function names.
            new ProjectFiles(project).Create(path,content);
            RefreshFiles(path);
        }
        // Open validates the graph and reuses an existing unsaved tab. Only
        // bind the caller after success, without reloading the parent graph.
        Open(relative);
        graph.ApplyResource(node,relative);
    }
}

internal sealed record ResourceSelection(string FullPath,ResourceListing? Listing)
{
    internal static string ModulePath(string path)=>ScriptPaths.IsVisualLuaPath(path)?path:
        throw new InvalidDataException("Для модуля Visual Lua нужен файл .vlua.");

    internal static string ContainerPath(string root,string path,bool shader)
    {
        if (shader)
        {
            if (Path.HasExtension(path) && !ScriptPaths.IsShaderPath(path))
                throw new InvalidDataException("Для шейдера нужен файл .kneshader.");
            PathSafety.ValidateFileName(Path.GetFileName(path));
            return File.Exists(path) && ScriptPaths.IsShaderPath(path)?PathSafety.EnsureInside(root,path):
                PathSafety.EnsureInside(root,ProjectShaderPaths.NewFile(root,path,true));
        }
        if (!Path.HasExtension(path)) path+=".knegraph";
        if (!ScriptPaths.IsVisualPath(path)) throw new InvalidDataException("Для подсистемы нужен файл .knegraph.");
        PathSafety.ValidateFileName(Path.GetFileName(path));
        return PathSafety.EnsureInside(root,path);
    }

    internal static ResourceSelection Read(string root,string current,string request,bool texture,bool allowFile,CancellationToken token,ScriptNodeKind? kind)
    {
        token.ThrowIfCancellationRequested();
        // Validate even manually entered paths before reading the destination.
        // EnsureInside intentionally excludes the root itself, which is a
        // legitimate directory to browse but never a valid file selection.
        var path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.Trim(),current));
        bool atRoot=string.Equals(root,path,StringComparison.OrdinalIgnoreCase);
        if (!texture && !atRoot) PathSafety.EnsureInside(root,path);
        else PathSafety.RejectLinks(path);
        if (!Directory.Exists(path))
        {
            if (allowFile && kind is ScriptNodeKind.Subsystem or ScriptNodeKind.ShaderContainer)
                return new(ContainerPath(root,path,kind==ScriptNodeKind.ShaderContainer),null);
            if (allowFile && kind==ScriptNodeKind.Script)
            {
                if (!Path.HasExtension(path)) path+=".lua";
                if (Path.GetExtension(path).ToLowerInvariant() is not (".lua" or ".krl" or ".cs"))
                    throw new InvalidDataException("Скрипт должен иметь расширение .lua, .krl или .cs.");
                PathSafety.ValidateFileName(Path.GetFileName(path));
                return new(PathSafety.EnsureInside(PathSafety.ResolveRelative(root,"game"),path),null);
            }
            if (kind==ScriptNodeKind.CallVisualLua) ModulePath(path);
            if (!allowFile || !File.Exists(path)) throw new IOException("Файл или папка не найдены.");
            if (texture) CheckTexture(path);
            return new(path,null);
        }
        var entries=new List<ResourceItem>();
        foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            entries.Add(new(item.Name,item is DirectoryInfo));
        }
        string? parent=atRoot && !texture?null:Directory.GetParent(path)?.FullName;
        var sorted=entries.OrderByDescending(e=>e.Folder).ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        return new(path,new(path,parent,sorted));
    }

    private static void CheckTexture(string file)
    {
        string extension=Path.GetExtension(file).ToLowerInvariant();
        if (!ResourcePaths.IsImageExtension(extension))
            throw new InvalidDataException("Для текстуры нужен файл PNG, JPG, JPEG, BMP или GIF.");
        // Read the encoded header before publishing anything under game/ui.
        using var codec=SKCodec.Create(file);
        if (codec==null || codec.EncodedFormat!= (extension switch
        {
            ".png"=>SKEncodedImageFormat.Png,".bmp"=>SKEncodedImageFormat.Bmp,
            ".gif"=>SKEncodedImageFormat.Gif,_=>SKEncodedImageFormat.Jpeg
        })) throw new InvalidDataException("Формат изображения не соответствует расширению файла.");
    }
}
