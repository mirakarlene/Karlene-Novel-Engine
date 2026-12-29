// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>A complete, immutable gameplay UI configuration. Coordinates are offsets from the chosen anchors.</summary>
public record GameplayStyleData
{
    // Copy only the portable record, even when called on a derived WPF profile.
    public GameplayStyleData ToData() => new(this);

    public double X { get; init; } = 28;
    public double Y { get; init; } = 28;
    public double Width { get; init; } = 1224;
    public double Height { get; init; } = 240;
    public string FontFamily { get; init; } = "Segoe UI";
    public double FontSize { get; init; } = 24;
    public string FontWeight { get; init; } = "Normal";
    public string TextColor { get; init; } = "#FFF5EEFF";
    public string BackgroundColor { get; init; } = "#ED21162F";
    public double Opacity { get; init; } = 1;
    public double CornerRadius { get; init; } = 16;
    public string? Texture { get; init; }
    public double PaddingLeft { get; init; } = 24;
    public double PaddingTop { get; init; } = 24;
    public double PaddingRight { get; init; } = 24;
    public double PaddingBottom { get; init; } = 24;
    public string HorizontalAlignment { get; init; } = "left";
    public string VerticalAlignment { get; init; } = "bottom";
    public string TextAlignment { get; init; } = "left";

    protected static readonly string[] Targets = ["choice", "save", "load", "auto_save", "pause", "rollback", "history"];

    /// <summary>Buttons offered for a new style. Legacy targets remain readable.</summary>
    public static IReadOnlyList<string> ConfigurableButtons { get; } = Array.AsReadOnly(Targets);

    // Keep saved UI configurations readable. The removed button has no visual target.
    public static bool SupportsTarget(string target) => target is "dialogue" or "next" || Targets.Contains(target);

    public static GameplayStyleData DefaultsFor(string target)
    {
        if (!SupportsTarget(target)) throw new ArgumentException("Элемент UI: dialogue, " + string.Join(", ", Targets) + ".");
        if (target == "dialogue") return new();
        return new()
        {
            X = target switch { "load" => 190, "auto_save" => 356, "pause" => 522, _ => 24 },
            Y = target is "choice" ? 160 : 24,
            Width = target is "choice" ? 600 : 158,
            Height = 44,
            FontSize = 16,
            BackgroundColor = "#EB3C2654",
            CornerRadius = 8,
            PaddingLeft = 14, PaddingRight = 14, PaddingTop = 7, PaddingBottom = 7,
            HorizontalAlignment = target is "choice" ? "center" : "right",
            VerticalAlignment = target is "choice" or "next" or "rollback" or "history" ? "bottom" : "top",
            TextAlignment = "center"
        };
    }

    protected internal void ValidateData(Action<string> validateColor, Action<string>? validateTexture)
    {
        static void Range(double value, double min, double max, string field)
        {
            if (!double.IsFinite(value) || value < min || value > max)
                throw new ArgumentException($"{field}: допустимо от {min} до {max}.");
        }
        Range(X, -100000, 100000, "X"); Range(Y, -100000, 100000, "Y");
        Range(Width, 1, 16384, "Ширина"); Range(Height, 1, 16384, "Высота");
        Range(FontSize, 1, 512, "Размер шрифта"); Range(Opacity, 0, 1, "Прозрачность");
        Range(CornerRadius, 0, 4096, "Скругление");
        Range(PaddingLeft, 0, 4096, "Отступ слева"); Range(PaddingTop, 0, 4096, "Отступ сверху");
        Range(PaddingRight, 0, 4096, "Отступ справа"); Range(PaddingBottom, 0, 4096, "Отступ снизу");
        if (string.IsNullOrWhiteSpace(FontFamily) || FontFamily.Length > 256 || FontFamily.Any(char.IsControl) || FontFamily.Contains("://") || FontFamily.Contains('#') || FontFamily.Contains('/') || FontFamily.Contains('\\'))
            throw new ArgumentException("Нужно локальное семейство шрифта, например Segoe UI.");
        if (FontWeight is not ("Thin" or "ExtraLight" or "Light" or "Normal" or "Medium" or "SemiBold" or "Bold" or "ExtraBold" or "Black"))
            throw new ArgumentException("Насыщенность: Thin, ExtraLight, Light, Normal, Medium, SemiBold, Bold, ExtraBold или Black.");
        foreach (string color in new[] { TextColor, BackgroundColor })
            validateColor(color);
        if (HorizontalAlignment is not ("left" or "center" or "right" or "stretch") || VerticalAlignment is not ("top" or "center" or "bottom" or "stretch"))
            throw new ArgumentException("Положение: left/center/right/stretch и top/center/bottom/stretch.");
        if (TextAlignment is not ("left" or "center" or "right" or "justify")) throw new ArgumentException("Выравнивание текста: left, center, right или justify.");
        if (Texture is not null)
        {
            if (string.IsNullOrWhiteSpace(Texture)) throw new ArgumentException("Для стандартной текстуры оставьте null.");
            validateTexture?.Invoke(Texture);
        }
    }
}
