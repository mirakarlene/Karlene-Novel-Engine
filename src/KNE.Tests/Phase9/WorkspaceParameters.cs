// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using Microsoft.Win32;
using KNE.Editor.UI;
using KNE.Graphics.Sdl;
using static KNE.MainWindow;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    private async Task<ParameterResult> ParametersAsync(ProjectInfo project,string opener)
    {
        bool scene=opener=="scene";
        var profile=workspace.ShellProfile;
        var colors=SettingsBinding.PaletteFor(EditorTheme.Normalize(profile.Theme));
        var scenes=scene ? new SceneParameterBinding(project,colors) : null;
        var options=scene ? null : new ProjectParameterBinding(project,profile.ProjectsStoragePath,colors);
        ParameterSheet sheet=(ParameterSheet?)scenes?.Sheet ?? options!.Sheet;
        var scale=Host.Panel.View.Projection.Scale;
        int min=scene?600:680;
        int width=MinimumDialog ? 740 : 780,height=MinimumDialog ? min : scene?640:840;
        using var child=Host.OpenModal(sheet,new((int)(width*scale),(int)(height*scale),96*scale),740,min);
        string? command=null;
        sheet.Command=action=>command??=action;
        var result=ParameterResult.Cancel;
        long metrics=Environment.TickCount64;
        child.ShellInput=input=>
        {
            if (command!=null) return true;
            if (options?.Sheet.Recording!=true) return false;
            if (input.Action==WindowAction.Blur)
                options.Sheet.Recording=false;
            if (input.Action!=WindowAction.Key) return false;
            if (input.Repeat || input.ScanCode is >=224 and <=231) return true;
            var (key,mods)=Translate(input);
            try
            {
                sheet.Get<TextValue>("shortcut").Replace(GameConsoleShortcut.Normalize(EditorHotkeys.Format(key,mods)));
                options.Sheet.Recording=false;
                sheet.Status="";
            }
            catch (InvalidDataException e) { sheet.Status=e.Message+" Нажмите клавишу или сочетание."; }
            child.Panel.Layout();
            return true;
        };

        await RunModalAsync(child,null,opener,async () =>
        {
            if (command==null)
            {
                if (options?.Sheet.Recording==true && child.Panel.Focused!="record")
                { options.Sheet.Recording=false; child.Panel.Layout(); }
                if (scenes!=null && Environment.TickCount64-metrics>=1000)
                {
                    metrics=Environment.TickCount64;
                    scenes.UpdateMetrics();
                    child.Panel.Layout();
                }
                return false;
            }
            string action=command;
            if (action=="cancel") return true;
            // Do not admit another click, a window close, or a queued UIA
            // invocation during a write or while a confirmation owns input.
            child.Enabled=()=>false;
            try
            {
                if (action=="save")
                {
                    if (scenes!=null) await scenes.SaveAsync(workspace.ValidateSceneWrites);
                    else await options!.SaveAsync();
                    result=ParameterResult.Saved;
                    return true;
                }
                if (action.StartsWith("browse/")) BrowseParameter(sheet,project.Path,action[7..]);
                else if (options!=null)
                {
                    var model=options.Sheet;
                    if (action=="record") model.Recording=!model.Recording;
                    if (action=="danger") model.Changed("danger");
                    if (action=="external")
                    {
                        using var process=System.Diagnostics.Process.Start(EditorLauncher.CreateStartInfo(profile.EditorPath,
                            PathSafety.ResolveRelative(project.Path,"project.json")));
                    }
                    if (action is "delete" or "reset" or "clear" or "reportsDelete")
                    {
                        if (await DangerAsync(action,project,options,child))
                        {
                            result=ParameterResult.Delete;
                            return true;
                        }
                    }
                }
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
            {
                sheet.Status=e.Message;
            }
            finally
            {
                command=null;
                child.Enabled=()=>ReferenceEquals(Modal,child);
            }
            child.Panel.Layout();
            return false;
        });
        return result;
    }

    private static void BrowseParameter(ParameterSheet sheet,string root,string id)
    {
        if (!sheet.Fields[id].Enabled) return;
        var field=sheet.Get<TextValue>(id);
        if (id is "testPath" or "releasePath" or "savesPath")
        {
            var folder=new OpenFolderDialog();
            if (folder.ShowDialog()==true) field.Replace(folder.FolderName);
            return;
        }
        var filter=id switch
        {
            "music"=>SceneResourceFilters.Music,
            "metadata.icon"=>"Иконка (*.ico;*.png)|*.ico;*.png",
            "pre_menu_scene"=>"Сцены (*.knegraph;*.krl;*.lua;*.vlua)|*.knegraph;*.krl;*.lua;*.vlua",
            "splash_image"=>"Изображения|"+SceneResourceFilters.Pattern(ProjectLifecycle.SplashExtensions),
            _=>"Скрипты (*.lua;*.vlua;*.krl)|*.lua;*.vlua;*.krl"
        };
        var file=new OpenFileDialog { Filter=filter,InitialDirectory=root,Title=field.Name };
        if (file.ShowDialog()==true) field.Replace(Path.GetRelativePath(root,file.FileName).Replace('\\','/'));
    }

    private async Task<bool> DangerAsync(string action,ProjectInfo project,ProjectParameterBinding binding,BrowserHost owner)
    {
        var sheet=binding.Sheet;
        var deletion=binding.Deletion;
        if (action=="delete" && deletion.IsArmed)
        {
            bool finished=deletion.RecordClick();
            sheet.Remaining=deletion.Remaining;
            return finished;
        }

        var (title,message)=action switch
        {
            "delete"=>("Удаление проекта",$"Удалить проект «{project.Title}» и все файлы в папке?\n{project.Path}\n\nНесохранённые изменения будут потеряны. После подтверждения нажмите кнопку ещё 72 раза. Внешняя папка сохранений не удаляется."),
            "reset"=>("Сброс прогресса","Удалить сохранения этого проекта из сохранённой папки? Настройки и посторонние файлы останутся. Действие нельзя отменить."),
            "clear"=>("Глобальные переменные","Очистить глобальные переменные в текущем хранилище persistent? Слоты сохранений и счётчик запусков сохранятся."),
            "reportsDelete"=>("Отчёты об ошибках","Удалить отчёты об ошибках текущего проекта?"),
            _=>throw new ArgumentOutOfRangeException(nameof(action))
        };
        bool? answer=null;
        bool warning=action is "clear" or "reportsDelete";
        var question=new ParameterQuestion(title,message,warning,sheet.Colors,yes=>answer??=yes){NextFocus="no"};
        double scale=owner.Panel.View.Projection.Scale;
        int width=warning?470:460,height=action=="delete"?268:164;
        using (var dialog=owner.OpenModal(question,new((int)(width*scale),(int)(height*scale),96*scale),width,height))
            await RunModalAsync(dialog,sheet,action,()=>Task.FromResult(answer!=null));
        if (answer!=true || disposed || workspace.ShellClosed || !ReferenceEquals(workspace.Session.Project,project)) return false;
        switch (action)
        {
            case "delete":
                deletion.Begin();
                sheet.Remaining=deletion.Remaining;
                break;
            case "reset": sheet.Status="Удалено сохранений: "+await new GameSaveStore(project.Path).DeleteAllProgressAsync(); break;
            case "reportsDelete": sheet.Status="Удалено отчётов: "+await GameCrashReports.DeleteAsync(project); break;
            case "clear":
                await Task.Run(()=>
                {
                    var active=PerformanceSettingsStore.LoadProject(project.Path);
                    var dirs=GameSystemServices.PersistentDirectories(project.Path,active.ResolveSavesPath(project.Path));
                    new PersistentGameStore(dirs.For(active.PersistentLocation)).ClearValues();
                });
                sheet.Status="Глобальные переменные очищены.";
                break;
        }
        return false;
    }
}
#endif
