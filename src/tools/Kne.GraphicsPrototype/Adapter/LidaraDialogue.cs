// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Player.UI;
using KNE.Rendering;
using KNE.UI.Adapter;
using Lidara.UI.Core;

namespace Kne.GraphicsPrototype.Adapter;

// One per view. This object outlives native target replacements, but owns
// neither the text engine nor the session. A click returns an intent only.
public sealed class LidaraDialogue(Func<PresentedDialogue?> accepted, bool focusFirst = true) : ISceneDialogue, IDisposable
{
    private UiRoot? root;
    private UiDrawing? drawing;
    private PresentedState? binding;
    private ITextMetrics? metrics;
    private readonly Dictionary<long, PresentedAnswer> choices = [];
    private SessionCommand.Choose? intent;
    private bool sent, disposed;
    private PresentedDialogue? press;
    public long Focused => root?.Input.Focused ?? 0;
    public UiFrame? Frame => drawing?.Current;

    public DialogueSlice Compose(PresentedState state, SceneTheme theme, DialogueSpec spec, ITextMetrics fonts)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (root == null || !ReferenceEquals(metrics, fonts) || binding?.Area.Language != state.Area.Language ||
            spec.Body.Family != family)
        {
            root?.Dispose();
            family = spec.Body.Family;
            metrics = fonts;
            drawing = new(fonts, family, state.Area.Language);
            root = new(drawing, drawing);
            root.SetViewport(new(1280, 720));
            root.Input.Invoked += Choose;
        }

        var panel = spec.Panel;
        var style = new DialogueStyle(new(panel.X, panel.Y, panel.Width, panel.Height), theme.Padding,
            spec.Inset, theme.Panel, theme.Button, theme.Foreground,
            state.Snapshot.Story.ChoicePlacement == ChoicePlacement.AboveCenter,
            theme.Footer.Select(c => new DialogueCaption(c.Text, c.Advance, c.Enabled)).ToArray());
        var measure = fonts.Measure(new(0, 0, panel.Width - 2 * (theme.Padding + 1), 0), spec.Body);
        static UiText Label(Text t) => new(t.Value, t.Size, t.Argb);
        // ChoiceOptionButton uses display rounding before the Viewbox
        // scales the stage. Round the two borders and the line independently.
        double Round(double dip) => Math.Round(dip * spec.Dpi) / spec.Dpi;
        var rows = new Dictionary<int, AnswerLayout>();
        var styles = new Dictionary<string, UiInk>
        {
            ["panel"] = new(Shape: new(theme.Panel, 16.5, theme.Border, 1)),
            ["speaker"] = new(spec.Speaker),
            ["body"] = new(spec.Body)
        };
        var first = focusFirst ? state.Answers.FirstOrDefault(a => a.Option.IsEnabled) : null;
        foreach (var answer in state.Answers)
        {
            string key = $"answer-{answer.Index}";
            double stroke = answer == first ? 2 : 1;
            double border = Round(stroke);
            var label = new Text(answer.Option.Text, theme.Font, state.Area.Language,
                16, 400, theme.Foreground, [], spec.Alignment) {
                    DisplayScale = spec.Dpi,
                    ViewportTop = style.AboveCenter ? 0 : panel.Y + spec.Inset + measure.InkTop,
                    ViewportLeft = style.AboveCenter ? 0 : panel.X + theme.Padding + 1
                };
            double buttonWidth = style.AboveCenter ? DialogueView.CenterWidth : panel.Width - 2 * (theme.Padding + 1);
            double width = buttonWidth - 2 * (12 + border);
            var lines = fonts.Measure(new(0, 0, width, 0), label).Lines;
            rows.Add(answer.Index, new(border, lines.Sum(l => Round(l.Height))));
            double opacity = answer.Option.IsEnabled ? 1 : .4;
            styles[key] = new(Shape: new Rectangle(theme.Button, 8 + border / 2, theme.Name, border) { SnapToPixels = true, FillRadius = 8 - stroke / 2 },
                GroupOpacity: opacity);
            styles[key + "-label"] = new(label, GroupOpacity: opacity);
        }
        var view = DialogueView.Create(state, style, Label(spec.Body), measure.Lines.Sum(l => l.Height),
            spec.Speaker is { } speaker ? Label(speaker) : null, rows);

        bool changed = binding?.Generation != state.Generation || binding.Version != state.Version;
        if (changed)
        {
            root.ReplaceDocument(view);
            sent = false;
            press = null;
        }
        else root.SetContent(view);
        root.TryPresent();
        binding = state;

        var frame = drawing!.Current!.Value;
        var nodes = frame.Nodes.ToDictionary(n => n.Key);
        var answers = ImmutableArray.CreateBuilder<Answer>();
        choices.Clear();
        foreach (var answer in state.Answers)
        {
            var key = $"answer-{answer.Index}";
            var node = nodes[key];
            if (changed && answer == first && !node.Visible.IsEmpty) root.Input.Focus(node.Id);
            choices.Add(node.Id, answer);
            answers.Add(new(answer.Index, answer.Option, UiDrawing.RectOf(node.Visible)));
        }
        for (int i = 0; i < theme.Footer.Length; i++)
        {
            var c = theme.Footer[i];
            double opacity = c.Enabled ? 1 : .4;
            styles[$"footer-{i}"] = new(Shape: new(theme.Button, 8.375, theme.Name, .75), GroupOpacity: opacity);
            styles[$"footer-{i}-label"] = new(new Text(c.Text, theme.Font, state.Area.Language, 12, 400,
                theme.Foreground, [], Alignment.Center) { CaptionAdvance = c.Advance }, GroupOpacity: opacity);
        }
        var commands = drawing.Translate("dialogue", n => styles[n.Key]);
        int body = 0;
        while (body < frame.Commands.Count && frame.Nodes[frame.Commands[body].Node].Key != "body") body++;
        return new(commands, answers.ToImmutable(), body, frame.Revision);
    }

    private string? family;

    private void Choose(long id)
    {
        if (sent || !choices.TryGetValue(id, out var answer)) return;
        intent = answer.Select();
        sent = intent != null;
    }

    private bool Current(PresentedDialogue frame) => !disposed && !sent && accepted() == frame &&
        binding?.Generation == frame.Id.Session && binding.Version == frame.Id.Publication &&
        Frame?.Revision == frame.Revision;

    public bool Press(PresentedDialogue frame, double x, double y)
    {
        press = null;
        root?.Input.CancelPress();
        if (!Current(frame)) return false;
        var point = frame.Projection.Logical(x, y);
        if (!root!.Input.Press(point.X, point.Y)) return false;
        press = frame;
        return true;
    }

    public SessionCommand.Choose? Release(PresentedDialogue frame, double x, double y)
    {
        var before = press;
        press = null;
        if (before is not { } down || down.Id.Surface != frame.Id.Surface ||
            down.FirstFrame != frame.FirstFrame || !Current(frame))
        {
            root?.Input.CancelPress();
            return null;
        }
        var point = frame.Projection.Logical(x, y);
        intent = null;
        root!.Input.Release(point.X, point.Y);
        return intent;
    }

    public void Dispose()
    {
        disposed = true;
        root?.Dispose();
        root = null;
        binding = null;
        drawing = null;
        choices.Clear();
    }
}
