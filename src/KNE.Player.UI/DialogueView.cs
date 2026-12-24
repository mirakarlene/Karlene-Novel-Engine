// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Controls;
using Lidara.UI.Core;

namespace KNE.Player.UI;

public readonly record struct DialogueCaption(string Text, double Advance, bool Enabled, bool Interactive = false);

public readonly record struct AnswerLayout(double Border, double TextHeight)
{
    public double Height => TextHeight + 2 * (8 + Border);
}

public sealed record InputView(UiEditor Editor, string Placeholder, string Mask, string Feedback, bool Cancel);

public sealed record DialogueStyle(UiRect Panel, double Padding, double Inset, uint Background,
    uint Button, uint Foreground, bool AboveCenter, IReadOnlyList<DialogueCaption> Footer);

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
        (string Text, UiRect Row, bool Overlay)? hint = null)
    {
        if (state.ShowInput != (input != null)) throw new InvalidOperationException("Missing or stale editor.");
        var panel = style.Panel;
        double x = style.Padding + 1;
        double inner = panel.Width - 2 * x;
        bool scroll = !style.AboveCenter && rows.Count > 0;
        double contentX = scroll ? 0 : x;
        double y = style.Inset;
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
        double buttonWidth = style.AboveCenter ? CenterWidth : inner;
        if (style.AboveCenter) y = Math.Max(0, (band - rows.Values.Sum(r => r.Height + 8)) / 2);
        foreach (var answer in state.Answers)
        {
            string key = $"answer-{answer.Index}";
            var option = answer.Option;
            var row = rows[answer.Index];
            double inset = 12 + row.Border;
            var bounds = new UiRect(0, y, buttonWidth, row.Height);
            var label = new UiText(option.Text, 16, style.Foreground);
            var button = Box(key, bounds, new("button", option.Text, Disabled: !option.IsEnabled,
                Action: "choose"), style.Button, null, true,
                Box(key + "-label", new(inset, 8 + row.Border, buttonWidth - 2 * inset, row.TextHeight), default, text: label));
            (style.AboveCenter ? outside : content).Add(button);
            y += row.Height + 8;
        }

        if (outside.Count > 0)
            outside = [Box("answers", new((1280 - CenterWidth) / 2, 720 * .2, CenterWidth, band),
                new("group"), children: outside.ToArray())];

        // Footer actions belong to the game shell. Keep disabled group
        // opacity and the authored caption advances in the rendering host.
        const double padding = 17.5, gap = 6, buttonHeight = 15.96 + 7.5;
        double footerWidth = style.Footer.Sum(c => c.Advance + padding + gap) - gap;
        double left = (panel.Width - footerWidth) / 2;
        if (scroll)
        {
            double limit = panel.Height - style.Inset - (style.Footer.Count > 0 ? buttonHeight + 8 : 0);
            content = [Box("scroll", new(x, 0, inner, Math.Max(0, limit)), default, children: content.ToArray())];
        }
        for (int i = 0; i < style.Footer.Count; i++)
        {
            var c = style.Footer[i];
            var bounds = new UiRect(left, panel.Height - style.Inset - buttonHeight, c.Advance + padding, buttonHeight);
            content.Add(Box($"footer-{i}", bounds, new(c.Interactive ? "button" : "text", c.Text, Disabled: !c.Enabled), style.Button, null, c.Interactive,
                Box($"footer-{i}-label", new(0, 0, bounds.Width, bounds.Height), default,
                    text: new(c.Text, 12, style.Foreground))));
            left += bounds.Width + gap;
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
