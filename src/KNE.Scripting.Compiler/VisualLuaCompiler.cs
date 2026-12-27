// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;

namespace KNE;

/// <summary>Convert Lua text and Visual Lua drafts without a project, Lua VM or file system.</summary>
public static class VisualLuaCompiler
{
    public static GraphDocument ParseSource(string source)
    {
        var draft = VisualLuaDraft<GraphNode>.Parse(source);
        return new GraphDocument
        {
            IsVisualLua = true, Nodes = draft.Nodes,
            LuaTrailingSource = draft.LuaTrailingSource, LuaComments = draft.LuaComments
        };
    }

    /// <summary>Emit the supplied revision synchronously, optionally mapping block IDs to one-based Lua lines.</summary>
    public static string Compile(GraphDocumentData graph, IDictionary<string, int>? lines = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (!graph.IsVisualLua) throw new InvalidDataException("Для .vlua нужна блок-схема Visual Lua.");
        graph.ValidateStructure();
        var commands = graph.GetNodes();
        var roots = commands.Where(node => node.Kind == ScriptNodeKind.Start).ToArray();
        if (roots.Length != 1) throw new InvalidDataException("В схеме Lua нужен один блок «Начало».");
        var nodes = commands.ToDictionary(node => node.Id, StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal) { roots[0].Id };
        bool hasContinue = commands.Any(node => node.Lua?.Operation == "continue");
        var code = new StringBuilder();
        int newlines = 0;
        var comments = (graph.LuaComments ?? []).ToLookup(placement => (placement.Node, placement.Part));
        var imported = (graph.LuaComments ?? []).Select(placement => placement.Id).ToHashSet();
        foreach (var note in commands.Where(node => node.Kind == ScriptNodeKind.Comment && !imported.Contains(node.Id)))
            Append(LuaCommentAnchors.Encode(note.Text, inline: false) + "\n");
        Emit(roots[0].Next, null,roots[0].Id);
        if (commands.FirstOrDefault(node=>node.Kind!=ScriptNodeKind.Comment && !used.Contains(node.Id)) is {} orphan)
            throw At(orphan.Id,"Соедините все блоки Lua с началом или удалите лишние блоки.");
        return code.Append(WithComments("", "trailing", graph.LuaTrailingSource ?? "")).ToString();

        // Count each fragment once. A preview must include inserted labels and comments
        // in subsequent offsets, but a text-only export needs no line map at all.
        void Append(string fragment)
        {
            code.Append(fragment);
            if (lines != null) newlines += fragment.AsSpan().Count('\n');
        }

        string WithComments(string id, string part, string text) =>
            LuaCommentAnchors.Apply(text, comments[(id, part)], nodes);

        // Keep the diagnostic text stable. If the destination no longer
        // exists, only the node owning the broken edge is navigable.
        static InvalidDataException At(string node,string message) =>
            new(message) { Data={["KNE.VisualLua.NodeId"]=node} };

        void Emit(string? id, string? continueLabel, string source, bool allowElseIf = false)
        {
            for (; id != null; source=id,id = nodes[id].Next)
            {
                if (!nodes.TryGetValue(id, out var node) || node.Lua is not { } part)
                    throw At(source,"Связь Visual Lua ведёт к отсутствующему или недопустимому блоку.");
                if (!used.Add(id)) throw At(id,"Ветви Visual Lua должны иметь собственные блоки. Используйте порт «Далее» для общего продолжения.");
                if (part.ElseIf && !allowElseIf) throw At(id,"Ветка elseif должна подключаться к порту «Иначе» предыдущего условия.");
                allowElseIf = false;
                string statement = WithComments(id, "code", part.Code);
                if (lines != null) lines[id] = newlines + (LuaSource.FirstExecutableLine(statement) ?? 1);
                var shape = LuaCommands.Blocks[part.Operation].Shape;
                if (shape == LuaBlockShape.Continue)
                {
                    if (continueLabel == null) throw At(id,"Блок «Следующая итерация» должен находиться внутри цикла.");
                    Append("\ngoto " + continueLabel + "\n");
                    continue;
                }
                Append(statement);
                if (!LuaCommands.Blocks[part.Operation].HasBody) continue;
                if (shape == LuaBlockShape.Loop && hasContinue)
                {
                    string label = "__kne_continue_" + used.Count;
                    Append("\ndo\n");
                    Emit(node.True, label,id);
                    Append("\nend\n::" + label + "::\n");
                }
                else Emit(node.True, shape == LuaBlockShape.Function ? null : continueLabel,id);
                if (shape == LuaBlockShape.If && (node.False != null || part.Otherwise.Length > 0))
                {
                    bool chained = part.Otherwise.Length == 0 && node.False != null &&
                        nodes.TryGetValue(node.False, out var alternative) && alternative.Lua?.ElseIf == true;
                    if (!chained) Append(part.Otherwise.Length > 0 ? WithComments(id, "else", part.Otherwise) : "\nelse\n");
                    Emit(node.False, continueLabel,id,chained);
                }
                Append(WithComments(id, "close", part.Close));
            }
        }
    }
}
