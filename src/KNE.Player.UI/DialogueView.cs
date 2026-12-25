// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Controls;
using Lidara.UI.Core;

namespace KNE.Player.UI;

public readonly record struct DialogueCaption(string Text, double Advance, bool Enabled, bool Interactive = false, UiRect? Bounds = null, double Size = 12, uint? Color = null, uint? Fill = null);

public readonly record struct AnswerLayout(double Border, double TextHeight, double Left=12, double Top=8, double Right=12, double Bottom=8, double Size=16, uint? Color=null, double? FixedHeight=null)
{
    public double Height => FixedHeight ?? TextHeight + Top + Bottom + 2 * Border;
}

public sealed record InputView(UiEditor Editor, string Placeholder, string Mask, string Feedback, bool Cancel);

public sealed record DialogueStyle(UiRect Panel, double Padding, double Inset, uint Background,
    uint Button, uint Foreground, bool AboveCenter, IReadOnlyList<DialogueCaption> Footer, double? Right = null, double? Bottom = null, UiRect? Band = null);

// Game coordinates and semantic keys are independent of the target API.
// The host supplies the shaped paragraph height including inline styles.
public static class DialogueView
{
    public const double CenterWidth = 600;

    private sealed class Part : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private static UiElement Box(string key, UiRect r, UiSemantics semantics, uint? fill = null,
        UiText? text = null, bool hit = false, params UiElement[] children) =>
        UiElement.Create<Part, UiVisual>(key, new(new(Width: r.Width, Height: r.Height),
            new(r.X, r.Y), semantics, HitTest: hit, Fill: fill, Text: text), children);

    public static UiElement Create(PresentedState state, DialogueStyle style, UiText body, double height, UiText? speaker,
        IReadOnlyDictionary<int, AnswerLayout> rows, InputView? input = null,
        (string Text, UiRect Row, bool Overlay)? hint = null, int scrollOffset = 0)
    {
        if (state.ShowInput != (input != null)) throw new InvalidOperationException("Missing or stale editor.");
        var panel = style.Panel;
        double x = style.Padding + 1;
        double inner = panel.Width - x - (style.Right ?? style.Padding) - 1;
        bool scroll = !style.AboveCenter && rows.Count > 0;
        const double buttonHeight = 15.96 + 7.5;
        double contentX = scroll ? 0 : x;
        // Keep the viewport, footer and panel stationary. Translate both the
        // question and options by the same amount, including the speaker.
        double limit = Math.Max(0, panel.Height - style.Inset - (style.Footer.Count > 0 ? buttonHeight + 8 : 0));
        double top = scroll ? Math.Min(style.Inset, limit) : 0;
        int maximum = 0;
        if (scroll)
        {
            double end = style.Inset + (speaker == null ? 0 : 36.6) + height + 16;
            foreach (var row in rows.Values) end += row.Height + 8;
            // Only overflowing lists need the last row's trailing gap. Keep
            // the same top inset at both ends so glyphs clear the panel pen.
            if (end - 8 > limit) maximum = (int)Math.Ceiling(end - limit);
        }
        int offset = Math.Clamp(scrollOffset, 0, maximum);
        double y = style.Inset - top - offset;
        var content = new List<UiElement>();
        if (speaker is { } name)
        {
            content.Add(Box("speaker", new(contentX, y, inner, 26.6), new("text", name.Value), text: name));
            y += 36.6;
        }
        content.Add(Box("body", new(contentX, y, inner, height), new("text", body.Value), text: body));
        if (input != null)
        {
            // Reserve the same field width and eight-unit button gap as
            // the player. Only the editor owns the unmasked draft.
            double fieldY = y + height + 8;
            const double fieldHeight = 46;
            content.Add(UiElement.Create<Part, UiVisual>("field", new(
                new(Width: inner, Height: fieldHeight, Padding: 8), new(x, fieldY),
                new("edit", body.Value), HitTest: true, Fill: 0xff000000, Outline: style.Foreground,
                Text: new("", 20, style.Foreground), Editor: input.Editor)));
            if (input.Placeholder.Length > 0 && input.Editor.Value.Length == 0)
                content.Add(Box("placeholder", new(x+10, fieldY+8, inner-20, 30), default,
                    text: new(input.Placeholder,20,style.Foreground)));
            double below = fieldY + fieldHeight + 8;
            if (input.Mask.Length != 0 || input.Feedback.Length != 0)
            {
                var message = input.Feedback.Length != 0 ? input.Feedback : "Формат: " + input.Mask;
                content.Add(Box("feedback", new(x, below, inner, 22), new("status", message),
                    text: new(message, 15, input.Feedback.Length != 0 ? 0xfff08080 : style.Foreground)));
                below += 22;
            }
            void Action(string key, string title, double left, double width) =>
                content.Add(Box(key, new(left, below, width, 36), new("button", title), style.Button,
                    hit: true, children: Box(key + "-label", new(12,6,width-24,24), default,
                        text: new(title, 16, style.Foreground))));
            Action("submit", "Подтвердить", x, 154);
            if (input.Cancel) Action("cancel", "Назад", x+162, 94);
        }
        // ChoicePanel starts 16 DIP below the question. The scroll viewport
        // ends before the footer. Its clip also limits pointer hit testing.
        y += height + 16;
        var outside = new List<UiElement>();
        // The middle band in GameplayUiPresenter spans 20%..62%.
        // Even the last row contributes its eight-unit bottom margin.
        const double band = 720 * .42;
        var area = style.Band ?? new UiRect((1280-CenterWidth)/2,720*.2,CenterWidth,band);
        double buttonWidth = style.AboveCenter ? area.Width : inner;
        if (style.AboveCenter) y = Math.Max(0, (band - rows.Values.Sum(r => r.Height + 8)) / 2);
        foreach (var answer in state.Answers)
        {
            string key = $"answer-{answer.Index}";
            var option = answer.Option;
            var row = rows[answer.Index];
            double inset = row.Left + row.Border;
            var bounds = new UiRect(0, y, buttonWidth, row.Height);
            var label = new UiText(option.Text, row.Size, row.Color ?? style.Foreground);
            var button = Box(key, bounds, new("button", option.Text, Disabled: !option.IsEnabled,
                Action: "choose"), style.Button, null, true,
                Box(key + "-label", new(inset, row.Top + row.Border, Math.Max(0,buttonWidth - inset - row.Right - row.Border), row.TextHeight), default, text: label));
            (style.AboveCenter ? outside : content).Add(button);
            y += row.Height + 8;
        }

        if (outside.Count > 0)
            outside = [Box("answers", area,
                new("group"), children: outside.ToArray())];

        // Footer actions belong to the game shell. Keep disabled group
        // opacity and the authored caption advances in the rendering host.
        const double padding = 17.5, gap = 6;
        double footerWidth = style.Footer.Where(c => c.Bounds == null).Sum(c => c.Advance + padding + gap) - gap;
        double left = (panel.Width - footerWidth) / 2;
        if (scroll)
        {
            int page = (int)Math.Ceiling(limit - top);
            content = [Box("scroll", new(x, top, inner, limit - top),
                new("group", Scroll: page > 0 ? new(offset, page, maximum + page) : null), children: content.ToArray())];
        }
        for (int i = 0; i < style.Footer.Count; i++)
        {
            var c = style.Footer[i];
            var bounds = c.Bounds ?? new UiRect(left, panel.Height - (style.Bottom ?? style.Inset) - buttonHeight, c.Advance + padding, buttonHeight);
            (c.Bounds == null ? content : outside).Add(Box($"footer-{i}", bounds, new(c.Interactive ? "button" : "text", c.Text, Disabled: !c.Enabled), c.Fill ?? style.Button, null, c.Interactive,
                Box($"footer-{i}-label", new(0, 0, bounds.Width, bounds.Height), default,
                    text: new(c.Text, c.Size, c.Color ?? style.Foreground))));
            if (c.Bounds == null) left += bounds.Width + gap;
        }
        if (hint is { } tip)
        {
            // Anchor to the clipped row, outside the scroll viewport so the
            // explanation does not intercept the answer or disappear at its edge.
            const double w = 320, h = 64;
            double tx = tip.Overlay ? tip.Row.X + (tip.Row.Width - w) / 2 : tip.Row.X + tip.Row.Width + 6;
            double ty = tip.Row.Y + (tip.Row.Height - h) / 2;
            outside.Add(Box("hint", new(Math.Clamp(tx, 0, 1280-w), Math.Clamp(ty, 0, 720-h), w, h),
                new("tooltip", tip.Text), style.Background, children: Box("hint-label",
                    new(8,8,w-16,h-16), default, text: new(tip.Text,16,style.Foreground,Wrap:true))));
        }
        var dialogue = Box("panel", panel, new("group"), style.Background, children: content.ToArray());
        var ui = new UiControls(UiTheme.Dark);
        return ui.Panel("stage", new(Width: 1280, Height: 720), null, [dialogue, .. outside]);
    }
}
