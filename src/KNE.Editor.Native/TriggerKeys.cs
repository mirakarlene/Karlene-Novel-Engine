// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Graphics.Sdl;

namespace KNE;

// These are the persisted scenario names, not editor shortcut bindings.
// Multi-key triggers can include several non-modifiers and standalone modifiers.
internal static class TriggerKeys
{
    internal static string Single(string text)
    {
        string key=Chord(text.Trim() switch
        {
            "↑"=>"Up","↓"=>"Down","←"=>"Left","→"=>"Right","Esc"=>"Escape",var name=>name
        });
        return !key.Contains('+')?key:throw new ArgumentException("Укажите отдельную клавишу без сочетания.");
    }

    internal static string Sequence(string text)=>text.Length is >0 and <=1024
        ?string.Join(',',text.Split(',').Select(Single))
        :throw new ArgumentException("Укажите последовательность отдельных клавиш через запятую.");

    private static readonly Dictionary<string,string> Names=Enum.GetNames<EditorHotkeys.Key>()
        .Where(k=>k is not ("None" or "Backspace"))
        .Concat("Back Return Capital CapsLock Pause PrintScreen Snapshot NumLock Scroll Apps OemBackslash Clear Help Print Select Cancel Sleep Separator Prior Next BrowserBack BrowserForward BrowserRefresh BrowserStop BrowserSearch BrowserFavorites BrowserHome VolumeMute VolumeDown VolumeUp MediaNextTrack MediaPreviousTrack MediaStop MediaPlayPause LaunchMail SelectMedia LaunchApplication1 LaunchApplication2".Split(' '))
        .ToDictionary(k=>k,StringComparer.OrdinalIgnoreCase);

    internal static string Chord(string text)
    {
        if (text.Length>160) throw new ArgumentException("Слишком длинное сочетание клавиш.");
        var keys=new SortedSet<string>(StringComparer.Ordinal);
        foreach (var part in text.Split('+',StringSplitOptions.TrimEntries))
            keys.Add(part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" or "LEFTCTRL" or "RIGHTCTRL"=>"Ctrl",
                "SHIFT" or "LEFTSHIFT" or "RIGHTSHIFT"=>"Shift",
                "ALT" or "LEFTALT" or "RIGHTALT"=>"Alt",
                "WIN" or "LWIN" or "RWIN"=>"Win",
                "BACKSPACE"=>"Back",
                _=>Names.GetValueOrDefault(part)??throw new ArgumentException("Неизвестная клавиша: "+part)
            });
        if (keys.Count>8) throw new ArgumentException("Сочетание должно содержать от 1 до 8 клавиш.");
        return string.Join('+',keys);
    }

    internal static string From(WindowInput input)=>input.ScanCode switch
    {
        224 or 228=>"Ctrl",225 or 229=>"Shift",226 or 230=>"Alt",227 or 231=>"Win",
        57=>"CapsLock",70=>"PrintScreen",71=>"Scroll",72=>"Pause",83=>"NumLock",100=>"OemBackslash",101=>"Apps",
        _=>EditorHotkeys.Translate(input).Item1.ToString()
    };
}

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
