// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Text.Json;
using KNE.Editor.UI;

namespace KNE;

internal sealed partial class Workspace
{
    private UserSettings preferences=new();
    private string PreferencesFile=>Path.Combine(Profile,"settings.json");
    private string Greeting=>string.IsNullOrWhiteSpace(preferences.UserName)
        ?"Добро пожаловать в Karlene Novel Engine!":"Добро пожаловать, "+preferences.UserName+"!";

    private void RestorePreferences()
    {
        try
        {
            if (!File.Exists(PreferencesFile)) return;
            var p=JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(PreferencesFile));
            if (p?.Editor==null || p.Hotkeys==null || p.Graphics==null || p.Editor.PlayerApi is not (null or "auto" or "vulkan" or "opengl"))
                throw new InvalidDataException("Проверьте настройки KNE.");
            p.Editor.Validate();
            ApplyPreferences(p);
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Panel.Status=ex.Message;
        }
    }

    private void ApplyPreferences(UserSettings next)
    {
        preferences=next;
        Panel.Model.Table=next.ProjectBrowserView=="table";
        Panel.LongNames=next.ScrollLongProjectTreeNames;
    }

    private void Settings()
    {
        preferences.ProjectsStoragePath=Storage;
        SettingsBinding? active=null;
        active=new SettingsBinding(preferences,EditorPreferences.DefaultBackupPath(Storage,PreferencesFile),
            action=>Queue(()=>SettingsAction(action)),window.Api.ToString());
        Panel.PresentForm(active.Sheet);

        void SettingsAction(string action)
        {
            if (active is not {} binding || Panel.Sheet!=binding.Sheet) return;
            try
            {
                if (action=="back")
                {
                    Panel.PresentForm(null);
                    Mount();
                }
                else if (action is "backupNow" or "versionsOpen") SnapshotAction(binding,action);
                else if (action=="clearRecent")
                {
                    recent.Clear();
                    WriteHistory();
                    binding.Sheet.Status="Список недавних проектов очищен.";
                }
                else if (action.StartsWith("browse/"))
                {
                    var id=action[7..];
                    var field=binding.Sheet.Field<TextValue>(id);
                    var path=id=="editor"?PickFile(window.Handle,field.Name,"Программа|*.exe"):Choose(window.Handle,field.Name);
                    if (path!=null) field.Replace(path);
                }
                else if (action=="save")
                {
                    var p=binding.Snapshot();
                    p.Editor.Validate();
                    p.UserName=p.UserName.Trim();
                    p.EditorPath=p.EditorPath.Trim();
                    p.ProjectsStoragePath=p.ProjectsStoragePath.Trim();
                    if (p.ProjectsStoragePath.Length==0 && Storage.Length>0) throw new InvalidDataException("Выберите папку хранилища.");
                    if (p.UserName.Length>60) throw new InvalidDataException("Укажите имя до 60 символов.");
                    if (p.EditorPath!="" && (!Path.IsPathFullyQualified(p.EditorPath) || !File.Exists(p.EditorPath) ||
                        !Path.GetExtension(p.EditorPath).Equals(".exe",StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("Укажите существующий EXE редактора.");
                    if (p.ProjectsStoragePath!="" && (!Path.IsPathFullyQualified(p.ProjectsStoragePath) || !Directory.Exists(p.ProjectsStoragePath)))
                        throw new InvalidDataException("Укажите существующую папку хранилища.");
                    if (p.Editor.Startup=="project" && !File.Exists(Path.Combine(p.Editor.StartupProject,"project.json")))
                        throw new InvalidDataException("Выберите папку с project.json.");
                    ValidateBackup(p);
                    Directory.CreateDirectory(Profile);
                    var temp=PreferencesFile+"."+Guid.NewGuid().ToString("N");
                    try
                    {
                        File.WriteAllText(temp,JsonSerializer.Serialize(p));
                        File.Move(temp,PreferencesFile,true);
                    }
                    finally { File.Delete(temp); }
                    ApplyPreferences(p);
                    binding.Sheet.Status="Настройки сохранены.";
                }
            }
            catch(Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                binding.Sheet.Status=e.Message;
            }
            Panel.Layout();
        }
    }
}
