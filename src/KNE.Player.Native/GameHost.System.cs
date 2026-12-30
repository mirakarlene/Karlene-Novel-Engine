// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using KNE.Player.UI;
using Lidara.UI.Platform.Windows;
using static KNE.SystemFiles;

namespace KNE.Player.Native;

internal sealed partial class GameHost
{
    private PersistentGameStore persistent = null!;
    private TaskCompletionSource? resumePause;
    private PageItem[] question = Permission;

    private async Task<SystemReply> InvokeService(SystemCall call, CancellationToken token)
    {
        var consent = new GameSystemConsent(profile, rememberDenial: false);
        if (call.Operation == "open_browser")
        {
            if (!project.AllowNetwork) return SystemReply.Failure("Внешние ссылки запрещены параметрами проекта.");
            if (!Uri.TryCreate(String(call,0),UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https") ||
                string.IsNullOrEmpty(uri.Host)) return SystemReply.Failure("Нужна ссылка HTTP или HTTPS.");
            if (!await consent.AllowAsync("external", () => AskOnOwner(token), token))
                return SystemReply.Failure("Игрок запретил доступ к внешним функциям.");
            token.ThrowIfCancellationRequested();
            if (verification == null)
            {
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
                    { UseShellExecute = true });
            }
            return SystemReply.From(true);
        }
        if (LuaSystemFunctions.FileOperations.Contains(call.Operation) || call.Operation == "take_screenshot")
        {
            // Validate before asking. Never reuse consent granted to WPF's
            // wider file APIs, and never let a test write into the project.
            string root = PathSafety.ResolveRelative(verification == null ? Installation.UserDirectory ?? project.Root : profile, "data");
            string relative = String(call, 0);
            var picture = call.Operation == "take_screenshot" ? Window.Presented : null;
            if (call.Operation == "take_screenshot")
            {
                if (picture == null) throw new InvalidOperationException("Нет кадра игры.");
                if (relative is "" or ".") relative = $"screenshots/game-{Guid.NewGuid():N}.png";
                if (!relative.EndsWith(".png",StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Ожидается PNG.");
            }
            bool listRoot = relative == "." && call.Operation is "path_exists" or "list_files";
            if (!listRoot)
                foreach (string part in relative.Split('/', '\\')) PathSafety.ValidateFileName(part);
            string path = listRoot ? root : PathSafety.ResolveRelative(root, relative);
            if (!await consent.AllowAsync("project-data", () => AskOnOwner(token, GamePages.Confirmation(
                    "Разрешение игрока", "Разрешить чтение и запись файлов в папке data этого проекта?", "Да", "Нет")), token))
                return SystemReply.Failure("Игрок запретил доступ к папке data.");
            if (picture != null)
            {
                if (!await consent.AllowAsync("external", () => AskOnOwner(token), token))
                    return SystemReply.Failure("Игрок запретил снимок.");
                // The consent overlay must not replace the game in the PNG.
                token.ThrowIfCancellationRequested();
                var pixels = Window.CaptureBgra(picture);
                return await Task.Run(() =>
                {
                    using var bitmap = new SKBitmap(picture.Width,picture.Height,SKColorType.Bgra8888,SKAlphaType.Opaque);
                    System.Runtime.InteropServices.Marshal.Copy(pixels,0,bitmap.GetPixels(),pixels.Length);
                    using var png = bitmap.Encode(SKEncodedImageFormat.Png,100);
                    token.ThrowIfCancellationRequested();
                    PathSafety.RejectLinks(path);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var temporary = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
                    var output = File.Open(temporary,FileMode.CreateNew);
                    try
                    {
                        using (output) png.SaveTo(output);
                        File.Move(temporary,path,true);
                    }
                    finally { File.Delete(temporary); }
                    return SystemReply.From(path);
                },token);
            }
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                PathSafety.RejectLinks(root);
                Directory.CreateDirectory(root);
                PathSafety.RejectLinks(path);
                return SystemFiles.Access(call, path, token, replace: true);
            }, token);
        }
        switch (call.Operation)
        {
            case "persistent_set": persistent.Set(String(call, 0), Arg(call, 1)); break;
            case "persistent_get": return SystemReply.From(persistent.Get(String(call, 0)));
            case "persistent_has": return SystemReply.From(persistent.Contains(String(call, 0)));
            case "persistent_delete": persistent.Remove(String(call, 0)); break;
            case "persistent_clear":
                if (!await AskOnOwner(token, GamePages.Confirmation("Сброс persistent",
                    "Очистить все глобальные переменные и счётчик запусков этой игры?", "Да", "Нет"))) return SystemReply.From(false);
                persistent.Clear();
                return SystemReply.From(true);
            case "save_exists": return SystemReply.From(saves.Exists(String(call, 0)));
            case "save_read":
            {
                string key = String(call, 1);
                PersistentGameStore.ValidateKey(key);
                var checkpoint = await LoadOwnedAsync(String(call, 0), token).ConfigureAwait(false);
                return key!=ExtensionSnapshot.Key && checkpoint.State.TryGetProperty(key, out var value)
                    ? SystemReply.From(value) : SystemReply.From<object?>(null);
            }
            case "save_delete":
            {
                string slot = String(call, 0);
                if (saves.Exists(slot))
                {
                    await LoadOwnedAsync(slot, token).ConfigureAwait(false);
                    saves.Delete(slot);
                }
                break;
            }
            case "save_list": return SystemReply.From(await ReadSlotsAsync(token).ConfigureAwait(false));
            case "save_checkpoint":
            {
                var checkpoint = Arg(call, 1).Deserialize<SessionCheckpoint>() ?? throw new InvalidDataException("Пустая точка сохранения.");
                DemandOwnership(checkpoint);
                if (saves.Exists(String(call, 0))) await LoadOwnedAsync(String(call, 0), token);
                await saves.SaveAsync(String(call, 0), await CapturePlayer(checkpoint,token), token).ConfigureAwait(false);
                break;
            }
            case "real_time":
            {
                var now = DateTime.Now;
                return SystemReply.From(new { hour = now.Hour, minute = now.Minute, weekday = ((int)now.DayOfWeek + 6) % 7 + 1 });
            }
            case "real_date":
            {
                var now = DateTime.Today;
                string format = String(call, 0, "dd.MM.yyyy");
                if (format.Length > 80) throw new ArgumentException("Формат даты слишком длинный.");
                return SystemReply.From(new { day = now.Day, month = now.Month, year = now.Year, formatted = now.ToString(format, CultureInfo.InvariantCulture) });
            }
            case "play_time": return SystemReply.From(elapsed.Elapsed.TotalSeconds / 60d);
            case "build_version": return SystemReply.From(project.Configuration.Metadata?.Version ?? "");
            case "build_info":
                var metadata = project.Configuration.Metadata;
                return SystemReply.From(new
                {
                    name = project.Window.Title, version = metadata?.Version ?? "", author = metadata?.Author ?? "",
                    team = metadata?.Team ?? "", format = "vm"
                });
            case "device_info": return SystemReply.From(OperatingSystem.IsWindows() ? "Windows" : System.Runtime.InteropServices.RuntimeInformation.OSDescription);
            case "launch_count": return SystemReply.From(persistent.LaunchCount);
            case "enable_console":
            case "disable_console":
                consoleEnabled = call.Operation == "enable_console";
                if (consoleEnabled.Value) OpenConsole(); else CloseConsole();
                return SystemReply.From(true);
            case "minimize_game":
                if (verification == null) ShowWindow(hwnd, 6);
                return SystemReply.From(true);
            case "fullscreen_game":
            case "windowed_game":
                if (fullscreen != (call.Operation == "fullscreen_game")) ToggleScreen();
                return SystemReply.From(true);
            case "global_pause":
                double duration = Arg(call, 0).GetDouble();
                if (!double.IsFinite(duration) || duration < 0 && duration != -1 || duration > 86400)
                    throw new ArgumentException("Длительность паузы.");
                bool skip = duration == -1 || call.Arguments.GetArrayLength() > 1 && Arg(call, 1).GetBoolean();
                using (var timer = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    if (skip) resumePause = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    try
                    {
                        var wait = Task.Delay(duration < 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(duration), timer.Token);
                        if (!skip || await Task.WhenAny(wait, resumePause!.Task) == wait) await wait;
                    }
                    finally { timer.Cancel(); resumePause = null; }
                }
                break;
            case "clipboard_write":
            case "clipboard_read":
                if (!await consent.AllowAsync("external", () => AskOnOwner(token), token))
                    return SystemReply.Failure("Игрок запретил доступ к внешним функциям.");
                token.ThrowIfCancellationRequested();
                if (call.Operation == "clipboard_write")
                {
                    var text = String(call, 0);
                    if (text.Length > 262144) throw new InvalidDataException("Слишком длинный текст.");
                    return SystemReply.From(verification != null || WindowsClipboard.Write(hwnd, text));
                }
                reads++;
                return SystemReply.From(verification != null ? "KNE test" : WindowsClipboard.Read(hwnd, 262144) ?? "");
            default: return SystemReply.Failure("Системная команда недоступна.");
        }
        return SystemReply.From<object?>(null);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int command);

    private void DemandOwnership(SessionCheckpoint checkpoint)
    {
        if (!string.Equals(checkpoint.ProjectPath, project.SaveIdentity, StringComparison.OrdinalIgnoreCase) ||
            checkpoint.Fingerprint != project.Program.Fingerprint)
            throw new InvalidDataException("Сохранение принадлежит другой игре.");
    }

    private async Task<SessionCheckpoint> LoadOwnedAsync(string slot, CancellationToken token)
    {
        var checkpoint = await saves.LoadAsync(slot, token).ConfigureAwait(false);
        DemandOwnership(checkpoint);
        return checkpoint;
    }

    private async Task<IReadOnlyList<string>> ReadSlotsAsync(CancellationToken token)
    {
        var result = new List<string>();
        foreach (var entry in await saves.ListAsync(token).ConfigureAwait(false))
        {
            if (entry.Damaged) continue;
            try { await LoadOwnedAsync(entry.Slot, token).ConfigureAwait(false); }
            catch (InvalidDataException) { continue; }
            if (result.Count == 10_000) throw new InvalidDataException("Больше 10 000 слотов сохранений.");
            result.Add(entry.Slot);
        }
        return result;
    }
}
