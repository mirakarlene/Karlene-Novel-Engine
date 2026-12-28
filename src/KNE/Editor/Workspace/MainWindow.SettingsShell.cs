// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_HOST
namespace KNE;

public partial class MainWindow
{
    internal bool DeferSettingsStartup { get; set; }
    internal UserSettings ShellProfile => settings;
    internal string DefaultBackup => EditorPreferences.DefaultBackupPath(settings.ProjectsStoragePath,settingsStore.SettingsPath);

    internal Task<string?> ShellSnapshotProjectAsync() => ChooseSnapshotProjectAsync();
    internal async Task<string> SnapshotTitleAsync(string path) =>
        currentProject?.Path == path ? currentProject.Title : (await ProjectLoader.LoadProjectAsync(path,lifetime.Token)).Title;

    internal bool ChangedPlugins(UserSettings draft) =>
        !draft.ApplicationPlugins.SequenceEqual(settings.ApplicationPlugins,StringComparer.OrdinalIgnoreCase) ||
        !new HashSet<string>(settings.DisabledApplicationPlugins,StringComparer.OrdinalIgnoreCase).SetEquals(draft.DisabledApplicationPlugins) ||
        draft.PluginSandboxMode != settings.PluginSandboxMode;

    // The form sends a fresh snapshot. Recent projects and their timestamps
    // belong to the workspace and may have changed since the form was opened.
    internal async Task<string> SettingsActionAsync(string action,UserSettings candidate,string? path,Action<string> add,
        Func<string,string?>? newPluginPath,Func<Task<bool>>? confirmReload)
    {
        if (closed || busy) return "";
        switch (action)
        {
            case "save":
                candidate.RecentProjects = settings.RecentProjects;
                candidate.ProjectLastOpened = settings.ProjectLastOpened;
                candidate.HiddenProjects = settings.HiddenProjects;
                candidate.Hotkeys = EditorHotkeys.Validate(candidate.Hotkeys);
                await RunOperationAsync(()=>CommitProfileAsync(candidate,ChangedPlugins(candidate),confirmReload),"Сохранение настроек…");
                if (ReferenceEquals(candidate,settings))
                {
                    RefreshThemeChoices();
                    UpdateDesignPreferences();
                }
                break;
            case "backupNow": await BackupWithPreferencesAsync(candidate.Editor); break;
            case "clearRecent":
                return await LibraryView.ClearRecentAsync() ? "Раздел «Недавнее» очищен." :
                    "Раздел «Недавнее» очищен в этом сеансе. Изменения не удалось записать.";
            case "notify":
                return await notificationDelivery.ShowAsync(new("test","Тестовое уведомление KNE"),
                    candidate.Editor with { Toasts = true },lifetime.Token);
            case "reset":
                SessionClock.Reset();
                lastClockTick = sessionTime.Elapsed;
                UpdateBreakUi();
                return "Статистика текущего сеанса сброшена.";
            case "clearCache": await ClearEditorCacheAsync(); break;
            case ".cs" or ".lua":
                if (candidate.ApplicationPlugins.Count >= ApplicationPluginFiles.MaximumCount)
                    return "Можно подключить не более 64 плагинов KNE.";
                if(newPluginPath?.Invoke(action) is not {} destination) return "";
                await PublishPluginTemplateAsync(action,destination,add);
                break;
            case "source" when path != null:
                await RunOperationAsync(()=>{ OpenPluginSource(path); return Task.CompletedTask; },"Открытие плагина…");
                break;
            case "test" when path != null:
                await RunOperationAsync(async ()=>
                {
                    await PluginTestSession.RunAsync(path,candidate.PluginSandboxMode,lifetime.Token);
                    OperationStatus.Text = "Тестовая сессия плагина завершилась успешно.";
                },"Тестирование плагина…");
                break;
            case "reload" or "reloadAll": return await ReloadFromProfileAsync(action == "reload" ? path : null,ChangedPlugins(candidate),confirmReload);
        }
        return OperationStatus.Text;
    }
}
#endif
