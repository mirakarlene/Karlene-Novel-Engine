// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Collections.Concurrent;
using System.Diagnostics;
using KNE.Editor.Sdl;

namespace KNE;

internal sealed partial class Workspace
{
    // AppearanceSession resumes on the SDL thread after writing the layout.
    // The parent queue is suspended until this modal window has closed.
    private sealed class DesignContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<Action> queue=new();
        public override void Post(SendOrPostCallback d,object? state)=>queue.Enqueue(()=>d(state));
        internal void Drain() { while (queue.TryDequeue(out var callback)) callback(); }
    }

    private void Design()
    {
        RequireClosed(["engine/screens.json"]);
        var project=Current();
        var draft=new AppearanceSession(project,AppearanceDocument.OpenAsync(project).GetAwaiter().GetResult());
        var scale=Panel.View.Projection.Scale;
        var previous=SynchronizationContext.Current;
        var local=new DesignContext();
        window.Enabled=()=>false;
        try
        {
            SynchronizationContext.SetSynchronizationContext(local);
            using var child=new AppearanceWindow(display,window.Api,draft,
                new((int)Math.Round(1280*scale),(int)Math.Round(800*scale),96*scale));
            window.Own(child.Surface);
            var handle=child.Surface.NativeHandle;
            DialogArea.Place(window.Handle,handle);
            using var bridge=new EditorAutomation(handle,child.Form.Root,()=>!child.Closed && !draft.Saving,
                ()=>child.Form.Root.TryPresent(),action=>local.Post(_=>action(),null));
            var clock=Stopwatch.StartNew();
            child.Draw(0);
            child.Surface.Show();
            long last=-1;
            try
            {
                while(!child.Closed)
                {
                    PumpBlockedWorkspace();
                    child.Pump();
                    local.Drain();
                    if (child.Closed) break;
                    if (child.Animating || last!=child.Form.Frame.Revision)
                    {
                        child.Draw(clock.Elapsed.TotalSeconds);
                        last=child.Form.Frame.Revision;
                        bridge.Publish();
                    }
                    Thread.Sleep(8);
                }
            }
            finally
            {
                // A graphics failure must not tear down the form during SaveAsync.
                while(!child.Write.IsCompleted) { local.Drain(); Thread.Sleep(1); }
                child.Write.GetAwaiter().GetResult();
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            window.Enabled=null;
            testing?.EnableInput(true);
        }
        RefreshFiles();
    }
}
