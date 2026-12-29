// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;

namespace KNE;

internal sealed partial class Workspace
{
    private string Profile=>Path.GetDirectoryName(history)!;
    private string StorageFile=>Path.Combine(Profile,"storage.txt");
    private string Storage=>preferences.ProjectsStoragePath is {Length:>0} path && Directory.Exists(path)
        ? path : File.Exists(StorageFile)?File.ReadAllText(StorageFile):preferences.ProjectsStoragePath??"";

    private static SetupSheet Configuration(FormColors colors)
    {
        static uint Parse(string css) => Convert.ToUInt32(css[1..],16);
        var palettes=ProjectCreationOptions.Palettes.Select(item=>
        {
            var theme=new GameTheme();
            ThemePalettes.Apply(theme,item.Value);
            return new SetupPalette(item.Label,Parse(theme.BackgroundColor),
                [Parse(theme.PatternColor),Parse(theme.AccentColor),Parse(theme.ButtonColor)]);
        }).ToArray();
        return new(colors,ProjectCreationOptions.Resolutions.Select(r=>(r.Width,r.Height)).ToArray(),palettes,
            new("api","Графический API",GraphicsSettings.Apis.Select(i=>i.Label).ToArray(),
                GraphicsSettings.Apis.ToList().FindIndex(i=>i.Value=="auto")),
            new("fps","Ограничение FPS",GraphicsSettings.FrameRates.Select(i=>i.Label).ToArray(),
                GraphicsSettings.FrameRates.ToList().FindIndex(i=>i.Value==60)));
    }

    private bool Compatible(string root)
    {
        ProjectInfo? project=null;
        IReadOnlyList<ProjectCompatibilityIssue> issues;
        try
        {
            project=ProjectLoader.LoadProjectAsync(root).GetAwaiter().GetResult();
            issues=ProjectCompatibility.InspectAsync(project).GetAwaiter().GetResult();
        }
        catch(InvalidDataException ex) when (ProjectCompatibility.FromError(ex)!=null)
        {
            issues=[ProjectCompatibility.FromError(ex)!];
        }
        if (issues.Count==0) return true;
        var decision=new CompatibilityDecision(issues);
        bool migrate=decision.CanMigrate && project!=null;
        var choice=Dialog(new CompatibilitySheet(decision.Title,CompatibilityDecision.Help,decision.Details,migrate,Colors)
            {NextFocus=migrate?"migrate":"replace"},720,460,580,360);
        if (choice=="replace") Create();
        if (choice!="migrate" || !migrate) return false;
        ProjectCompatibility.MigrateAsync(project!).GetAwaiter().GetResult();
        return true;
    }

    private void Create()
    {
        var prompt=new CreationPrompt("Создание проекта","Введите имя нового проекта:","",Colors);
        var mode=new AuthoringSheet(Colors);
        var template=new TemplateSheet(Colors,ProjectLicenses.Cards.Select(c=>
            new LicenseChoice(c.Title,c.Description,c.RequiresHolder)).ToArray(),ProjectLicenses.IsValidHolder){ScriptDescription="скрипт инициализации"};
        var setup=Configuration(Colors);
        CreationForm page=prompt;
        bool retry=false;
        while(true)
        {
            if (page==prompt)
            {
                prompt.NextFocus="name";
                if (Dialog(prompt,420,prompt.Error==""?140:192)!="ok") return;
                try { PathSafety.ValidateFileName(prompt.Input!.Text); }
                catch(ArgumentException error) { prompt.Error=error.Message.Split(Environment.NewLine)[0]; continue; }
                page=retry?setup:mode;
                retry=false;
            }
            if (page==mode)
            {
                mode.NextFocus=mode.Visual?"visual":"code";
                if (Dialog(mode,860,550,760,520)!="continue") return;
                page=template;
            }
            if (page==template)
            {
                template.Visual=mode.Visual;
                template.Revisit();
                var choice=Dialog(template,648,template.DesiredHeight,648,478);
                if (choice=="back") { page=mode; continue; }
                if (choice.StartsWith("slot/")) { Notify("KNE ещё на стадии разработки."); continue; }
                if (choice!="confirm") return;
                page=setup;
            }
            setup.NextFocus="size/"+setup.Size;
            var action=Dialog(setup,1040,740,760,520);
            if (action=="back") { page=template; continue; }
            if (action!="create") return;
            var name=prompt.Input!.Text;
            var folder=Storage;
            string root;
            try
            {
                var options=ProjectCreationOptions.FromFields(ProjectCreationOptions.Resolutions.ElementAtOrDefault(setup.Size),
                    setup.Width.Text,setup.Height.Text,GraphicsSettings.Apis[setup.Api].Value,
                    GraphicsSettings.FrameRates[setup.Fps].Value,ProjectCreationOptions.Palettes[setup.Palette].Value,
                    ProjectLicenses.Cards[template.License].License,template.Holder.Text.Trim());
                if (!Directory.Exists(folder))
                {
                    if (Choose(window.Handle,"Выберите место для хранилища проектов KNE") is not {} parent) continue;
                    var storage=new CreationPrompt("Хранилище проектов","Название папки хранилища проектов:","projects",Colors){NextFocus="name"};
                    if (Dialog(storage,420,140)!="ok") continue;
                    PathSafety.ValidateFileName(storage.Input!.Text);
                    folder=PathSafety.ResolveRelative(parent,storage.Input.Text);
                    Directory.CreateDirectory(folder);
                    Directory.CreateDirectory(Profile);
                    File.WriteAllText(StorageFile,folder);
                    preferences.ProjectsStoragePath=folder;
                }
                root=ProjectCreator.CreateEmptyProjectAsync(name,folder,mode.Visual?ProjectAuthoringMode.Visual:ProjectAuthoringMode.Code,
                    options).GetAwaiter().GetResult();
            }
            catch(Exception ex) when (ex is not OutOfMemoryException)
            {
                // A naming collision must not destroy the configured template or license.
                if (Directory.Exists(folder) && Path.Exists(Path.Combine(folder,name)))
                {
                    prompt.Error=ex.Message;
                    retry=true;
                    page=prompt;
                }
                else setup.Error=ex.Message;
                continue;
            }
            Load(root);
            return;
        }
    }

    private static Lesson[] Lessons(IEnumerable<TutorialTopic> topics)
    {
        static uint Ink(string hex)=>Convert.ToUInt32("ff"+hex[1..],16);
        return topics.Select(t=>new Lesson(t.Title,t.Level,Ink(t.LevelColor),t.AccessibleName,t.EstimatedDuration,
            t.StatusText,t.CanStart,t.Completed,t.Description,
            (t.Sections??[]).Select(g=>(g.Title,Ink(g.Color))).ToArray(),
            t.Labels.Select(p=>(p.Name,new FileTile(p.Format.Title,p.Format.Extension,p.Format.Symbol,Ink(p.Format.Color)))).ToArray())).ToArray();
    }

    private void Tutorials()
    {
        var tutorials=new TutorialsSheet(Lessons(TutorialCatalog.Code),Lessons(TutorialCatalog.Graph),Colors){NextFocus="code"};
        tutorials.Send=action=>Queue(()=>
        {
            if (action=="start" && tutorials.Selected is {} lesson)
                Dialog(new NoticeSheet(new(lesson.Title,TutorialCatalog.UnavailableMessage,NoticeIcon.None),Colors),470,240);
            else if (action is "home" or "cancel")
            {
                Panel.PresentForm(null);
                Panel.Focus("general.help");
            }
        });
        Panel.PresentForm(tutorials);
    }
}
