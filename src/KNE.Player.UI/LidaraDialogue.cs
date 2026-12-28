// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.UI.Adapter;
using Lidara.UI.Core;

namespace KNE.Player.UI;

// One per view. This object outlives native target replacements, but owns
// neither the text engine nor the session. A click returns an intent only.
public sealed class LidaraDialogue(Func<PresentedDialogue?> accepted, bool focusFirst = true) : ISceneDialogue, IDisposable
{
    private UiRoot? root;
    private UiDrawing? drawing;
    private PresentedState? binding;
    private ITextMetrics? metrics;
    private readonly Dictionary<long, PresentedAnswer> choices = [];
    // The host binds localized captions by position. Shell actions never
    // become game commands or depend on the language of the label.
    public event Action<int>? FooterInvoked;
    private readonly Dictionary<long,int> footer = [];
    private SessionCommand? intent;
    private UiEditor? editor;
    private int? revealed;
    public bool HoverInline(PresentedDialogue frame, InlineTarget? target, double x, double y)
    {
        if (!Current(frame)) return false;
        int? next = target?.Spoiler != null ? target.Start : null;
        var pt = frame.Projection.Logical(x,y);
        var previous = hint;
        hint = target?.Tooltip is { } text ? (text,new UiRect(pt.X,pt.Y,8,16),false) : null;
        if (previous != hint || next != revealed) LocalRevision++;
        revealed = next;
        return target != null;
    }

    private (string Text, UiRect Row, bool Overlay)? hint;
    public UiRoot? AutomationRoot => root;

    public SessionCommand? TakeAutomationAction()
    {
        if (editor != null && !editor.Composing) Normalize();
        LocalRevision++;
        return Take();
    }

    public long LocalRevision { get; private set; }

    public bool Hover(PresentedDialogue frame, double x, double y)
    {
        if (!Current(frame)) return false;
        var point = frame.Projection.Logical(x, y);
        var previous = hint;
        hint = null;
        foreach (var node in Frame!.Value.Nodes)
        {
            if (!node.Visible.Contains(point.X, point.Y) || !choices.TryGetValue(node.Id, out var answer) ||
                answer.Option is not { IsEnabled: false, Hint.Length: > 0 } option) continue;
            hint = (option.Hint, node.Visible, option.HintPlacement == "overlay");
            break;
        }
        if (previous != hint) LocalRevision++;
        return hint != null;
    }
    private long fieldId, submitId, cancelId;
    private int scrollOffset;
    private long pendingFocus;

    // Always use the last presented viewport, including its DPI and letterbox.
    // The question, disabled rows and gaps must all accept the wheel.
    public bool Scroll(PresentedDialogue frame, double x, double y, int steps)
    {
        if (!Current(frame) || steps == 0) return false;
        var point = frame.Projection.Logical(x, y);
        foreach (var node in Frame!.Value.Nodes)
        {
            if (node.Key != "scroll" || node.Semantics.Scroll is not { } range ||
                !node.Visible.Contains(point.X, point.Y)) continue;
            int next = (int)Math.Clamp(scrollOffset + 48L * steps, 0, range.Maximum);
            if (next == scrollOffset) return false;
            MoveViewport(next, 0);
            return true;
        }
        return false;
    }

    private void MoveViewport(int offset, long focus)
    {
        // Never allow a release to activate the row that slid under a press.
        root!.Input.CancelPress();
        press = null;
        hint = null;
        pendingFocus = focus;
        scrollOffset = offset;
        LocalRevision++;
    }

    private bool NavigateInline(bool backwards)
    {
        var nodes = Frame!.Value.Nodes;
        var viewport = nodes.FirstOrDefault(n => n.Key == "scroll");
        if (viewport.Semantics.Scroll is not { Maximum: > 0 } range || viewport.Visible.IsEmpty) return false;
        // Generic navigation deliberately skips clipped nodes. Here only the
        // host knows how to reveal an offscreen answer. Keep the footer in
        // tab order and never activate an ID before its new frame is accepted.
        var order = nodes.Where(n => !n.Semantics.Disabled && !n.Semantics.SkipTab &&
            (choices.ContainsKey(n.Id) || footer.ContainsKey(n.Id) && n.HitTest && !n.Visible.IsEmpty)).ToArray();
        if (order.Length == 0) return false;
        int index = Array.FindIndex(order, n => n.Id == Focused);
        if (index < 0 && backwards) index = 0;
        var target = order[(index + (backwards ? -1 : 1) + order.Length) % order.Length];
        int offset = range.First;
        if (choices.ContainsKey(target.Id))
        {
            double top = target.Bounds.Y - viewport.Visible.Y;
            double bottom = top + target.Bounds.Height - viewport.Visible.Height;
            if (top < 0 || target.Bounds.Height > viewport.Visible.Height) offset += (int)Math.Floor(top);
            else if (bottom > 0) offset += (int)Math.Ceiling(bottom);
        }
        MoveViewport(Math.Clamp(offset, 0, range.Maximum), target.Id);
        return true;
    }
    private bool sent, disposed;
    private PresentedDialogue? press;
    public (int Anchor,int Caret)? Selection => editor == null ? null : (editor.Anchor,editor.Caret);
    public bool EditorLayout { get; set; }
    public bool Editing => editor != null && fieldId != 0 && Focused == fieldId;
    public long Focused => root?.Input.Focused ?? 0;
    public UiFrame? Frame => drawing?.Current;
    // Sample at publication boundaries only. Reading these counters does
    // not force a layout or keep the detached element tree alive.
    public UiStatistics Statistics => root?.Statistics ?? default;
    public UiLayoutStatistics Layout => root?.LayoutStatistics ?? default;

    public DialogueSlice Compose(PresentedState state, SceneTheme theme, DialogueSpec spec, ITextMetrics fonts)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        bool rebuilt = root == null || !ReferenceEquals(metrics, fonts) || binding?.Area.Language != state.Area.Language ||
            spec.Body.Family != family;
        if (rebuilt)
        {
            root?.Dispose();
            family = spec.Body.Family;
            metrics = fonts;
            drawing = new(fonts, family, state.Area.Language);
            root = new(drawing, drawing);
            root.SetViewport(new(1280, 720));
            root.Input.Invoked += Choose;
        }

        drawing!.EditorLayout = EditorLayout && state.ShowInput;
        var tree = root!;
        var panel = spec.Panel;
        var settingsList = state.Snapshot.Visuals.UiConfigurations;
        GameplayStyleData? Configuration(string key) => settingsList.LastOrDefault(c => c.Target == key)?.Style;
        var profile = Configuration("dialogue");
        var choice = Configuration("choice");
        string[] actions = ["rollback","history","auto_save","save","load","pause"];
        var captions = theme.Footer.Select((c,i) =>
        {
            var profile = i < actions.Length ? Configuration(actions[i]) : null;
            if (profile == null) return new DialogueCaption(c.Text,c.Advance,c.Enabled,FooterInvoked != null);
            var box = SceneBuilder.Geometry(profile);
            return new DialogueCaption(c.Text,c.Advance,c.Enabled,FooterInvoked != null,
                new(box.X,box.Y,box.Width,box.Height),profile.FontSize,SceneBuilder.Color(profile.TextColor),
                SceneBuilder.Color(profile.BackgroundColor));
        }).ToArray();
        var placement = state.Snapshot.Story.ChoicePlacement;
        bool detached = placement == ChoicePlacement.AboveCenter || placement == null && choice != null;
        double widthOfChoice = Math.Min(1280,choice?.Width ?? DialogueView.CenterWidth);
        var area = new UiRect((1280-widthOfChoice)/2,720*.2,widthOfChoice,720*.42);
        if (placement == null && choice != null)
        {
            var box = SceneBuilder.Geometry(choice);
            area = new(box.X,box.Y,box.Width,720-box.Y);
        }
        var style = new DialogueStyle(new(panel.X, panel.Y, panel.Width, panel.Height), profile?.PaddingLeft ?? theme.Padding,
            spec.Inset, theme.Panel, choice == null ? theme.Button : SceneBuilder.Color(choice.BackgroundColor),theme.Foreground,
            detached,captions,profile?.PaddingRight,profile?.PaddingBottom + 1,area);
        double inner = Math.Max(0,panel.Width - style.Padding - (style.Right ?? style.Padding) - 2);
        var measure = fonts.Measure(new(0,0,inner,0),spec.Body);
        if (binding?.Generation != state.Generation || binding.Version != state.Version) revealed = null;
        static UiText Label(Text t) => new(t.Value, t.Size, t.Argb);
        // ChoiceOptionButton uses display rounding before the Viewbox
        // scales the stage. Round the two borders and the line independently.
        double Round(double dip) => Math.Round(dip * spec.Dpi) / spec.Dpi;
        var rows = new Dictionary<int, AnswerLayout>();
        var styles = new Dictionary<string, UiInk>
        {
            ["panel"] = new(Shape: new(theme.Panel,(profile?.CornerRadius ?? 16)+.5,theme.Border,1)),
            ["speaker"] = new(spec.Speaker),
            ["body"] = new(spec.Body with { RevealedSpan = revealed })
        };
        var story = state.Snapshot.Story;
        bool newSession = binding?.Generation != state.Generation;
        bool fresh = newSession || binding!.Snapshot.Story.Kind != story.Kind ||
            binding.Snapshot.Story.Identity != story.Identity ||
            binding.Snapshot.Story.PresentationId != story.PresentationId || binding.Snapshot.Story.Input != story.Input;
        if (fresh || rebuilt || detached || state.Answers.IsEmpty)
        {
            scrollOffset = 0;
            pendingFocus = 0;
        }
        long target = pendingFocus != 0 ? pendingFocus : Focused;
        int? highlighted = !detached && !fresh && !rebuilt && choices.TryGetValue(target, out var selected) ? selected.Index : null;
        var first = focusFirst ? state.Answers.FirstOrDefault(a => a.Option.IsEnabled) : null;
        foreach (var answer in state.Answers)
        {
            string key = $"answer-{answer.Index}";
            double stroke = answer == first ? 2 : 1;
            double border = Round(stroke);
            var label = new Text(answer.Option.Text,choice?.FontFamily ?? theme.Font,state.Area.Language,
                choice?.FontSize ?? 16,SceneBuilder.Weight(choice),choice == null ? theme.Foreground : SceneBuilder.Color(choice.TextColor),
                [],state.Snapshot.Story.ChoiceTextAlignment == null && choice != null ?
                    Enum.Parse<Alignment>(choice.TextAlignment,true) : spec.Alignment) {
                    DisplayScale = spec.Dpi,
                    ViewportTop = style.AboveCenter ? 0 : panel.Y + spec.Inset + measure.InkTop,
                    ViewportLeft = style.AboveCenter ? 0 : panel.X + theme.Padding + 1
                };
            double buttonWidth = style.AboveCenter ? area.Width : inner;
            double width = Math.Max(0,buttonWidth - (choice?.PaddingLeft ?? 12) - (choice?.PaddingRight ?? 12) - 2*border);
            var lines = fonts.Measure(new(0, 0, width, 0), label).Lines;
            rows.Add(answer.Index, new(border,lines.Sum(l => Round(l.Height)),choice?.PaddingLeft ?? 12,
                choice?.PaddingTop ?? 8,choice?.PaddingRight ?? 12,choice?.PaddingBottom ?? 8,label.Size,label.Argb,choice?.Height));
            double opacity = (answer.Option.IsEnabled ? 1 : .4) * (choice?.Opacity ?? 1);
            // The border may move with focus, but the measured rows must not.
            if (highlighted.HasValue)
            {
                stroke = highlighted == answer.Index ? 2 : 1;
                border = Round(stroke);
            }
            styles[key] = new(Shape: new Rectangle(style.Button, (choice?.CornerRadius ?? 8) + border / 2, theme.Name, border) { SnapToPixels = true, FillRadius = Math.Max(0,(choice?.CornerRadius ?? 8) - stroke/2) },
                GroupOpacity: opacity);
            styles[key + "-label"] = new(label, GroupOpacity: opacity);
        }
        InputView? input = null;
        if (state.ShowInput && story.Input is { } settings)
        {
            if (fresh || editor == null) editor = new(password: settings.IsPassword, singleLine: true);
            bool focused = fresh ? settings.AutoFocus : Focused == fieldId;
            input = new(editor, focused ? "" : settings.Placeholder, settings.InputMask, story.InputFeedback,
                settings is { BranchOnResult: true, HasCancelOutput: true });
        }
        else editor = null;
        if (binding?.Generation != state.Generation || binding.Version != state.Version) hint = null;
        var view = DialogueView.Create(state, style, Label(spec.Body), measure.Lines.Sum(l => l.Height),
            spec.Speaker is { } speaker ? Label(speaker) : null, rows, input, hint, scrollOffset);

        bool changed = binding?.Generation != state.Generation || binding.Version != state.Version;
        if (changed)
        {
            // The component keys belong to this session. A publication only
            // invalidates its input lease. Keep stable panel and footer nodes.
            if (fresh) tree.Input.ClearFocus();
            else tree.Input.CancelPress();
            intent = null;
            sent = false;
            press = null;
        }
        if (newSession && !rebuilt) tree.ReplaceDocument(view);
        else tree.SetContent(view);
        tree.TryPresent();
        binding = state;

        var frame = drawing!.Current!.Value;
        var nodes = frame.Nodes.ToDictionary(n => n.Key);
        scrollOffset = nodes.TryGetValue("scroll", out var viewport) ? viewport.Semantics.Scroll?.First ?? 0 : 0;
        if (pendingFocus != 0)
        {
            tree.Input.Focus(pendingFocus);
            pendingFocus = 0;
        }
        fieldId = submitId = cancelId = 0;
        if (input != null)
        {
            fieldId = nodes["field"].Id;
            submitId = nodes["submit"].Id;
            if (input.Cancel) cancelId = nodes["cancel"].Id;
            if ((fresh || rebuilt) && story.Input!.AutoFocus && tree.Input.Focus(fieldId))
            {
                tree.TryPresent();
                frame = drawing.Current!.Value;
            }
        }
        var answers = ImmutableArray.CreateBuilder<Answer>();
        choices.Clear();
        foreach (var answer in state.Answers)
        {
            var key = $"answer-{answer.Index}";
            var node = nodes[key];
            if ((fresh || rebuilt) && answer == first && !node.Visible.IsEmpty) tree.Input.Focus(node.Id);
            choices.Add(node.Id, answer);
            answers.Add(new(answer.Index, answer.Option, UiDrawing.RectOf(node.Visible)));
        }
        footer.Clear();
        for (int i = 0; i < theme.Footer.Length; i++)
        {
            var c = theme.Footer[i];
            var skin = i < actions.Length ? Configuration(actions[i]) : null;
            if (c.Enabled) footer.Add(nodes[$"footer-{i}"].Id, i);
            double opacity = (c.Enabled ? 1 : .4) * (skin?.Opacity ?? 1);
            styles[$"footer-{i}"] = new(Shape: new(captions[i].Fill ?? theme.Button, (skin?.CornerRadius ?? 8)+.375,theme.Name,.75), GroupOpacity: opacity);
            styles[$"footer-{i}-label"] = new(new Text(c.Text,skin?.FontFamily ?? theme.Font,state.Area.Language,captions[i].Size,SceneBuilder.Weight(skin),
                captions[i].Color ?? theme.Foreground,[], Alignment.Center) { CaptionAdvance = skin == null ? c.Advance : null }, GroupOpacity: opacity);
        }
        var commands = drawing.Translate("dialogue", n => styles.GetValueOrDefault(n.Key));
        int body = 0;
        while (body < frame.Commands.Count && frame.Nodes[frame.Commands[body].Node].Key != "body") body++;
        return new(commands, answers.ToImmutable(), body == frame.Commands.Count ? -1 : body, frame.Revision);
    }

    private string? family;

    private void Choose(long id)
    {
        if (sent) return;
        if (footer.TryGetValue(id, out var index))
        {
            FooterInvoked?.Invoke(index);
            return;
        }
        if (editor != null && id == submitId) intent = new SessionCommand.Submit(editor.Value);
        else if (editor != null && id == cancelId) intent = new SessionCommand.Submit("", true);
        else if (choices.TryGetValue(id, out var answer)) intent = answer.Select();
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

    // Normalize after insertion, including paste. A rejected submit and a
    // background tick retain the editor as long as the input identity matches.
    public bool ComposeInput(PresentedDialogue frame, string? pending)
    {
        if (!Current(frame) || editor == null || Focused != fieldId || !root!.Input.Compose(pending)) return false;
        LocalRevision++;
        return true;
    }

    public SessionCommand? Key(PresentedDialogue frame,UiKey key,bool shift=false,bool repeat=false,IUiClipboard? clipboard=null)
    {
        if (!Current(frame)) return null;
        if (pendingFocus != 0 || key == UiKey.Tab && NavigateInline(shift)) return null;
        if (key == UiKey.Enter && editor != null && Focused == fieldId)
            return repeat || editor.Composing ? null : Submit(frame);
        if (key == UiKey.Escape && editor != null && !editor.Composing)
            return repeat ? null : Submit(frame,escape:true);
        intent = null;
        if (root!.Input.Key(key,shift,repeat,clipboard))
        {
            if (editor != null && !editor.Composing) Normalize();
            LocalRevision++;
        }
        return Take();
    }

    public bool Insert(PresentedDialogue frame, string value)
    {
        if (!Current(frame) || editor == null || Focused != fieldId || !root!.Input.Text(value)) return false;
        Normalize();
        LocalRevision++;
        return true;
    }

    private void Normalize()
    {
        string formatted = binding!.Snapshot.Story.Input!.NormalizeDraft(editor!.Value);
        if (formatted != editor.Value) root!.Input.SetValue(fieldId, formatted);
    }

    public SessionCommand.Submit? Submit(PresentedDialogue frame, bool cancel = false, bool escape = false)
    {
        if (!Current(frame) || editor == null || editor.Composing) return null;
        if (escape && binding!.Snapshot.Story.Input!.IgnoreEscape) return null;
        long id = cancel || escape ? cancelId : submitId;
        intent = null;
        return id != 0 && root!.Input.Invoke(id) ? Take() as SessionCommand.Submit : null;
    }

    private SessionCommand? Take()
    {
        var result = intent;
        intent = null;
        return result;
    }

    public SessionCommand.Choose? Release(PresentedDialogue frame, double x, double y) =>
        ReleaseCommand(frame,x,y) as SessionCommand.Choose;

    public SessionCommand? ReleaseCommand(PresentedDialogue frame, double x, double y)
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
        long focused = Focused;
        root!.Input.Release(point.X, point.Y);
        if (editor != null && Focused != focused) LocalRevision++;
        return Take();
    }

    public void Dispose()
    {
        disposed = true;
        FooterInvoked = null;
        footer.Clear();
        root?.Dispose();
        root = null;
        binding = null;
        intent = null;
        editor = null;
        drawing = null;
        choices.Clear();
    }
}
