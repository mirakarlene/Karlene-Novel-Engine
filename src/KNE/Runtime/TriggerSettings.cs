// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json.Serialization;
#if KNE_NATIVE_PLAYER
using KNE.Graphics.Sdl;
#else
using System.Windows.Input;
#endif

namespace KNE;

/// <summary>An event delivered by the game UI and recorded in replay history.</summary>
public sealed record TriggerSignal(string Kind, string Keys = "", string Button = "", double X = 0, double Y = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? PreviousX = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? PreviousY = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Elapsed = null)
{
    public void Validate()
    {
        if (!TriggerData.Events.Values.Contains(Kind)) throw new ArgumentException("Неизвестное событие триггера.");
        if (Kind == "key") _ = TriggerSettings.NormalizeKeys(Keys);
        if (Kind == "sequence") _ = TriggerSettings.NormalizeSequence(Keys);
        if (Kind == "button" && (string.IsNullOrWhiteSpace(Button) || Button.Length > 256)) throw new ArgumentException("Укажите ID игровой кнопки.");
        if (!double.IsFinite(X) || !double.IsFinite(Y) || PreviousX is double x && !double.IsFinite(x) || PreviousY is double y && !double.IsFinite(y))
            throw new ArgumentException("Координаты события должны быть конечными.");
        if (Elapsed is double time && (!double.IsFinite(time) || time < 0)) throw new ArgumentException("Укажите корректное время события.");
        if (Kind == "double_click" && (Button is not ("left" or "right" or "middle") || Elapsed == null)) throw new ArgumentException("Для двойного щелчка нужны кнопка и интервал.");
        if (Kind == "long_press")
        {
            if (Elapsed == null || Button is not ("" or "left" or "right" or "middle"))
                throw new ArgumentException("Для удержания нужны длительность и клавиша или кнопка.");
            if (Button == "") _ = TriggerSettings.NormalizeSingleKey(Keys);
        }
        if (Kind == "wheel" && Button is not ("up" or "down") ||
            Kind == "focus" && Button is not ("gained" or "lost") ||
            Kind == "resize" && Button is not ("changing" or "finished") ||
            Kind == "clipboard" && Button is not ("copy" or "paste" or "cut"))
            throw new ArgumentException("Неизвестный вариант события триггера.");
        if (Kind == "gesture" && (Button is not ("left" or "right" or "middle") || !TriggerSettings.IsGesture(Keys)))
            throw new ArgumentException("Укажите поддерживаемый жест мыши и кнопку.");
    }
}

// Replay signals and the Windows Key aliases belong to the host.
public sealed record TriggerSettings : TriggerData
{
    public TriggerSettings() { }
    internal TriggerSettings(TriggerData source) : base(source) { }

    internal double EffectiveHoldSeconds => ResolvedHoldSeconds;
    internal double EffectiveDoubleClickMilliseconds => ResolvedDoubleClickMilliseconds;
    internal string EffectiveMouseButton => ResolvedMouseButton;
    internal string EffectiveMode => ResolvedMode;

    public void Validate() => ValidateData(NormalizeKeys, NormalizeSequence, NormalizeSingleKey);

    public bool Matches(TriggerSignal signal) => Kind == signal.Kind && Kind switch
    {
        "key" => NormalizeKeys(Keys) == NormalizeKeys(signal.Keys),
        "button" => Button.Equals(signal.Button, StringComparison.OrdinalIgnoreCase),
        "hotspot" => Contains(signal.X, signal.Y),
        "sequence" => NormalizeSequence(Keys) == NormalizeSequence(signal.Keys),
        "pointer_enter_zone" => Contains(signal.X, signal.Y) &&
            (signal.PreviousX is not double px || signal.PreviousY is not double py || !Contains(px, py)),
        "pointer_move" or "pointer_leave" or "text_closed" => true,
        "double_click" => EffectiveMouseButton == signal.Button && signal.Elapsed is double milliseconds && milliseconds <= EffectiveDoubleClickMilliseconds,
        "long_press" => EffectiveHoldSeconds == signal.Elapsed && (MouseButton == null
            ? signal.Button == "" && NormalizeSingleKey(Keys) == NormalizeSingleKey(signal.Keys)
            : MouseButton == signal.Button),
        "wheel" or "focus" or "resize" or "clipboard" => EffectiveMode == "both" || EffectiveMode == signal.Button,
        "gesture" => EffectiveMouseButton == signal.Button && EffectiveMode == signal.Keys,
        _ => false
    };

    private bool Contains(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;

    internal static bool IsGesture(string value) => IsGestureMode(value);

    internal static string NormalizeSingleKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Укажите клавишу.");
        string trimmed = key.Trim();
        string normalized = NormalizeKeys(trimmed switch
        {
            "↑" => "Up", "↓" => "Down", "←" => "Left", "→" => "Right", "Esc" => "Escape", _ => trimmed
        });
        if (normalized.Contains('+')) throw new ArgumentException("Укажите отдельную клавишу без сочетания.");
        return normalized;
    }

    internal static string NormalizeSequence(string sequence)
    {
        if (string.IsNullOrWhiteSpace(sequence) || sequence.Length > 1024)
            throw new ArgumentException("Укажите последовательность отдельных клавиш через запятую.");
        return string.Join(',', sequence.Split(',').Select(NormalizeSingleKey));
    }

    /// <summary>Canonicalizes a chord without treating modifier aliases or key order as different actions.</summary>
    public static string NormalizeKeys(string chord)
    {
        if (chord == null || chord.Length > 160) throw new ArgumentException("Укажите клавишу или сочетание клавиш.");
#if KNE_NATIVE_PLAYER
        return TriggerKeys.Chord(chord);
#else
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string part in chord.Split('+', StringSplitOptions.TrimEntries))
        {
            string key = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" or "LEFTCTRL" or "RIGHTCTRL" => "Ctrl",
                "ALT" or "LEFTALT" or "RIGHTALT" => "Alt",
                "SHIFT" or "LEFTSHIFT" or "RIGHTSHIFT" => "Shift",
                "WIN" or "LWIN" or "RWIN" => "Win",
                _ => Enum.TryParse<Key>(part, true, out var value) && Enum.IsDefined(value) && value is not (Key.None or Key.System or Key.DeadCharProcessed or Key.ImeProcessed)
                    ? value.ToString() : throw new ArgumentException("Неизвестная клавиша: " + part)
            };
            keys.Add(key);
        }
        if (keys.Count is < 1 or > 8) throw new ArgumentException("Сочетание должно содержать от 1 до 8 клавиш.");
        return string.Join('+', keys);
#endif
    }
}
