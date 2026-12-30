// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Sdl;

namespace KNE;

internal sealed partial class GraphSession
{
    internal GraphNode? CaptureTarget(string id)=>Selected is {} n && n.Id==id &&
        n.Kind is ScriptNodeKind.TriggerCombination or ScriptNodeKind.TriggerKey?n:null;
    internal void RecordKeys(string value)=>Edit("triggerKeys",value);
}

internal sealed partial class Workspace
{
    private GraphNode? recording;
    private readonly HashSet<int> held=[];
    private readonly HashSet<string> chord=[];

    private void StartCapture(string id)
    {
        if (session.ActiveDocument?.Graph?.CaptureTarget(id) is not {} node) return;
        recording=node;
        Panel.TriggerPrompt=node.Kind==ScriptNodeKind.TriggerKey?"Нажмите нужную клавишу.":
            "Нажмите сочетание клавиш, затем отпустите все клавиши.";
        Panel.Layout();
        Panel.Focus("cancel-trigger");
    }

    private void StopCapture(string? value=null)
    {
        var node=recording;
        recording=null;
        held.Clear();
        chord.Clear();
        Panel.TriggerPrompt=null;
        Panel.Layout();
        if (node!=null && session.ActiveDocument?.Graph is {} graph && graph.CaptureTarget(node.Id)==node)
        {
            if (value!=null) graph.RecordKeys(value);
            graph.Inspector.Focus("captureKeys");
        }
    }

    private bool CaptureInput(WindowInput e)
    {
        switch (e.Action)
        {
            case WindowAction.Blur: StopCapture(); return false;
            case WindowAction.Close: StopCapture(); return true;
            case WindowAction.Press: Panel.Root.Input.Press(e.X,e.Y); return true;
            case WindowAction.Release: Panel.Root.Input.Release(e.X,e.Y); return true;
            case WindowAction.Move: case WindowAction.Wheel: case WindowAction.Text: case WindowAction.Composition: return true;
            case WindowAction.KeyUp:
                // Track physical keys, not labels. Left and right Ctrl share a
                // stored name but releasing one must not finish the chord.
                if (held.Remove(e.ScanCode) && held.Count==0) StopCapture(TriggerKeys.Chord(string.Join('+',chord)));
                return true;
            case WindowAction.Key:
                if (e.Repeat || !held.Add(e.ScanCode)) return true;
                chord.Add(TriggerKeys.From(e));
                if (recording!.Kind==ScriptNodeKind.TriggerCombination)
                {
                    if (e.Control) chord.Add("Ctrl");
                    if (e.Alt) chord.Add("Alt");
                    if (e.Shift) chord.Add("Shift");
                    if (e.Win) chord.Add("Win");
                }
                try
                {
                    var value=TriggerKeys.Chord(string.Join('+',chord));
                    if (recording.Kind==ScriptNodeKind.TriggerKey) StopCapture(value);
                    else { Panel.TriggerPrompt=value.Replace("+"," + "); Panel.Layout(); }
                }
                catch (ArgumentException error) { Panel.Status=error.Message; StopCapture(); }
                return true;
            default: return false;
        }
    }
}
