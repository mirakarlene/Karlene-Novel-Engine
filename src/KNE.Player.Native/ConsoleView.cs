// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Sdl;
using KNE.UI.Adapter;
using Lidara.UI.Core;

namespace KNE.Player.Native;

// Layout is in window DIP. Only the embedded form is mapped back into the
// game's logical coordinates before joining its existing GPU submission.
internal sealed class ConsoleView : IDisposable
{
    private sealed class Element : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private readonly UiDrawing drawing;
    internal readonly UiRoot Root;
    private readonly UiEditor editor = new(singleLine: true);
    private string? invoked;
    private bool dragging;
    private int logOffset, stateOffset;
    private double height = 260, width, bottom;
    internal bool Editing => Root.Input.Focused == Field;
    internal double Height => height;
    private long Field => drawing.Current!.Value.Nodes.First(n => n.Key == "command").Id;

    internal ConsoleView(ITextMetrics metrics, string language)
    {
        drawing = new(metrics, "Consolas", language) { EditorLayout = true };
        Root = new(drawing, drawing);
        Root.Input.Invoked += id => invoked = drawing.Current!.Value.Nodes.First(n => n.Id == id).Key;
    }

    private static UiElement Node(string id, UiVisual visual, params UiElement[] children) =>
        UiElement.Create<Element, UiVisual>(id, visual, children);

    internal ImmutableArray<Draw> Build(GameViewport area, bool embedded, string status, string output, string variables)
    {
        double scale = embedded ? area.Scale : 1;
        width = embedded ? area.LogicalWidth * scale : area.Width;
        double available = embedded ? area.LogicalHeight * scale : area.Height;
        double m = embedded ? 16 : 0;
        double x = m + 16, right = width - x;
        double half = (right - x - 16) / 2;
        bottom = embedded ? Math.Min(m + height, available - m) : available;
        double field = bottom - (embedded ? 62 : 48);
        bool small = right - x < 385;
        double top = m + (small ? 46 : 16);
        double y = top + 36;
        List<UiElement> controls = [];
        void Label(string id, double left, double pos, double w, double h, string text, uint color = 0xffdddddd)
        {
            controls.Add(Node(id, new(new(Width:w, Height:h), new(left,pos),
                new("text",text), Text:new(text,12,color))));
        }
        void Button(string id, double left, double w, string text)
        {
            controls.Add(Node(id, new(new(Width:w, Height:28, Padding:5),new(left,top),
                new("button",text,Action:id), HitTest:true, Fill:0xff563972, FocusColor:0xffd3acff, Text:new(text,13,0xffffffff))));
        }
        void Pane(string id, string text, double left, ref int offset, bool tail)
        {
            int rows = Math.Max(1, (int)((field - y - 25) / 16));
            int columns = Math.Max(1, (int)(half / 7.5));
            var lines = new List<string>();
            foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
            {
                for (int i = 0; i < line.Length;)
                {
                    int end = Math.Min(line.Length, i + columns);
                    if (end < line.Length)
                    {
                        // Wrap command names as a unit where possible. Long
                        // values still have to fit in the narrow variables pane.
                        int space = line.LastIndexOf(' ', end - 1, end - i);
                        if (space > i) end = space + 1;
                        else if (char.IsHighSurrogate(line[end-1])) end++;
                    }
                    lines.Add(line[i..end]);
                    i = end;
                }
            }
            int max = Math.Max(0, lines.Count - rows);
            offset = Math.Clamp(offset, 0, max);
            int start = tail ? max - offset : offset;
            for (int i = 0; i < rows && start+i < lines.Count; i++)
                Label(id+i, left, y+20+i*16, half, 16, lines[start+i]);
        }
        controls.Add(Node("panel",new(new(Width:width-2*m,Height:bottom-m),new(m,m),Fill:0xf0181024)));
        double statusWidth = small ? right-x : right-x-252;
        int capacity = Math.Max(1, (int)(statusWidth/7.5)-1);
        // Keep the node or line number at the end of long scene paths.
        if (status.Length > capacity+1)
        {
            if (char.IsLowSurrogate(status[^capacity])) capacity++;
            status = "…" + status[^capacity..];
        }
        Label("status", x, m+18, statusWidth, 22, status, 0xffffffff);
        Button("stop", right-244, 98, "Остановить");
        Button("close", right-138, 138, "Закрыть консоль");
        Label("log", x, y, half, 18, "Вывод", 0xffd3acff);
        Label("vars", x+half+16, y, half, 18, "Переменные проекта", 0xffd3acff);
        Pane("out", output, x, ref logOffset, true);
        Pane("var", variables, x+half+16, ref stateOffset, false);
        controls.Add(Node("command",new(new(Width:right-x,Height:32,Padding:6),new(x,field),
            new("edit","Команда отладки"),HitTest:true,Fill:0xffffffff,Text:new("",14,0xff121212),Editor:editor)));
        if (embedded)
            controls.Add(Node("grip",new(new(Width:44,Height:2),new(width/2-22,bottom-19),Fill:0xff8e60b5)));

        bool initial = drawing.Current == null;
        Root.SetViewport(new((int)Math.Ceiling(width), (int)Math.Ceiling(available)));
        Root.SetContent(Node("console",new(new(Width:width,Height:available),
            Semantics:new("dialog","Консоль игры")), controls.ToArray()));
        Root.TryPresent();
        if (initial) { Root.Input.Focus(Field); Root.TryPresent(); }
        var result = drawing.Translate("shell:console");
        if (scale == 1) return result;
        Rect Logical(Rect r) => new(r.X/scale, r.Y/scale, r.Width/scale, r.Height/scale);
        return [.. result.Select(c => c with
        {
            Bounds = Logical(c.Bounds), Clip = Logical(c.Clip),
            Paint = c.Paint is Text t ? t with { Size=t.Size/scale } : c.Paint
        })];
    }

    internal string? TakeAction()
    {
        var action = invoked;
        invoked = null;
        return action switch { "stop" => ":stop", "close" => ":close", _ => null };
    }

    internal string? Input(WindowInput input, GameViewport area, bool embedded, UiKey? key)
    {
        double x = input.X / area.DpiX - (embedded ? area.Left : 0);
        double y = input.Y / area.DpiY - (embedded ? area.Top : 0);
        switch (input.Action)
        {
            case WindowAction.Close:
            case WindowAction.Key when input.Key == WindowKey.Escape: return ":close";
            case WindowAction.Press when embedded && Math.Abs(y-bottom+19) <= 6:
                dragging = true;
                break;
            case WindowAction.Press: Root.Input.Press(x,y,input.Shift); break;
            case WindowAction.Move when dragging:
                height = Math.Clamp(y+3, 200, Math.Max(200, area.Height-32));
                break;
            case WindowAction.Move: Root.Input.Drag(x,y); break;
            case WindowAction.Release:
                if (!dragging) Root.Input.Release(x,y);
                dragging = false;
                break;
            case WindowAction.Blur: dragging = false; Root.Input.CancelPress(); Root.Input.Compose(null); break;
            case WindowAction.Wheel:
                if (x < width/2) logOffset += input.Steps*3;
                else stateOffset -= input.Steps*3;
                break;
            case WindowAction.Text when input.Text != null && editor.Value.Length+input.Text.Length <= 4096:
                Root.Input.Text(input.Text);
                break;
            case WindowAction.Composition: Root.Input.Compose(input.Text); break;
            case WindowAction.Key when key == UiKey.Enter && Editing && !editor.Composing:
                var command = editor.Value;
                Root.Input.SetValue(Field,"");
                return command;
            case WindowAction.Key when key.HasValue: Root.Input.Key(key.Value,input.Shift,input.Repeat); break;
        }
        return TakeAction();
    }

    public void Dispose() => Root.Dispose();
}
