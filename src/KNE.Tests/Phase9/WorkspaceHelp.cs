// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Diagnostics;
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    internal Action<string>? OpenRepository { get; init; }
    private TutorialsSheet? tutorials;

    private static Lesson[] Lessons(IEnumerable<TutorialTopic> topics)
    {
        static uint Ink(string hex)=>Convert.ToUInt32("ff"+hex[1..],16);
        return topics.Select(t=>new Lesson(t.Title,t.Level,Ink(t.LevelColor),t.AccessibleName,t.EstimatedDuration,
            t.StatusText,t.CanStart,t.Completed,t.Description,
            (t.Sections??[]).Select(g=>(g.Title,Ink(g.Color))).ToArray(),
            t.Labels.Select(p=>(p.Name,new FileTile(p.Format.Title,p.Format.Extension,p.Format.Symbol,Ink(p.Format.Color)))).ToArray())).ToArray();
    }

    private async Task HelpAsync()
    {
        if(workspace.ShellHome)
        {
            var sheet=new HelpSheet(AboutKne.Version,AboutKne.Repository,CreationColors){NextFocus="guide"};
            var choice=await TransferAsync(sheet,528,118,528,118,"general.help",async (key,child)=>
            {
                if(key!="repository") return true;
                try
                {
                    if(OpenRepository!=null) OpenRepository(AboutKne.Repository);
                    else using(Process.Start(new ProcessStartInfo(AboutKne.Repository){UseShellExecute=true})) { }
                }
                catch(System.ComponentModel.Win32Exception error)
                {
                    await NoticeAsync(new("Открытие GitHub",error.Message,NoticeIcon.Error),"repository",child);
                }
                return false;
            });
            if(choice=="tutorials")
            {
                tutorials??=new(Lessons(TutorialCatalog.Code),Lessons(TutorialCatalog.Graph),CreationColors)
                { Send=key=>Dispatch("tutorial",key) };
                tutorials.CurrentColors=CreationColors;
                restoreAfterModal=null;
                tutorials.NextFocus=tutorials.Graph?"graph":"code";
                Host.Panel.PresentForm(tutorials);
                return;
            }
            if(choice!="guide") return;
        }
        await workspace.OpenGuideAsync();
    }

    private async Task TutorialActionAsync(string? action)
    {
        if(action=="start" && tutorials?.Selected is {} lesson)
            await NoticeAsync(new(lesson.Title,TutorialCatalog.UnavailableMessage,NoticeIcon.None),"start");
        else if(action is "home" or "cancel")
        {
            Host.Panel.PresentForm(null);
            restoreAfterModal="general.help";
        }
    }
}
#endif
