// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using KNE.Graphics.Sdl;
using System.Runtime.InteropServices;
using Host = KNE.Editor.Sdl.EditorSurface<KNE.Workspace,KNE.Artwork>;

namespace KNE;

internal sealed partial class Workspace
{
    private readonly EditorSessionClock work=new();
    private readonly EditorNotificationQueue notifications=new();
    private readonly CancellationTokenSource lifetime=new();
    private readonly WindowsEditorNotifications delivery;
    private TimeSpan lastTick;
    private TimeSpan nextDelivery;

    private void StartupScene()
    {
        var project=Current();
        var name="scene_"+Guid.NewGuid().ToString("N")[..12];
        bool visual=project.Configuration.AuthoringMode==ProjectAuthoringMode.Visual;
        string relative="game/scenes/"+name+(visual?".knegraph":".krl");
        string path=PathSafety.ResolveRelative(Root,relative);
        string source="function "+name+"()\nend\n";
        if (visual)
        {
            var graph=new GraphDocument { FunctionName=name,Nodes=[
                new(){ Id="start",Kind=ScriptNodeKind.Start,X=40,Y=60,Next="end" },
                new(){ Id="end",Kind=ScriptNodeKind.End,X=620,Y=60 }] };
            source=graph.Serialize();
        }
        PathSafety.RejectLinks(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        new ProjectFiles(project).Create(path,source);
        RefreshFiles(path);
        Open(relative);
    }

    [DllImport("user32")]
    private static extern bool IsIconic(nint hWnd);

    private void AdvanceClock()
    {
        var now=clock.Elapsed;
        var settings=preferences.Editor;
        if (now-lastTick<TimeSpan.FromMilliseconds(200)) return;
        bool reminder=work.Advance(now-lastTick,settings);
        lastTick=now;
        if (reminder && !settings.StrictBreak)
            notifications.Add(new("break",$"Вы работаете уже {settings.BreakMinutes} минут. Для вашего здоровья лучше взять перерыв."));
        string time=settings.ShowWorkTime?$"Время работы: {(int)work.WorkTime.TotalHours:00}:{work.WorkTime.Minutes:00}:{work.WorkTime.Seconds:00}  ":"";
        if (time!=Panel.WorkTime) { Panel.WorkTime=time; Panel.Layout(); }
        if (now<nextDelivery) return;
        nextDelivery=now+TimeSpan.FromSeconds(1);
        foreach (var item in notifications.Drain(settings,IsIconic(window.Handle),Done)) Send(item,settings);
    }

    private void CheckBreak(Host parent)
    {
        AdvanceClock();
        if (!work.IsOnBreak) return;
        var panel=parent.Panel;
        panel.Cancel();
        var pause=new BreakSheet(panel.Sheet?.Colors??Colors,window.Minimize,work.EndBreak)
            {NextFocus="minimize",Countdown=work.Countdown};
        Dialog(pause,470,210,input:e=>e.Action==WindowAction.Close,owner:parent);
    }

    private async void Send(EditorNotification item,EditorPreferences options,SettingsSheet? sheet=null)
    {
        string message;
        try { message=await delivery.ShowAsync(item,options,lifetime.Token).ConfigureAwait(false); }
        catch(OperationCanceledException) { return; }
        catch(Exception ex) { message=ex.Message; }
        if (sheet==null) return;
        post(()=>
        {
            if (Panel.Sheet!=sheet || Done) return;
            sheet.Status=message;
            Panel.Layout();
        });
    }

    private void StopNotifications()
    {
        lifetime.Cancel();
        delivery.Dispose();
        lifetime.Dispose();
    }
}

internal sealed class DuplicateSheet(FormColors colors) : FormSheet
{
    internal override FormColors Colors=>colors;
    internal override string Title=>"Karlene Novel Engine";
    internal override void Invoke(string action) { }
    internal override void Draw(FormSurface s,double width,double height)
    {
        const string first="Ой, кажется KNE уже запущен.";
        const string second="Пожалуйста закройте это окно";
        s.Label("message",new((width-s.Measure(first,16))/2,height/2-24,width/2+180,24),first,16);
        s.Label("close",new((width-s.Measure(second,16))/2,height/2,width/2+180,24),second,16);
    }
}
