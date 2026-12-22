// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace KNE;

/// <summary>Bridge project files and host drafts to the portable Visual Lua converter.</summary>
internal static class VisualLua
{
    internal const string LayoutDirectory = ".kne-vlua-layout";

    internal static string ReadProjectSource(string path)
        => PrepareProjectSource(path, ScriptProtection.ReadText(path));

    internal static string PrepareProjectSource(string path, string text)
    {
        if (!ScriptPaths.IsVisualLuaPath(path)) return text;
        var graph = VisualScript.Parse(text);
        if (!graph.IsVisualLua) throw new InvalidDataException("Для .vlua нужна блок-схема Visual Lua.");
        return graph.Compile();
    }

    internal static string ResolveTwin(string path)
    {
        if (!File.Exists(path) && ScriptPaths.IsLuaPath(path))
        {
            string twin = Path.ChangeExtension(path, ScriptPaths.IsVisualLuaPath(path) ? ".lua" : ".vlua");
            if (File.Exists(twin)) return twin;
        }
        return path;
    }

    internal static VisualScript ParseSource(string source)
    {
        var draft = VisualLuaDraft<ScriptNode>.Parse(source);
        return new VisualScript
        {
            IsVisualLua = true, Nodes = draft.Nodes,
            LuaTrailingSource = draft.LuaTrailingSource, LuaComments = draft.LuaComments
        };
    }

    internal static string Compile(VisualScript graph, Dictionary<string, int>? lines = null) =>
        VisualLuaCompiler.Compile(graph, lines);
}
