// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace KNE;

public sealed record GameplayUiStyle : GameplayStyleData
{
    public GameplayUiStyle() { }
    internal GameplayUiStyle(GameplayStyleData source) : base(source) { }

    public static readonly JsonSerializerOptions JsonOptions = new(EngineSettings.JsonOptions)
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };

    internal static readonly string[] ButtonTargets = Targets;
    public static bool IsTarget(string target) => SupportsTarget(target);
    public static GameplayUiStyle ForTarget(string target) => new(DefaultsFor(target));

    public void Validate(string? projectRoot = null) =>
        ValidateData(ValidateColor, projectRoot is null ? null : texture => ValidateTexture(projectRoot, texture));

    private static void ValidateColor(string color)
    {
        if (string.IsNullOrWhiteSpace(color) || color.Length > 40) throw new ArgumentException("Нужен цвет UI.");
        try { _ = (Color)ColorConverter.ConvertFromString(color); }
        catch (Exception error) when (error is FormatException or NotSupportedException or ArgumentException)
        { throw new ArgumentException("Некорректный цвет UI: " + color, error); }
    }

    private static void ValidateTexture(string projectRoot, string texture)
    {
        string path = ResourcePaths.Resolve(projectRoot, texture);
        try
        {
            using var input = System.IO.File.OpenRead(path);
            var image = System.Windows.Media.Imaging.BitmapDecoder.Create(input,
                System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            if (image.Frames.Count == 0) throw new ArgumentException("В текстуре UI нет изображения.");
        }
        catch (Exception error) when (error is System.IO.IOException or NotSupportedException or FormatException or System.Runtime.InteropServices.COMException)
        { throw new ArgumentException("Не удалось прочитать текстуру UI: " + texture, error); }
    }
}

public sealed record GameplayUiConfiguration(string Target, GameplayUiStyle Style);
