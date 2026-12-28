// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using Microsoft.Win32;
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    internal Func<string,string?>? ImportSource { get; init; }
    internal Func<string,string?>? ImportFolder { get; init; }

    private async Task<(string Path,bool Script)?> ImportAsync(ProjectInfo project,CancellationToken token)
    {
        var formats=ProjectFormatCatalog.ImportGroups.SelectMany(group=>group).ToArray();
        var tiles=formats.Select(f=>new FileTile(f.Title,f.Extension,f.Symbol,
            Convert.ToUInt32("ff"+f.Color[1..],16),f.IsDirectory,f.IsPlaceholder)).ToArray();
        var picker=new ImportPicker(tiles,CreationColors){NextFocus="format/0"};
        var selected=await TransferAsync(picker,648,438,648,438,"import",async (key,parent)=>
        {
            if(!formats[int.Parse(key[7..])].IsPlaceholder) return true;
            var notice=new CreationPrompt("KNE","KNE ещё на стадии разработки.",null,CreationColors){NextFocus="ok"};
            await PageAsync(notice,420,100,420,100,key,parent);
            return false;
        });
        if(selected=="cancel") return null;
        token.ThrowIfCancellationRequested();
        var format=formats[int.Parse(selected[7..])];
        bool adapt=format.Extension is ".docx" or ".rpy";
        string? path;
        if(ImportSource!=null) path=ImportSource(format.Extension);
        else if(format.IsDirectory)
        {
            var folder=new OpenFolderDialog { Title="Выберите папку для импорта" };
            path=folder.ShowDialog()==true ? folder.FolderName : null;
        }
        else
        {
            var file=new OpenFileDialog { Title=adapt?"Экспериментальный импорт "+format.Extension:"Выберите файл для импорта",Filter=format.Filter };
            path=file.ShowDialog()==true ? file.FileName : null;
        }
        if(path==null) return null;
        var game=PathSafety.ResolveRelative(project.Path,"game");
        string extension=format.IsDirectory?"":Path.GetExtension(path);
        if(!format.Accepts(extension)) throw new InvalidDataException("Выберите файл для импорта через плитку «"+format.Title+"».");
        if(!adapt)
        {
            var name=format.IsDirectory?Path.GetFileName(PathSafety.NormalizeDirectory(path)):Path.GetFileNameWithoutExtension(path);
            var target=await DestinationAsync(game,game,name==""?"Папка":name,extension,null,token);
            if(target==null) return null;
            if(format.IsDirectory) await ProjectDirectories.CopyAsync(project.Path,path,target,token);
            else await ProjectImport.CopyFileAsync(project.Path,path,target,token);
            return (target,false);
        }

        workspace.OperationStatus.Text="Преобразование сценария…";
        var conversion=await ScriptImportConverter.FromPathAsync(path,"import_"+Guid.NewGuid().ToString("N")[..8],token);
        token.ThrowIfCancellationRequested();
        string warnings=conversion.Warnings.Count==0?"Дополнительных замечаний нет. Проверьте адаптацию перед запуском.":
            string.Join(Environment.NewLine,conversion.Warnings.Select(w=>(w.Line>0?"Строка "+w.Line+": ":"")+w.Message));
        var review=new ScriptReviewSheet(Path.GetFileName(path),conversion.Original,conversion.Code,warnings,CreationColors){NextFocus="code"};
        string? published=null;
        // Keep the original editor alive across folder cancellation, conflicts
        // and write failures. Never reopen or overwrite an existing destination.
        await TransferAsync(review,1250,800,800,500,"import",async (_,parent)=>
        {
            var target=await DestinationAsync(game,Path.Combine(game,"scenes"),Path.GetFileNameWithoutExtension(path),".krl",parent,token);
            if(target==null) return false;
            await ProjectImport.WriteScriptAsync(project.Path,target,review.Code.Text,token);
            published=target;
            return true;
        });
        return published==null?null:(published,true);
    }

    private async Task<string?> DestinationAsync(string root,string initial,string suggested,string extension,
        BrowserHost? parent,CancellationToken token)
    {
        var prompt=new CreationPrompt("Имя",extension==""?"Введите имя:":$"Введите имя. Формат {extension} выбран.",
            suggested,CreationColors){NextFocus="name"};
        while(await PageAsync(prompt,420,148,420,148,parent==null?"import":"save",parent)=="ok")
        {
            token.ThrowIfCancellationRequested();
            string name;
            try { name=ProjectFormatCatalog.CompleteFileName(prompt.Input!.Text,extension); }
            catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                await NoticeAsync(new("Ошибка",e.Message,NoticeIcon.Error),"save",parent);
                prompt.NextFocus="name";
                continue;
            }
            string? path;
            if(ImportFolder!=null) path=ImportFolder(initial);
            else
            {
                var choose=new OpenFolderDialog { Title="Выберите папку назначения",
                    InitialDirectory=Directory.Exists(initial)?initial:root };
                path=choose.ShowDialog()==true?choose.FolderName:null;
            }
            if(path==null) return null;
            token.ThrowIfCancellationRequested();
            path=PathSafety.NormalizeDirectory(path);
            if(!path.Equals(PathSafety.NormalizeDirectory(root),StringComparison.OrdinalIgnoreCase))
                path=PathSafety.EnsureInside(root,path);
            PathSafety.RejectLinks(path);
            return PathSafety.EnsureInside(root,Path.Combine(path,name));
        }
        return null;
    }
}
#endif
