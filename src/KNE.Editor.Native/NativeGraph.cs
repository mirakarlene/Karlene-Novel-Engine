// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace KNE;

internal static class NativeGraph
{
    internal static ScriptCompilation CompileScene(this GraphDocument graph) => new ScriptCompiler().Compile(graph);
    internal static string Compile(this GraphDocument graph) =>
        graph.IsVisualLua ? VisualLuaCompiler.Compile(graph) : graph.CompileScene().Source;

    internal static GraphDocument ReadShaderSource(string root,string relative)
    {
        if (!ScriptPaths.IsShaderPath(relative)) throw new InvalidDataException("Ожидается файл .kneshader.");
        var file=PathSafety.ResolveRelative(root,relative);
        if (new FileInfo(file).Length>2*1024*1024) throw new InvalidDataException("Шейдер больше 2 МБ.");
        return GraphDocument.Parse(File.ReadAllText(file));
    }

    internal static ShaderCompilation ReadShader(string root,string relative) =>
        CompileShader(ReadShaderSource(root,relative),root,relative);

    internal static ShaderCompilation CompileShader(GraphDocument graph,string root,string relative) =>
        ShaderCompiler.Compile(graph,relative,container=>
        {
            var path=((GraphNode)container).Path;
            var key=Path.GetRelativePath(root,PathSafety.ResolveRelative(root,path)).Replace('\\','/');
            return new ShaderInclude(key,()=>ReadShaderSource(root,key));
        },null,node=>GraphSession.Title((GraphNode)node));
}

internal static class GameSystemServices
{
    // Match the unpackaged player. Editing a project never redirects saves
    // through the manifest of a previously exported game.
    internal static (string Slots,string Local,string Profile) PersistentDirectories(string root,string slots)
    {
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..24];
        return (slots,PathSafety.ResolveRelative(root,"saves"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNE","persistent",key));
    }

    internal static string For(this (string Slots,string Local,string Profile) locations,string location) =>
        location switch { "appdata"=>locations.Profile, "local"=>locations.Local, _=>locations.Slots };
}

internal static class GameConsoleShortcut
{
    internal static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length>60) throw new InvalidDataException("Укажите сочетание клавиш.");
        var parts=input.Split('+',StringSplitOptions.TrimEntries);
        if (parts[..^1].Any(m=>m is not ("Ctrl" or "Shift" or "Alt")) ||
            parts.Distinct().Count()!=parts.Length || input is "Alt+F4" or "F11" || parts[^1].Length==0)
            throw new InvalidDataException("Недопустимое сочетание для консоли.");
        return string.Join('+',parts);
    }
}

public sealed record PluginDialogue(string Id,string Speaker,string Text);

public static partial class PluginDialogues
{
    // Reuse Skia's PDF backend to keep the export independent of MigraDoc-WPF.
    private static byte[] ExportPdf(IReadOnlyList<PluginDialogue> rows)
    {
        using var buffer=new MemoryStream();
        using var document=SKDocument.CreatePdf(buffer);
        using var face=SKTypeface.FromFamilyName("Segoe UI");
        using var font=new SKFont(face,11);
        using var ink=new SKPaint{Color=SKColors.Black,IsAntialias=true};
        var page=document.BeginPage(595,842);
        float y=48;
        foreach (var row in rows)
        {
            foreach(var line in (row.Speaker+"\n"+row.Text).ReplaceLineEndings("\n").Split('\n'))
            {
                var chunk=new StringBuilder();
                foreach(var rune in line.EnumerateRunes())
                {
                    if (chunk.Length>0 && font.MeasureText(chunk.ToString()+rune)>515)
                    {
                        Print(chunk.ToString());
                        chunk.Clear();
                    }
                    chunk.Append(rune.ToString());
                }
                Print(chunk.ToString());
            }
            y+=8;
        }
        document.EndPage();
        document.Close();
        return buffer.ToArray();

        void Print(string text)
        {
            if (y>800)
            {
                document.EndPage();
                page=document.BeginPage(595,842);
                y=48;
            }
            page.DrawText(text,40,y,SKTextAlign.Left,font,ink);
            y+=16;
        }
    }
}
