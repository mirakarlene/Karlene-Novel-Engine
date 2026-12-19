// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.IO;
using System.Text;

namespace KNE;

/// <summary>Literal text with style ranges and pauses measured in displayed text offsets.</summary>
public sealed record InlineTextDocument(string Text, IReadOnlyList<InlineTextRun> Runs, IReadOnlyList<InlineTextPause> Pauses);
public sealed record InlineTextRun(int Start, int Length, string? Color)
{
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public double? Size { get; init; }
    public string? Font { get; init; }
    internal bool Normal { get; init; }
    internal InlineTextStyle Extra { get; init; } = InlineTextStyle.Plain;

    // Methods expose the read-only rendering contract without adding properties
    // to the serialized record or changing its generated ToString output.
    public bool IgnoresEffect() => Normal;
    public InlineTextStyle GetStyle() => Extra;
    public bool HasExtendedStyle() => Extra != InlineTextStyle.Plain;
}
public sealed record InlineTextStyle
{
    // The parser derives every variation with 'with'. Sharing the immutable
    // default keeps unformatted runs independent of the parser and its caches.
    internal static readonly InlineTextStyle Plain = new();
    internal InlineTextStyle() { }
    public bool Strike { get; internal init; }
    public bool SmallCaps { get; internal init; }
    public bool Monospace { get; internal init; }
    public bool Blockquote { get; internal init; }
    public bool Shadow { get; internal init; }
    public bool Glow { get; internal init; }
    public bool Outline { get; internal init; }
    public string? Alignment { get; internal init; }
    public string? Language { get; internal init; }
    public string? Direction { get; internal init; }
    internal string? Case { get; init; }
    public string? Spoiler { get; internal init; }
    public string? Tooltip { get; internal init; }
    public string? Link { get; internal init; }
    public string? Ruby { get; internal init; }
    public string? Phonetic { get; internal init; }
    public double? LetterSpacing { get; internal init; }
    public double? LineHeight { get; internal init; }
    public double? Indent { get; internal init; }
    public double? MarginLeft { get; internal init; }
    public double? MarginRight { get; internal init; }
    public double? Opacity { get; internal init; }
    public double? Rotate { get; internal init; }
    public double? Scale { get; internal init; }
}
public sealed record InlineTextPause(int Offset, double? Seconds)
{
    internal string? Marker { get; init; }
    public string? GetMarker() => Marker;
}
public sealed record InlineTextValue(string Text, string? Color = null);

/// <summary>Parses narrative markup without executing expressions or interpreting substituted values as markup.</summary>
public static class InlineText
{
    private static readonly IReadOnlyDictionary<string, string> Colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["red"] = "#FF0000", ["blue"] = "#0000FF", ["green"] = "#008000", ["yellow"] = "#FFFF00",
        ["white"] = "#FFFFFF", ["black"] = "#000000", ["gray"] = "#808080", ["orange"] = "#FFA500",
        ["purple"] = "#800080", ["pink"] = "#FFC0CB", ["cyan"] = "#00FFFF", ["magenta"] = "#FF00FF"
    };

    public static InlineTextDocument Parse(string source, Func<string, string>? resolveVariable = null)
        => ParseValues(source, resolveVariable == null ? null : name => new(resolveVariable(name)));

    public static InlineTextDocument ParseValues(string source, Func<string, InlineTextValue>? resolveVariable, Func<string, bool>? fontIsConnected = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.AsSpan().IndexOfAny('{', '}') < 0) return new(source, [], []);
        var text = new StringBuilder(source.Length);
        var runs = new List<InlineTextRun>();
        var pauses = new List<InlineTextPause>();
        var styles = new Stack<(string Tag, InlineTextRun Style)>();
        var plain = new InlineTextRun(0, 0, null);
        var style = plain;
        int copied = 0;
        for (int position = 0; position < source.Length; position++)
        {
            if (position + 1 < source.Length && source[position] is '{' or '}' && source[position + 1] == source[position])
            {
                Append(source[copied..position]); Append(source[position].ToString());
                copied = position + 2; position++; continue;
            }
            if (source[position] != '{') continue;
            int end = source.IndexOf('}', position + 1);
            if (end < 0) break;
            int nested = source.AsSpan(position + 1, end - position - 1).LastIndexOf('{');
            if (nested >= 0) { position += nested; continue; }
            string tag = source[(position + 1)..end];
            int equals = tag.IndexOf('=');
            string name = equals < 0 ? tag : tag[..equals];
            bool opening = IsStyle(name, equals >= 0);
            bool closing = equals < 0 && tag.StartsWith('/') && (IsStyle(tag[1..], false) || IsStyle(tag[1..], true));
            bool pause = tag == "w" || tag.StartsWith("w=", StringComparison.Ordinal);
            string? character = tag switch
            { "br" => "\n", "tab" => "\t", "nbsp" => "\u00a0", "em" => "—", "eps" => "…", _ => null };
            string? marker = tag switch { "clr" or "page-break" => "clear", "input" => "input", _ => null };
            bool variable = resolveVariable != null && LuaSource.IsIdentifier(tag) && tag != "w";
            if (!opening && !closing && !pause && !variable && character == null && marker == null) continue;
            Append(source[copied..position]);
            if (opening)
            {
                if (styles.Count >= 128) throw new InvalidDataException("Слишком много вложенных тегов форматирования.");
                styles.Push((name, style));
                string argument = tag[(equals + 1)..];
                style = name switch
                {
                    "color" => style with { Color = ParseColor(argument) },
                    "b" => style with { Bold = true },
                    "i" => style with { Italic = true },
                    "size" => style with { Size = ParseSize(argument) },
                    "font" => style with { Font = ParseFont(argument, fontIsConnected) },
                    "normal" => style with { Normal = true },
                    _ => style with { Extra = ExtraStyle(style.Extra, name, equals < 0 ? null : argument) }
                };
                if (name == "quote") Append("«");
            }
            else if (closing)
            {
                if (!styles.TryPop(out var previous) || previous.Tag != tag[1..])
                    throw new InvalidDataException($"Тег {{{tag}}} закрывает неверный тег форматирования.");
                if (previous.Tag == "quote") Append("»");
                style = previous.Style;
            }
            else if (pause)
            {
                double? seconds = null;
                if (tag != "w")
                {
                    if (!double.TryParse(tag.AsSpan(2), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double duration) ||
                        !double.IsFinite(duration) || duration is < 0 or > 3600)
                        throw new InvalidDataException("Пауза {w=...}: от 0 до 3600 секунд, десятичный разделитель — точка.");
                    seconds = duration;
                }
                pauses.Add(new(text.Length, seconds));
            }
            else if (character != null) Append(character);
            else if (marker != null) pauses.Add(new(text.Length, null) { Marker = marker });
            else
            {
                var value = resolveVariable!(tag); Append(value.Text, value.Color);
            }
            copied = end + 1; position = end;
        }
        Append(source[copied..]);
        if (styles.TryPeek(out var unclosed)) throw new InvalidDataException($"Тег {{{unclosed.Tag}}} не закрыт тегом {{/{unclosed.Tag}}}.");
        return new(text.ToString(), runs.ToArray(), pauses.ToArray());

        void Append(string value, string? explicitColor = null)
        {
            int start = text.Length;
            if (style.Extra.Case is { } transform)
            {
                var culture = style.Extra.Language is { } language ? CultureInfo.GetCultureInfo(language) : CultureInfo.InvariantCulture;
                value = transform switch
                {
                    "upper" => value.ToUpper(culture),
                    "lower" => value.ToLower(culture),
                    _ => culture.TextInfo.ToTitleCase(value.ToLower(culture))
                };
                if (transform == "title" && start > 0 && value.Length > 0 && char.IsLetterOrDigit(text[start - 1]))
                    value = char.ToLower(value[0], culture) + value[1..];
            }
            text.Append(value);
            var applied = explicitColor == null ? style : style with { Color = explicitColor };
            if (applied.Extra.Case != null) applied = applied with { Extra = applied.Extra with { Case = null } };
            if (value.Length != 0 && applied != plain)
                AppendRun(runs, applied with { Start = start, Length = value.Length });
        }
    }

    /// <summary>Re-encodes resolved text with balanced tags and escaped literal braces, without pauses.</summary>
    public static string ToMarkup(InlineTextDocument document, int? length = null, int offset = 0)
    {
        int copied = Math.Clamp(offset, 0, document.Text.Length);
        int end = copied + Math.Clamp(length ?? document.Text.Length, 0, document.Text.Length - copied);
        var result = new StringBuilder();
        foreach (var run in document.Runs)
        {
            if (run.Start >= end) break;
            if (run.Start + run.Length <= copied) continue;
            int start = Math.Max(copied, run.Start);
            result.Append(Escape(document.Text[copied..start]));
            copied = Math.Min(end, run.Start + run.Length);
            if (run.Color != null) result.Append("{color=").Append(run.Color).Append('}');
            if (run.Bold) result.Append("{b}");
            if (run.Italic) result.Append("{i}");
            if (run.Size is double size) result.Append("{size=").Append(size.ToString(CultureInfo.InvariantCulture)).Append('}');
            if (run.Font != null) result.Append("{font=").Append(run.Font).Append('}');
            if (run.Normal) result.Append("{normal}");
            var extended = run.HasExtendedStyle() ? StyleTags(run.Extra).ToArray() : [];
            foreach (var (tag, argument) in extended)
            {
                result.Append('{').Append(tag);
                if (argument != null) result.Append('=').Append(argument);
                result.Append('}');
            }
            result.Append(Escape(document.Text[start..copied]));
            for (int i = extended.Length - 1; i >= 0; i--) result.Append("{/").Append(extended[i].Tag).Append('}');
            if (run.Normal) result.Append("{/normal}");
            if (run.Font != null) result.Append("{/font}");
            if (run.Size != null) result.Append("{/size}");
            if (run.Italic) result.Append("{/i}");
            if (run.Bold) result.Append("{/b}");
            if (run.Color != null) result.Append("{/color}");
        }
        return result.Append(Escape(document.Text[copied..end])).ToString();
    }

    private static bool IsStyle(string name, bool hasArgument) => hasArgument
        ? name is "color" or "size" or "font" or "ls" or "lh" or "indent" or "ml" or "mr" or "opacity" or "rotate" or "scale" or
            "spoiler" or "tooltip" or "link" or "lang" or "dir" or "ruby" or "phonetic"
        : name is "b" or "i" or "s" or "sc" or "mono" or "center" or "right" or "left" or "justify" or
            "upper" or "lower" or "title" or "shadow" or "glow" or "outline" or "quote" or "blockquote" or "spoiler" or "normal";

    private static InlineTextStyle ExtraStyle(InlineTextStyle style, string name, string? value) => name switch
    {
        "s" => style with { Strike = true },
        "sc" => style with { SmallCaps = true },
        "mono" => style with { Monospace = true },
        "center" or "right" or "left" or "justify" => style with { Alignment = name },
        "upper" or "lower" or "title" => style with { Case = name },
        "ls" => style with { LetterSpacing = Number(name, value, -16, 64) },
        "lh" => style with { LineHeight = Number(name, value, 50, 400) },
        "indent" => style with { Indent = Number(name, value, 0, 512) },
        "ml" => style with { MarginLeft = Number(name, value, 0, 512) },
        "mr" => style with { MarginRight = Number(name, value, 0, 512) },
        "shadow" => style with { Shadow = true },
        "glow" => style with { Glow = true },
        "outline" => style with { Outline = true },
        "opacity" => style with { Opacity = Number(name, value, 0, 1) },
        "rotate" => style with { Rotate = Number(name, value, -360, 360) },
        "scale" => style with { Scale = Number(name, value, .1, 8) },
        "blockquote" => style with { Blockquote = true },
        "quote" => style,
        "spoiler" => style with { Spoiler = value is null ? "blur" : value is "blur" or "dark" or "strike" or "garble" ? value : throw BadTag(name) },
        "tooltip" => style with { Tooltip = Bounded(name, value) },
        "link" => style with { Link = WebLink(value) },
        "lang" => style with { Language = Language(value) },
        "dir" => style with { Direction = value is "rtl" or "ltr" ? value : throw BadTag(name) },
        "ruby" => style with { Ruby = Bounded(name, value) },
        "phonetic" => style with { Phonetic = Bounded(name, value) },
        _ => throw BadTag(name)
    };

    private static IEnumerable<(string Tag, string? Argument)> StyleTags(InlineTextStyle style)
    {
        if (style.Strike) yield return ("s", null);
        if (style.SmallCaps) yield return ("sc", null);
        if (style.Monospace) yield return ("mono", null);
        if (style.Blockquote) yield return ("blockquote", null);
        if (style.Shadow) yield return ("shadow", null);
        if (style.Glow) yield return ("glow", null);
        if (style.Outline) yield return ("outline", null);
        if (style.Alignment != null) yield return (style.Alignment, null);
        if (style.Spoiler != null) yield return ("spoiler", style.Spoiler);
        if (style.Tooltip != null) yield return ("tooltip", style.Tooltip);
        if (style.Link != null) yield return ("link", style.Link);
        if (style.Language != null) yield return ("lang", style.Language);
        if (style.Direction != null) yield return ("dir", style.Direction);
        if (style.Ruby != null) yield return ("ruby", style.Ruby);
        if (style.Phonetic != null) yield return ("phonetic", style.Phonetic);
        if (style.LetterSpacing is double spacing) yield return ("ls", Format(spacing));
        if (style.LineHeight is double height) yield return ("lh", Format(height));
        if (style.Indent is double indent) yield return ("indent", Format(indent));
        if (style.MarginLeft is double left) yield return ("ml", Format(left));
        if (style.MarginRight is double right) yield return ("mr", Format(right));
        if (style.Opacity is double opacity) yield return ("opacity", Format(opacity));
        if (style.Rotate is double rotate) yield return ("rotate", Format(rotate));
        if (style.Scale is double scale) yield return ("scale", Format(scale));
        static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }

    private static InvalidDataException BadTag(string tag) => new($"Недопустимый параметр тега {{{tag}}}.");
    private static string Bounded(string name, string? value) => value is { Length: > 0 and <= 1024 } ? value : throw BadTag(name);
    private static double Number(string name, string? value, double minimum, double maximum) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && number >= minimum && number <= maximum
            ? number : throw BadTag(name);
    private static string WebLink(string? value) =>
        value is { Length: <= 2048 } && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0
            ? value : throw BadTag("link");
    private static string Language(string? value)
    {
        try { return CultureInfo.GetCultureInfo(Bounded("lang", value)).Name; }
        catch (CultureNotFoundException) { throw BadTag("lang"); }
    }

    public static InlineTextDocument? Page(InlineTextDocument document, int page)
    {
        int start = 0, end = document.Text.Length, current = 1;
        foreach (var marker in document.Pauses)
        {
            if (marker.Marker != "clear") continue;
            if (current == page) { end = marker.Offset; break; }
            start = marker.Offset;
            current++;
        }
        if (current != page) return null;
        if (start == 0 && end == document.Text.Length) return document;
        var runs = document.Runs.Where(run => run.Start < end && run.Start + run.Length > start).Select(run =>
        {
            int begin = Math.Max(start, run.Start);
            return run with { Start = begin - start, Length = Math.Min(end, run.Start + run.Length) - begin };
        }).ToArray();
        return new(document.Text[start..end], runs, []);
    }

    public static InlineTextDocument Reverse(InlineTextDocument document, bool reverseWords, bool reverseLetters)
    {
        if (!reverseWords && !reverseLetters || document.Text.Length == 0) return document;
        int[] offsets = [.. StringInfo.ParseCombiningCharacters(document.Text), document.Text.Length];
        var groups = new List<(int Start, int End, bool Space)>();
        for (int index = 0; index < offsets.Length - 1;)
        {
            int start = index++;
            bool space = char.IsWhiteSpace(document.Text[offsets[start]]);
            while (index < offsets.Length - 1 && char.IsWhiteSpace(document.Text[offsets[index]]) == space) index++;
            groups.Add((start, index, space));
        }
        var words = groups.Where(group => !group.Space).ToArray();
        int word = reverseWords ? words.Length - 1 : 0;
        int[] reordered = groups.SelectMany(group =>
        {
            if (group.Space) return Enumerable.Range(group.Start, group.End - group.Start);
            var next = words[word];
            word += reverseWords ? -1 : 1;
            var letters = Enumerable.Range(next.Start, next.End - next.Start);
            return reverseLetters ? letters.Reverse() : letters;
        }).ToArray();
        var text = new StringBuilder(document.Text.Length);
        var runs = new List<InlineTextRun>();
        var outputOffsets = new int[offsets.Length];
        for (int index = 0; index < reordered.Length; index++)
        {
            int start = offsets[reordered[index]], end = offsets[reordered[index] + 1];
            foreach (var run in document.Runs)
            {
                if (run.Start >= end) break;
                int intersection = Math.Max(start, run.Start);
                int length = Math.Min(end, run.Start + run.Length) - intersection;
                if (length > 0) AppendRun(runs, run with { Start = text.Length + intersection - start, Length = length });
            }
            text.Append(document.Text.AsSpan(start, end - start));
            outputOffsets[index + 1] = text.Length;
        }
        return new(text.ToString(), runs, document.Pauses.Select(pause =>
        {
            int index = Array.BinarySearch(offsets, pause.Offset);
            return pause with { Offset = outputOffsets[index < 0 ? ~index : index] };
        }).ToArray());
    }

    private static void AppendRun(List<InlineTextRun> runs, InlineTextRun run)
    {
        if (runs.Count > 0 && runs[^1] is var previous && previous.Start + previous.Length == run.Start &&
            previous == (run with { Start = previous.Start, Length = previous.Length }))
            runs[^1] = previous with { Length = previous.Length + run.Length };
        else runs.Add(run);
    }

    private static double ParseSize(string value)
    {
        if (double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double size) && size is >= 1 and <= 256)
            return size;
        throw new InvalidDataException("Размер {size=...}: от 1 до 256, десятичный разделитель — точка.");
    }

    private static string ParseFont(string alias, Func<string, bool>? isConnected)
    {
        if (alias.Length <= 80 && LuaSource.IsIdentifier(alias) && isConnected?.Invoke(alias) != false) return alias;
        throw new InvalidDataException($"Шрифт «{alias}» должен быть подключён по этому имени до использования {{font=...}}.");
    }

    private static string Escape(string value) => value.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    private static string ParseColor(string value)
    {
        if (Colors.TryGetValue(value, out string? named)) return named;
        if (TryParseRgbColor(value, out string color)) return color;
        throw new InvalidDataException("Цвет {color=...}: ключевое слово, #RRGGBB или rgb(0–255,0–255,0–255). Получено: " + value);
    }

    public static bool TryParseRgbColor(string value, out string color)
    {
        value = value.Trim();
        if (value.Length == 7 && value[0] == '#' && value[1..].All(Uri.IsHexDigit))
        {
            color = value.ToUpperInvariant();
            return true;
        }
        if (value.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && value.EndsWith(')'))
        {
            string[] channels = value[4..^1].Split(',');
            if (channels.Length == 3 && byte.TryParse(channels[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out byte r) &&
                byte.TryParse(channels[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out byte g) &&
                byte.TryParse(channels[2].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out byte b))
            {
                color = $"#{r:X2}{g:X2}{b:X2}";
                return true;
            }
        }
        color = "";
        return false;
    }
}
