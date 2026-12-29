// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Runtime.CompilerServices;

namespace KNE;

// The shared formula library only needs graph data. Reading a recipe must
// not instantiate the legacy editor or execute any project scripts.
internal static class ProjectGraphSource
{
    internal static async IAsyncEnumerable<(string Path,GraphDocument Graph)> ReadScenesAsync(
        string root,[EnumeratorCancellation] CancellationToken token)
    {
        foreach (var path in ProjectLoader.EnumerateFiles(root,token).Files.Where(ScriptPaths.IsVisualPath))
        {
            token.ThrowIfCancellationRequested();
            GraphDocument graph;
            try
            {
                var source=await ProjectDocumentFile.ReadSourceAsync(PathSafety.EnsureInside(root,path),
                    8*1024*1024,"Граф больше 8 МиБ.",token);
                graph=GraphDocument.Parse(source.Text);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException) { continue; }
            yield return (Path.GetRelativePath(root,path),graph);
        }
    }
}

internal sealed partial class GraphSession
{
    internal GraphNode? FormulaTarget(string id)=>Selected is {Kind:ScriptNodeKind.Formula} n && n.Id==id?n:null;
    internal void PasteFormula(GraphNode n,CalculationSettings settings)=>
        EditRecipe(()=>ReplaceFormula(recipeDraft??n,settings),"pasteFormula");

    internal void ShowFormulas(IReadOnlyList<FormulaTemplate> saved)
    {
        // Snapshot drafts before exposing them. Later changes to the source
        // or destination must never mutate another recipe's list of steps.
        templates=graph.Nodes.Where(n=>n.Kind==ScriptNodeKind.Formula && n.Calculation!=null)
            .Select(n=>new FormulaTemplate(n.Calculation!.FormulaName+" · открытая схема · "+n.Id,
                FormulaLibrary.Decode(FormulaLibrary.Encode(n.Calculation)))).Concat(saved).ToArray();
        panel.Status="Выберите формулу: вставится независимая копия шагов.";
        Rebuild(focus:"templates");
    }
}

internal sealed partial class Workspace
{
    private void FormulaCommand(string action,string id)
    {
        if (session.ActiveDocument?.Graph is not {} graph || graph.FormulaTarget(id) is not {} node) return;
        if (action=="formula.paste")
        {
            graph.PasteFormula(node,FormulaLibrary.Decode(window.Clipboard.Read()??""));
            return;
        }
        if (graph.PropertyError is {} error) throw new InvalidDataException(error);
        if (action=="formula.copy")
        {
            if (!window.Clipboard.Write(FormulaLibrary.Encode(node.Calculation??new())))
                throw new IOException("Не удалось скопировать формулу.");
            Panel.Status="Формула скопирована. Выберите другой блок «Формула» и вставьте её.";
            Panel.Layout();
            return;
        }
        var root=Root;
        var saved=Run("Поиск формул…",token=>FormulaLibrary.LoadAsync(root,token));
        if (session.ActiveDocument?.Graph==graph && graph.FormulaTarget(id)==node) graph.ShowFormulas(saved);
    }
}
