// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json.Serialization;

namespace KNE;

/// <summary>One externally adjustable numeric shader argument.</summary>
public sealed record ShaderParameter(string Key, string Label, double Default, double Min = -10000, double Max = 10000);
/// <summary>Ports and description of a shader operation.</summary>
public sealed record ShaderDefinition(ScriptNodeKind Kind, string Title, string Description, string[] Inputs)
{
    public string[] Outputs => ShaderCommands.Outputs(Kind);
}
/// <summary>The shader-only data-flow library, independent of Lua commands.</summary>
public static class ShaderLibrary
{
    internal static bool IsPlugin(ScriptNodeKind kind) => ShaderCommands.IsPlugin(kind);
    internal static bool CanPlace(ScriptNodeKind kind, bool shaderGraph) => ShaderCommands.CanPlace(kind, shaderGraph);
    private static ShaderDefinition Define(ScriptNodeKind kind, string title, string description) =>
        new(kind, title, description, ShaderCommands.Inputs(kind));
    internal static bool IsData(ScriptNode node) => IsShader(node.Kind) && !node.IsShaderInvocation;
    public static IReadOnlyList<ShaderDefinition> Definitions { get; } = [
        Define(ScriptNodeKind.ShaderContainer, "Контейнер GLSL/HLSL", "Вызывает .kneshader в нужный момент сценария; внутри шейдера — функция значений. Двойной клик открывает файл."),
        Define(ScriptNodeKind.ShaderTexture, "Texture · Текстура", "Цель шейдера: фон, спрайт, UI, именованный экран или вся сцена."),
        Define(ScriptNodeKind.ShaderUv, "UV", "Нормализованные координаты пикселя 0…1."),
        Define(ScriptNodeKind.ShaderTime, "Time · Время", "Время в секундах для анимации."),
        Define(ScriptNodeKind.ShaderScreenPosition, "Screen Position", "Координаты пикселя на мониторе."),
        Define(ScriptNodeKind.ShaderFloat, "Exposed Float", "Числовой параметр, доступный снаружи."),
        Define(ScriptNodeKind.ShaderVector, "Exposed Vector", "Четырёхкомпонентный внешний параметр."),
        Define(ScriptNodeKind.ShaderColor, "Exposed Color", "Внешняя палитра RGBA."),
        Define(ScriptNodeKind.ShaderTilingOffset, "Tiling & Offset", "Масштаб и сдвиг UV."),
        Define(ScriptNodeKind.ShaderRotate, "Rotate", "Вращение UV вокруг центра."),
        Define(ScriptNodeKind.ShaderPolar, "Polar Coordinates", "Радиус и угол относительно центра."),
        Define(ScriptNodeKind.ShaderFlipbook, "Flipbook", "Кадры спрайт-листа по времени."),
        Define(ScriptNodeKind.ShaderTwirl, "Twirl", "Закручивание UV около центра."),
        Define(ScriptNodeKind.ShaderSimplex, "Simplex Noise", "Плавный двумерный симплексный шум."),
        Define(ScriptNodeKind.ShaderVoronoi, "Voronoi", "Расстояния до центров ячеек."),
        Define(ScriptNodeKind.ShaderCheckerboard, "Checkerboard", "Шахматный узор."),
        Define(ScriptNodeKind.ShaderLinearGradient, "Gradient · Linear", "Линейный градиент двух цветов."),
        Define(ScriptNodeKind.ShaderRadialGradient, "Gradient · Radial", "Радиальный градиент двух цветов."),
        Define(ScriptNodeKind.ShaderSplit, "Split · RGBA", "Разделить цвет на четыре канала."),
        Define(ScriptNodeKind.ShaderCombine, "Combine · RGBA", "Собрать цвет из каналов."),
        Define(ScriptNodeKind.ShaderHueShift, "Hue Shift", "Сдвиг цветового тона."),
        Define(ScriptNodeKind.ShaderSaturation, "Saturation", "Насыщенность цвета."),
        Define(ScriptNodeKind.ShaderContrast, "Contrast", "Контрастность цвета."),
        Define(ScriptNodeKind.ShaderBrightness, "Brightness", "Яркость цвета."),
        Define(ScriptNodeKind.ShaderInvert, "Invert", "Негатив RGB с сохранением альфа-канала."),
        Define(ScriptNodeKind.ShaderGrayscale, "Grayscale", "Чёрно-белый фильтр."),
        Define(ScriptNodeKind.ShaderPosterize, "Posterize", "Ограничение количества цветовых уровней."),
        Define(ScriptNodeKind.ShaderGaussianBlur, "Gaussian Blur", "Гауссово размытие: радиус и качество."),
        Define(ScriptNodeKind.ShaderBoxBlur, "Box Blur", "Усредняющее размытие: радиус и качество."),
        Define(ScriptNodeKind.ShaderMotionBlur, "Motion Blur", "Смазывание вдоль вектора скорости."),
        Define(ScriptNodeKind.ShaderBloom, "Bloom / Glow", "Свечение ярких участков."),
        Define(ScriptNodeKind.ShaderChromatic, "Chromatic Aberration", "Раздельный сдвиг RGB-каналов."),
        Define(ScriptNodeKind.ShaderVignette, "Vignette", "Затемнение краёв."),
        Define(ScriptNodeKind.ShaderScanlines, "Scanlines", "Анимированные полосы телевизора."),
        Define(ScriptNodeKind.ShaderLensDistortion, "Lens Distortion", "Выпуклая или вогнутая линза."),
        Define(ScriptNodeKind.ShaderPixelate, "Pixelate", "Пикселизация с заданным размером ячейки."),
        Define(ScriptNodeKind.ShaderSharpen, "Sharpen", "Повышение резкости."),
        Define(ScriptNodeKind.ShaderSobel, "Edge Detection · Sobel", "Выделение контуров."),
        Define(ScriptNodeKind.ShaderDithering, "Dithering", "Упорядоченный точечный узор."),
        Define(ScriptNodeKind.ShaderMix, "Mix · Lerp", "Смешивание цветов или текстур."),
        Define(ScriptNodeKind.ShaderAdd, "Add", "Сложение цветов."),
        Define(ScriptNodeKind.ShaderSubtract, "Subtract", "Вычитание цветов."),
        Define(ScriptNodeKind.ShaderMultiply, "Multiply", "Умножение цветов."),
        Define(ScriptNodeKind.ShaderScreen, "Screen", "Осветляющий режим наложения."),
        Define(ScriptNodeKind.ShaderStep, "Step", "Резкое разделение по порогу."),
        Define(ScriptNodeKind.ShaderSmoothstep, "Smoothstep", "Плавное разделение по двум порогам."),
        Define(ScriptNodeKind.ShaderOutput, "Fragment Output", "Финальный цвет. Компиляция GLSL/HLSL для OpenGL, Vulkan и Direct3D 11.")
    ];
    public static bool IsShader(ScriptNodeKind kind) => ShaderCommands.IsShader(kind);
    public static ShaderDefinition Get(ScriptNodeKind kind) => Definitions.Single(entry => entry.Kind == kind);
    public static IReadOnlyList<ShaderParameter> Parameters(ScriptNodeKind kind)
    {
        var labels = Labels(kind);
        return ShaderCommands.Parameters(kind).Select((p, i) => new ShaderParameter(p.Key, labels[i], p.Default, p.Min, p.Max)).ToArray();
    }

    private static string[] Labels(ScriptNodeKind kind) => kind switch
    {
        ScriptNodeKind.ShaderFloat => ["Значение", "Минимум слайдера", "Максимум слайдера"],
        ScriptNodeKind.ShaderVector => ["X", "Y", "Z", "W"],
        ScriptNodeKind.ShaderColor => ["R", "G", "B", "A"],
        ScriptNodeKind.ShaderTilingOffset => ["Tiling X", "Tiling Y", "Offset X", "Offset Y"],
        ScriptNodeKind.ShaderRotate => ["Угол, радианы"],
        ScriptNodeKind.ShaderFlipbook => ["Столбцы", "Строки", "Кадров в секунду"],
        ScriptNodeKind.ShaderTwirl => ["Сила закручивания"],
        ScriptNodeKind.ShaderSimplex or ScriptNodeKind.ShaderVoronoi or ScriptNodeKind.ShaderCheckerboard => ["Масштаб"],
        ScriptNodeKind.ShaderPosterize or ScriptNodeKind.ShaderDithering => ["Уровни цвета"],
        ScriptNodeKind.ShaderGaussianBlur or ScriptNodeKind.ShaderBoxBlur or ScriptNodeKind.ShaderBloom => ["Радиус / сила", "Качество (радиус выборки)", "Порог свечения"],
        ScriptNodeKind.ShaderMotionBlur => ["Скорость X, пиксели", "Скорость Y, пиксели", "Количество выборок"],
        ScriptNodeKind.ShaderChromatic => ["Сдвиг, пиксели"],
        ScriptNodeKind.ShaderPixelate => ["Размер пикселя"],
        ScriptNodeKind.ShaderSaturation or ScriptNodeKind.ShaderContrast or ScriptNodeKind.ShaderBrightness => ["Множитель"],
        ScriptNodeKind.ShaderHueShift => ["Сдвиг тона (полный круг = 1)"],
        ScriptNodeKind.ShaderVignette or ScriptNodeKind.ShaderScanlines or ScriptNodeKind.ShaderSharpen or ScriptNodeKind.ShaderLensDistortion => ["Сила"],
        _ => []
    };
    internal static double Value(ScriptNode node, string key) => node.Shader?.Values.GetValueOrDefault(key, Parameters(node.Kind).First(p => p.Key == key).Default) ?? Parameters(node.Kind).First(p => p.Key == key).Default;
    internal static void ValidateNode(ScriptNode node)
    {
        var settings = node.Shader ?? throw new InvalidDataException("У шейдерного блока отсутствуют параметры.");
        if (settings.Inputs == null || settings.Values == null || settings.Name == null || settings.Screen == null || settings.Target is not ("scene" or "background" or "sprite" or "ui" or "screen")) throw new InvalidDataException("Некорректные параметры шейдера.");
        if (settings.Name.Length > 80 || settings.Screen.Length > 128 || settings.Inputs.Any(entry => !Get(node.Kind).Inputs.Contains(entry.Key) || entry.Value == null || string.IsNullOrEmpty(entry.Value.Node) || entry.Value.Output is < 0 or > 3)) throw new InvalidDataException("Некорректный вход шейдера.");
        foreach (var pair in settings.Values)
        {
            var parameter = Parameters(node.Kind).FirstOrDefault(value => value.Key == pair.Key);
            if (parameter == null || !double.IsFinite(pair.Value) || pair.Value < parameter.Min || pair.Value > parameter.Max) throw new InvalidDataException("Недопустимый параметр шейдера: " + pair.Key);
            if (pair.Key is "quality" or "columns" or "rows" or "levels" && pair.Value != Math.Truncate(pair.Value)) throw new InvalidDataException("Параметр " + pair.Key + " должен быть целым числом.");
        }
        if (node.Kind == ScriptNodeKind.ShaderFloat && Value(node, "max") <= Value(node, "min")) throw new InvalidDataException("Максимум слайдера должен быть больше минимума.");
        if (node.Kind == ScriptNodeKind.ShaderFloat && (Value(node, "x") < Value(node, "min") || Value(node, "x") > Value(node, "max"))) throw new InvalidDataException("Значение внешнего Float должно находиться в диапазоне слайдера.");
    }
}
