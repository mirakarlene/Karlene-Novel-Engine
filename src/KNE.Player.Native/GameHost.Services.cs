// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KNE.Player.UI;
using Lidara.UI.Platform.Windows;

namespace KNE.Player.Native;

internal sealed partial class GameHost
{
    private TaskCompletionSource<bool>? prompt;
    private static readonly PageItem[] Permission = GamePages.Confirmation("Разрешение игрока",
        "Эта сцена будет запрашивать доступ к внешним функциям. Разрешить?\n\nБраузер, буфер обмена и снимок окна игры.",
        "Да", "Нет");
    private int questions, reads;
    private Movie? movie;
    private string profile = "";
    private readonly Dictionary<string, Track> channels = [];
    private sealed class Track(long version, WaveStream reader, SampleChannel gain, IWavePlayer? output) : IDisposable
    {
        public long Version => version;
        public void Update(double volume, bool paused)
        {
            gain.Volume = (float)Math.Clamp(volume, 0, 1);
            if (paused) output?.Pause();
            else if (output?.PlaybackState == PlaybackState.Paused) output.Play();
        }
        public void Dispose()
        {
            try { output?.Dispose(); }
            finally { reader.Dispose(); }
        }
    }

    private void OpenProfile()
    {
        if (!project.Full) return;
        // A verification run must never grant consent in a user's profile.
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(project.Root.ToUpperInvariant())))[..24];
        profile = verification != null ? Directory.CreateTempSubdirectory("kne-player-").FullName :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KNE", "persistent", key);
    }

    private void CloseProfile()
    {
        StopSound();
        if (verification == null || profile.Length == 0) return;
        // Only this run's private, flat directory is eligible for cleanup.
        foreach (var path in Directory.EnumerateFiles(profile)) File.Delete(path);
        Directory.Delete(profile);
    }

    private Task<SystemReply> RequestAsync(SystemCall call, CancellationToken token)
    {
        // WorkerClient reads on a pool thread. Only the video STA may touch
        // the modal, its input scope, the HWND or the native clipboard.
        var reply = new TaskCompletionSource<SystemReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.Post(async _ =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                reply.TrySetResult(await HandleRequest(call, token));
            }
            catch (Exception ex) { reply.TrySetException(ex); }
        }, null);
        return reply.Task;
    }

    private async Task<SystemReply> HandleRequest(SystemCall call, CancellationToken token)
    {
        if (project.Full && call.Operation == "show_video" && call.Arguments.ValueKind == JsonValueKind.Array &&
            call.Arguments.GetArrayLength() is 1 or 2 or 5 or 6)
        {
            string path = project.MediaPath(call.Arguments[0].GetString()!);
            movie = new();
            try
            {
                var size = Window.Metrics();
                var playback = movie.PlayAsync(hwnd, (int)Math.Round(size.Width * size.DpiX), (int)Math.Round(size.Height * size.DpiY), path, call.Arguments,
                    verification == null ? (float)preferences.SoundVolume : 0, token);
                if (verification == "--verify-media-close")
                {
                    Console.WriteLine("video-close");
                    ControlRoute.Close();
                }
                await playback;
                if (verification != null) Console.WriteLine("video-ended");
                return SystemReply.From<object?>(null);
            }
            finally { movie = null; pump.BeginInputScope(); }
        }
        if (!project.Full || call.Arguments.ValueKind != JsonValueKind.Array)
            return SystemReply.Failure("Системная команда недоступна.");
        switch (call.Operation)
        {
            case "persistent_set" when call.Arguments.GetArrayLength() == 2 && call.Arguments[0].GetString() == "last":
                if (verification == "--verify-uia" && call.Arguments[1].GetString() != "UIA")
                    throw new InvalidDataException("Incorrect UIA value");
                // Match WPF local persistent storage. Consent stays outside the
                // project so a downloaded project cannot grant itself access.
                new PersistentGameStore(saves.DirectoryPath).Set("last", call.Arguments[1]);
                return SystemReply.From<object?>(null);
            case "clipboard_read":
                var consent = new GameSystemConsent(profile, rememberDenial: false);
                if (!await consent.AllowAsync("external", () => AskOnOwner(token), token))
                    return SystemReply.Failure("Игрок запретил доступ к внешним функциям.");
                token.ThrowIfCancellationRequested();
                reads++;
                return SystemReply.From(verification != null ? "KNE test" : WindowsClipboard.Read(hwnd, 262144) ?? "");
            default:
                return SystemReply.Failure("Системная команда недоступна.");
        }
    }

    private Task<bool> AskOnOwner(CancellationToken token)
    {
        // Consent storage is asynchronous and may resume on a pool thread.
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.Post(_ =>
        {
            if (token.IsCancellationRequested || prompt != null || lifetime.IsCancellationRequested)
            {
                pending.TrySetCanceled();
                return;
            }
            try
            {
                questions++;
                prompt = pending;
                pump.BeginInputScope();
                ready = true;
                Paint();
                if (verification == "--verify-uia") Console.WriteLine("uia prompt");
                else if (verification != null) ControlRoute.Permission(questions, menu.FocusedAction, verification);
            }
            catch (Exception ex) { failure = ex; lifetime.Cancel(); pending.TrySetException(ex); }
        }, null);
        return pending.Task.WaitAsync(token);
    }

    private void StopSound()
    {
        foreach (var channel in channels.Values) channel.Dispose();
        channels.Clear();
    }

    private void SyncAudio(SceneSnapshot scene)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        foreach (var name in channels.Keys.ToArray())
            if (!scene.AudioChannels.Any(c => c.Channel == name && c.Version == channels[name].Version))
            {
                channels[name].Dispose();
                channels.Remove(name);
            }
        foreach (var item in scene.AudioChannels)
        {
            if (item.Path == null) continue;
            bool start = !channels.TryGetValue(item.Channel, out var track);
            if (start)
            {
                string path = project.MediaPath(item.Path);
                WaveStream reader = path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
                    ? new WaveFileReader(path) : new MediaFoundationReader(path);
                IWavePlayer? output = null;
                try
                {
                    var gain = new SampleChannel(reader, forceStereo: false);
                    if (verification == null)
                    {
                        output = new WaveOut { BufferMilliseconds = 75, NumberOfBuffers = 2 };
                        output.Init(gain.ToWaveProvider());
                        // A late completion must not restart a replaced or paused channel.
                        output.PlaybackStopped += (_, e) => owner.Post(_ =>
                        {
                            if (e.Exception == null && item.Loop && !lifetime.IsCancellationRequested &&
                                channels.GetValueOrDefault(item.Channel) == track)
                            {
                                reader.Position = 0;
                                if (!HasPage) output.Play();
                            }
                        }, null);
                    }
                    else if (verification is "--verify-media" or "--verify-media-close")
                    {
                        // Test the actual playback provider without opening an audio device.
                        float[] samples = new float[256];
                        int n, count = 0, crossings = 0;
                        float last = 0, peak = 0;
                        while ((n = gain.Read(samples)) > 0)
                        {
                            if ((count += n) > 8000) throw new InvalidDataException("Длина сигнала.");
                            foreach (float sample in samples.AsSpan(0, n))
                            {
                                if (last <= 0 && sample > 0) crossings++;
                                peak = Math.Max(peak, Math.Abs(sample));
                                last = sample;
                            }
                        }
                        if (count != 8000 || peak is < .061f or > .064f || crossings != 440 || gain.WaveFormat.SampleRate != 8000)
                            throw new InvalidDataException($"PCM {count} {peak} {crossings}");
                        Console.WriteLine($"pcm {item.Channel} {count} {crossings}");
                    }
                    else if (gain.Read(new float[128]) == 0) throw new InvalidDataException("Пустая аудиодорожка.");
                    channels[item.Channel] = track = new(item.Version, reader, gain, output);
                    track.Update(item.Volume * scene.MasterVolume * (item.Channel == "music"
                        ? preferences.MusicVolume : preferences.SoundVolume), HasPage);
                    if (!HasPage) output?.Play();
                }
                catch { channels.Remove(item.Channel); output?.Dispose(); reader.Dispose(); throw; }
            }
            else track!.Update(item.Volume * scene.MasterVolume *
                (item.Channel == "music" ? preferences.MusicVolume : preferences.SoundVolume), HasPage);
        }
    }
}
