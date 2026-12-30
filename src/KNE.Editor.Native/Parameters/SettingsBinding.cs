// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST || KNE_NATIVE_EDITOR
using KNE.Editor.UI;
using System.IO;

#if KNE_NATIVE_EDITOR
namespace KNE;
#else
namespace KNE.Tests.Phase9;
#endif

// Stable values travel with each label, so translating or reordering the list
// cannot silently change the serialized preference.
internal sealed partial class SettingsBinding
{
#if !KNE_NATIVE_EDITOR
    private readonly MainWindow owner;
#endif
    private readonly Dictionary<string,FormValue> fields = [];
    private readonly Dictionary<string,Array> options = [];
    internal SettingsSheet Sheet { get; }
    internal Dictionary<string,string> Keys { get; set; }
    private readonly GraphicsSettings graphics;

#if KNE_NATIVE_EDITOR
    private readonly Dictionary<string,(string Title,FormColors Colors)> palettes;
    internal SettingsBinding(UserSettings p,string backup,Action<string> dispatch,string backend,
        Dictionary<string,(string Title,FormColors Colors)>? themes=null)
    {
        palettes=themes??[];
        manifests.AddRange(p.ApplicationPlugins);
        disabled.UnionWith(p.DisabledApplicationPlugins);
#else
    internal SettingsBinding(MainWindow owner,Action<string> dispatch,string backend)
    {
        this.owner = owner;
        var p = owner.ShellProfile;
        string backup=owner.DefaultBackup;
        plugins=new(p);
#endif
        var e = p.Editor;
        var m = GraphMinimapSettings.Normalize(p.GraphMinimap);
        var g = graphics = p.Graphics with {};
        Keys = new(p.Hotkeys);
        Text("backupPath","Путь хранения",e.BackupPath.Length == 0 ? backup : e.BackupPath);
        Choice("frequency","Частота создания",e.BackupMinutes,
            [new(-1, "При каждом сохранении проекта"), new(120, "Раз в два часа"), new(60, "Раз в час"), new(30, "Раз в 30 минут"), new(10, "Раз в 10 минут"), new(0, "Вручную (только по кнопке)")]);
        Choice("copies","Хранить последних копий",e.BackupCopies,
            Numbers(EditorPreferences.BackupLimits));
        Flag("extended","Увеличить лимит блоков до 1000 на сцену",e.ExtendedSceneBlockLimit);
        Choice("glow","Свечение вокруг блоков",e.GlowMode,
            [ new(BlockGlowMode.Off, "Отключить"), new(BlockGlowMode.Weak, "Слабое"), new(BlockGlowMode.Medium, "Среднее"), new(BlockGlowMode.Squares, "Квадратные лампочки")]);
        Choice("smooth","Сглаживание свечения",e.SmoothBlockGlow,
            [ new(false, "Отключить"), new(true, "Включить")]);
        Choice("gradient","Градиент для блоков шейдеров",e.DynamicShaderGradient,
            [ new(true, "Динамичный"), new(false, "Статичный")]);
        Choice("badge","Ярлыки для выборов ответа",e.NumberChoiceBadges,
            [ new(false, "Кружки"), new(true, "Номер")]);
        Choice("expand","Иконка настроек для варианта ответа",e.ChoiceChevron,
            [ new(false, "Шестерёнка"), new(true, "Шеврон")]);
        Choice("autosave","Интервал автосохранения",e.AutosaveMinutes,
            [new(1, "1 минута"), new(5, "5 минут"), new(10, "10 минут"), new(30, "30 минут"), new(0, "Отключено")]);
        Choice("versions","Максимум версий на проект",e.AutosaveVersions,
            Numbers(EditorPreferences.HistoryLimits));
        Flag("history","Сохранять историю изменений",e.KeepHistory);
        Choice("startup","При запуске KNE…",e.Startup,
            [new("home", "Открыть главный экран"), new("last", "Открыть последний проект"), new("project", "Открыть назначенный проект"),
             new("new_scene", "Создать новую пустую сцену в назначенном проекте"),
             new("settings", "Открыть экран настроек")]);
        Text("startupProject","Назначенный проект",e.StartupProject,true);
        Flag("multiple","Разрешить открытие нескольких KNE одновременно",e.AllowMultipleInstances);
#if KNE_NATIVE_EDITOR
        Choice("player","Игровая оболочка","lidara",[new("lidara","Lidara.UI")]);
#else
        Choice("player","Игровая оболочка",e.PlayerShell ?? "wpf",
            [ new("wpf", "WPF"), new("lidara", "Lidara.UI")]);
#endif
        Choice("api","Графический API Lidara.UI",e.PlayerApi ?? "auto",
            [ new("auto", "Автоматически"), new("vulkan", "Vulkan"), new("opengl", "OpenGL")]);
        Flag("break","Включить напоминания о перерыве",e.BreakReminders);
        Choice("interval","Интервал напоминания",e.BreakMinutes,
            [new(30, "30 минут"), new(45, "45 минут"), new(60, "1 час"), new(90, "1.5 часа"), new(120, "2 часа")]);
        Choice("breakType","Тип напоминания",e.StrictBreak,
            [new(false, "Мягкое (уведомление)"), new(true, "Строгое (блокировка интерфейса)")]);
        Choice("duration","Длительность строгого перерыва",e.BreakDuration,
            Numbers(EditorPreferences.BreakDurations," минут"));
        Flag("work","Показывать время работы в статус-баре",e.ShowWorkTime);
        Flag("soundEnabled","Звуковые сигналы",e.NotificationSound);
        Choice("sound","Звук уведомления",e.Sound,
            [new("quiet", "Тихий"), new("standard", "Стандартный"), new("loud", "Громкий"), new("custom", "Свой файл")]);
        Text("soundFile","Файл WAV",e.SoundFile,true);
        Flag("toasts","Визуальные тосты (Windows Action Center)",e.Toasts);
        Flag("aggregate","Группировать похожие уведомления",e.AggregateNotifications);
        Flag("minimized","Когда программа свёрнута",e.NotifyMinimized);
        Flag("tips","Некритичные уведомления (советы, напоминания)",e.NotifyTips);
        Text("editor","Путь к текстовому редактору",p.EditorPath);
        Text("storage","Хранилище проектов",p.ProjectsStoragePath);
        Choice("graphicsApi","Графический API",g.Api,
#if KNE_NATIVE_EDITOR
            [new("auto","Автоматически (Vulkan / OpenGL)"),new("vulkan","Только Vulkan"),new("opengl","Только OpenGL")]);
#else
            GraphicsSettings.Apis);
#endif
        Flag("vsync","Вертикальная синхронизация (VSync)",g.VSync);
        Choice("fps","Ограничение FPS",g.MaxFps,
            GraphicsSettings.FrameRates);
        Choice("msaa","Сглаживание",g.MsaaSamples,
            GraphicsSettings.Antialiasing);
        Flag("limit","Ограничить кэш ресурсов",g.LimitResourceCache);
        Choice("cache","Лимит кэша",g.ResourceCacheLimitMb,
            GraphicsSettings.CacheLimits);
        Flag("motion","Не отображать плавающие символы Lua и VLua",!e.LuaLibraryMotion);
        Text("name","Имя пользователя",p.UserName);
#if KNE_NATIVE_EDITOR
        Choice("theme","Тема оформления",p.Theme,EditorTheme.BuiltInThemes.Select(t=>new GraphicsOption<string>(t.Id,t.Label))
            .Concat(palettes.Select(t=>new GraphicsOption<string>(t.Key,t.Value.Title))).ToArray());
        Choice("welcome","Летающие объекты главного экрана",p.WelcomeObjects,[new("bubbles","Мыльные пузыри"),new("stars","Звёзды"),new("petals","Лепестки"),new("crystals","Кристаллы"),new("fireflies","Светлячки")]);
#else
        Choice("theme","Тема оформления",p.Theme,
            EditorTheme.Themes.Select(t=>new GraphicsOption<string>(t.Id,t.Label)).ToArray());
        Choice("welcome","Летающие объекты главного экрана",p.WelcomeObjects,
            WelcomeBubbles.Objects.Select(o=>new GraphicsOption<string>(o.Id,o.Label)).ToArray());
#endif
        Choice("files","Отображение файлов проекта",p.ProjectBrowserView,
            [new("tiles","Плитки"),new("table","Таблица")]);
        Choice("long","Длинные имена в дереве файлов",p.ScrollLongProjectTreeNames,
            [new(false,"Многоточие"),new(true,"Горизонтальная прокрутка")]);
        Flag("grid","Показывать сетку в редакторе блок-схем",p.ShowGraphGrid);
        Flag("colors","Цветная миникарта",m.ColorCategories);
        Choice("size","Размер миникарты",m.Width,
            GraphMinimapSettings.Sizes);
        Choice("corner","Угол миникарты",m.Corner,
            GraphMinimapSettings.Corners);
        var modes = BlockAccessibility.Modes.Select(o=>new VisionMode(o.Id,o.Title,o.Description,
            new[] { "narrative","logic","visual" }.Select(group =>
            {
                var item = BlockAccessibility.Presentation(group,o.Id);
                return new BlockSample(Rgba(ColorVisionFilter.Transform(item.Color,o.Id)),
                    Rgba(ColorVisionFilter.Transform(item.Foreground,o.Id)),item.Badges);
            }).ToArray())).ToArray();
        Choice("mode","Доступность блоков",p.AccessibilityMode,modes.Select(m=>new GraphicsOption<string>(m.Id,m.Title)).ToArray());
        Choice("sandbox","Режим песочницы плагинов",p.PluginSandboxMode,
            [new("strict","Строгий"),new("limited","Ограниченный"),new("trusted","Доверенный")]);
        Sheet = new(fields,modes,Palette,dispatch,Update) { Backend = "Действующий API этого окна: "+backend };
        Update("");
#if KNE_NATIVE_EDITOR
        Sheet.NativeGraphics=true;
        Sheet.Backend=backend+" · API и VSync после перезапуска KNE";
        Sheet.Available=key=>key is "clearRecent" or "backupNow" or "versionsOpen" or "keysOpen" or "reset" or "notify" or "clearCache" or "addPlugin" or "createPlugin" or "reloadAll";
#endif
        ReadPlugins();
    }

    private static GraphicsOption<int>[] Numbers(IEnumerable<int> numbers,string suffix="") =>
        numbers.Select(n=>new GraphicsOption<int>(n,n+suffix)).ToArray();

    private void Text(string id,string name,string text,bool readOnly=false) => fields.Add(id,new TextValue(id,name,text,readOnly));
    private void Flag(string id,string name,bool value) => fields.Add(id,new FlagValue(id,name,value));
    private void Choice<T>(string id,string name,T value,IReadOnlyList<GraphicsOption<T>> items)
    {
        var values = items.Select(o=>o.Value).ToArray();
        options.Add(id,values);
        fields.Add(id,new ChoiceValue(id,name,items.Select(o=>o.Label).ToArray(),Math.Max(0,Array.IndexOf(values,value))));
    }
    private T Selected<T>(string key) => ((T[])options[key])[Sheet.Field<ChoiceValue>(key).Index];
    private bool On(string key) => Sheet.Field<FlagValue>(key).Checked;
    private string Input(string key) => Sheet.Field<TextValue>(key).Text;

    private void Update(string key)
    {
        fields["startupProject"].Enabled = Selected<string>("startup") is "project" or "new_scene";
        fields["sound"].Enabled = On("soundEnabled");
        fields["soundFile"].Enabled = On("soundEnabled") && Selected<string>("sound") == "custom";
        fields["interval"].Enabled = fields["breakType"].Enabled = On("break");
        fields["duration"].Enabled = On("break") && Selected<bool>("breakType");
        fields["cache"].Enabled = On("limit");
#if KNE_NATIVE_EDITOR
        // Keep the four-page layout but never accept changes for missing services.
        foreach (var (id,value) in fields)
            if (id is not ("startup" or "startupProject" or "extended" or "badge" or "expand" or "api" or
                "backupPath" or "frequency" or "copies" or "autosave" or "versions" or "history" or
                "theme" or "colors" or "size" or "corner" or "grid" or "mode" or "glow" or "smooth" or "gradient" or
                "motion" or "welcome" or "fps" or "limit" or "cache" or "graphicsApi" or "vsync" or "multiple" or "break" or "interval" or "breakType" or "duration" or "work" or
                "soundEnabled" or "sound" or "soundFile" or "toasts" or "aggregate" or "minimized" or "tips" or
                "name" or "long" or "files" or "storage" or "editor" or "sandbox")) value.Enabled=false;
#endif
        if (key == "sandbox") ReadPlugins();
    }

    internal UserSettings Snapshot() => new()
    {
        EditorPath = Input("editor"),
        ProjectsStoragePath = Input("storage"),
        UserName = Input("name"),
        Theme = Selected<string>("theme"),
        WelcomeObjects = Selected<string>("welcome"),
        ProjectBrowserView = Selected<string>("files"),
        ScrollLongProjectTreeNames = Selected<bool>("long"),
        ShowGraphGrid = On("grid"),
#if KNE_NATIVE_EDITOR
        ApplicationPlugins = [..manifests],
        DisabledApplicationPlugins = [..disabled],
#else
        ApplicationPlugins = [..plugins.Paths],
        DisabledApplicationPlugins = plugins.Disabled.ToList(),
#endif
        PluginSandboxMode = Selected<string>("sandbox"),
        GraphMinimap = new(On("colors"),Selected<double>("size"),Selected<string>("corner")),
        AccessibilityMode = Selected<string>("mode"),
        Hotkeys = new(Keys),
        Graphics = graphics with
        {
            Api = Selected<string>("graphicsApi"),
            VSync = On("vsync"),
            MaxFps = Selected<int>("fps"),
            MsaaSamples = Selected<int>("msaa"),
            LimitResourceCache = On("limit"),
            ResourceCacheLimitMb = Selected<int>("cache"),
        },
        Editor = new()
        {
            BackupPath = Input("backupPath").Trim(),
            BackupMinutes = Selected<int>("frequency"),
            BackupCopies = Selected<int>("copies"),
            ExtendedSceneBlockLimit = On("extended"),
            BlockGlow = Selected<BlockGlowMode>("glow").ToString(),
            SmoothBlockGlow = Selected<bool>("smooth"),
            DynamicShaderGradient = Selected<bool>("gradient"),
            NumberChoiceBadges = Selected<bool>("badge"),
            ChoiceChevron = Selected<bool>("expand"),
            AutosaveMinutes = Selected<int>("autosave"),
            AutosaveVersions = Selected<int>("versions"),
            KeepHistory = On("history"),
            Startup = Selected<string>("startup"),
            StartupProject = Input("startupProject").Trim(),
            AllowMultipleInstances = On("multiple"),
            PlayerShell = Selected<string>("player"),
            PlayerApi = Selected<string>("api"),
            BreakReminders = On("break"),
            BreakMinutes = Selected<int>("interval"),
            StrictBreak = Selected<bool>("breakType"),
            BreakDuration = Selected<int>("duration"),
            ShowWorkTime = On("work"),
            NotificationSound = On("soundEnabled"),
            Sound = Selected<string>("sound"),
            SoundFile = Input("soundFile"),
            Toasts = On("toasts"),
            AggregateNotifications = On("aggregate"),
            NotifyMinimized = On("minimized"),
            NotifyTips = On("tips"),
            LuaLibraryMotion = !On("motion"),
        }
    };

#if KNE_NATIVE_EDITOR
    private static uint Rgba(CategoryColor c)=>c.Argb;
#else
    private static uint Rgba(System.Windows.Media.Color c) => (uint)(c.A<<24 | c.R<<16 | c.G<<8 | c.B);

#endif
    private FormColors Palette()
    {
        string id=Selected<string>("theme");
#if KNE_NATIVE_EDITOR
        if (palettes.TryGetValue(id,out var custom)) return custom.Colors;
#endif
        return PaletteFor(id);
    }

    internal static FormColors PaletteFor(string theme)
    {
#if !KNE_NATIVE_EDITOR
        if (PluginCatalog.Current?.Palettes.FirstOrDefault(p=>p.Id==theme) is {} p)
        {
            static uint Parse(string css) => Rgba((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(css));
            return new(Parse(p.Background),Parse(p.Surface),Parse(p.Text),Parse(p.Muted),Parse(p.Muted),Parse(p.Surface),Parse(p.Accent));
        }
#endif
        // Built-in samples mirror the editor's theme data without loading a
        // ResourceDictionary or installing the preview on any other window.
        return theme switch
        {
            "kne" => new(0xff171222,0xff241D34,0xffF4EFFA,0xff514065,0xffBDAFCF,0xff4C3979,0xff7c5cff),
            "light" => new(0xffF7F6FA,0xffFFFFFF,0xff202733,0xffB9C3D2,0xff536174,0xffCCDEF9,0xff7c5cff),
            "dark" => new(0xff191C24,0xff242935,0xffE5EAF3,0xff56647B,0xffAAB6CA,0xff37577F,0xff7c5cff),
            "rose" => new(0xffFCF3F7,0xffFFF9FC,0xff422B42,0xffC9A5BF,0xff795B73,0xffEACBE3,0xff7c5cff),
            "ocean" => new(0xff10232C,0xff19333E,0xffE4F3F6,0xff416673,0xffA2C4CD,0xff356275,0xff7c5cff),
            "forest" => new(0xff172622,0xff243932,0xffE7F3EC,0xff4C6A5B,0xffAECABD,0xff456957,0xff7c5cff),
            "amber" => new(0xffFBF5EB,0xffFFFCF6,0xff45382A,0xffCAB797,0xff79684F,0xffE8D6AC,0xff7c5cff),
            "lavender" => new(0xffF3EFFB,0xffFCFAFF,0xff352747,0xffBBA7D1,0xff715B86,0xffD4C3EB,0xff7c5cff),
            "midnight" => new(0xff111729,0xff1C2540,0xffE9EDFC,0xff4D608B,0xffADBBDD,0xff384F80,0xff7c5cff),
            "cherry" => new(0xff2A1422,0xff3B2130,0xffFBEFF3,0xff825466,0xffD1ADBE,0xff724359,0xff7c5cff),
            "sand" => new(0xffF8F3E8,0xffFFFCF3,0xff3F3629,0xffBCAA8C,0xff75634C,0xffDDCDAE,0xff7c5cff),
            "aurora" => new(0xff14292E,0xff203C42,0xffEAF8F2,0xff507B79,0xffACCCC3,0xff406B69,0xff7c5cff),
            "sapphire" => new(0xff101E32,0xff1A304D,0xffEDF6FF,0xff526F96,0xffB2CBE5,0xff355A87,0xff7c5cff),
            "peach" => new(0xffFFF0E9,0xffFFF9F5,0xff4B302E,0xffC79A8C,0xff805A56,0xffEBC9C0,0xff7c5cff),
            "graphite" => new(0xff202227,0xff2E3138,0xffF2F2F5,0xff676E7B,0xffBCC0CA,0xff535A68,0xff7c5cff),
            "mint" => new(0xffECF7F1,0xffF7FFFA,0xff243F35,0xff97BAA9,0xff527264,0xffBCDACB,0xff7c5cff),
            "plum" => new(0xff261B32,0xff392846,0xffF9EFFC,0xff806191,0xffCEB5DB,0xff694A79,0xff7c5cff),
            _ => PaletteFor("kne")
        };
    }
}
#endif
