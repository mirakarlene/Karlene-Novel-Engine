// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Diagnostics;
using KNE.Editor.UI;

namespace KNE;

internal sealed partial class GraphSession
{
    // Parse the selection once. A half-entered argument can have unbalanced
    // quotes or parentheses, but must never turn into a whole-statement edit.
    private sealed record LuaSlice(string Label,string Before,string After);
    private LuaSlice? luaSlice;
    private void LuaFields(GraphNode n,PropertyFields p)
    {
        var part=n.Lua!;
        if (part.Operation!="continue")
        {
            var slice=luaSlice??=LuaParameter(part) is {} range
                ?new(range.Label,part.Code[..range.Start],part.Code[range.End..])
                :new(part.Operation=="raw"?"Исходный код":"Команда Lua 5.4","","");
            p.Code("luaCode",slice.Label,part.Code[slice.Before.Length..^slice.After.Length],
                text=>n.Lua=part with {Code=slice.Before+text+slice.After});
        }
        if (VisualLuaCatalog.Blocks[part.Operation].HasBody)
            p.Code("luaClose","Закрытие тела",part.Close,text=>n.Lua=part with {Close=text});
        if (part.Operation=="raw")
            p.Button("externalLua","Открыть исходник во внешнем редакторе",()=>panel.Command?.Invoke("graph.raw",n.Id));
    }

    internal GraphNode? RawBlock(string id)=>Selected is {Lua.Operation:"raw"} n && n.Id==id?n:null;

    internal void ImportRaw(GraphNode block,string code)
    {
        if (RawBlock(block.Id)!=block || block.Lua!.Code==code) return;
        properties.Forget("luaCode");
        Edit("luaCode",code);
    }

    private static (int Start, int End, string Label)? LuaParameter(LuaBlockSettings part)
    {
        if (part.Operation=="raw") return null;
        var tokens = LuaSyntax.Parse(part.Code).Where(token => token.Kind != LuaTokenKind.Comment).ToArray();
        if (part.Operation is "if" or "while" && tokens.Length >= 3)
            return (tokens[1].Start, tokens[^2].End, "Условие");
        if (part.Operation is "number" or "string" or "boolean" or "nil" && tokens.Length >= 3 &&
            part.Code[tokens[^2].Start..tokens[^2].End] == "=")
            return (tokens[^1].Start, tokens[^1].End, "Значение");
        if (VisualLuaCatalog.Blocks[part.Operation].Symbol is not { } symbol) return null;
        string[] name = symbol.Split('.');
        for (int i = 0; i < tokens.Length; i++)
        {
            if (part.Code[tokens[i].Start..tokens[i].End] != name[0]) continue;
            int opening = i + 1;
            if (name.Length == 2)
            {
                if (i + 2 >= tokens.Length || part.Code[tokens[i + 1].Start..tokens[i + 1].End] != "." ||
                    part.Code[tokens[i + 2].Start..tokens[i + 2].End] != name[1]) continue;
                opening += 2;
            }
            if (opening < tokens.Length && part.Code[tokens[opening].Start] == '(' && tokens[opening].Partner is int end)
                return (tokens[opening].End, end, "Аргументы");
        }
        return null;
    }
}

internal sealed partial class Workspace
{
    private void ExternalLua(string id)
    {
        if (session.ActiveDocument is not {Graph:{} graph} document || graph.RawBlock(id) is not {} node) return;
        string file=Path.Combine(Path.GetTempPath(),"kne-raw-lua-"+Guid.NewGuid().ToString("N")+".lua");
        using var created=new FileStream(file,FileMode.CreateNew,FileAccess.Write);
        try
        {
            using (var writer=new StreamWriter(created)) writer.Write(node.Lua!.Code);
            Process.Start(EditorLauncher.CreateStartInfo(preferences.EditorPath,file))?.Dispose();
            var dialog=new NoticeSheet(new("Исходный код Lua",
                "Сохраните изменения во внешнем редакторе и нажмите «ОК», чтобы обновить блок.",
                NoticeIcon.None,NoticeButtons.OkCancel),Colors);
            if (Dialog(dialog,520,260)!="ok" || session.ActiveDocument!=document) return;
            PathSafety.RejectLinks(file);
            using var reader=new StreamReader(file);
            if (reader.BaseStream.Length>8*1024*1024) throw new InvalidDataException("Исходник больше 8 МБ.");
            graph.ImportRaw(node,reader.ReadToEnd());
        }
        finally
        {
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e.Message); }
        }
    }

    private void CheckLua(Document document)
    {
        string message;
        string? node=null;
        try
        {
            string snapshot=document.Source;
            var lines=new Dictionary<string,int>();
            var result=Run("Проверка Visual Lua…",async token=>
            {
                var chunk=VisualLuaCompiler.Compile(GraphDocument.Parse(snapshot),lines);
                // The syntax worker loads the chunk but never calls it.
                await using var check=new SyntaxCheckSession();
                return await check.CheckAsync(chunk,token);
            });
            if (result.Error!=null && result.Line is int line)
                node=lines.Where(p=>p.Value<=line).OrderByDescending(p=>p.Value).FirstOrDefault().Key;
            message=result.Error??"Компиляция Lua 5.4 завершена успешно. Сценарий не запускался.";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            node=e.Data["KNE.VisualLua.NodeId"] as string;
            message=e.Message;
        }
        if (session.ActiveDocument!=document) return;
        if (node!=null) document.Graph!.RevealNode(node);
        document.View.Status=message;
        Panel.Layout();
        Dialog(new LuaReport(document.Title,message,Colors),650,360,400,240);
    }
}
