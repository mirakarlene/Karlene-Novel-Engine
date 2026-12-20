// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace KNE;

// Coordinates always refer to the unmasked source. Comments are skipped only
// after LuaSyntax has paired delimiters, so strings cannot create new calls.
internal static class LuaAnalysisSyntax
{
    internal sealed record Lexeme(LuaToken Token, string Text, int Line);

    internal static List<Lexeme> Lex(string text)
    {
        // LuaSyntax emits tokens in source order. Advance one cursor through
        // whitespace, skipped comments and multiline literals, counting CRLF once.
        var tokens = LuaSyntax.Parse(text);
        var result = new List<Lexeme>(tokens.Count);
        int cursor = 0, line = 1;
        foreach (var token in tokens)
        {
            if (token.Kind == LuaTokenKind.Comment) continue;
            for (; cursor < token.Start; cursor++)
                if (text[cursor] == '\n' || text[cursor] == '\r' && text[cursor + 1] != '\n') line++;
            result.Add(new(token, text.Substring(token.Start, token.Length), line));
        }
        return result;
    }

    internal static bool IsGlobalCall(IReadOnlyList<Lexeme> tokens, int index) => index + 1 < tokens.Count && tokens[index + 1].Text == "(" &&
        (index == 0 || tokens[index - 1].Text is not ("function" or "." or ":"));

    internal static List<string?> LiteralArguments(IReadOnlyList<Lexeme> tokens, int opening)
    {
        var arguments = new List<string?>();
        if (tokens[opening].Token.Partner is not int end) return arguments;
        int start = opening + 1;
        for (int i = start; i < tokens.Count && tokens[i].Token.Start <= end; i++)
        {
            if (tokens[i].Token.Start == end || tokens[i].Text == ",")
            {
                if (start < i) arguments.Add(i == start + 1 ? Literal(tokens[start]) : null);
                start = i + 1;
            }
            else if (tokens[i].Text is "(" or "[" or "{" && tokens[i].Token.Partner is int nested && nested < end)
                while (i + 1 < tokens.Count && tokens[i + 1].Token.Start <= nested) i++;
        }
        return arguments;
    }

    internal static string? Literal(Lexeme token, bool navigation = false)
    {
        if (token.Token.Kind != LuaTokenKind.String || token.Text.Length < 2) return null;
        string text = token.Text;
        if (text[0] == '[')
        {
            int opening = text.IndexOf('[', 1);
            if (opening < 0 || text.Length < (opening + 1) * 2) return null;
            string body = text[(opening + 1)..^(opening + 1)];
            // Navigation also treats LF-CR as one newline in a long string.
            if (navigation && body.StartsWith("\n\r", StringComparison.Ordinal)) return body[2..];
            return body.StartsWith("\r\n", StringComparison.Ordinal) ? body[2..] : body.StartsWith('\n') || body.StartsWith('\r') ? body[1..] : body;
        }
        if (text[^1] != text[0]) return null;
        var result = new StringBuilder();
        for (int i = 1; i < text.Length - 1; i++)
        {
            if (text[i] != '\\') { result.Append(text[i]); continue; }
            if (++i >= text.Length - 1) return null;
            char c = text[i];
            if (c is '\\' or '\'' or '"') result.Append(c);
            else if (c is 'n' or 'r' or 't') result.Append(c == 'n' ? '\n' : c == 'r' ? '\r' : '\t');
            else return null; // An unrecognized escape is not a proven literal path.
        }
        return result.ToString();
    }

    // The caller starts just after the outer block's header; nested do/loop headers share a scope.
    internal static int BlockEnd(IReadOnlyList<Lexeme> tokens, int start)
    {
        int depth = 1, awaitingDo = 0;
        for (int i = start; i < tokens.Count; i++)
        {
            string text = tokens[i].Text;
            if (tokens[i].Token.Kind == LuaTokenKind.String) continue;
            if (text is "function" or "if" or "repeat") depth++;
            else if (text is "while" or "for") { depth++; awaitingDo++; }
            else if (text == "do") { if (awaitingDo > 0) awaitingDo--; else depth++; }
            else if (text is "end" or "until") { if (--depth == 0) return i; }
        }
        return -1;
    }
}
