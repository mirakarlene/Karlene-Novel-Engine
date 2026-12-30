// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal sealed partial class GraphSession
{
    internal static string Title(GraphNode node)=>node.Kind switch
    {
        ScriptNodeKind.RemoveLayerShaders => "Удалить шейдер с слоя",
        ScriptNodeKind.RemoveAllShaders => "Удалить все шейдеры",
        ScriptNodeKind.Start => "Начало",
        ScriptNodeKind.End => "Конец",
        ScriptNodeKind.Dialogue => "Реплика",
        ScriptNodeKind.Choice => "Выбор",
        ScriptNodeKind.TimedChoice => "Выбор с таймером",
        ScriptNodeKind.Condition => "Условие (значение, прежний формат)",
        ScriptNodeKind.Branching => "Ветвление",
        ScriptNodeKind.CompareVariables => "Условие",
        ScriptNodeKind.SetVariable => "Переменная",
        ScriptNodeKind.Background => "Фон",
        ScriptNodeKind.Character => "Спрайт",
        ScriptNodeKind.HideCharacter => "Скрыть спрайт",
        ScriptNodeKind.Music => "Музыка",
        ScriptNodeKind.StopMusic => "Остановить музыку",
        ScriptNodeKind.Sound => "Звук",
        ScriptNodeKind.GotoScene => "Перейти на сцену",
        ScriptNodeKind.CallScene => "Вызвать сцену",
        ScriptNodeKind.Anchor => "Якорь",
        ScriptNodeKind.SendFlow => "Отправить поток",
        ScriptNodeKind.ConditionalGoto => "Условный переход",
        ScriptNodeKind.Comment => "Комментарий",
        ScriptNodeKind.Title => "Титр",
        ScriptNodeKind.Switch => "Switch / Case",
        ScriptNodeKind.While => "Цикл While",
        ScriptNodeKind.ForEach => "Цикл For Each",
        ScriptNodeKind.TryCatch => "Try / Catch",
        ScriptNodeKind.SetFlag => "Установить флаг",
        ScriptNodeKind.CheckFlag => "Проверить флаг",
        ScriptNodeKind.Random => "Случайное значение",
        ScriptNodeKind.HideBackground => "Скрыть фон",
        ScriptNodeKind.MoveBackground => "Передвижение фона",
        ScriptNodeKind.MoveCharacter => "Передвижение спрайта",
        ScriptNodeKind.Animation => "Анимация",
        ScriptNodeKind.Shake => "Тряска экрана",
        ScriptNodeKind.Flash => "Вспышка экрана",
        ScriptNodeKind.Camera => "Камера",
        ScriptNodeKind.ShowScreen => "Показать экран",
        ScriptNodeKind.AudioChannel => "Канал аудио",
        ScriptNodeKind.StopSound => "Остановить звук",
        ScriptNodeKind.Voice => "Озвучка",
        ScriptNodeKind.MasterVolume => "Общая громкость",
        ScriptNodeKind.Parallel => "Параллель",
        ScriptNodeKind.Async => "Асинхронность",
        ScriptNodeKind.Join => "Join",
        ScriptNodeKind.Timer => "Таймер",
        ScriptNodeKind.Pause => "Пауза",
        ScriptNodeKind.WaitCondition => "Ожидание условия",
        ScriptNodeKind.IncludeLua => "Подключить .lua",
        ScriptNodeKind.IncludeCs => "Подключить .cs",
        ScriptNodeKind.Script => "Скрипт",
        ScriptNodeKind.CallVisualLua => "Вызвать VLua",
        ScriptNodeKind.ConfigureDialogue => "Настроить текстовое окно",
        ScriptNodeKind.ConfigureButton => "Настроить кнопку",
        ScriptNodeKind.SetDialogueSpeed => "Изменить скорость текста",
        ScriptNodeKind.SetHistorySize => "Размер истории",
        ScriptNodeKind.ClearBackgrounds => "Удалить все фоны",
        ScriptNodeKind.ClearSprites => "Удалить все спрайты",
        ScriptNodeKind.RegisterCharacter => "Персонаж",
        ScriptNodeKind.UpdateCharacter => "Изменить персонажа",
        ScriptNodeKind.SetSpeaker => "Установить спикера",
        ScriptNodeKind.ResetSpeakers => "Сбросить спикеров",
        ScriptNodeKind.TextPause => "Пауза в тексте",
        ScriptNodeKind.ClearText => "Очистить текст",
        ScriptNodeKind.AutoDialogue => "Авто-пропуск",
        ScriptNodeKind.ConsoleWrite => "Запись в консоль",
        ScriptNodeKind.RandomBranch => "Случайная ветка",
        ScriptNodeKind.EffectDialogue => "Реплика с эффектом",
        ScriptNodeKind.TextInput => "Ввод текста",
        ScriptNodeKind.ReverseDialogue => "Обратная реплика",
        ScriptNodeKind.Initialization => "Инициализация",
        ScriptNodeKind.Arithmetic => "Арифметика",
        ScriptNodeKind.Modulo => "Остаток от деления",
        ScriptNodeKind.Increment => "Инкремент",
        ScriptNodeKind.Decrement => "Декремент",
        ScriptNodeKind.Pow => "Степень",
        ScriptNodeKind.Sqrt => "Корень",
        ScriptNodeKind.Trigonometry => "Тригонометрия",
        ScriptNodeKind.Absolute => "Модуль числа",
        ScriptNodeKind.Clamp => "Ограничитель",
        ScriptNodeKind.Round => "Округление",
        ScriptNodeKind.Floor => "Floor",
        ScriptNodeKind.Ceil => "Ceil",
        ScriptNodeKind.Lerp => "Линейная интерполяция",
        ScriptNodeKind.Remap => "Переназначение диапазона",
        ScriptNodeKind.WeightedRandom => "Продвинутая случайность",
        ScriptNodeKind.Constant => "Константа",
        ScriptNodeKind.Formula => "Формула",
        ScriptNodeKind.ShaderContainer => "Контейнер GLSL/HLSL",
        ScriptNodeKind.ShaderTexture => "Texture · Текстура",
        ScriptNodeKind.ShaderUv => "UV",
        ScriptNodeKind.ShaderTime => "Time · Время",
        ScriptNodeKind.ShaderScreenPosition => "Screen Position",
        ScriptNodeKind.ShaderFloat => "Exposed Float",
        ScriptNodeKind.ShaderVector => "Exposed Vector",
        ScriptNodeKind.ShaderColor => "Exposed Color",
        ScriptNodeKind.ShaderTilingOffset => "Tiling & Offset",
        ScriptNodeKind.ShaderRotate => "Rotate",
        ScriptNodeKind.ShaderPolar => "Polar Coordinates",
        ScriptNodeKind.ShaderFlipbook => "Flipbook",
        ScriptNodeKind.ShaderTwirl => "Twirl",
        ScriptNodeKind.ShaderSimplex => "Simplex Noise",
        ScriptNodeKind.ShaderVoronoi => "Voronoi",
        ScriptNodeKind.ShaderCheckerboard => "Checkerboard",
        ScriptNodeKind.ShaderLinearGradient => "Gradient · Linear",
        ScriptNodeKind.ShaderRadialGradient => "Gradient · Radial",
        ScriptNodeKind.ShaderSplit => "Split · RGBA",
        ScriptNodeKind.ShaderCombine => "Combine · RGBA",
        ScriptNodeKind.ShaderHueShift => "Hue Shift",
        ScriptNodeKind.ShaderSaturation => "Saturation",
        ScriptNodeKind.ShaderContrast => "Contrast",
        ScriptNodeKind.ShaderBrightness => "Brightness",
        ScriptNodeKind.ShaderInvert => "Invert",
        ScriptNodeKind.ShaderGrayscale => "Grayscale",
        ScriptNodeKind.ShaderPosterize => "Posterize",
        ScriptNodeKind.ShaderGaussianBlur => "Gaussian Blur",
        ScriptNodeKind.ShaderBoxBlur => "Box Blur",
        ScriptNodeKind.ShaderMotionBlur => "Motion Blur",
        ScriptNodeKind.ShaderBloom => "Bloom / Glow",
        ScriptNodeKind.ShaderChromatic => "Chromatic Aberration",
        ScriptNodeKind.ShaderVignette => "Vignette",
        ScriptNodeKind.ShaderScanlines => "Scanlines",
        ScriptNodeKind.ShaderLensDistortion => "Lens Distortion",
        ScriptNodeKind.ShaderPixelate => "Pixelate",
        ScriptNodeKind.ShaderSharpen => "Sharpen",
        ScriptNodeKind.ShaderSobel => "Edge Detection · Sobel",
        ScriptNodeKind.ShaderDithering => "Dithering",
        ScriptNodeKind.ShaderMix => "Mix · Lerp",
        ScriptNodeKind.ShaderAdd => "Add",
        ScriptNodeKind.ShaderSubtract => "Subtract",
        ScriptNodeKind.ShaderMultiply => "Multiply",
        ScriptNodeKind.ShaderScreen => "Screen",
        ScriptNodeKind.ShaderStep => "Step",
        ScriptNodeKind.ShaderSmoothstep => "Smoothstep",
        ScriptNodeKind.ShaderOutput => "Fragment Output",
        ScriptNodeKind.LuaBlock when node.Lua!=null=>LuaCaptions.Titles.GetValueOrDefault(node.Lua.Operation,node.Lua.Operation),
        _=>node.Plugin?.Title ?? node.Lua?.Operation ?? node.Kind.ToString()
    };

    private uint Color(GraphNode node)=>panel.Style.Vision=="normal"
        ? Original(node) : Presentation(node).Color.Argb;

    private static string Group(GraphNode node)=>string.IsNullOrEmpty(node.Category)
        ?CommandCatalog.Category(node.Kind)??"terminals":node.Category;

    private CategoryPresentation Presentation(GraphNode node)=>
        BlockAccessibility.Presentation(Group(node),panel.Style.Vision);

    private static uint Original(GraphNode node)=>node.Kind switch
    {
        ScriptNodeKind.Start=>0xffffffff,
        ScriptNodeKind.End=>0xff000000,
        _=>CommandCatalog.Category(node.Kind) switch
        {
            "terminals" => 0xff64748B,
            "narrative" => 0xffC65C16,
            "logic" => 0xff2563A6,
            "visual" => 0xff8246B3,
            "audio" => 0xff228052,
            "flows" => 0xffC44A88,
            "calculations" => 0xff83CFF0,
            "async" => 0xffBA3846,
            "triggers" => 0xff8B5A35,
            "configurations" => 0xff137C83,
            "meta_system" => 0xffE3B52D,
            "shaders" => 0xffAF5CFF,
            "plugins" => 0xff6B7280,
            _=>0xff6B7280
        }
    };
}

public readonly record struct CategoryColor(byte A,byte R,byte G,byte B)
{
    internal uint Argb=>(uint)(A<<24|R<<16|G<<8|B);
    internal static CategoryColor FromArgb(byte a,byte r,byte g,byte b)=>new(a,r,g,b);
    internal static CategoryColor FromRgb(byte r,byte g,byte b)=>new(255,r,g,b);
    internal static CategoryColor Parse(string hex)
    {
        uint rgb=Convert.ToUInt32(hex[1..],16);
        return new(255,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
    }
}
