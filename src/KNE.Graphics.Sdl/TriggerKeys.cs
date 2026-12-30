// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE.Graphics.Sdl;

public enum PhysicalKey
{
    None,A,B,C,D,E,F,G,H,I,J,K,L,M,N,O,P,Q,R,S,T,U,V,W,X,Y,Z,
    D0,D1,D2,D3,D4,D5,D6,D7,D8,D9,
    F1,F2,F3,F4,F5,F6,F7,F8,F9,F10,F11,F12,F13,F14,F15,F16,F17,F18,F19,F20,F21,F22,F23,F24,
    Insert,Delete,Tab,Home,End,PageUp,PageDown,Space,Enter,Escape,Left,Right,Up,Down,Backspace,
    OemMinus,OemPlus,OemOpenBrackets,OemCloseBrackets,OemPipe,OemSemicolon,OemQuotes,
    OemTilde,OemComma,OemPeriod,OemQuestion,Divide,Multiply,Subtract,Add,Decimal,
    NumPad0,NumPad1,NumPad2,NumPad3,NumPad4,NumPad5,NumPad6,NumPad7,NumPad8,NumPad9
}

// These are the persisted scenario names, not editor shortcut bindings.
// Multi-key triggers can include several non-modifiers and standalone modifiers.
public static class TriggerKeys
{
    public static string Single(string text)
    {
        string key=Chord(text.Trim() switch
        {
            "↑"=>"Up","↓"=>"Down","←"=>"Left","→"=>"Right","Esc"=>"Escape",var name=>name
        });
        return !key.Contains('+')?key:throw new ArgumentException("Укажите отдельную клавишу без сочетания.");
    }

    public static string Sequence(string text)=>text.Length is >0 and <=1024
        ?string.Join(',',text.Split(',').Select(Single))
        :throw new ArgumentException("Укажите последовательность отдельных клавиш через запятую.");

    private static readonly Dictionary<string,string> Names=Enum.GetNames<PhysicalKey>()
        .Where(k=>k is not ("None" or "Backspace"))
        .Concat("Back Return Capital CapsLock Pause PrintScreen Snapshot NumLock Scroll Apps OemBackslash Clear Help Print Select Cancel Sleep Separator Prior Next BrowserBack BrowserForward BrowserRefresh BrowserStop BrowserSearch BrowserFavorites BrowserHome VolumeMute VolumeDown VolumeUp MediaNextTrack MediaPreviousTrack MediaStop MediaPlayPause LaunchMail SelectMedia LaunchApplication1 LaunchApplication2".Split(' '))
        .ToDictionary(k=>k,StringComparer.OrdinalIgnoreCase);

    public static string Chord(string text)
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
                "BACKSPACE"=>"Back", "RETURN"=>"Enter", "CAPITAL"=>"CapsLock", "SNAPSHOT"=>"PrintScreen",
                "PRIOR"=>"PageUp", "NEXT"=>"PageDown", "ESC"=>"Escape",
                _=>Names.GetValueOrDefault(part)??throw new ArgumentException("Неизвестная клавиша: "+part)
            });
        if (keys.Count>8) throw new ArgumentException("Сочетание должно содержать от 1 до 8 клавиш.");
        return string.Join('+',keys);
    }

    public static string From(WindowInput input)=>input.ScanCode switch
    {
        224 or 228=>"Ctrl",225 or 229=>"Shift",226 or 230=>"Alt",227 or 231=>"Win",
        57=>"CapsLock",70=>"PrintScreen",71=>"Scroll",72=>"Pause",83=>"NumLock",100=>"OemBackslash",101=>"Apps",
        _=>Physical(input) switch { PhysicalKey.Backspace => "Back", var key => key.ToString() }
    };

    public static PhysicalKey Physical(WindowInput input)
    {
        // USB positions are invariant under a switch between RU and EN.
        return input.ScanCode switch
        {
            >= 4 and <= 29 => PhysicalKey.A+(input.ScanCode-4),
            >= 30 and <= 38 => PhysicalKey.D1+(input.ScanCode-30),
            39 => PhysicalKey.D0,
            45 => PhysicalKey.OemMinus,46 => PhysicalKey.OemPlus,47 => PhysicalKey.OemOpenBrackets,48 => PhysicalKey.OemCloseBrackets,
            49 => PhysicalKey.OemPipe,51 => PhysicalKey.OemSemicolon,52 => PhysicalKey.OemQuotes,53 => PhysicalKey.OemTilde,
            54 => PhysicalKey.OemComma,55 => PhysicalKey.OemPeriod,56 => PhysicalKey.OemQuestion,
            >= 58 and <= 69 => PhysicalKey.F1+(input.ScanCode-58),
            >= 104 and <= 115 => PhysicalKey.F13+(input.ScanCode-104),
            73 => PhysicalKey.Insert,84 => PhysicalKey.Divide,85 => PhysicalKey.Multiply,86 => PhysicalKey.Subtract,87 => PhysicalKey.Add,
            >= 89 and <= 97 => PhysicalKey.NumPad1+(input.ScanCode-89),
            98 => PhysicalKey.NumPad0,99 => PhysicalKey.Decimal,
            _ => Enum.TryParse<PhysicalKey>(input.Key.ToString(),out var parsed) ? parsed : PhysicalKey.None
        };
    }
}
