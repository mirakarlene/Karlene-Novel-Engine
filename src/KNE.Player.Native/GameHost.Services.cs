// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Runtime.InteropServices;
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
    private string profile = "";
    private GCHandle sound;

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
        foreach (var name in new[] { GameSystemConsent.FileName, "persistent" })
            File.Delete(Path.Combine(profile, name));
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
        if (!project.Full || call.Arguments.ValueKind != JsonValueKind.String)
            return SystemReply.Failure("Системная команда недоступна.");
        switch (call.Operation)
        {
            case "persistent_set":
                if (verification == "--verify-uia" && call.Arguments.GetString() != "UIA")
                    throw new InvalidDataException("Incorrect UIA value");
                new PersistentGameStore(profile).Set("last", call.Arguments);
                return SystemReply.From(true);
            case "play_sound" when call.Arguments.GetString() == "game/tone.wav":
                // Only the reviewed in-memory PCM clip is supported here.
                // Keep its bytes pinned until the asynchronous sound stops.
                if (verification == null)
                {
                    StopSound();
                    sound = GCHandle.Alloc(project.Tone, GCHandleType.Pinned);
                    if (!PlaySoundW(sound.AddrOfPinnedObject(), 0, 0x0007))
                        throw new IOException("Не удалось воспроизвести звук.");
                }
                return SystemReply.From(true);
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
        if (!sound.IsAllocated) return;
        PlaySoundW(0, 0, 0);
        sound.Free();
    }

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern bool PlaySoundW(nint data, nint module, uint flags);
}
