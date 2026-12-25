// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.OpenGL;

namespace KNE.Graphics.OpenGL;

// Context lifetime is independent of the framebuffer size. SDL supplies the
// native operations, while this object owns the context and dispatch table.
internal sealed unsafe class GlDevice : IDisposable
{
    private readonly IContextWindow window;
    private readonly nint context;
    private readonly OutputDiagnostics? plan;
    private readonly int owner = Environment.CurrentManagedThreadId;
    internal GL Api { get; }
    internal string Adapter { get; }
    private bool disposed;

    internal GlDevice(IContextWindow window, OutputDiagnostics? plan)
    {
        this.window = window;
        this.plan = plan;
        plan?.Step("context");
        context = window.CreateContext();
        plan?.Log.Add("context");
        try
        {
            if (!Bind()) throw new OutputFault("make current", "GL context");
            Api = GL.GetApi(window.Resolve);
            Adapter = Api.GetStringS(StringName.Renderer);
            if (plan != null) plan.Adapter = Adapter;
            KNE.Graphics.Backends.OutputLog.Write?.Invoke($"GL {Adapter} version={Api.GetStringS(StringName.Version)}");
        }
        catch { Dispose(); throw; }
    }

    internal bool Bind()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (owner != Environment.CurrentManagedThreadId) throw new InvalidOperationException("GL owner thread");
        return window.Bind(context);
    }

    public void Dispose()
    {
        if (disposed) return;
        if (owner != Environment.CurrentManagedThreadId) throw new InvalidOperationException("GL owner thread");
        disposed = true;
        Api?.Dispose();
        window.DestroyContext(context);
        plan?.Log.Remove("context");
    }
}
