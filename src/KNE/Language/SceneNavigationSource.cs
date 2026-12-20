// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using static KNE.LuaAnalysisSyntax;

namespace KNE;

/// <summary>Conservative static links: strings/comments/member calls never become scene transitions.</summary>
internal static class SceneNavigationSource
{
    internal sealed record Reference(int? Owner, string Target, string Kind, bool Path = false, bool Required = true, int? Start = null, int Length = 0, bool Quoted = false);
    internal sealed record Result(IReadOnlyList<Reference> References, int Dynamic);

    internal static Result Read(string source, IReadOnlyList<LuaFunctionDeclaration> functions)
        => Read(Lex(source), functions);

    internal static Result Read(List<Lexeme> tokens, IReadOnlyList<LuaFunctionDeclaration> functions)
    {
        var ranges = new List<Scope>();
        var used = new HashSet<int>();
        for (int index = 0; index < functions.Count; index++)
        {
            var declaration = functions[index];
            int name = Enumerable.Range(0, tokens.Count).FirstOrDefault(i => tokens[i].Line == declaration.Line && tokens[i].Text == declaration.Name && !used.Contains(tokens[i].Token.Start) &&
                (i > 0 && tokens[i - 1].Text == "function" || i + 2 < tokens.Count && tokens[i + 1].Text == "=" && tokens[i + 2].Text == "function"), -1);
            if (name < 0) continue;
            used.Add(tokens[name].Token.Start);
            int opening = name + 1;
            while (opening < tokens.Count && tokens[opening].Text != "(") opening++;
            if (opening == tokens.Count || tokens[opening].Token.Partner is not { } close) continue;
            int closing = tokens.FindIndex(opening, token => token.Token.Start == close);
            if (closing < 0) continue;
            int end = BlockEnd(tokens, closing + 1);
            ranges.Add(new(closing + 1, end < 0 ? tokens.Count : end, index));
        }
        var shadowed = ShadowedNames(tokens);
        var result = new List<Reference>(); int dynamic = 0;
        for (int i = 0; i + 1 < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Token.Kind == LuaTokenKind.String || tokens[i + 1].Text != "(" || i > 0 && tokens[i - 1].Text is "function" or "." or ":") continue;
            if (IsShadowed(shadowed, token.Text, i)) continue;
            int? owner = Innermost(ranges, i)?.Owner;
            if (token.Text is "goto" or "goto_scene" or "jump" or "call" or "call_scene" or "kne_subsystem")
            {
                if (i + 3 >= tokens.Count || tokens[i + 3].Text is not (")" or ",")) { dynamic++; continue; }
                bool path = token.Text == "kne_subsystem";
                string? target = Literal(tokens[i + 2], navigation: true);
                bool literal = target != null;
                if (target == null && !path && LuaSource.IsIdentifier(tokens[i + 2].Text)) target = tokens[i + 2].Text;
                if (target == null) { dynamic++; continue; }
                result.Add(new(owner, target, token.Text, path, literal, tokens[i + 2].Token.Start, tokens[i + 2].Token.Length, literal));
            }
            else if (LuaSource.IsIdentifier(token.Text)) result.Add(new(owner, token.Text, "Вызов", Required: false, Start: token.Token.Start, Length: token.Token.Length));
        }
        return new(result, dynamic);
    }

    private static bool IsShadowed(List<(string Name, int Start, int End)> names, string name, int index)
    {
        foreach (var local in names)
            if (index >= local.Start && index < local.End && local.Name == name) return true;
        return false;
    }

    private readonly record struct Scope(int Start, int End, int? Owner = null);

    // Strict comparison keeps the first declaration on ties, like a stable
    // ordering by span, without sorting and allocating a query for every call.
    private static Scope? Innermost(List<Scope> ranges, int index)
    {
        Scope? match = null;
        int shortest = int.MaxValue;
        foreach (var range in ranges)
            if (index >= range.Start && index < range.End && range.End - range.Start < shortest)
            {
                match = range;
                shortest = range.End - range.Start;
            }
        return match;
    }

    private static List<(string Name, int Start, int End)> ShadowedNames(List<Lexeme> tokens)
    {
        var scopes = new List<Scope>();
        var result = new List<(string, int, int)>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text != "function" || tokens[i].Token.Kind == LuaTokenKind.String) continue;
            int opening = i + 1;
            while (opening < tokens.Count && tokens[opening].Text is not ("(" or "end")) opening++;
            if (opening == tokens.Count || tokens[opening].Token.Partner is not { } close) continue;
            int closing = tokens.FindIndex(opening, token => token.Token.Start == close);
            if (closing < 0) continue;
            int end = BlockEnd(tokens, closing + 1); if (end < 0) end = tokens.Count;
            scopes.Add(new(closing + 1, end));
            for (int parameter = opening + 1; parameter < closing; parameter++)
                if (LuaSource.IsIdentifier(tokens[parameter].Text)) result.Add((tokens[parameter].Text, opening + 1, end));
        }
        for (int i = 0; i < tokens.Count; i++)
            if (tokens[i].Token.Kind != LuaTokenKind.String && tokens[i].Text is "do" or "then" or "else" or "repeat")
            {
                int end = BlockEnd(tokens, i + 1);
                if (tokens[i].Text == "then" && end >= 0) end = BranchEnd(tokens, i + 1, end);
                if (tokens[i].Text == "repeat" && end >= 0) end = ExpressionEnd(tokens, end + 1);
                if (end < 0) end = tokens.Count;
                scopes.Add(new(i + 1, end));
            }
        for (int i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Text != "for") continue;
            int first = i + 1, last = first;
            while (last < tokens.Count && tokens[last].Text is not ("=" or "in" or "do")) last++;
            int body = last; while (body < tokens.Count && tokens[body].Text != "do") body++;
            int end = BlockEnd(tokens, body + 1); if (end < 0) end = tokens.Count;
            for (int name = first; name < last; name++)
                if (LuaSource.IsIdentifier(tokens[name].Text))
                { result.Add((tokens[name].Text, name, name + 1)); result.Add((tokens[name].Text, body + 1, end)); }
        }
        for (int i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Text != "local" || tokens[i].Token.Kind == LuaTokenKind.String) continue;
            int end = Innermost(scopes, i)?.End ?? tokens.Count;
            int name = i + 1; bool recursive = tokens[name].Text == "function"; if (recursive) name++;
            var declarations = new List<int>();
            while (name < tokens.Count && LuaSource.IsIdentifier(tokens[name].Text))
            {
                declarations.Add(name);
                if (name + 1 >= tokens.Count || tokens[name + 1].Text != ",") break;
                name += 2;
            }
            int binding = name + 1;
            if (!recursive && binding < tokens.Count && tokens[binding].Text == "=")
            {
                binding++;
                do { int next = ExpressionEnd(tokens, binding); if (next == binding) break; binding = next; if (binding >= tokens.Count || tokens[binding].Text != ",") break; binding++; } while (true);
            }
            foreach (int declaration in declarations)
            {
                result.Add((tokens[declaration].Text, declaration, declaration + 1));
                result.Add((tokens[declaration].Text, recursive ? i : binding, end));
            }
        }
        return result;
    }
    private static int BranchEnd(List<Lexeme> tokens, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            if (tokens[i].Token.Kind == LuaTokenKind.String) continue;
            if (tokens[i].Text is "else" or "elseif") return i;
            if (tokens[i].Text is "while" or "for")
            { while (i < end && tokens[i].Text != "do") i++; }
            if (i < end && tokens[i].Text is "function" or "if" or "do" or "repeat")
            { int close = BlockEnd(tokens, i + 1); if (close > i) i = close; }
        }
        return end;
    }
    // Only expression boundaries are needed here; operator precedence does not affect a local's binding point.
    private static int ExpressionEnd(List<Lexeme> tokens, int start)
    {
        int i = start;
        if (i >= tokens.Count) return i;
        if (tokens[i].Text is "not" or "#" or "-" or "~") return ExpressionEnd(tokens, i + 1);
        if (tokens[i].Text == "function") { int end = BlockEnd(tokens, i + 1); return end < 0 ? tokens.Count : end + 1; }
        bool expression = LuaSource.IsIdentifier(tokens[i].Text) || tokens[i].Token.Kind is LuaTokenKind.String or LuaTokenKind.Number || tokens[i].Text is "nil" or "true" or "false" or "...";
        if (tokens[i].Text is "(" or "{")
        {
            if (tokens[i].Token.Partner is not { } partner) return i;
            i = tokens.FindIndex(i, t => t.Token.Start == partner); if (i < 0) return tokens.Count; expression = true;
        }
        if (!expression) return start;
        i++;
        while (i < tokens.Count)
        {
            if (tokens[i].Text is "." or ":" && i + 1 < tokens.Count) { i += 2; continue; }
            if (tokens[i].Text is "(" or "[" or "{" && tokens[i].Token.Partner is { } partner)
            { int close = tokens.FindIndex(i, t => t.Token.Start == partner); if (close < 0) return tokens.Count; i = close + 1; continue; }
            if (tokens[i].Token.Kind == LuaTokenKind.String) { i++; continue; }
            if (tokens[i].Text is "+" or "-" or "*" or "/" or "//" or "%" or "^" or ".." or "<" or "<=" or ">" or ">=" or "==" or "~=" or "and" or "or" or "&" or "|" or "~" or "<<" or ">>")
            { int next = ExpressionEnd(tokens, i + 1); return next > i + 1 ? next : i; }
            break;
        }
        return i;
    }
    internal static IEnumerable<(int Start, int Length, bool Quoted)> RenameTokens(string source, string name)
    {
        var tokens = Lex(source);
        var locals = ShadowedNames(tokens); int tableDepth = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i]; if (token.Text == "{") tableDepth++; else if (token.Text == "}") tableDepth--;
            if (token.Token.Kind == LuaTokenKind.String)
            {
                if (i >= 2 && tokens[i - 1].Text == "[" && tokens[i - 2].Text == "_G" && Literal(token, navigation: true) == name && !IsShadowed(locals, "_G", i)) yield return (token.Token.Start, token.Token.Length, true);
                continue;
            }
            bool globalField = i >= 2 && tokens[i - 1].Text == "." && tokens[i - 2].Text == "_G";
            if (token.Text != name || IsShadowed(locals, globalField ? "_G" : name, i)) continue;
            if (!globalField && i > 0 && tokens[i - 1].Text is "." or ":" or "::" or "goto") continue;
            if (tableDepth > 0 && i + 1 < tokens.Count && tokens[i + 1].Text == "=" && !globalField) continue;
            yield return (token.Token.Start, token.Token.Length, false);
        }
    }
}
