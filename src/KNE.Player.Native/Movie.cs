// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using KNE.Graphics.Sdl;

namespace KNE.Player.Native;

// IMFPMediaPlayerCallback from mfplay.h. The free-threaded callback only
// signals tasks. SDL, the child HWND and COM teardown stay on the owner STA.
[ComVisible(true), Guid("766C8FFB-5FDB-4FEA-A28D-B912996F51BD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMovieEvents
{
    [PreserveSig] void OnMediaPlayerEvent(nint header);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed partial class Movie : IMovieEvents
{
    private readonly TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private nint child, player;
    private double x, y, width = 1280, height = 720;
    private WindowKey? skip = WindowKey.Escape;

    public void OnMediaPlayerEvent(nint header)
    {
        // MFP_EVENT_HEADER starts with two 32-bit fields, event and HRESULT.
        int kind = Marshal.ReadInt32(header), result = Marshal.ReadInt32(header, 4);
        if (result < 0 || kind == 10)
        {
            var error = new IOException($"Media Foundation HRESULT 0x{result:X8}");
            if (!opened.TrySetException(error)) finished.TrySetException(error);
        }
        else if (kind == 6) opened.TrySetResult(); // MEDIAITEM_SET
        else if (kind == 11) finished.TrySetResult(); // PLAYBACK_ENDED
    }

    internal void Key(WindowInput input)
    {
        if (input.Action == WindowAction.Key && skip == input.Key && !input.Repeat &&
            !input.Control && !input.Alt && !input.Shift && !input.Win)
        {
            opened.TrySetCanceled();
            finished.TrySetResult();
        }
    }

    internal void Resize(int w, int h)
    {
        if (child == 0 || w <= 0 || h <= 0) return;
        double scale = Math.Min(w / 1280d, h / 720d);
        if (MoveWindow(child, (int)((w-1280*scale)/2+x*scale), (int)((h-720*scale)/2+y*scale),
            Math.Max(1,(int)(width*scale)), Math.Max(1,(int)(height*scale)), 1) == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        if (player != 0 && opened.Task.IsCompletedSuccessfully) Invoke(UpdateVideo);
    }

    internal async Task PlayAsync(nint parent, int w, int h, string path, JsonElement args, float volume, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        int count = args.GetArrayLength();
        if (count is 5 or 6)
        {
            x = args[1].GetDouble(); y = args[2].GetDouble();
            width = args[3].GetDouble(); height = args[4].GetDouble();
            if (!(x >= 0 && y >= 0 && width > 0 && height > 0 && x + width <= 1280 && y + height <= 720))
                throw new InvalidDataException("Недопустимая область видео.");
        }
        if (count is 2 or 6)
            skip = args[count-1].ValueKind switch
            {
                JsonValueKind.False => null,
                JsonValueKind.True => WindowKey.Escape,
                JsonValueKind.String when args[count-1].GetString() == "Escape" => WindowKey.Escape,
                _ => throw new InvalidDataException("Неизвестная клавиша пропуска видео.")
            };

        // A disabled, non-activating child keeps keyboard focus and the only
        // top-level window in SDL. DestroyWindow must run on its creator thread.
        child = CreateWindowExW(0x08000000, "STATIC", "", 0x58000004, 0,0,1,1, parent,0,0,0);
        if (child == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            Resize(w,h);
            Marshal.ThrowExceptionForHR(MFPCreateMediaPlayer(path, 0, 1, this, child, out player));
            try { await opened.Task.WaitAsync(TimeSpan.FromSeconds(15), token); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && finished.Task.IsCompletedSuccessfully) { return; }
            SetVolume(volume);
            Invoke(Play);
            await finished.Task.WaitAsync(token);
        }
        finally
        {
            if (player != 0)
            {
                Call(Shutdown);
                Marshal.Release(player);
                player = 0;
            }
            DestroyWindow(child);
            child = 0;
            GC.KeepAlive(this);
        }
    }

    // IMFPMediaPlayer slots including IUnknown. These three methods have
    // identical HRESULT(void) signatures. SetVolume takes a single float.
    private const int Play = 3, UpdateVideo = 32, Shutdown = 38;
    private unsafe int Call(int slot) => ((delegate* unmanaged[Stdcall]<nint,int>)(*(nint**)player)[slot])(player);
    private void Invoke(int slot) => Marshal.ThrowExceptionForHR(Call(slot));
    private unsafe void SetVolume(float volume) =>
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint,float,int>)(*(nint**)player)[20])(player,volume));

    [DllImport("mfplay", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MFPCreateMediaPlayer(string url, int play, uint flags,
        [MarshalAs(UnmanagedType.Interface)] IMovieEvents events, nint hwnd, out nint result);
    [LibraryImport("user32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint ex, string name, string title, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32", SetLastError = true)]
    private static partial int MoveWindow(nint hwnd, int x, int y, int width, int height, int repaint);
    [LibraryImport("user32")]
    private static partial int DestroyWindow(nint hwnd);
}
