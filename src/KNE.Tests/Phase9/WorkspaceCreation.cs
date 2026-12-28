// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using Microsoft.Win32;
using KNE.Editor.UI;
using KNE.Graphics.Sdl;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    private bool replacement;
    private FormColors CreationColors => SettingsBinding.PaletteFor(EditorTheme.Normalize(workspace.ShellProfile.Theme));
    internal Func<string?>? PickStorageParent { get; init; }

    private async Task<ProjectCompatibilityAction> CompatibilityAsync(IReadOnlyList<ProjectCompatibilityIssue> issues)
    {
        var decision=new CompatibilityDecision(issues);
        var sheet=new CompatibilitySheet(decision.Title,CompatibilityDecision.Help,decision.Details,
            decision.CanMigrate,CreationColors){NextFocus=decision.CanMigrate?"migrate":"replace"};
        var command=await PageAsync(sheet,720,460,580,360,Host.Panel.Focused ?? "new");
        if(command=="migrate" && decision.CanMigrate) return ProjectCompatibilityAction.Migrate;
        if(command!="replace") return ProjectCompatibilityAction.Cancel;
        replacement=true;
        return ProjectCompatibilityAction.NewProject;
    }

    private async Task<(string,string)?> ChooseStorageAsync()
    {
        string? path;
        if(PickStorageParent!=null) path=PickStorageParent();
        else
        {
            var dialog=new OpenFolderDialog { Title="Выберите место для хранилища проектов KNE" };
            path=dialog.ShowDialog()==true ? dialog.FolderName : null;
        }
        if(path==null) return null;
        var prompt=new CreationPrompt("Хранилище проектов","Название папки хранилища проектов:","projects",CreationColors){NextFocus="name"};
        var action=await PageAsync(prompt,420,140,420,140,"create",Modal);
        return action=="ok" ? (path,prompt.Input!.Text) : null;
    }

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

    private async Task CreateAsync()
    {
        var colors=CreationColors;
        var prompt=new CreationPrompt("Создание проекта","Введите имя нового проекта:","",colors);
        var mode=new AuthoringSheet(colors);
        var template=new TemplateSheet(colors,ProjectLicenses.Cards.Select(c=>
            new LicenseChoice(c.Title,c.Description,c.RequiresHolder)).ToArray(),ProjectLicenses.IsValidHolder);
        var setup=Configuration(colors);
        CreationForm page=prompt;
        bool retryName=false;
        while(!disposed && !workspace.ShellClosed)
        {
            if(page==prompt)
            {
                prompt.NextFocus="name";
                int height=prompt.Error==""?140:192;
                if(await PageAsync(prompt,420,height,420,height,"new")!="ok") return;
                try { PathSafety.ValidateFileName(prompt.Input!.Text); }
                catch(ArgumentException error) { prompt.Error=error.Message.Split(Environment.NewLine)[0]; continue; }
                page=retryName?setup:mode;
                retryName=false;
                continue;
            }
            if(page==mode)
            {
                mode.NextFocus=mode.Visual?"visual":"code";
                if(await PageAsync(mode,860,550,760,520,"new")!="continue") return;
                page=template;
                continue;
            }
            if(page==template)
            {
                template.Visual=mode.Visual;
                template.Revisit();
                string command=await PageAsync(template,648,template.DesiredHeight,648,478,"new");
                if(command=="back") { page=mode; continue; }
                if(command!="confirm") return;
                page=setup;
            }
            setup.NextFocus="size/"+setup.Size;
            string result=await PageAsync(setup,1040,740,760,520,"new",submit:Submit);
            if(result=="back") { page=template; continue; }
            if(!retryName) return;
            page=prompt;
        }

        // A failed validation or write keeps the very same SDL window,
        // editors, selection and keyboard focus alive for a second attempt.
        async Task<bool> Submit()
        {
            ProjectCreationOptions options;
            try
            {
                options=ProjectCreationOptions.FromFields(ProjectCreationOptions.Resolutions.ElementAtOrDefault(setup.Size),
                    setup.Width.Text,setup.Height.Text,GraphicsSettings.Apis[setup.Api].Value,
                    GraphicsSettings.FrameRates[setup.Fps].Value,ProjectCreationOptions.Palettes[setup.Palette].Value,
                    ProjectLicenses.Cards[template.License].License,template.Holder.Text.Trim());
            }
            catch(InvalidDataException error) { setup.Error=error.Message; return false; }
            Exception? failure=null;
            string name=prompt.Input!.Text;
            await workspace.CreateFromDraftAsync(name,mode.Visual?ProjectAuthoringMode.Visual:ProjectAuthoringMode.Code,
                options,ChooseStorageAsync,error=>failure=error);
            if(failure==null) return true;
            string root=workspace.ShellProfile.ProjectsStoragePath;
            if(!string.IsNullOrWhiteSpace(root) && Path.Exists(Path.Combine(root,name)))
            {
                retryName=true;
                prompt.Error=failure.Message;
                return true;
            }
            setup.Error=failure.Message;
            return false;
        }
    }

    private async Task<string> PageAsync(CreationForm sheet,int width,int height,int minWidth,int minHeight,string opener,
        BrowserHost? parent=null,Func<Task<bool>>? submit=null)
    {
        var owner=parent ?? Host;
        double scale=owner.Panel.View.Projection.Scale;
        if(MinimumDialog && sheet is not TemplateSheet) (width,height)=(minWidth,minHeight);
        int limit=MinimumDialog ? 520 : interactive ? DialogArea.AvailableHeight(owner.Handle,scale) : 900;
        if(sheet is TemplateSheet or SetupSheet) height=Math.Min(height,Math.Max(minHeight,limit));
        using var child=owner.OpenModal(sheet,new((int)(width*scale),(int)(height*scale),96*scale),minWidth,minHeight);
        if (sheet is CreationPrompt {Input:not null})
            child.Input(new(WindowAction.Key){Control=true,Shortcut='A'});
        if (!interactive) child.SimulationDpi=96*scale;
        else DialogArea.Place(owner.Handle,child.Handle);
        string? action=null;
        sheet.Send=key=>action??=key;
        child.ShellInput=_=>action!=null;
        await RunModalAsync(child,parent?.Panel.Sheet,opener,async ()=>
        {
            if(sheet is TemplateSheet templates && height!=Math.Min(limit,templates.DesiredHeight))
            {
                height=Math.Max(minHeight,Math.Min(limit,templates.DesiredHeight));
                child.FitHeight((int)(height*scale));
                if(interactive) DialogArea.Place(owner.Handle,child.Handle);
            }
            if(action=="create" && submit!=null)
            {
                child.Enabled=()=>false;
                try { if(await submit()) return true; }
                finally { child.Enabled=()=>ReferenceEquals(Modal,child); }
                action=null;
                child.Panel.Layout();
            }
            if(action?.StartsWith("slot/")==true)
            {
                var info=new CreationPrompt("KNE","KNE ещё на стадии разработки.",null,sheet.Colors){NextFocus="ok"};
                await PageAsync(info,420,100,420,100,action,child);
                action=null;
                child.Panel.Layout();
            }
            return action!=null;
        });
        sheet.Send=_=>{};
        return disposed || workspace.ShellClosed ? "cancel" : action ?? "cancel";
    }
}
#endif
