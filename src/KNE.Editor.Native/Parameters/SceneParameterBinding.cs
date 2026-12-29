// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST || KNE_NATIVE_EDITOR
using System.Globalization;
using System.IO;
using System.Text.Json;
using KNE.Editor.UI;

#if KNE_NATIVE_EDITOR
namespace KNE;
#else
namespace KNE.Tests.Phase9;
#endif

// Conversion at the composition boundary. The session owns project files,
// the sheet owns the edit buffers, including temporarily invalid JSON.
internal sealed class SceneParameterBinding
{
    private readonly SceneParameterSession session;
    private readonly ProjectInfo project;
    private readonly (string,string)[] shaders;
    private SceneDefinition? selected;
    internal SceneSheet Sheet { get; }

    internal SceneParameterBinding(ProjectInfo project,FormColors colors)
    {
        this.project=project;
        session=new(project);
        Sheet=new(colors){Ready=false,Update=Changed};
        shaders=project.Files.Where(f=>ScriptDocument.IsShaderPath(f.FilePath))
            .Select(f=>Path.GetRelativePath(project.Path,f.FilePath).Replace('\\','/')).Select(path=>(path,path)).ToArray();
        Sheet.List("scene","Выберите сцену: файл · функция (.krl / .knegraph)",null,
            session.Definitions.Select(d=>(d.Key,d.Label)).ToArray());
        Load(new());
    }

    private void Changed(string key)
    {
        var s=Sheet;
        if (key=="scene")
        {
            var next=session.Definitions.FirstOrDefault(d=>d.Key==s.Value(key));
            try { Store(); }
            catch (InvalidDataException e)
            {
                s.Status=e.Message;
                s.Select(key,selected?.Key ?? "");
                return;
            }
            selected=next;
            s.Ready=selected!=null;
            if (next!=null) Load(session.Read(next));
        }
        else if (key is "entryDuration" or "exitDuration")
            s.Get<TextValue>(key[..^8]+"Time").Replace(s.Value(key));
        Refresh();
    }

    internal void UpdateMetrics() => Sheet.Metrics=selected==null ? "" : SceneMetrics.Describe(project.Path,selected.Path);

    private void Refresh()
    {
        var s=Sheet;
        foreach (var field in s.Fields.Values) field.Enabled=s.Ready || field.Key=="scene";
        s.Fields["width"].Enabled=s.Fields["height"].Enabled=s.Ready && !s.On("inherit");
        s.Fields["volume"].Enabled=s.Ready && !s.On("defaultVolume");
        s.Fields["depth"].Enabled=s.Ready && s.On("limit");
        s.Fields["autosave"].Enabled=s.Fields["checkpoint"].Enabled=s.Ready && s.On("saves");
        foreach (var id in new[]{"entry","exit"}) s.Fields[id+"Time"].Enabled=s.Ready && s.Value(id)!="none";
    }

    private void Load(ScenePerformanceSettings v)
    {
        var s=Sheet;
        s.Text("name","Название сцены",v.Name);
        s.Text("function","Имя функции",selected==null ? "" : session.Names.GetValueOrDefault(selected,selected.Function),selected?.Function=="main");
        s.Check("inherit","Как в проекте",v.WindowWidth==null);
        s.Text("width","Ширина окна сцены",(v.WindowWidth ?? project.Engine.Window.Width).ToString());
        s.Text("height","Высота окна сцены",(v.WindowHeight ?? project.Engine.Window.Height).ToString());
        s.List("quality","Качество эффектов",v.EffectsQuality,ScenePerformanceSettings.Qualities.Select(o=>(o.Value,o.Label)).ToArray());
        s.Check("post","Отключить постобработку (вспышки, тряска)",!v.PostProcessing);
        s.Check("hide","Не отображать шейдеры",v.HideShaders);
        s.Text("music","Фоновая музыка сцены (необязательно)",v.Music ?? "");
        s.Check("loop","Зациклить музыку",v.LoopMusic);
        s.Check("defaultVolume","Громкость как в проекте / настройках игрока",v.MusicVolume==null);
        s.Fields["volume"]=new SliderValue("volume","Громкость",v.MusicVolume ?? 100);
        s.Check("stop","Остановить музыку при выходе из сцены",v.StopMusicOnExit);
        Transition("entry","При входе",v.EntryTransition);
        Transition("exit","При выходе",v.ExitTransition);
        s.Check("saves","Разрешить сохранения в этой сцене",v.AllowSaves);
        s.Check("autosave","Разрешить автосохранение",v.AllowAutosave);
        s.Check("checkpoint","Создать точку сохранения при входе",v.CheckpointOnEntry);
        s.Check("limit","Ограничить глубину вызовов",v.MaxCallDepth.HasValue);
        s.Text("depth","Максимум дополнительных вложенных call (1–63)",(v.MaxCallDepth ?? 8).ToString());
        s.Check("triggers","Разрешить клавиатурные и мышиные триггеры",v.AllowTriggers);
        s.Text("state","Начальное состояние (JSON)",selected==null ? "" : JsonSerializer.Serialize(v.InitialState,ProjectConfiguration.JsonOptions),multiline:true);
        UpdateMetrics();
        Refresh();

        void Transition(string id,string label,SceneTransitionSettings t)
        {
            s.List(id,label,t.Kind,[("none","Нет"),("fade","Fade"),("dissolve","Dissolve"),
                ..SceneTransitionSettings.Presets.Keys.Select(k=>(k,k)),("custom","Свой эффект")]);
            s.List(id+"Shader",label+" · шейдер",t.Shader,shaders);
            string time=t.Duration.ToString(CultureInfo.InvariantCulture);
            s.Text(id+"Time",label+" · длительность",time);
            s.List(id+"Duration",label+" · длительность",time,("0.5","0.5"),("1.0","1.0"),("1.5","1.5"),("2.0","2.0"));
        }
    }

    private void Store()
    {
        if (selected==null) return;
        var s=Sheet;
        JsonElement state;
        try { state=JsonSerializer.Deserialize<JsonElement>(s.Input("state")); }
        catch (JsonException ex) { throw new InvalidDataException("Начальное состояние: "+ex.Message,ex); }
        int Number(string key) => int.TryParse(s.Input(key),out var n) ? n :
            throw new InvalidDataException(s.Fields[key].Name+": укажите целое число.");
        SceneTransitionSettings Transition(string id)
        {
            if (!double.TryParse(s.Input(id+"Time").Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds))
                throw new InvalidDataException("Длительность перехода должна быть числом.");
            return new() { Kind=s.Value(id),Duration=seconds,Shader=s.Value(id+"Shader") is {Length:>0} name ? name : null };
        }
        session.Drafts[selected]=new()
        {
            Name=s.Input("name").Trim(),WindowWidth=s.On("inherit")?null:Number("width"),
            WindowHeight=s.On("inherit")?null:Number("height"),EffectsQuality=s.Value("quality"),
            PostProcessing=!s.On("post"),HideShaders=s.On("hide"),Music=s.Input("music").Trim(),
            LoopMusic=s.On("loop"),MusicVolume=s.On("defaultVolume")?null:s.Get<SliderValue>("volume").Value,
            StopMusicOnExit=s.On("stop"),EntryTransition=Transition("entry"),ExitTransition=Transition("exit"),
            AllowSaves=s.On("saves"),AllowAutosave=s.On("autosave"),CheckpointOnEntry=s.On("checkpoint"),
            InitialState=state,MaxCallDepth=s.On("limit")?Number("depth"):null,AllowTriggers=s.On("triggers")
        };
        session.Names[selected]=s.Input("function").Trim();
    }

    internal Task SaveAsync(Action<IReadOnlyList<string>> validate)
    {
        if (selected==null) throw new InvalidOperationException("Сначала выберите сцену.");
        Store();
        return session.SaveAsync(validate);
    }
}
#endif
