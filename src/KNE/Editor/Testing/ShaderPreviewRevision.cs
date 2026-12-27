// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

// All state changes run on the owning UI thread. A preview owns one
// revision stream, independent of other previews of the same document.
internal sealed class ShaderPreviewRevision(CancellationToken lifetime)
{
    internal int Current { get; private set; }
    internal void Invalidate() => Current++;
    internal bool Accepts(int version) => !lifetime.IsCancellationRequested && version==Current;

    internal async Task RunAsync<T>(Func<CancellationToken,Task<T>> compile,Action<T> publish,Action<Exception> fail)
    {
        if (lifetime.IsCancellationRequested) return;
        int version=++Current;
        T result;
        try { result=await compile(lifetime); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Accepts(version)) fail(error);
            return;
        }
        // Only a current CPU result may request textures or a GPU program.
        if (Accepts(version)) publish(result);
    }

    internal static string? Node(Exception error) => error.Data["KNE.Shader.NodeId"] as string;
}
