// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace KNE;

internal sealed partial class LidaraHost
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, (long Version, GameAudioPlayer Player)> audio = [];
    private GameSystemServices services = null!;
    private GameSystemConsent consent = null!;
    private GamePreferences preferences = new();
    private ProjectTranslations translations = null!;
    private bool writable;
    private GameSaveStore saves = null!;
    private TaskCompletionSource<bool>? prompt;
    private string PreferenceFile => PathSafety.ResolveRelative(saves.DirectoryPath, "preferences.json");

    private void InitializeServices()
    {
        var configured = launch.Saves ?? StandalonePlayer.RuntimeSaves(launch.Project);
        var storage = GameStartupDiagnostics.SelectStorage(launch.Project, configured.DirectoryPath);
        writable = storage.Effective.Writable;
        saves = storage.Effective.Directory == configured.DirectoryPath ? configured :
            new GameSaveStore(launch.Project.Path, storage.Effective.Directory);
        services = new(launch.Project, saves);
        consent = new(services.ConsentDirectory);
        if (!Full) return;
        try
        {
            if (File.Exists(PreferenceFile))
                preferences = JsonSerializer.Deserialize<GamePreferences>(File.ReadAllText(PreferenceFile)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace("preferences-unreadable");
        }
        preferences.TextSpeed = Math.Clamp(preferences.TextSpeed, 0, DialogueSpeed.Maximum);
        preferences.SoundVolume = Math.Clamp(preferences.SoundVolume, 0, 1);
        preferences.MusicVolume = Math.Clamp(preferences.MusicVolume, 0, 1);
        translations = ProjectTranslations.Load(launch.Project, language);
        theme = theme with { Animate = preferences.Animate };
        if (preferences.Fullscreen == true) Window.Fullscreen(true);
    }

    private string Local(string text) => Full
        ? translations.ScreenText(launch.Project, GameTextCategory.Interface, text) : text;

    private void SetPreference(string action)
    {
        switch (action)
        {
            case "animation":
                preferences.Animate = !preferences.Animate;
                theme = theme with { Animate = preferences.Animate };
                break;
            case "fullscreen":
                Window.Fullscreen(preferences.Fullscreen != true);
                preferences.Fullscreen = preferences.Fullscreen != true;
                break;
            case "text_speed":
                preferences.TextSpeed = (int)Math.Round(menu.SliderValue * DialogueSpeed.Maximum);
                (owner?.Session as ProcessGameSession)?.SetPlayerDialogueSpeed(preferences.TextSpeed);
                break;
            case "music_volume": preferences.MusicVolume = menu.SliderValue; break;
            case "sound_volume": preferences.SoundVolume = menu.SliderValue; break;
        }
        if (!inMenu) SyncAudio(runtime!.Snapshot.Visuals);
        if (!writable) { OpenPage("settings", action); return; }
        string temporary = PreferenceFile + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(saves.DirectoryPath);
            File.WriteAllText(temporary, JsonSerializer.Serialize(preferences));
            PathSafety.RejectLinks(PreferenceFile);
            File.Move(temporary, PreferenceFile, true);
            Trace("setting-" + action);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace("preferences-write-failed"); }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace("preferences-cleanup-failed"); }
        }
        OpenPage("settings", action);
    }

    private async Task<SystemReply> SystemRequest(SystemCall call, CancellationToken token)
    {
        if (admission.Features.HasFlag(GameFeature.Persistent) &&
            call.Operation is "persistent_set" or "persistent_get" or "persistent_has")
            return await services.InvokeAsync(call, token);
        if (call.Operation != "clipboard_read" || !admission.Features.HasFlag(GameFeature.SystemPrompt))
            return SystemReply.Failure("Системная команда недоступна в экспериментальной оболочке.");

        // The worker is blocked on this reply. Keep pumping SDL and accept
        // only the confirmation page, with the negative answer focused.
        bool allowed = await consent.AllowAsync("external", async () =>
            await await dispatcher.InvokeAsync(() => ConfirmAccessAsync(token), DispatcherPriority.Normal, token), token);
        if (!allowed) return SystemReply.Failure("Игрок запретил доступ к внешним функциям.");
        return await dispatcher.InvokeAsync(() =>
        {
            var text = System.Windows.Clipboard.GetText();
            return text.Length <= 262144 ? SystemReply.From(text) : SystemReply.Failure("Текст в буфере обмена слишком длинный.");
        }, DispatcherPriority.Normal, token);
    }

    private async Task<bool> ConfirmAccessAsync(CancellationToken token)
    {
        if (closing || !visible || prompt != null) return false;
        prompt = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            OpenPage("permission", "no");
            return await prompt.Task.WaitAsync(token);
        }
        finally { prompt = null; }
    }

    private void SyncAudio(SceneSnapshot scene)
    {
        if (scene.AudioChannels.Any(channel => channel.Path != null) && !admission.Features.HasFlag(GameFeature.Audio))
            throw new PlayerShellException("Звук не разрешён для этого контрольного проекта.");
        foreach (var key in audio.Keys.ToArray())
        {
            if (scene.AudioChannels.Any(c => c.Channel == key && c.Path != null && c.Version == audio[key].Version)) continue;
            audio[key].Player.Dispose();
            audio.Remove(key);
        }
        foreach (var channel in scene.AudioChannels)
        {
            if (channel.Path == null) continue;
            double level = channel.Channel is "music" or "ambient" ? preferences.MusicVolume : preferences.SoundVolume;
            double volume = Math.Clamp(level * scene.MasterVolume * channel.Volume, 0, 1);
            if (audio.TryGetValue(channel.Channel, out var current)) { current.Player.Volume = volume; continue; }
            var player = new GameAudioPlayer
            {
                Backend = launch.Project.Engine.Performance.AudioBackend,
                BufferProfile = launch.Project.Engine.Performance.AudioBuffer,
                Volume = volume
            };
            audio.Add(channel.Channel, (channel.Version, player));
            player.MediaFailed += (_, _) => Trace("audio-failed");
            player.MediaEnded += (_, _) =>
            {
                if (!audio.TryGetValue(channel.Channel, out var live) || live.Player != player) return;
                if (channel.Loop) { player.Position = TimeSpan.Zero; player.Play(); }
                else { player.Close(); Trace("audio-ended"); }
            };
            player.Open(new Uri(channel.Path));
            player.Play();
            if (player.Source != null) Trace("audio-started");
        }
    }

    private void StopAudio()
    {
        foreach (var channel in audio.Values) channel.Player.Dispose();
        audio.Clear();
    }
}
