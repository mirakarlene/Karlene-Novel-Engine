// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Lidara.UI.Core;

namespace Lidara.UI.Platform.Windows;

/// <summary>Visual run order from the Windows ICU library. Offsets refer to the original UTF-16 text.</summary>
public static partial class WindowsBidi
{
    /// <summary>Resolve a line with an explicit paragraph direction, including neutral characters and numbers.</summary>
    public static unsafe IReadOnlyList<UiBidiRun> Resolve(string text, int start, int length, bool rtl)
    {
        var line = text.AsSpan(start, length);
        if (line.IsEmpty) return Array.Empty<UiBidiRun>();
        // ICU borrows the text until the paragraph is closed. Pin the entire
        // operation, including access to the resolved visual runs.
        fixed (char* data = line)
        {
            nint bidi = ubidi_open();
            if (bidi == 0) throw new OutOfMemoryException();
            try
            {
                int status = 0;
                ubidi_setPara(bidi, data, length, (byte)(rtl ? 1 : 0), 0, ref status);
                int count = ubidi_countRuns(bidi, ref status);
                if (status > 0 || count < 0) throw new InvalidOperationException($"ICU bidi failure {status}.");
                var result = new UiBidiRun[count];
                for (int i = 0; i < count; i++)
                {
                    int direction = ubidi_getVisualRun(bidi, i, out int offset, out int size);
                    result[i] = new(start + offset, size, direction == 1);
                }
                return result;
            }
            finally { ubidi_close(bidi); }
        }
    }

    [LibraryImport("icu.dll")] private static partial nint ubidi_open();
    [LibraryImport("icu.dll")] private static partial void ubidi_close(nint bidi);
    [LibraryImport("icu.dll")] private static unsafe partial void ubidi_setPara(nint bidi, char* text,
        int length, byte level, nint levels, ref int status);
    [LibraryImport("icu.dll")] private static partial int ubidi_countRuns(nint bidi, ref int status);
    [LibraryImport("icu.dll")] private static partial int ubidi_getVisualRun(nint bidi, int index, out int start, out int length);
}
