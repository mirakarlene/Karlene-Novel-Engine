// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using KNE.Editor.UI;
using KNE.Graphics.Sdl;

namespace KNE;

internal sealed partial class Workspace
{
    private void Parameters(bool scene)
    {
        var project=Current();
        var scenes=scene?new SceneParameterBinding(project,Colors):null;
        var options=scene?null:new ProjectParameterBinding(project,Storage,Colors);
        ParameterSheet sheet=(ParameterSheet?)scenes?.Sheet??options!.Sheet;
        bool changed=false;
        var result=Dialog(sheet,780,scene?640:840,740,scene?600:680,(action,child)=>
        {
            sheet.Status="";
            if (action=="danger") { sheet.Changed(action); return false; }
            if (options!=null && action is "delete" or "reset" or "clear" or "reportsDelete")
            {
                return Maintain(project,options,action,child,ref changed);
            }
            if (action=="save")
            {
                if (scenes!=null) scenes.SaveAsync(RequireClosed).GetAwaiter().GetResult();
                else
                {
                    RequireClosed(["project.json","engine/window.json","engine/security.json","engine/screens.json",
                        "engine/game.json","engine/theme.json","engine/performance.json","engine/build.json"]);
                    options!.SaveAsync().GetAwaiter().GetResult();
                }
                AfterSave();
                return true;
            }
            if (action.StartsWith("browse/"))
            {
                var id=action[7..];
                var field=sheet.Get<TextValue>(id);
                if (id is "testPath" or "releasePath" or "savesPath")
                {
                    if (Choose(child.Handle,field.Name) is {} folder) field.Replace(folder);
                }
                else
                {
                    var filter=id switch
                    {
                        "music"=>"Музыка|"+string.Join(';',ResourcePaths.AudioExtensions.Select(ext=>"*"+ext)),
                        "metadata.icon"=>"Иконка (*.ico;*.png)|*.ico;*.png",
                        "pre_menu_scene"=>"Сцены|*.knegraph;*.krl;*.lua;*.vlua",
                        "splash_image"=>"Изображения|"+string.Join(';',ProjectLifecycle.SplashExtensions.Select(ext=>"*"+ext)),
                        _=>"Скрипты|*.lua;*.vlua;*.krl"
                    };
                    if (PickFile(child.Handle,field.Name,filter) is {} path)
                        field.Replace(Path.GetRelativePath(Root,PathSafety.EnsureInside(Root,path)).Replace('\\','/'));
                }
                sheet.Changed(id);
            }
            if (action=="external") Process.Start(EditorLauncher.CreateStartInfo(preferences.EditorPath,PathSafety.ResolveRelative(Root,"project.json")))?.Dispose();
            if (action=="record" && options!=null) options.Sheet.Recording=!options.Sheet.Recording;
            return false;
        },input=>
        {
            if (options?.Sheet.Recording!=true) return false;
            if (input.Action==WindowAction.Blur) options.Sheet.Recording=false;
            if (input.Action!=WindowAction.Key) return false;
            if (input.Repeat || input.ScanCode is >=224 and <=231) return true;
            try
            {
                var key=((SDL.SDL_Scancode)input.ScanCode).ToString().Replace("SDL_SCANCODE_","");
                if (key.Length==1 && char.IsDigit(key[0])) key="D"+key;
                if (input.Win || input.ScanCode==0) throw new InvalidDataException("Выберите другое сочетание.");
                var combination=(input.Control?"Ctrl+":"")+(input.Alt?"Alt+":"")+(input.Shift?"Shift+":"")+key;
                sheet.Get<TextValue>("shortcut").Replace(GameConsoleShortcut.Normalize(combination));
                sheet.Status="";
                options.Sheet.Recording=false;
            }
            catch(InvalidDataException ex) { sheet.Status=ex.Message; }
            return true;
        });
        if (result=="delete")
        {
            // The folder is already gone. Never ask to save or recreate it.
            ResetTools();
            Panel.ShowFiles();
            DisposeDocuments();
            StopExtensions();
            session.CloseProject();
            recent.RemoveAll(x=>StringComparer.OrdinalIgnoreCase.Equals(x.Path,project.Path));
            Panel.Status="Проект удалён.";
            Mount();
            WriteHistory();
        }
        else if (result=="save" || changed) RefreshFiles();
    }
}
