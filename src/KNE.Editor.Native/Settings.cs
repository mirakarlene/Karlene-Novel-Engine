// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Text.Json;
using KNE.Editor.UI;

namespace KNE;

internal sealed partial class Workspace
{
    private UserSettings preferences=new();
    internal static string ProfileRoot=>Environment.GetEnvironmentVariable("KNE_EDITOR_PROFILE") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNE","Lidara");
    internal static string PreferencesFile=>Path.Combine(ProfileRoot,"settings.json");
    private string Greeting=>string.IsNullOrWhiteSpace(preferences.UserName)
        ?"Добро пожаловать в Karlene Novel Engine!":"Добро пожаловать, "+preferences.UserName+"!";

    internal static UserSettings ReadPreferences(out string error)
    {
        try
        {
            error="";
            if (!File.Exists(PreferencesFile)) return new();
            var p=JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(PreferencesFile));
            if (p?.Editor==null || p.Hotkeys==null || p.Graphics==null || p.Editor.PlayerApi is not (null or "auto" or "vulkan" or "opengl"))
                throw new InvalidDataException("Проверьте настройки KNE.");
            p.Editor.Validate();
            p.Hotkeys=EditorHotkeys.Validate(p.Hotkeys);
            p.Graphics.Validate();
            // The old Windows renderer could persist a backend SDL does not expose.
            if (p.Graphics.Api=="directx") p.Graphics.Api="auto";
            return p;
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            error=ex.Message;
            return new();
        }
    }

    private void ApplyPreferences(UserSettings next)
    {
        preferences=next;
        shortcuts=EditorHotkeys.Lookup(next.Hotkeys);
        string Binding(string id)=>EditorHotkeys.Keys(EditorHotkeys.Actions.Single(a=>a.Id==id),next.Hotkeys);
        Panel.SaveKeys=Binding("file.save");
        Panel.SearchKeys=Binding("blocks.search");
        Panel.Decoration=next.WelcomeObjects;
        ApplyPalette(next.Theme);
        var map=GraphMinimapSettings.Normalize(next.GraphMinimap);
        Panel.Style=new(next.ShowGraphGrid,map.ColorCategories,map.Width,map.Corner,next.Editor.GlowMode.ToString(),
            next.Editor.SmoothBlockGlow,next.Editor.DynamicShaderGradient,next.AccessibilityMode,next.Editor.LuaLibraryMotion);
        window.FrameRate=next.Graphics.MaxFps;
        window.Cache(next.Graphics.CacheBudgetBytes);
        SkiaSharp.SKGraphics.SetResourceCacheTotalByteLimit(next.Graphics.CacheBudgetBytes);
        Panel.Model.Table=next.ProjectBrowserView=="table";
        Panel.LongNames=next.ScrollLongProjectTreeNames;
        foreach (var tab in session.Tabs) tab.Document?.Graph?.Configure(next.Editor);
    }

    private string? settingsFocus;

    private void LeaveSettings()
    {
        Panel.PresentForm(null);
        Mount();
        if (settingsFocus!=null) Panel.Focus(settingsFocus);
        settingsFocus=null;
    }

    private void Settings()
    {
        settingsFocus=Panel.Focused;
        preferences.ProjectsStoragePath=Storage;
        SettingsBinding? active=null;
        active=new SettingsBinding(preferences,EditorPreferences.DefaultBackupPath(Storage,PreferencesFile),
            action=>Queue(()=>SettingsAction(action)),window.Api.ToString(),extensionPalettes);
        Panel.PresentForm(active.Sheet);

        void SettingsAction(string action)
        {
            if (active is not {} binding || Panel.Sheet!=binding.Sheet) return;
            try
            {
                if (action=="back")
                {
                    LeaveSettings();
                }
                else if (action is "backupNow" or "versionsOpen") SnapshotAction(binding,action);
                else if (action=="clearCache")
                {
                    display.ClearTextCache();
                    window.Cache(preferences.Graphics.CacheBudgetBytes,true);
                    SkiaSharp.SKGraphics.PurgeAllCaches();
                    binding.Sheet.Status="Кэш очищен.";
                }
                else if (action=="reset")
                {
                    work.Reset();
                    lastTick=clock.Elapsed;
                    binding.Sheet.Status="Статистика текущего сеанса сброшена.";
                }
                else if (action=="notify")
                {
                    var p=binding.Snapshot().Editor;
                    p.Validate();
                    Send(new("test","Тестовое уведомление KNE"),p with {Toasts=true},binding.Sheet);
                }
                else if (action=="keysOpen") Shortcuts(binding);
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
                    var path=id=="soundFile"?PickFile(window.Handle,field.Name,"Аудио WAV|*.wav"):id=="editor"?PickFile(window.Handle,field.Name,"Программа|*.exe"):Choose(window.Handle,field.Name);
                    if (path!=null) field.Replace(path);
                }
                else if (CatalogAction(binding,action)) { }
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
                    if (p.Editor.Startup is "project" or "new_scene" && !File.Exists(Path.Combine(p.Editor.StartupProject,"project.json")))
                        throw new InvalidDataException("Выберите папку с project.json.");
                    ValidateBackup(p);
                    if (p.PluginSandboxMode!=preferences.PluginSandboxMode ||
                        !p.ApplicationPlugins.SequenceEqual(preferences.ApplicationPlugins) ||
                        !p.DisabledApplicationPlugins.SequenceEqual(preferences.DisabledApplicationPlugins))
                        ReloadCatalog(p);
                    Directory.CreateDirectory(Profile);
                    var temp=PreferencesFile+"."+Guid.NewGuid().ToString("N");
                    try
                    {
                        File.WriteAllText(temp,JsonSerializer.Serialize(p));
                        File.Move(temp,PreferencesFile,true);
                    }
                    finally { File.Delete(temp); }
                    ApplyPreferences(p);
                    schedule.Reset(clock.Elapsed);
                    binding.Sheet.Status="Настройки сохранены.";
                }
            }
            catch(OperationCanceledException) { binding.Sheet.Status="Операция отменена."; }
            catch(Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException or JsonException or PluginSourceException)
            {
                binding.Sheet.Status=e.Message;
            }
            Panel.Layout();
        }
    }
}
