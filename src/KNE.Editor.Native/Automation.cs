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
        CheckBreak(window);
        if (Done || Panel.Picking || pending || operation!=null || session.Project==null || Panel.Sheet!=null) return;
        // Leave the deadline pending until the current edit has been committed.
        if (Panel.Root.Input.Composing || Panel.Graph?.Gestures.Captured==true || Panel.Root.Input.Captured!=0) return;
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

    private void SaveDocuments(IEnumerable<Document> documents,bool automatic=false,bool manualBackup=false)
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
        finally
        {
            foreach (var item in changed.Take(count))
                notifications.Add(new("saved","Сохранён файл: "+Path.GetFileName(item.Full)));
            if (count>0 && !manualBackup) AfterSave();
        }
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
        string path;
        try { path=ValidateBackup(settings); }
        catch(Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Panel.Status="Ошибка резервного копирования. "+e.Message;
            Panel.Layout();
            return;
        }
        // Keep retention serialized across project switches. Finish accepted
        // copies on exit but never send their messages to the next project.
        backups=Task.Run(async ()=>
        {
            await prior;
            string message;
            bool failed=false;
            try
            {
                await new ProjectSnapshots(path).CreateAsync(root,"backup",settings.Editor.BackupCopies);
                message="Резервная копия проекта создана.";
            }
            catch(Exception e) { failed=true; message="Ошибка резервного копирования. "+e.Message; }
            post(()=>
            {
                if (!lifetime.IsCancellationRequested && !Done) {
                    notifications.Add(new("backup",message,Critical:failed));
                    Panel.Status=message;
                    Panel.Layout();
                }
            });
        });
    }

    private void SnapshotAction(SettingsBinding parent,string action)
    {
        var active=session.Project;
        if ((active?.Root??Choose(window.Handle,"Выберите проект для резервной копии / истории")) is not {} folder) return;
        var project=Project.Read(folder);
        if (action=="backupNow")
        {
            var draft=parent.Snapshot();
            draft.Editor.Validate();
            var store=new ProjectSnapshots(ValidateBackup(draft));
            _=store.DirectoryFor(project.Root,"backup");
            if (active!=null) SaveDocuments(session.Tabs.Select(t=>t.Document!),manualBackup:true);
            var prior=backups;
            parent.Sheet.Status="Резервное копирование…";
            var copy=Run("Резервное копирование…",async token=>
            {
                await prior.WaitAsync(token);
                return await store.CreateAsync(project.Root,"backup",draft.Editor.BackupCopies,token:token);
            });
            parent.Sheet.Status="Резервная копия: "+copy?.Archive;
            return;
        }
        var historyStore=History;
        var versions=Run("Чтение истории…",token=>Task.FromResult(historyStore.List(project.Root,"history")));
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
            bool restored=false;
            try
            {
                var opened=session.Tabs.Select(t=>t.Document!).ToArray();
                var current=Panel.Code?.Id;
                if (!Confirm(opened.Where(d=>selected.Manifest.Files.Any(f=>f.Path.Equals(d.Path,StringComparison.OrdinalIgnoreCase))),child)) return false;
                // Keep both windows responsive while the snapshot store makes
                // its rollback copy. Never interrupt the disk transaction on close.
                var prior=backups;
                var keep=preferences.Editor.AutosaveVersions;
                var restore=Task.Run(async ()=>
                {
                    await prior;
                    await historyStore.RestoreAsync(project.Root,selected,keep:keep);
                });
                sheet.Status="Восстановление версии…";
                child.Panel.Layout();
                child.Draw();
                while (!restore.IsCompleted)
                {
                    PumpBlockedWorkspace();
                    child.Pump();
                    if (child.Repaint) child.Draw();
                    Thread.Sleep(8);
                }
                restore.GetAwaiter().GetResult();
                restored=true;
                if (active!=null)
                {
                    // The disk fingerprint and undo history belong to the old
                    // revision. Reopen replaced files instead of reusing them.
                    var replaced=selected.Manifest.Files.Select(f=>f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (current!=null && replaced.Contains(current)) Panel.ShowFiles();
                    foreach (var tab in session.Tabs.ToArray())
                    {
                        if (!replaced.Contains(tab.Document!.Path)) continue;
                        session.Close(tab);
                        tab.Document.Dispose();
                    }
                    RefreshFiles();
                    foreach (var d in opened.Where(d=>replaced.Contains(d.Path)))
                        session.OpenDocumentAsync(d.Path,(p,t)=>Document.Read(Panel,p,d.Path,t,preferences.Editor)).GetAwaiter().GetResult();
                    if (current!=null) Open(current);
                    else session.Select(null);
                    Mount();
                }
                parent.Sheet.Status="Версия восстановлена.";
                return true;
            }
            catch(Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                sheet.Status=(restored ? "Версия восстановлена, ошибка обновления вкладок: " : "Откат не выполнен: ")+e.Message;
                return false;
            }
        },response:()=>command);
    }
}
