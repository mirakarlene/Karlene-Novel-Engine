// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST || KNE_NATIVE_EDITOR
using System.Globalization;
using System.IO;

#if KNE_NATIVE_EDITOR
namespace KNE;
#else
namespace KNE.Tests.Phase9;
#endif

internal sealed partial class ProjectParameterBinding
{
    private MenuTransitionSettings Transition(string id)
    {
        string kind=Sheet.Value(id);
        double seconds=1;
        string time=Sheet.Input(id+"Time");
        if (kind!="none" && !double.TryParse(time,NumberStyles.AllowDecimalPoint,CultureInfo.CurrentCulture,out seconds) &&
            !double.TryParse(time,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out seconds))
            throw new InvalidDataException("Укажите длительность перехода в секундах.");
        var transition=new MenuTransitionSettings { Kind=kind,Direction=Sheet.Value(id+"Dir"),Duration=seconds };
        transition.Validate();
        return transition;
    }

    internal async Task SaveAsync()
    {
        var s=Sheet;
        var values=ParameterMetadata.Paths.Concat(ParameterMetadata.LifecycleKeys).ToDictionary(key=>key,s.Input);
        var config=ParameterMetadata.Draft(project.Path,s.Input("additional"),values);
        int Number(string key) => int.Parse(s.Value(key),CultureInfo.InvariantCulture);
        var settings=new ProjectPerformanceSettings
        {
            Graphics=new()
            {
                Api=s.Value("api"),MaxFps=Number("fpsLimit"),MsaaSamples=Number("msaa"),
                TextureQuality=s.Value("texture"),VSync=s.On("vsync"),LimitResourceCache=s.On("limitCache"),
                ResourceCacheLimitMb=Number("cache")
            },
            RenderProxy=s.Value("proxy"),SkiaBackend=s.Value("backend"),AudioBackend=s.Value("audio"),
            AudioBuffer=s.Value("buffer"),PreloadScenes=Number("preloadCount"),MaxAsyncTasks=Number("tasks"),
            ConsoleMode=s.Value("console"),ConsoleHotkey=s.Input("shortcut").Trim(),FpsCorner=s.Value("corner"),
            SavesPath=s.Input("savesPath").Trim(),PersistentLocation=s.Value("persistent"),UnavailableSaves=s.Value("unavailable"),
            DisableDefaultAnimations=s.On("default_animations_off"),
            UnloadPreviousScene=s.On("unload"),
            Preloading=s.On("preload"),
            FpsCounter=s.On("fps"),
            StatisticsOverlay=s.On("stats"),
            LoadingIndicator=s.On("loading"),
            DebugMode=s.On("debug"),
            DragDiagnostics=s.On("drag_diagnostics"),
            ShaderDiagnostics=s.On("shader_diagnostics"),
            RenderDiagnostics=s.On("render_diagnostics"),
            SceneDiagnostics=s.On("scene_diagnostics"),
            DisableReleaseStartupLog=s.On("disable_release_startup_log"),
        };
        var game=session.GameDraft();
        if (!int.TryParse(s.Input("rollback"),out int rollback) || !int.TryParse(s.Input("actions"),out int actions))
            throw new InvalidDataException("Глубина отката и число действий должны быть целыми числами.");
        game.RollbackDepth=rollback;
        game.AutoSaveActions=actions;
        game.AutoSave=s.On("autosave");
        game.AutoSaveInterval=s.Value("interval");
        game.MenuMusic=s.Input("music").Trim();
        game.StoryStartTransition=Transition("start");
        game.MainMenuReturnTransition=Transition("return");
        game.RightMousePriority=s.Value("priority");
        game.ShowProjectLoadingNotice=s.On("project_loading_notice");
        var security=new ProjectSecuritySettings
        {
            EncryptScripts=s.On("encrypt"),
            ReleaseDebugConsole=s.On("release_debug"),
            CrashReports=s.On("reports"),
            AllowPlugins=s.On("plugins"),
            AllowNetwork=s.On("network"),
            FileSystem=s.Value("filesystem")
        };
        var next=build with
        {
            TestMode=s.Value("testMode"),TestPath=s.Input("testPath").Trim(),BuildShell=s.Value("buildShell"),ReleaseMode=s.Value("releaseMode"),
            ReleasePath=s.Input("releasePath").Trim(),SaveLocation=s.Value("saveLocation"),UseProjectNameForBuild=s.On("original"),
            Author=s.Input("metadata.author").Trim(),Team=s.Input("metadata.team").Trim(),Version=s.Input("metadata.version").Trim()
        };
        await session.SaveAsync(settings,game,s.Value("resolution"),s.Input("width"),s.Input("height"),
            s.Value("palette") is {Length:>0} palette ? palette : project.Engine.Theme.Palette,
            security,next,ProjectExeMetadata.From(build),config,(current,draft)=>ParameterMetadata.Merge(original,current,draft));
    }
}
#endif
