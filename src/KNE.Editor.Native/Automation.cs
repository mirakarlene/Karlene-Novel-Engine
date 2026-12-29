// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using KNE.Editor.UI;

namespace KNE;

internal sealed partial class Workspace
{
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private readonly EditorSaveSchedule schedule=new();
    private Task backups=Task.CompletedTask;
    private ProjectSnapshots History=>new(Path.Combine(Profile,"autosave"));

    internal void Automation()
    {
        if (Done || pending || operation!=null || session.Project==null || Panel.Sheet!=null) return;
        var now=clock.Elapsed;
        var policy=preferences.Editor;
        var save=schedule.TakeAutosaveDue(now,policy);
        var copy=schedule.TakeBackupDue(now,policy);
        if (!save && !copy) return;
        Queue(()=>
        {
            try
            {
                if (save && session.Tabs.Any(t=>t.Document!.Dirty))
                {
                    SaveDocuments(session.Tabs.Select(t=>t.Document!),automatic:true);
                    Panel.Status="Автосохранение завершено.";
                    Panel.Layout();
                }
            }
            finally { if (copy) Backup(); }
        });
    }

    private void SaveDocuments(IEnumerable<Document> documents,bool automatic=false)
    {
        // Freeze both graph JSON and text on the SDL thread. The worker must
        // never visit UI controls, even after a partial failure in another tab.
        var batch=documents.Select(d=>(d.File,d.Source,Full:PathSafety.ResolveRelative(Root,d.Path))).ToArray();
        var changed=batch.Where(d=>d.Source!=d.File.Saved.Content).ToArray();
        if (changed.Length==0) return;
        var root=Root;
        var limit=preferences.Editor.AutosaveVersions;
        var historyStore=automatic && preferences.Editor.KeepHistory ? History : null;
        var paths=batch.Select(d=>d.Full).ToArray();
        int count=0;
        async Task<int> Write(CancellationToken token)
        {
            if (historyStore!=null) await historyStore.CreateAsync(root,"history",limit,paths,token);
            try
            {
                foreach (var d in changed)
                {
                    await d.File.SaveAsync(d.Source,token);
                    count++;
                }
            }
            finally
            {
                // Capture successful writes even when a later file was changed externally.
                if (historyStore!=null && count>0)
                    await historyStore.CreateAsync(root,"history",limit,paths,CancellationToken.None);
            }
            return count;
        }
        try
        {
            if (automatic) Run("Автосохранение…",Write);
            else Write(session.ProjectCancellation).GetAwaiter().GetResult();
        }
        finally { if (count>0) AfterSave(); }
    }

    private void AfterSave()
    {
        if (preferences.Editor.BackupMinutes==-1) Backup();
    }

    private string ValidateBackup(UserSettings p)
    {
        string path=p.Editor.BackupPath.Length==0
            ?EditorPreferences.DefaultBackupPath(p.ProjectsStoragePath,PreferencesFile):p.Editor.BackupPath;
        if (!Path.IsPathFullyQualified(path)) throw new IOException("Укажите полный путь к папке резервных копий.");
        path=PathSafety.NormalizeDirectory(path);
        PathSafety.RejectLinks(path);
        if (!string.IsNullOrEmpty(p.ProjectsStoragePath))
            _=new ProjectSnapshots(path).DirectoryFor(p.ProjectsStoragePath,"backup");
        foreach (var project in recent.Where(r=>Directory.Exists(r.Path)))
            _=new ProjectSnapshots(path).DirectoryFor(project.Path,"backup");
        return path;
    }

    private void Backup()
    {
        string root=Root;
        var lifetime=session.ProjectCancellation;
        var settings=preferences;
        var prior=backups;
        var path=ValidateBackup(settings);
        // Keep retention serialized across project switches. Finish accepted
        // copies on exit but never send their messages to the next project.
        backups=Task.Run(async ()=>
        {
            await prior;
            string message;
            try
            {
                await new ProjectSnapshots(path).CreateAsync(root,"backup",settings.Editor.BackupCopies);
                message="Резервная копия проекта создана.";
            }
            catch(Exception e) { message="Ошибка резервного копирования. "+e.Message; }
            post(()=>
            {
                if (!lifetime.IsCancellationRequested && !Done) { Panel.Status=message; Panel.Layout(); }
            });
        });
    }

    private void SnapshotAction(SettingsBinding parent,string action)
    {
        if (Choose(window.Handle,"Выберите проект для резервной копии / истории") is not {} folder) return;
        var project=Project.Read(folder);
        backups.GetAwaiter().GetResult();
        if (action=="backupNow")
        {
            var draft=parent.Snapshot();
            draft.Editor.Validate();
            var store=new ProjectSnapshots(ValidateBackup(draft));
            var copy=store.CreateAsync(project.Root,"backup",draft.Editor.BackupCopies).GetAwaiter().GetResult();
            parent.Sheet.Status="Резервная копия: "+copy?.Archive;
            return;
        }
        var historyStore=History;
        var versions=historyStore.List(project.Root,"history");
        string? command=null;
        var sheet=new HistorySheet(project.Name,versions.Select(s=>new SavedVersion(s.Label,
            s.Manifest.Files.Select(f=>f.Path).ToArray())).ToArray(),parent.Sheet.Colors,id=>command=id);
        Dialog(sheet,850,550,620,400,(key,child)=>
        {
            command=null;
            if (key=="close") return true;
            if (key!="restore" || sheet.Selected<0) return false;
            var selected=versions[sheet.Selected];
            string? answer=null;
            var question=new ConfirmRestoreSheet(sheet.Colors,value=>answer=value){NextFocus="no"};
            if (Dialog(question,470,148,response:()=>answer,owner:child)!="yes") return false;
            try
            {
                historyStore.RestoreAsync(project.Root,selected,keep:preferences.Editor.AutosaveVersions).GetAwaiter().GetResult();
                parent.Sheet.Status="Версия восстановлена.";
                return true;
            }
            catch(Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                sheet.Status="Откат не выполнен: "+e.Message;
                return false;
            }
        },response:()=>command);
    }
}
