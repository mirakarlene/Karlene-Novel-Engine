// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;

namespace Lidara.UI.Platform.Windows;

/// <summary>Unicode clipboard for a live owner window. The host checks consent before a scripted read.</summary>
public static class WindowsClipboard
{
    private const uint UnicodeText = 13;

    /// <summary>Returns null if unavailable. Rejects oversized input before copying it into managed memory.</summary>
    public static unsafe string? Read(nint owner, int limit = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        if (!OpenClipboard(owner)) return null;
        try
        {
            nint block = GetClipboardData(UnicodeText);
            if (block == 0) return null;
            var size = GlobalSize(block) / 2;
            var address = GlobalLock(block);
            if (address == 0) return null;
            try
            {
                // CF_UNICODETEXT may come from another process. Bound the
                // terminator search by the actual allocation, even for bad data.
                int count = (int)Math.Min((ulong)size, Math.Min((ulong)limit + 1, int.MaxValue));
                var text = new ReadOnlySpan<char>((void*)address, count);
                int end = text.IndexOf('\0');
                if (end < 0 && count > limit) throw new InvalidDataException("Clipboard text exceeds the limit.");
                return end < 0 ? null : new string(text[..end]);
            }
            finally { GlobalUnlock(block); }
        }
        finally { CloseClipboard(); }
    }

    /// <summary>Copies Unicode text using the supplied owner HWND. Returns false if the clipboard is unavailable.</summary>
    public static unsafe bool Write(nint owner, string text)
    {
        if (owner == 0 || text.Contains('\0')) return false;
        nint block = GlobalAlloc(2, checked((nuint)(text.Length + 1) * 2));
        if (block == 0) return false;
        try
        {
            nint address = GlobalLock(block);
            if (address == 0) return false;
            try
            {
                var buffer = new Span<char>((void*)address, text.Length + 1);
                text.CopyTo(buffer);
                buffer[^1] = '\0';
            }
            finally { GlobalUnlock(block); }
            if (!OpenClipboard(owner)) return false;
            try
            {
                if (!EmptyClipboard() || SetClipboardData(UnicodeText, block) == 0) return false;
                block = 0; // The system owns the allocation only after a successful transfer.
                return true;
            }
            finally { CloseClipboard(); }
        }
        finally { if (block != 0) GlobalFree(block); }
    }

    [DllImport("user32")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32")] private static extern bool CloseClipboard();
    [DllImport("user32")] private static extern bool EmptyClipboard();
    [DllImport("user32")] private static extern nint SetClipboardData(uint format, nint block);
    [DllImport("user32")] private static extern nint GetClipboardData(uint format);
    [DllImport("kernel32")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32")] private static extern nint GlobalFree(nint block);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint block);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint block);
    [DllImport("kernel32")] private static extern nuint GlobalSize(nint block);
}
