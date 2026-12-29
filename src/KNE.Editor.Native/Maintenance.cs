// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Diagnostics;
using KNE.Editor.UI;
using Host = KNE.Editor.Sdl.EditorSurface<KNE.Workspace,KNE.Artwork>;

namespace KNE;

internal sealed partial class Workspace
{
    // StopGames requests a graceful exit. Keep the lease until the OS actually
    // signals exit, including when a project is immediately reopened.
    private readonly List<(string Root,Task Exit)> runningGames=[];

    private void TrackGame(Process process,bool standalone)
    {
        var exit=process.WaitForExitAsync();
        runningGames.RemoveAll(x=>x.Exit.IsCompletedSuccessfully);
        runningGames.Add((Root,exit));
        if (standalone) _=exit.ContinueWith(_=>process.Dispose(),TaskScheduler.Default);
    }

    private void RequireIdle(string root)
    {
        if (!backups.IsCompleted)
            throw new IOException("Дождитесь завершения резервного копирования.");
        if (runningGames.Any(x=>StringComparer.OrdinalIgnoreCase.Equals(x.Root,root) && !x.Exit.IsCompletedSuccessfully))
            throw new IOException("Сначала закройте игру и окна предпросмотра проекта.");
    }

    private bool Maintain(ProjectInfo project,ProjectParameterBinding binding,string action,Host child,ref bool changed)
    {
        var sheet=binding.Sheet;
        var deletion=binding.Deletion;
        var root=project.Path;
        RequireIdle(root);
        if (action=="delete" && deletion.IsArmed)
        {
            var ready=deletion.RecordClick();
            sheet.Remaining=deletion.Remaining;
            if (!ready) return false;
            WaitForMaintenance(child,ProjectMaintenance.DeleteAsync(project));
            return true;
        }

        deletion.Cancel();
        sheet.Remaining=0;
        // Use the persisted configuration, never the text currently being
        // edited. The same absolute path is shown and used after confirmation.
        var target=root;
        if (action!="delete")
        {
            var saved=PerformanceSettingsStore.LoadProject(root);
            string slots=saved.ResolveSavesPath(root);
            target=action switch
            {
                "reportsDelete"=>PathSafety.ResolveRelative(slots,"diagnostics"),
                "clear"=>GameSystemServices.PersistentDirectories(root,slots).For(saved.PersistentLocation),
                _=>slots
            };
            PathSafety.RejectLinks(target);
        }
        var (title,message)=action switch
        {
            "delete"=>("Удаление проекта",$"Удалить проект «{project.Title}» и все файлы в папке?\n{root}\n\nНесохранённые изменения будут потеряны. После подтверждения нажмите кнопку ещё 72 раза. Внешняя папка сохранений не удаляется."),
            "reset"=>("Сброс прогресса",$"Удалить сохранения этого проекта из папки?\n{target}\nНастройки и посторонние файлы останутся. Действие нельзя отменить."),
            "clear"=>("Глобальные переменные",$"Очистить глобальные переменные? Слоты сохранений и счётчик запусков сохранятся.\n{Path.Combine(target,"persistent")}"),
            "reportsDelete"=>("Отчёты об ошибках",$"Удалить отчёты об ошибках текущего проекта?\n{target}"),
            _=>throw new ArgumentOutOfRangeException(nameof(action))
        };
        string? answer=null;
        bool warning=action is "clear" or "reportsDelete";
        var question=new ParameterQuestion(title,message,warning,sheet.Colors,yes=>answer??=yes?"yes":"no"){NextFocus="no"};
        if (Dialog(question,warning?470:460,action=="delete"?268:164,response:()=>answer,owner:child)!="yes") return false;
        RequireIdle(root);
        if (action=="delete")
        {
            deletion.Begin();
            sheet.Remaining=deletion.Remaining;
            return false;
        }
        var operation=Task.Run(async ()=>
        {
            if (action=="reset")
                return "Удалено сохранений: "+await new SlotStore<SessionCheckpoint>(root,target,SlotCodec.Portable).DeleteAllProgressAsync();
            if (action=="reportsDelete")
                return "Удалено отчётов: "+await GameCrashReports.DeleteFromAsync(project,target);
            new PersistentGameStore(target).ClearValues();
            return "Глобальные переменные очищены.";
        });
        WaitForMaintenance(child,operation);
        sheet.Status=operation.GetAwaiter().GetResult();
        changed=true;
        return false;
    }

    // Both owners are disabled by Dialog. Keep dispatching resize/paint events
    // while a confirmed operation finishes, without accepting a second action.
    private void WaitForMaintenance(Host child,Task operation)
    {
        while (!operation.IsCompleted)
        {
            window.Pump();
            child.Pump();
            if (child.Repaint) child.Draw();
            Thread.Sleep(8);
        }
        operation.GetAwaiter().GetResult();
    }
}
