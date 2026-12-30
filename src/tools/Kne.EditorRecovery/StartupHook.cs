// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.Loader;

// Only the isolated R12 probe opts in. No hook or forced GC ships in KNE.
// The callback receives the actual mounted object, not just an assembly name:
// after Unload(), AssemblyLoadContext.All alone can already look empty.
internal static class StartupHook
{
    private static readonly List<WeakReference[]> batches=[];
    private static int detached, disposed;
    private static bool badOrder;

    public static void Initialize()
    {
        if(Environment.GetEnvironmentVariable("KNE_R12_PROBE") is not {Length:>0} root) return;
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS",null);
        Environment.SetEnvironmentVariable("KNE_R12_PROBE",null);
        AppContext.SetData("KNE.R12", (Action<string,object>)Observe);
        new Thread(()=>MonitorCycles(root)){IsBackground=true}.Start();
    }

    private static void Observe(string step,object target)
    {
        lock(batches)
        {
            if(step=="attach")
            {
                var type=target.GetType();
                var assembly=type.Assembly;
                var context=AssemblyLoadContext.GetLoadContext(assembly)!;
                if(!context.IsCollectible) throw new InvalidOperationException("Non-collectible R12 component");
                batches.Add([new(context),new(assembly),new(type),new(target)]);
            }
            if(step=="detach") detached++;
            if(step=="dispose" && ++disposed!=detached) badOrder=true;
        }
    }

    private static void MonitorCycles(string root)
    {
        string output=Path.Combine(root,"sdk2.tsv");
        File.WriteAllText(output,"cycle\tcontexts\tassemblies\ttypes\tcomponents\tdetached\tdisposed\n");
        for(int cycle=1;cycle<=10;cycle++)
        {
            // UI Automation signals only after the clean project has rendered.
            while(!File.Exists(Path.Combine(root,"measure-"+cycle))) Thread.Sleep(30);
            int[] alive=[];
            for(int i=0;i<10;i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                lock(batches)
                    alive=Enumerable.Range(0,4).Select(k=>batches.Count(row=>row[k].IsAlive)).ToArray();
                if(alive.All(n=>n==0)) break;
                Thread.Sleep(40);
            }
            lock(batches)
            {
                File.AppendAllText(output,$"{cycle}\t{string.Join("\t",alive)}\t{detached}\t{disposed}\n");
                bool valid=!badOrder && batches.Count==cycle && detached==cycle && disposed==cycle && alive.All(n=>n==0);
                // Publish only the completed verdict to the polling UI driver.
                string verdict=Path.Combine(root,"measured-"+cycle);
                File.WriteAllText(verdict+".tmp",valid?"ok":"failed");
                File.Move(verdict+".tmp",verdict);
            }
        }
    }
}
