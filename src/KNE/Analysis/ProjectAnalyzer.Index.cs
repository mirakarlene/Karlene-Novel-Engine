// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using static KNE.LuaAnalysisSyntax;

namespace KNE;

public static partial class ProjectAnalyzer
{
    // Keep token ranges and prepared source local to one document. References to
    // names assigned later and state conditions are resolved only after the scan.
    private sealed record Source(string Path, List<Lexeme> Tokens);
    private sealed record Function(string Name, string Path, int Line, string[]? Calls, SceneEdge[] Transfers);
    private sealed record ScriptLink(string Path, LuaFunctionDeclaration? Owner, SceneNavigationSource.Reference Reference);
    private sealed record ScriptCall(string Path, string Name, int Line, List<string?> Arguments);

    private sealed class ScriptIndex
    {
        internal readonly List<Function> Functions = [];
        internal readonly List<Reference> References = [];
        internal readonly HashSet<string> Assigned = new(StringComparer.Ordinal);
        internal readonly List<ScriptLink> Links = [];
        internal readonly List<ScriptCall> Calls = [];
        internal readonly List<(string Key, string Path, int? Line)> Conditions = [];
        internal bool DynamicNavigation { get; private set; }
        internal bool DynamicState { get; private set; }

        internal void Read(Source source, string text, string prepared, List<ProjectDiagnostic> findings, CancellationToken token)
        {
            var declarations = LuaSource.Functions(text);
            foreach (var declaration in declarations)
            {
                token.ThrowIfCancellationRequested();
                var body = FunctionBody(source, declaration);
                Functions.Add(new(declaration.Name, source.Path, declaration.Line, RecursionTargets(body), ScriptTransfers(body).ToArray()));
                if (body.Count == 0) findings.Add(new(ProjectDiagnosticSeverity.Warning, "KNE301", source.Path, declaration.Line,
                    "Пустая функция " + declaration.Name + "()."));
            }

            // Legacy goto rewriting and init declarations can change token offsets.
            // Only reuse raw tokens if they describe exactly the prepared chunk.
            if (!DynamicNavigation)
            {
                bool same = string.Equals(text, prepared, StringComparison.Ordinal);
                var owners = same ? declarations : LuaSource.Functions(prepared);
                var navigation = SceneNavigationSource.Read(same ? source.Tokens : Lex(prepared), owners);
                if (navigation.Dynamic > 0 || source.Tokens.Any(t => t.Text is "_G" or "_ENV" or "load" or "dofile" or "loadfile"))
                {
                    DynamicNavigation = true;
                    Links.Clear();
                }
                else
                    foreach (var link in navigation.References)
                        Links.Add(new(source.Path, link.Owner is int owner ? owners[owner] : null, link));
            }

            Assigned.UnionWith(ParameterNames(source.Tokens));
            for (int i = 0; i + 1 < source.Tokens.Count; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                string name = source.Tokens[i].Text;
                if (source.Tokens[i + 1].Text == "=" && LuaSource.IsIdentifier(name)) Assigned.Add(name);
                if (name is "_G" or "_ENV" or "rawset" or "load" or "loadfile" or "dofile" or "include_cs")
                    DynamicState = true;
                if (!IsGlobalCall(source.Tokens, i) || !(name.StartsWith("list_", StringComparison.Ordinal) ||
                    name is "create_list" or "clear_list" or "delete_list" or "persistent_get" or "persistent_has" or "persistent_set" or "save_named")) continue;
                var args = LiteralArguments(source.Tokens, i + 1);
                // Only list_merge and list_copy need a second literal across files.
                Calls.Add(new(source.Path, name, source.Tokens[i].Line, args.Take(name is "list_merge" or "list_copy" ? 2 : 1).ToList()));
            }
            AnalyzeScriptConditions(source, Conditions, findings);
        }

        private static string[]? RecursionTargets(IReadOnlyList<Lexeme> body) =>
            HasYield(body) ? null : body.Select((token, i) => (token, i))
                .Where(p => IsGlobalCall(body, p.i)).Select(p =>
                    p.token.Text is "call" or "call_scene" or "goto" or "goto_scene" && p.i + 3 < body.Count && body[p.i + 3].Text == ")"
                        ? Literal(body[p.i + 2]) ?? body[p.i + 2].Text : p.token.Text)
                .Distinct(StringComparer.Ordinal).ToArray();
    }
}
