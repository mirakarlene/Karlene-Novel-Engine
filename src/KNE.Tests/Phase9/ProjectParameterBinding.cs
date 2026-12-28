// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

internal sealed partial class ProjectParameterBinding
{
    private readonly ProjectParameterSession session;
    private readonly JsonObject original;
    private readonly ProjectBuildSettings build;
    private readonly ProjectInfo project;
    internal ProjectSheet Sheet { get; }
    internal ProjectDeletionConfirmation Deletion { get; } = new();

    internal ProjectParameterBinding(ProjectInfo project,string storage,FormColors colors)
    {
        this.project=project;
        session=new(project);
        original=ProjectBuildMetadata.Read(project.Path).Configuration;
        build=ProjectBuildSettingsStore.Load(project.Path);
        var s=Sheet=new(colors){Update=Changed};
        var value=PerformanceSettingsStore.LoadProject(project.Path);
        var g=GraphicsSettings.Normalize(value.Graphics);
        var game=project.Engine.Game;
        var window=project.Engine.Window;

        void Options<T>(string id,string title,T current,IEnumerable<GraphicsOption<T>> items) where T:notnull =>
            s.List(id,title,current.ToString(),items.Select(o=>(o.Value.ToString()!,o.Label)).ToArray());
        Options("api","Графический API",g.Api,GraphicsSettings.Apis.Select(o=>o.Value=="auto" ? o with { Label="Автоматически" } : o));
        Options("fpsLimit","Ограничение FPS",g.MaxFps,GraphicsSettings.FrameRates);
        Options("msaa","Сглаживание",g.MsaaSamples,GraphicsSettings.Antialiasing);
        Options("texture","Качество текстур",g.TextureQuality,GraphicsSettings.TextureQualities);
        Options("proxy","Прокси рендеринга",value.RenderProxy,ProjectPerformanceSettings.RenderProxies);
        Options("backend","Бэкенд SkiaSharp",value.SkiaBackend,ProjectPerformanceSettings.SkiaBackends);
        Options("cache","Лимит кэша",g.ResourceCacheLimitMb,GraphicsSettings.CacheLimits.Select(o=>o with { Label=o.Value+" МБ" }));
        Options("buffer","Аудио буфер",value.AudioBuffer,ProjectPerformanceSettings.AudioBuffers);
        Options("audio","Аудиобэкенд",value.AudioBackend,ProjectPerformanceSettings.AudioBackends);
        Options("tasks","Лимит асинхронных задач",value.MaxAsyncTasks,ProjectPerformanceSettings.AsyncTaskLimits);
        Options("corner","Угол счётчика FPS",value.FpsCorner,ProjectPerformanceSettings.Corners.Where(o=>o.Value!="bottom_left" || value.FpsCorner=="bottom_left")
            .OrderBy(o=>o.Value=="top_right"?0:o.Value=="top_left"?1:2));
        Options("testMode","Режим запуска",build.TestMode,ProjectBuildSettings.TestModes);
        Options("releaseMode","Формат",build.ReleaseMode,ProjectBuildSettings.ReleaseModes);
        var size=ProjectCreationOptions.Resolutions.FirstOrDefault(r=>r.Width==window.Width && r.Height==window.Height);
        s.List("resolution","Разрешение окна",size?.Id ?? "custom",
            [..ProjectCreationOptions.Resolutions.Select(r=>(r.Id,r.Title)),("custom","Своё разрешение…")]);
        s.Text("width","Ширина",window.Width.ToString());
        s.Text("height","Высота",window.Height.ToString());
        s.List("palette","Палитра проекта",project.Engine.Theme.Palette,[..EditorTheme.BuiltInThemes.Select(o=>(o.Id,o.Label)),
            ("violet","Фиолетовая (прежняя)"),("custom","Своя (сохранить цвета)")]);
        s.Check("vsync","Вертикальная синхронизация (VSync)",g.VSync);
        s.Check("limitCache","Ограничить кэш ресурсов",g.LimitResourceCache);
        s.List("preloadCount","Количество сцен",value.PreloadScenes.ToString(),("1","1"),("2","2"),("3","3"));
        s.List("console","Режим отображения",value.ConsoleMode,("embedded","Встроенная панель"),
            ("window","Отдельное окно KNE"),("terminal","Системная консоль Windows"));
        s.Text("shortcut","Клавиша или сочетание",value.ConsoleHotkey);
        s.List("priority","Приоритет ПКМ",game.RightMousePriority,("pause_menu","Меню паузы"),("scene_triggers","Триггеры сцены"));
        s.Check("project_loading_notice","Показывать уведомление «Загрузка проекта»",game.ShowProjectLoadingNotice);
        Transition("start","Переход при старте истории",game.StoryStartTransition);
        Transition("return","Переход при выходе в главное меню",game.MainMenuReturnTransition);
        s.Text("savesPath","Папка сохранений",value.SavesPath);
        s.List("persistent","Расположение persistent",value.PersistentLocation=="appdata"?"appdata":"local",("local","Папка игры (saves)"),("appdata","AppData"));
        s.List("unavailable","Если запись недоступна",value.UnavailableSaves,("read_only","Продолжить без записи"),("appdata","Использовать LocalAppData"));
        s.Text("rollback","Максимальная история действий (глубина отката)",game.RollbackDepth.ToString());
        s.List("interval","Интервал",game.AutoSaveInterval,("dialogue","После каждой реплики"),("choice","После каждого выбора"),("actions","Каждые N действий"));
        s.Text("actions","Каждые N действий",game.AutoSaveActions.ToString());
        s.Text("music","Фоновая музыка по умолчанию (главное меню, необязательно)",game.MenuMusic ?? "");
        s.Check("default_animations_off","Удалить все стандартные анимации",value.DisableDefaultAnimations);
        s.Check("unload","Выгружать ресурсы прошлой сцены",value.UnloadPreviousScene);
        s.Check("preload","Предзагрузка сцен",value.Preloading);
        s.Check("fps","Счётчик FPS",value.FpsCounter);
        s.Check("stats","Оверлей статистики (RAM, GPU, Draw Calls)",value.StatisticsOverlay);
        s.Check("loading","Показывать уведомление о выполнении",value.LoadingIndicator);
        s.Check("debug","Режим отладки (консоль при запуске)",value.DebugMode);
        s.Check("drag_diagnostics","Передвигать панель диагностики с помощью курсора",value.DragDiagnostics);
        s.Check("autosave","Автосохранение",project.Engine.Game.AutoSave);
        s.Check("shader_diagnostics","Активные пользовательские шейдеры",value.ShaderDiagnostics);
        s.Check("render_diagnostics","Прокси и API рендеринга",value.RenderDiagnostics);
        s.Check("scene_diagnostics","Файл и функция сцены",value.SceneDiagnostics);
        s.Check("disable_release_startup_log","Не создавать log.txt в релизе",value.DisableReleaseStartupLog);
        s.Check("encrypt","Шифровать сценарии в релизе",project.Engine.Security.EncryptScripts);
        s.Check("release_debug","Включить консоль отладки в релизе",project.Engine.Security.ReleaseDebugConsole);
        s.Check("reports","Генерировать отчёты при краше",project.Engine.Security.CrashReports);
        s.Check("plugins","Разрешить плагины (.lua / .cs)",project.Engine.Security.AllowPlugins);
        s.Check("network","Разрешить внешние запросы",project.Engine.Security.AllowNetwork);
        s.List("filesystem","Доступ к файловой системе",project.Engine.Security.FileSystem,("project","Только папка проекта"),("full","Полный доступ"));
        var output=ProjectBuildSettings.DefaultOutput(project.Path,storage);
        s.Text("testPath","Папка тестового билда",build.TestPath=="" ? Path.Combine(output,"test") : build.TestPath);
        s.Text("releasePath","Папка выходных файлов",build.ReleasePath=="" ? output : build.ReleasePath);
        s.List("saveLocation","Сохранения и настройки игрока",build.SaveLocation,("appdata","AppData (для текущего пользователя)"),("local","Папка игры (saves)"));
        s.Check("original","Использовать исходное название проекта для имени папки сборки",build.UseProjectNameForBuild);
        LoadMetadata();
        Changed("");
    }

    private void LoadMetadata()
    {
        var rest=(JsonObject)original.DeepClone();
        var s=Sheet;
        void Metadata(string name,string label,string fallback="")
        {
            var key=name.Split('.');
            var text=name switch
            {
                "metadata.author"=>build.Author,"metadata.team"=>build.Team,"metadata.version"=>build.Version,
                _=>original[key[0]]?[key[1]]?.GetValue<string>() ?? fallback
            };
            s.Text(name,label,text,multiline:name=="game_info.description");
            (rest[key[0]] as JsonObject)?.Remove(key[1]);
        }
        Metadata("metadata.name","Название проекта",project.Title);
        Metadata("metadata.author","Автор / никнейм");
        Metadata("metadata.team","Команда разработчиков");
        Metadata("metadata.version","Версия");
        Metadata("game_info.description","Описание");
        Metadata("metadata.icon","Иконка проекта (.ico / .png)");
        Metadata("metadata.default_language","Язык по умолчанию","ru");
        Metadata("metadata.created_date","Дата создания");
        Metadata("metadata.kne_version","Версия KNE");
        Metadata("entry_points.main_scene","Начальная сцена");
        Metadata("entry_points.init_script","Скрипт инициализации");
        var entries=rest["entry_points"] as JsonObject;
        void Entry(string key,string label,double? seconds=null)
        {
            string text=seconds!=null ? (entries?[key]?.GetValue<double>() ?? seconds.Value).ToString(CultureInfo.InvariantCulture)
                : entries?[key]?.GetValue<string>() ?? "";
            s.Text(key,label,text);
            entries?.Remove(key);
        }
        Entry("pre_menu_scene","Сцена до главного меню");
        Entry("splash_image","Сплэш-скрин");
        Entry("splash_seconds","Показ, с",ProjectLifecycle.DefaultSplashSeconds);
        Entry("menu_script","Скрипт для главного меню");
        Entry("idle_script","Скрипт при AFK");
        Entry("idle_seconds","AFK, с",ProjectLifecycle.DefaultIdleSeconds);
        Entry("save_script","Скрипт при сохранении");
        Entry("exit_script","Скрипт при выходе");
        Entry("error_script","Скрипт при ошибке");
        s.Text("additional","Остальные параметры project.json",rest.ToJsonString(ProjectConfiguration.JsonOptions),multiline:true);
    }

    private void Transition(string id,string label,MenuTransitionSettings t)
    {
        Sheet.List(id,label,t.Kind,("none","Без перехода"),("fade","Fade"),("dissolve","Dissolve"),("pixellate","Pixellate"),
            ("wipe","Wipe"),("slide","Slide"),("slideaway","Slideaway"),("iris","Iris"));
        Sheet.Text(id+"Time",label+" · длительность в секундах",t.Duration.ToString(CultureInfo.CurrentCulture));
        Direction(id,t.Direction);
    }
    private void Direction(string id,string? direction)
    {
        bool iris=Sheet.Value(id)=="iris";
        Sheet.List(id+"Dir",Sheet.Fields[id].Name+" · направление",direction,
            iris ? [("in","Из центра"),("out","К центру")] : [("left","Влево"),("right","Вправо"),("up","Вверх"),("down","Вниз")]);
        if (Sheet.Value(id+"Dir")=="") Sheet.Select(id+"Dir",iris?"in":"left");
    }

    private void Changed(string key)
    {
        var s=Sheet;
        if (key=="page" || key=="danger")
        {
            s.Danger=key=="danger" && !s.Danger;
            Deletion.Cancel();
            s.Remaining=0;
            s.Recording=false;
        }
        if (key is "start" or "return") Direction(key,s.Value(key+"Dir"));
        s.Fields["backend"].Enabled=s.Value("proxy")=="skia";
        s.Fields["cache"].Enabled=s.On("limitCache");
        s.Fields["actions"].Enabled=s.Value("interval")=="actions";
        s.Fields["testPath"].Enabled=s.Value("testMode")!="vm";
        string mode=s.Value("releaseMode");
        s.Fields["saveLocation"].Enabled=mode is not ("portable" or "msix");
        if (mode=="portable") s.Select("saveLocation","local");
        if (mode=="msix") s.Select("saveLocation","appdata");
        s.TestHint = s.Value("testMode") switch { "standalone" => "Компиляция и запуск отдельного EXE тем же профилем, что и релиз.", "remote_debug" => "Standalone + JSON-соединение с вкладкой отладки: переменные, пауза, шаги и точки останова.", _ => "Быстрый запуск через Lua worker, обновление ресурсов и GPU через Veldrid-прокси. Режим по умолчанию." };
        s.ReleaseHint = mode switch { "framework_dependent" => "ZIP с EXE и зависимостями; игроку нужен .NET Desktop Runtime 11 x64.", "single_file" => "Один сжатый EXE с .NET. WPF не поддерживает trimming: код рантайма не обрезается. При запуске ресурсы распаковываются в кэш.", "msix" => "Пакет без цифровой подписи для последующего подписания / Microsoft Store. Нужен Windows SDK (MakeAppx). Сохранения — AppData.", "portable" => "ZIP с полным рантаймом. Данные KNE остаются в папке игры, AppData и реестр не используются.", _ => "ZIP с EXE, зависимостями и .NET Desktop Runtime; игроку не нужна установка .NET." };
    }
}
#endif
