// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using SkiaSharp;

namespace KNE;

internal sealed partial class GraphSession
{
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
    private void BrowseResource(string id)
    {
        if (session.ActiveDocument is not {Graph:{} graph} document || graph.ResourceTarget(id) is not {} node) return;
        bool texture=node.Kind is ScriptNodeKind.ConfigureButton or ScriptNodeKind.ConfigureDialogue;
        string root=Root;
        var title=texture?"Загрузить текстуру":node.Kind==ScriptNodeKind.CallVisualLua?
            "Выберите модуль Visual Lua":"Выберите ресурс внутри проекта";
        var sheet=new ResourceSheet(title,root,texture?Directory.GetLogicalDrives():[],Colors){Loading=true};
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(session.ProjectCancellation);
        var token=lifetime.Token;
        Task<ResourceSelection>? reading=Read(root,root,false);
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
        string relative;
        if (texture)
        {
            relative=Run("Загрузка текстуры…",ct=>ProjectScriptFiles.ImportTextureAsync(root,selected,ct));
            if (session.ActiveDocument!=document || graph.ResourceTarget(id)!=node) return;
        }
        else relative=Path.GetRelativePath(root,PathSafety.EnsureInside(root,selected)).Replace('\\','/');
        graph.ApplyResource(node,relative);
        if (texture && !string.Equals(selected,Path.GetFullPath(relative,root),StringComparison.OrdinalIgnoreCase))
            RefreshFiles();

        Task<ResourceSelection> Read(string current,string request,bool allowFile)=>
            Task.Run(()=>ResourceSelection.Read(root,current,request,texture,allowFile,token),token);
    }
}

internal sealed record ResourceSelection(string FullPath,ResourceListing? Listing)
{
    internal static ResourceSelection Read(string root,string current,string request,bool texture,bool allowFile,CancellationToken token)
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
