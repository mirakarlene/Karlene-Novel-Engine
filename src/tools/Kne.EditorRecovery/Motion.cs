// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Text.Json;
using KNE;
using KNE.Graphics.Sdl;
using KNE.Editor.Sdl;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Output;
using Lidara.UI.Core;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    private readonly record struct Tick(long Input,long Ready,long Submitted,long Allocated,long Updates,long Pause,int Collections);

    // Drive the editor's SDL event handler directly. Input time is the QPC of
    // this call, not the timestamp of a hardware mouse event. ETW is external.
    private static void Motion(OutputMode api,string root,string fixtures,int width,int seconds,bool visible)
    {
        Check(width is 1100 or 1500 && seconds is >=1 and <=90,"Motion parameters");
        SetThreadDpiAwarenessContext(-4);
        var folder=Path.Combine(root,"project");
        string source=Path.Combine(fixtures,"D");
        foreach(string file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories))
        {
            string target=Path.Combine(folder,Path.GetRelativePath(source,file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file,target);
        }
        var settings=new UserSettings();
        var queue=new System.Collections.Concurrent.ConcurrentQueue<Action>();
        int w=width*3/2,h=width==1100 ? 1050 : 1425;
        var begin=Stopwatch.GetTimestamp();
        using var display=new SceneDisplay { MatchDesktopWhite=true,VSync=settings.Graphics.VSync };
        using var host=new EditorSurface<Workspace,Artwork>(display,api,m=>new(m,queue.Enqueue),queue.Enqueue,
            new(w,h,144),title:"KNE · D · "+api);
        if (!visible) host.SimulationDpi=144;
        var app=host.Binding;
        var panel=host.Panel;
        host.ShellInput=app.Input;
        app.Start(host,display,folder,settings,"");
        void Pump()
        {
            host.Pump();
            while(queue.TryDequeue(out var callback)) callback();
            Check(!host.Closed && !app.Done,"Closed");
        }
        bool trace=Environment.GetEnvironmentVariable("KNE_PROBE_EDITOR_DWM")=="1";
        int phase=trace && int.TryParse(Environment.GetEnvironmentVariable("KNE_PROBE_EDITOR_PHASE"),out int value)?value:-1;
        Check(phase==-1 || (api==OutputMode.OpenGL && phase is >=0 and <100),"Invalid phase");
        MotionDeadline? clock=phase<0?null:new(phase);
        bool precise=clock!=null && Environment.GetEnvironmentVariable("KNE_PROBE_EDITOR_TIMER")=="1";
        using var timerSignal=precise ? new MotionTimer() : null;
        long draw=0,deadline=0;
        void Present()
        {
            var limit=Stopwatch.GetTimestamp()+Stopwatch.Frequency*3;
            do
            {
                // The limiter can skip Draw multiple times. Only retain the
                // start of the final attempt that submitted a frame.
                if(trace) draw=Stopwatch.GetTimestamp();
                host.Draw();
                Check(Stopwatch.GetTimestamp()<limit,"No submission");
            }while(host.Repaint);
        }
        Pump();
        Present();
        long opened=Stopwatch.GetTimestamp();
        panel.Command!("document",@"game\scenes\main.knegraph");
        Pump();
        Present();
        var graph=(GraphSession)panel.Graph!;
        var canvas=graph.Canvas;
        Check(canvas.Index.Blocks.Length==203,"Expected D");
        long loaded=Stopwatch.GetTimestamp();
        if(visible)
        {
            Check(GetDpiForWindow(host.Handle)==144,"Expected 150% display");
            host.Visible(true);
            PositionClient(host.Handle,w,h);
            SetForegroundWindow(host.Handle);
            var timer=Stopwatch.StartNew();
            while(GetForegroundWindow()!=host.Handle && timer.ElapsedMilliseconds<5000){Pump();Thread.Sleep(10);}
            Check(GetForegroundWindow()==host.Handle,"Missing focus");
        }
        Pump();
        var area=panel.CanvasArea;
        double scale=panel.View.Projection.Scale;
        double x=(area.X+area.Width*.55)*scale,y=(area.Y+area.Height*.7)*scale;
        host.Input(new(WindowAction.Press,X:x,Y:y){RightButton=true});
        Check(graph.Gestures.Captured,"No pan");
        var initial=canvas.View.Camera;
        var data=new Tick[seconds*500+1000];
        var samples=trace ? new (long Draw,MotionClock Clock,long Read,long Deadline)[data.Length] : null;
        int i=0;
        Tick Step(int frame)
        {
            Pump();
            if(visible) Check(GetForegroundWindow()==host.Handle,"Lost focus");
            double delta=frame%120;
            if(delta>60)delta=120-delta;
            double offset=delta*5;
            long old=canvas.Frame.Revision;
            long bytes=GC.GetAllocatedBytesForCurrentThread();
            int gen0=GC.CollectionCount(0);
            long pause=GC.GetTotalPauseDuration().Ticks;
            long input=Stopwatch.GetTimestamp();
            host.Input(new(WindowAction.Move,X:x-offset*scale,Y:y){RightButton=true});
            long ready=Stopwatch.GetTimestamp();
            Check(Math.Abs(canvas.View.Camera.X-(initial.X-offset))<.01,"Pan mismatch");
            int rate=host.FrameRate;
            if(clock!=null)
            {
                deadline=clock.Next;
                // The probe replaces only this frame's wait. Keep the same
                // SDL surface, swap interval and scene submission.
                if(timerSignal!=null) timerSignal.WaitUntil(deadline);
                else while(Stopwatch.GetTimestamp()<deadline) Thread.Sleep(1);
                host.FrameRate=0;
            }
            Present();
            long submitted=Stopwatch.GetTimestamp();
            if(samples!=null)
            {
                var sample=MotionClock.Read();
                samples[i]=(draw,sample,Stopwatch.GetTimestamp(),deadline);
                if(clock!=null)
                {
                    host.FrameRate=rate;
                    clock.Advance(sample,draw,rate);
                }
            }
            return new(input,ready,submitted,GC.GetAllocatedBytesForCurrentThread()-bytes,
                canvas.Frame.Revision-old,GC.GetTotalPauseDuration().Ticks-pause,GC.CollectionCount(0)-gen0);
        }
        for(int j=0;j<60;j++)Step(j);
        using var process=Process.GetCurrentProcess();
        object Sample()
        {
            process.Refresh();
            return new {process.WorkingSet64,process.PrivateMemorySize64,process.HandleCount,
                dedicated=GpuMemory.Read("Dedicated").GetValueOrDefault(process.Id,-1),
                shared=GpuMemory.Read("Shared").GetValueOrDefault(process.Id,-1)};
        }
        var warm=Sample();
        long frequency=Stopwatch.Frequency;
        long start=Stopwatch.GetTimestamp();
        while(Stopwatch.GetTimestamp()-start<seconds*frequency)
        {
            data[i]=Step(i+60);
            i++;
        }
        var end=Sample();
        host.Input(new(WindowAction.Release,X:x,Y:y){RightButton=true});
        Check(!graph.Gestures.Captured && !graph.CanUndo,"Gesture changed history");
        File.WriteAllText(Path.Combine(root,"summary.json"),JsonSerializer.Serialize(new{api=api.ToString(),width,visible,phase,precise,
            process.Id,frequency,host.FrameRate,settings.Graphics.VSync,begin,opened,loaded,start,count=i,warm,end}));
        if(samples!=null)
        {
            using var timing=new StreamWriter(Path.Combine(root,"dwm.csv"));
            timing.WriteLine("submitted,draw,period,blank,refresh,compose,frame,read,deadline");
            for(int j=0;j<i;j++)
            {
                var (at,c,read,target)=samples[j];
                timing.WriteLine(FormattableString.Invariant($"{data[j].Submitted},{at},{c.Period},{c.Blank},{c.Refresh},{c.Compose},{c.Frame},{read},{target}"));
            }
        }
        using var writer=new StreamWriter(Path.Combine(root,"frames.csv"));
        writer.WriteLine("input,ready,submitted,allocated,updates,pauseTicks,collections");
        foreach(var row in data.AsSpan(0,i))
            writer.WriteLine(FormattableString.Invariant($"{row.Input},{row.Ready},{row.Submitted},{row.Allocated},{row.Updates},{row.Pause},{row.Collections}"));
        Console.WriteLine($"{api} D {width} {i} frames");
    }
}
