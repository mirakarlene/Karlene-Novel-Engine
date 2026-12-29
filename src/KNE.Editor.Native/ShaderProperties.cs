// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Globalization;
using static KNE.ScriptNodeKind;

namespace KNE;

internal sealed partial class GraphSession
{
    private sealed class FormatShaderException(string label):ArgumentException(label+" — укажите число с точкой.");

    private static void ShaderTarget(PropertyFields p,string label,string current,Action<string> write)
    {
        string[] targets=["scene","background","sprite","ui","screen"];
        p.Choice("shaderTarget",label,Array.IndexOf(targets,current),
            ["Вся сцена","Фон","Спрайт","Игровой UI","Экран по названию"],i=>write(targets[i]));
    }

    private static void ShaderRemoval(GraphNode n,PropertyFields p)
    {
        if (n.Kind==RemoveLayerShaders)
        {
            ShaderTarget(p,"Слой шейдера",n.Target,v=>n.Target=v);
            p.Text("path","Название экрана (для цели «Экран»)",n.Path,v=>n.Path=v.Trim());
        }
        p.Check("suppress","Не отображать шейдеры после этого блока, пока поток не дойдёт до следующего контейнера GLSL/HLSL",
            n.SuppressShadersUntilContainer,v=>n.SuppressShadersUntilContainer=v);
    }

    private void ShaderFields(GraphNode n,PropertyFields p)
    {
        var settings=n.Shader!;
        if (n.Kind==ShaderContainer)
        {
            p.Text("path","Файл .kneshader от корня проекта",n.Path,v=>n.Path=v.Trim());
            p.Button("browseResource","Открыть / создать контейнер…",()=>OpenNested(n.Id));
            if (!graph.IsShader)
            {
                p.Check("shaderEnabled","Включить шейдер",settings.Enabled,v=>settings.Enabled=v);
                p.Hint("effect","Снимите галочку, чтобы отключить эффект в этой точке сценария.");
                return;
            }
        }
        if (n.Kind==ShaderTexture)
        {
            ShaderTarget(p,"Цель шейдера",settings.Target,v=>settings.Target=v);
            p.Text("shaderScreen","Название экрана (для цели «Экран»)",settings.Screen,v=>settings.Screen=v.Trim());
        }
        if (n.Kind is ShaderFloat or ShaderVector or ShaderColor)
            p.Text("shaderName","Имя внешнего параметра",settings.Name,v=>settings.Name=v.Trim());
        var labels=ShaderLabels(n.Kind);
        int index=0;
        foreach (var parameter in ShaderCommands.Parameters(n.Kind))
        {
            string label=labels[index++];
            p.Text("shader_"+parameter.Key,label,n.ShaderValue(parameter.Key).ToString("R",CultureInfo.InvariantCulture),text=>
            {
                if (!double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double value) || !double.IsFinite(value))
                    throw new FormatShaderException(label);
                settings.Values[parameter.Key]=value;
            });
        }
        p.Hint("wiring","Потяните выход значения к нужному входу. Один выход может питать несколько блоков. Неподключённые входы используют значения по умолчанию.");
    }

    private static string[] ShaderLabels(ScriptNodeKind kind) => kind switch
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
}
