// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if !KNE_PLAYER
using System.IO;

namespace KNE;

internal sealed class EditorRole(EditorWindowFactory? factory = null) : IDisposable
{
    private FileStream? instance;
    private bool disposed;

    internal async Task<bool> OpenAsync(Action<MainWindow> adopt, Action<string> duplicate)
        => await OpenShellAsync(adopt,duplicate,editor => { editor.Show(); return Task.CompletedTask; });

    // Reserve the profile before constructing a workspace. Both launch paths
    // use exactly the same settings task, even when the profile is damaged.
    internal async Task<bool> OpenShellAsync(Action<MainWindow> adopt, Action<string> duplicate,
        Func<MainWindow,Task> present)
    {
        var windows = factory ?? new EditorWindowFactory();
        var store = windows.Settings;
        var preferences = store.LoadAsync();
        UserSettings? profile = null;
        try { profile = await preferences; }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { /* The editor reports settings errors through its normal loading screen. */ }
        if (disposed) return false;

        MainWindow? prepared = null;
        bool opened = TryOpen(store.SettingsPath, profile?.Editor.AllowMultipleInstances == true, () =>
        {
            var editor = prepared = windows.Create();
            adopt(editor);
            editor.PrepareStartup(preferences);
            if (!EngineLaunch.PluginsEnabled) editor.Title += " · Без плагинов";
        });
        if (!opened) { duplicate(profile?.Theme ?? "kne"); return false; }
        try { await present(prepared!); return true; }
        catch
        {
            prepared!.Close();
            Dispose();
            throw;
        }
    }

    internal bool TryOpen(string path, bool allowMultiple, Action open)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (instance != null) throw new InvalidOperationException();
        instance = EditorInstance.Enter(path, allowMultiple);
        if (instance == null) return false;
        // Hold the lock through Show (which can reenter the dispatcher), but
        // never leave a failed constructor blocking a recovery launch.
        try { open(); return true; }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        disposed = true;
        instance?.Dispose();
        instance = null;
    }
}
#endif
