// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // At 120 px/s a bar moves two physical pixels per 60 Hz tick.
    // Time determines the position even if a late submission skips a tick.
    internal static int Track(string[] args)
    {
        if (args is not ["track","vk" or "gl",var shaders,var folder,var observer])
            throw new ArgumentException("track vk|gl shaders output Observe.exe");
        if (Directory.Exists(folder)) throw new IOException("Use a new directory");
        Directory.CreateDirectory(folder);
        using var video = new SdlVideo();
        var (assets,_,_) = LoadScene();
        using var typography = new SceneTypography(folder);
        var api = args[1]=="vk" ? OutputMode.Vulkan : OutputMode.OpenGL;
        using var window = new RecoveryWindow(api,new(default,new(),api,new(),new(),false),
            typography,shaders,assets,1280,720,diagnostic:false,controls:false);
        window.Verify(default);
        var issued = new List<(long At,int X)>(610);
        void Paint(long elapsed,int x)
        {
            Rect full = new(0,0,1280,720);
            var plan = FramePlan.Compose([
                new(full,full,new Rectangle(0xff000000)),
                new(new(x,320,24,80),full,new Rectangle(0xffffffff))
            ],ResourceTable.Empty);
            window.Present(new(new(1,1,1,issued.Count+1),new(0,0,1,1),TimeSpan.FromTicks(elapsed),plan)
                { Width=1280,Height=720 });
            issued.Add((elapsed,x));
        }
        Paint(0,20);
        using var watcher = StartObserver(window.Handle,observer,folder,track:true);
        var clock = new CompositorClock();
        long origin;
        try
        {
            long until = Now()+7_500_000;
            while (Now()<until) { Pump(); Thread.Sleep(10); }
            origin = Now();
            long previous = -1;
            while (Now()-origin<100_000_000)
            {
                Pump();
                long at = Now()-origin;
                long tick = at*60/10_000_000;
                if (tick>=600) break;
                if (tick!=previous) Paint(at,(int)(32+tick*2));
                previous = tick;
                long deadline = origin+((tick+1)*10_000_000+59)/60;
                long wait = clock.Align(deadline,Now())-Now();
                if (wait>0) SdlVideo.Delay(wait);
            }
            Thread.Sleep(400);
            File.WriteAllText(Path.Combine(folder,"observer.stop"),"");
            if (!watcher.WaitForExit(5000) || watcher.ExitCode!=0) throw new IOException("Track WGC failed");
        }
        finally { if (!watcher.HasExited) { watcher.Kill(); watcher.WaitForExit(); } }

        var seen = File.ReadLines(Path.Combine(folder,"display.csv")).Skip(1).Select(line=>
        {
            var fields = line.Split(',');
            return (At:long.Parse(fields[0])-origin,X:int.Parse(fields[1]),Width:int.Parse(fields[2]));
        }).ToArray();
        int offset = seen.Last(v=>v.At<0 && v.Width==24).X-20;
        var observed = seen.Where(v=>v.At>=0).ToArray();
        var expected = issued.ToDictionary(t=>t.X,t=>t.At);
        int last=20;
        foreach (var sample in observed)
        {
            int x = sample.X-offset;
            CheckProbe(sample.Width==24 && x>=last && expected.TryGetValue(x,out long sent) && sent<=sample.At,
                $"unexpected position {sample} offset {offset} last {last}");
            last=x;
        }
        CheckProbe(last==issued[^1].X && last>1180 && observed.Min(t=>t.X-offset)<80,"incomplete track");
        File.WriteAllLines(Path.Combine(folder,"positions.csv"),
            issued.Select(t=>$"predicted,{t.At},{t.X}").Concat(observed.Select(t=>$"observed,{t.At},{t.X-offset}"))
                .Prepend("kind,at100ns,x"));
        Console.WriteLine($"samples={clock.Samples} period={clock.Period}");
        Console.WriteLine($"issued={issued.Count-1} observed={observed.Length} distinct={observed.Select(t=>t.X).Distinct().Count()}");
        return 0;
    }
}
