// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Text;
using KNE.Editor.UI;

namespace KNE;

internal sealed partial class Workspace
{
    // Use the system picker on the SDL STA. OFN_NOCHANGEDIR keeps relative
    // paths stable for workers started after the dialog closes.
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private sealed class FilePicker
    {
        public int Size=Marshal.SizeOf<FilePicker>();
        public nint Owner,Instance;
        public string Filter="";
        public nint Custom;
        public int CustomMax,Index=1;
        public nint File;
        public int Max=32768;
        public nint Caption;
        public int CaptionMax;
        public string? Initial,Title;
        public int Flags=0x80000|0x800|8|4;
        public ushort Offset,Extension;
        public string? DefaultExtension;
        public nint Data,Hook,Template,Reserved;
        public int Reserved2,Extended;
    }

    [DllImport("comdlg32.dll",CharSet=CharSet.Unicode)]
    private static extern bool GetOpenFileNameW([In,Out]FilePicker dialog);
    [DllImport("comdlg32.dll",CharSet=CharSet.Unicode)]
    private static extern bool GetSaveFileNameW([In,Out]FilePicker dialog);
    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();

    private string? PickFile(nint owner,string title,string filter,string? suggested=null)
    {
        var dialog=new FilePicker{Owner=owner,Title=title,Initial=session.Project?.Root,Filter=filter.Replace('|','\0')+"\0\0"};
        dialog.Flags|=suggested==null ? 0x1000 : 2;
        dialog.DefaultExtension=suggested==null ? null : Path.GetExtension(suggested).TrimStart('.');
        if (suggested?.Length>=dialog.Max) throw new PathTooLongException();
        dialog.File=Marshal.AllocHGlobal(dialog.Max*2);
        try
        {
            var initial=(suggested??"")+'\0';
            Marshal.Copy(initial.ToCharArray(),0,dialog.File,initial.Length);
            if (suggested==null ? GetOpenFileNameW(dialog) : GetSaveFileNameW(dialog))
                return Marshal.PtrToStringUni(dialog.File);
            int error=CommDlgExtendedError();
            if (error!=0) throw new IOException($"Не удалось выбрать файл ({error:X}).");
            return null;
        }
        finally { Marshal.FreeHGlobal(dialog.File); }
    }

    private void Translate()
    {
        var project=Current();
        var sources=Sources();
        var session=new TranslationSession(project,this.session.ProjectCancellation);
        Run("Подготовка переводов…",async token=>
        {
            await session.LoadAsync(sources);
            token.ThrowIfCancellationRequested();
            return true;
        });
        FileTile[] formats=[
            new("TXT",".txt","≡",0xff53647b),new("Markdown",".md","M↓",0xff7166b5),
            new("JSON",".json","{}",0xff916219),new("PDF",".pdf","P",0xffae483f),new("Word",".docx","W",0xff2856ad)];
        var sheet=new TranslationSheet(ProjectTranslations.LanguageLabel(session.Original),session.Languages,formats,Colors)
        {
            NextFocus="language",Edit=(i,value)=>session.Rows[i].Draft.Text=value
        };
        void Refresh(bool reset) => sheet.Present(session.Language,ProjectTranslations.LanguageLabel(session.Language),
            session.Rows.Select((r,i)=>new TranslationLine(r.QuotedSource,r.Location,r.Heading,r.Entry.Key,
                new("row/"+i,r.Location,r.Draft.Text,Multiline:true))).ToArray(),reset);
        Refresh(true);
        sheet.Status=session.Status;
        Dialog(sheet,1020,720,760,510,(key,child)=>
        {
            sheet.Error="";
            switch(key)
            {
                case "select":
                    session.SelectLanguage(sheet.Language.Text);
                    Refresh(true);
                    break;
                case "save":
                    session.SaveAsync().GetAwaiter().GetResult();
                    break;
                case "import":
                    if (PickFile(child.Handle,"Импорт перевода","Переводы (*.json;*.docx)|*.json;*.docx") is not {} path) return false;
                    session.ImportAsync(path).GetAwaiter().GetResult();
                    Refresh(false);
                    break;
                default:
                    bool translate=key.StartsWith("target/");
                    var format=formats[int.Parse(key.Split('/')[1])];
                    var file="texts-"+(translate?session.Language:session.Original)+format.Extension;
                    if (PickFile(child.Handle,"Экспорт перевода",format.Title+"|*"+format.Extension,file) is {} output)
                        session.ExportAsync(output,format.Extension,translate).GetAwaiter().GetResult();
                    break;
            }
            sheet.Status=session.Status;
            return false;
        });
    }

    private string? Prompt(string title,string caption,string initial)
    {
        var form=new CreationPrompt(title,caption,initial,Colors){NextFocus="name"};
        while(Dialog(form,420,form.Error==""?148:200)=="ok")
        {
            try
            {
                string name=form.Input!.Text.Trim();
                PathSafety.ValidateFileName(name);
                return name;
            }
            catch(ArgumentException error) { form.Error=error.Message.Split(Environment.NewLine)[0]; }
        }
        return null;
    }

    private string? Destination(string root,string suggestion,string extension)
    {
        string? name=Prompt("Имя",extension==""?"Введите имя:":$"Введите имя. Формат {extension} выбран.",suggestion);
        if (name==null || Choose(window.Handle,"Выберите папку назначения") is not {} folder) return null;
        name=ProjectFormatCatalog.CompleteFileName(name,extension);
        PathSafety.RejectLinks(folder);
        return PathSafety.EnsureInside(root,Path.Combine(folder,name));
    }

    private ProjectFileFormat? SelectFormat(bool create)
    {
        var formats=(create?ProjectFormatCatalog.CreateGroups:ProjectFormatCatalog.ImportGroups)
            .SelectMany(group=>group).ToArray();
        var tiles=formats.Select(f=>new FileTile(f.Title,f.Extension,f.Symbol,
            Convert.ToUInt32("ff"+f.Color[1..],16),f.IsDirectory,f.IsPlaceholder)).ToArray();
        var selected=Dialog(new ImportPicker(tiles,Colors,create){NextFocus="format/0"},create?494:648,438);
        if (selected=="cancel") return null;
        var format=formats[int.Parse(selected[7..])];
        if (!format.IsPlaceholder) return format;
        Notify("KNE ещё на стадии разработки.");
        return null;
    }

    private void CreateFile()
    {
        if (SelectFormat(true) is not {} format ||
            Destination(Root,format.IsDirectory?"Новая папка":"new_file",format.Extension) is not {} target) return;
        var project=Current();
        if (format.IsDirectory) ProjectDirectories.Create(Root,target);
        else
        {
            string content=ScriptPaths.IsGraphPath(target)
                ?Run("Создание файла…",token=>ProjectCreator.NewGraphAsync(project.Path,target,token))
                :Path.GetExtension(target).Equals(".json",StringComparison.OrdinalIgnoreCase)?"{}":"";
            new ProjectFiles(project).Create(target,content);
        }
        RefreshFiles(target);
        if (!format.IsDirectory && (ScriptPaths.IsCodePath(target) || ScriptPaths.IsGraphPath(target)))
            Open(Path.GetRelativePath(Root,target).Replace('\\','/'));
    }

    private void Import()
    {
        if (SelectFormat(false) is not {} format) return;
        string? path=format.IsDirectory?Choose(window.Handle,"Выберите папку для импорта"):
            PickFile(window.Handle,"Выберите файл для импорта",format.Filter);
        if (path==null) return;
        string folder=PathSafety.ResolveRelative(Root,"game");
        string extension=format.IsDirectory?"":Path.GetExtension(path);
        if (!format.Accepts(extension)) throw new InvalidDataException("Выберите файл формата «"+format.Title+"».");
        string name=format.IsDirectory?Path.GetFileName(PathSafety.NormalizeDirectory(path)):Path.GetFileNameWithoutExtension(path);
        if (format.Extension is ".docx" or ".rpy")
        {
            var conversion=Run("Преобразование сценария…",token=>ScriptImportConverter.FromPathAsync(path,"import_"+Guid.NewGuid().ToString("N")[..8],token));
            string warnings=conversion.Warnings.Count==0?"Дополнительных замечаний нет. Проверьте адаптацию перед запуском.":
                string.Join(Environment.NewLine,conversion.Warnings.Select(w=>(w.Line>0?"Строка "+w.Line+": ":"")+w.Message));
            var review=new ScriptReviewSheet(Path.GetFileName(path),conversion.Original,conversion.Code,warnings,Colors){NextFocus="code"};
            while (Dialog(review,1250,800,800,500)=="save")
            {
                if (Destination(folder,name,".krl") is not {} target) continue;
                try { ProjectImport.WriteScriptAsync(Root,target,review.Code.Text,session.ProjectCancellation).GetAwaiter().GetResult(); }
                catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                { review.Error=ex.Message; continue; }
                RefreshFiles(target);
                Open(Path.GetRelativePath(Root,target).Replace('\\','/'));
                break;
            }
            return;
        }
        if (Destination(folder,name,extension) is not {} destination) return;
        var root=Root;
        Run("Импорт файла…",async token=>
        {
            if (format.IsDirectory) await ProjectDirectories.CopyAsync(root,path,destination,token);
            else await ProjectImport.CopyFileAsync(root,path,destination,token);
            return true;
        });
        RefreshFiles(destination);
    }

    private void RefreshFiles(string? target=null)
    {
        var next=Project.Read(Root);
        var folder=Panel.Model.Folder;
        session.SetProject(next);
        Panel.Model.Bind(next,next.Root,next.Items);
        if (target!=null)
        {
            string path=Path.GetRelativePath(next.Root,target).Replace('\\','/');
            if (Panel.Model.Get(path) is {} item) Panel.Model.Navigate(item.Parent,path);
        }
        else if (Panel.Model.Get(folder)?.Folder==true) Panel.Model.Navigate(folder);
        Panel.Rebind();
        Mount();
    }

    private void FileAction(BrowserRequest request)
    {
        var project=Current();
        var files=new ProjectFiles(project);
        bool directory=Panel.Model.Get(request.Path)?.Folder==true;
        string source=directory?ProjectDirectories.Validate(project,request.Path):PathSafety.ResolveRelative(Root,request.Path);
        var file=new ProjectFile{FilePath=source};
        if (!directory) files.ValidateSource(file);
        if (request.Verb!=BrowserVerb.Duplicate)
        {
            if (directory) ProjectDirectories.CheckEditable(project,source);
            // Never strand a tab with a stale destination or discard a draft.
            RequireClosed([source]);
        }
        string current=Path.GetFileName(source);
        if (request.Verb==BrowserVerb.Delete)
        {
            if (Dialog(new NoticeSheet(new("Удаление",$"Удалить «{request.Path}»"+(directory?" и всё содержимое?":"?"),
                NoticeIcon.Warning,NoticeButtons.YesNo,"no"),Colors){NextFocus="no"},470,260)!="yes") return;
            if (directory) ProjectDirectories.Delete(Root,source);
            else files.Delete(file);
            RefreshFiles();
            return;
        }
        var parent=Path.GetDirectoryName(source)!;
        if (request.Verb==BrowserVerb.Move)
        {
            if (Choose(window.Handle,"Выберите папку назначения") is not {} folder) return;
            parent=folder;
        }
        else
        {
            var suggestion=request.Verb==BrowserVerb.Duplicate
                ? (directory?current+" — копия":Path.GetFileNameWithoutExtension(current)+" — копия"+Path.GetExtension(current))
                :current;
            if (Prompt(request.Verb==BrowserVerb.Duplicate?"Дублировать":"Переименовать","Введите имя:",suggestion) is not {} name) return;
            current=name;
        }
        var destination=PathSafety.EnsureInside(Root,Path.Combine(parent,current));
        if (request.Verb==BrowserVerb.Duplicate)
        {
            if (directory) ProjectDirectories.CopyAsync(Root,source,destination,session.ProjectCancellation).GetAwaiter().GetResult();
            else files.Duplicate(file,destination);
        }
        else if (directory) ProjectDirectories.Move(Root,source,destination);
        else files.Move(file,destination);
        RefreshFiles(destination);
    }

    private void RequireClosed(IEnumerable<string> paths)
    {
        foreach (var doc in session.Tabs.Select(t=>t.Document!))
        {
            var file=PathSafety.ResolveRelative(Root,doc.Path);
            if (paths.Any(p=>ProjectDirectories.Contains(Path.IsPathRooted(p)?p:PathSafety.ResolveRelative(Root,p),file)))
                throw new InvalidOperationException("Сначала закройте вкладку «"+doc.Title+"».");
        }
    }
}
