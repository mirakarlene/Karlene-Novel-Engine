// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Analysis;

namespace KNE;

// VisualScript and ScriptNode implement the portable read-only views. Keep
// parsing, localized command labels and compilation on the owning side.
internal abstract class HostAnalysisInput : AnalysisInput
{
    public override GraphDocumentData ParseGraph(string text) => VisualScript.Parse(text);

    public override NodeFacts Describe(GraphNodeData node)
    {
        var command = (ScriptNode)node;
        return new(command.Options, command.Character, command.Ui?.Texture);
    }

    public override string SystemTitle(ScriptNodeKind kind) =>
#if KNE_NATIVE_EDITOR
        GraphSession.Title(new(){Kind=kind});
#else
        SystemBlocks.All[kind].Title;
#endif
    public override string StripDeclaration(string text) => StartupScripts.Declaration(text).Source;

    public override string CompileCalculation(GraphNodeData node) =>
        CalculationCompiler.Compile(node.Kind, node.Calculation ?? new CalculationSettings(), node.Variable);

    public override string Compile(string path, GraphDocumentData graph, CancellationToken token)
    {
        var visual = (VisualScript)graph;
        if (ScriptPaths.IsVisualLuaPath(path)) return visual.Compile();

        // Reuse the same compilation for variable diagnostics and frame IDs.
        // Drafts that fail compilation still reserve their nodes in the registry.
        IReadOnlyDictionary<string, int>? lines = null;
        try
        {
            if (visual.IsVisualLua || visual.IsShader) return visual.Compile();
            var scene = visual.CompileScene();
            lines = scene.NodeLines;
            return scene.Source;
        }
        finally { RecordGraph(path, visual, lines, token); }
    }

    protected virtual void RecordGraph(string path, VisualScript graph, IReadOnlyDictionary<string, int>? lines, CancellationToken token) { }
}
