// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json.Serialization;

namespace KNE;

/// <summary>A scene-scoped input subscription, independent of the linear scenario.</summary>
public record TriggerData
{
    // Copy only the portable record, even when called on a derived WPF profile.
    public TriggerData ToData() => new(this);

    public static IReadOnlyDictionary<ScriptNodeKind, string> Events { get; } = new Dictionary<ScriptNodeKind, string>
    {
        [ScriptNodeKind.TriggerKey] = "key",
        [ScriptNodeKind.TriggerButton] = "button",
        [ScriptNodeKind.TriggerHotspot] = "hotspot",
        [ScriptNodeKind.TriggerTextClosed] = "text_closed",
        [ScriptNodeKind.TriggerCombination] = "key",
        [ScriptNodeKind.TriggerSequence] = "sequence",
        [ScriptNodeKind.TriggerPointerMove] = "pointer_move",
        [ScriptNodeKind.TriggerPointerEnterZone] = "pointer_enter_zone",
        [ScriptNodeKind.TriggerPointerLeave] = "pointer_leave",
        [ScriptNodeKind.TriggerDoubleClick] = "double_click",
        [ScriptNodeKind.TriggerLongPress] = "long_press",
        [ScriptNodeKind.TriggerWheel] = "wheel",
        [ScriptNodeKind.TriggerFocus] = "focus",
        [ScriptNodeKind.TriggerResize] = "resize",
        [ScriptNodeKind.TriggerClipboard] = "clipboard",
        [ScriptNodeKind.TriggerGesture] = "gesture"
    }.AsReadOnly();

    public string Kind { get; init; } = "key";
    public string Keys { get; init; } = "E";
    public string Button { get; init; } = "next";
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; } = 100;
    public double Height { get; init; } = 100;
    public bool Once { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Mode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MouseButton { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? HoldSeconds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? DoubleClickMilliseconds { get; init; }

    [JsonIgnore]
    public double ResolvedHoldSeconds => HoldSeconds ?? 5;
    [JsonIgnore]
    public double ResolvedDoubleClickMilliseconds => DoubleClickMilliseconds ?? 300;
    [JsonIgnore]
    public string ResolvedMouseButton => MouseButton ?? "left";
    [JsonIgnore]
    public string ResolvedMode => Mode ?? (Kind switch { "resize" => "finished", "clipboard" => "copy", "gesture" => "circle", _ => "both" });

    protected internal void ValidateData(Func<string, string> chord, Func<string, string> sequence, Func<string, string> singleKey)
    {
        if (!Events.Values.Contains(Kind)) throw new ArgumentException("Неизвестное событие триггера.");
        if (Kind == "key") _ = chord(Keys);
        if (Kind == "sequence") _ = sequence(Keys);
        if (Kind == "button" && (string.IsNullOrWhiteSpace(Button) || Button.Length > 256))
            throw new ArgumentException("Укажите ID игровой кнопки.");
        if (new[] { X, Y, Width, Height }.Any(value => !double.IsFinite(value)) || X < 0 || Y < 0 || Width <= 0 || Height <= 0 || X + Width > 100000 || Y + Height > 100000)
            throw new ArgumentException("Зона триггера: положительные размеры и координаты от 0 до 100000.");
        if (MouseButton is not (null or "left" or "right" or "middle")) throw new ArgumentException("Выберите кнопку мыши.");
        if (Kind == "long_press" && MouseButton == null) _ = singleKey(Keys);
        if (!double.IsFinite(ResolvedHoldSeconds) || ResolvedHoldSeconds <= 0 ||
            !double.IsFinite(ResolvedDoubleClickMilliseconds) || ResolvedDoubleClickMilliseconds <= 0)
            throw new ArgumentException("Длительность удержания и интервал двойного щелчка должны быть больше нуля.");
        bool valid = Kind switch
        {
            "wheel" => ResolvedMode is "up" or "down" or "both",
            "focus" => ResolvedMode is "gained" or "lost" or "both",
            "resize" => ResolvedMode is "changing" or "finished",
            "clipboard" => ResolvedMode is "copy" or "paste" or "cut",
            "gesture" => IsGestureMode(ResolvedMode),
            _ => true
        };
        if (!valid) throw new ArgumentException("Выберите вариант срабатывания триггера.");
    }

    protected static bool IsGestureMode(string value) => value is "circle" or "up" or "down" or "left" or "right";
}
