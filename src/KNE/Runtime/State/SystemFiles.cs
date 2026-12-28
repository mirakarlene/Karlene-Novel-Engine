// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text;
using System.Text.Json;

namespace KNE;

internal static class SystemFiles
{
    // Path resolution and consent belong to the host. Both players use
    // the same encoding, size limits and units after validating the path.
    internal static SystemReply Access(SystemCall call, string path, CancellationToken token, bool replace = false)
    {
        const int textLimit = 1_048_576;
        switch (call.Operation)
        {
            case "read_text_file":
            {
                using var source = File.OpenRead(path);
                if (replace) RejectAliases(source);
                if (source.Length > textLimit) throw new InvalidDataException("Текстовый файл больше 1 МБ.");
                var data = new byte[(int)source.Length];
                source.ReadExactly(data);
                string value = new UTF8Encoding(false, true).GetString(data);
                return SystemReply.From(value.StartsWith('\uFEFF') ? value[1..] : value);
            }
            case "write_text_file":
            {
                string content = String(call, 1);
                long bytes = Encoding.UTF8.GetByteCount(content);
                string mode = String(call, 2, "write");
                if (mode is not ("write" or "append")) throw new ArgumentException("Укажите write или append.");
                if (mode == "append" && File.Exists(path)) bytes += new FileInfo(path).Length;
                if (bytes > textLimit) throw new InvalidDataException("Текстовый файл больше 1 МБ.");
                if (replace)
                {
                    // Never overwrite the contents of another file through a hard link.
                    string temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
                    var staging = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    try
                    {
                        using (staging)
                        {
                            if (mode == "append" && File.Exists(path))
                            {
                                using var old = File.OpenRead(path);
                                RejectAliases(old);
                                if (old.Length + Encoding.UTF8.GetByteCount(content) > textLimit)
                                    throw new InvalidDataException("Текстовый файл больше 1 МБ.");
                                old.CopyTo(staging);
                            }
                            staging.Write(Encoding.UTF8.GetBytes(content));
                        }
                        File.Move(temp, path, overwrite: true);
                    }
                    finally { File.Delete(temp); }
                }
                else if (mode == "append") File.AppendAllText(path, content);
                else File.WriteAllText(path, content);
                break;
            }
            case "path_exists": return SystemReply.From(File.Exists(path) || Directory.Exists(path));
            case "file_size":
            {
                double unit = String(call, 1, "bytes") switch
                {
                    "bytes" => 1, "kib" => 1024, "mib" => 1_048_576, "gib" => 1_073_741_824,
                    _ => throw new ArgumentException("Укажите bytes, kib, mib или gib.")
                };
                return SystemReply.From(new FileInfo(path).Length / unit);
            }
            case "list_files":
            {
                var files = new List<string>();
                foreach (string file in Directory.EnumerateFiles(path))
                {
                    token.ThrowIfCancellationRequested();
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                    if (files.Count == 10_000) throw new InvalidDataException("В папке больше 10 000 файлов.");
                    files.Add(Path.GetFileName(file));
                }
                files.Sort(StringComparer.OrdinalIgnoreCase);
                return SystemReply.From(files);
            }
            case "create_folder": Directory.CreateDirectory(path); break;
            default: throw new ArgumentException("Неизвестная файловая команда.");
        }
        return SystemReply.From<object?>(null);
    }

    // Reject a hard-linked script or slot even if its second name is
    // under data. Query the actual opened handle before reading any byte.
    private static void RejectAliases(FileStream file)
    {
        if (!GetFileInformationByHandle(file.SafeFileHandle, out var info) || info.Links != 1)
            throw new IOException("Ожидается обычный файл без жёстких ссылок.");
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct FileInfoByHandle
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Modified;
        public uint Volume, High, Low, Links, IndexHigh, IndexLow;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, out FileInfoByHandle info);

    internal static JsonElement Arg(SystemCall call, int index)
    {
        if (call.Arguments.ValueKind == JsonValueKind.Array && index < call.Arguments.GetArrayLength())
            return call.Arguments[index];
        throw new ArgumentException("Не задан аргумент " + (index + 1) + ".");
    }

    internal static string String(SystemCall call, int index, string? fallback = null)
    {
        if (fallback != null && call.Arguments.ValueKind == JsonValueKind.Array && index >= call.Arguments.GetArrayLength())
            return fallback;
        var value = Arg(call, index);
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new ArgumentException("Аргумент должен быть строкой.");
    }
}
