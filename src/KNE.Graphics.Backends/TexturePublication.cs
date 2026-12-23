// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace KNE.Graphics.Backends;

// Owned by one window. The caller pumps events while Ready runs and commits
// only on the rendering thread. Closing the window need not wait for a codec.
internal sealed class TexturePublication(ISceneOutput output, ImageLoader loader) : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private Pending? current;
    private bool closed;

    private void Check()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("Publication thread");
        ObjectDisposedException.ThrowIf(closed, this);
    }

    internal Pending Begin(IEnumerable<ImageSource> sources, CancellationToken token = default)
    {
        Check();
        var snapshot = sources.ToArray();
        token.ThrowIfCancellationRequested();
        if (snapshot.Length > DeviceResources.MaxTextures)
            throw new ResourceLimit("texture descriptors", snapshot.Length, DeviceResources.MaxTextures);
        if (snapshot.Select(s => s.Request.Key).Distinct().Count() != snapshot.Length)
            throw new InvalidDataException("Duplicate texture keys");
        current?.Dispose();
        return current = new(this, snapshot, token);
    }

    public void Dispose()
    {
        if (closed) return;
        Check();
        closed = true;
        current?.Dispose();
        current = null;
    }

    internal sealed class Pending : IDisposable
    {
        private readonly TexturePublication parent;
        private readonly CancellationTokenSource stop;
        private readonly TextureRequest[] requests;
        private readonly ImageSource[] missing;
        private readonly Task<ImageLoader.Lease>[] loads;
        private int disposed;
        internal Task Ready { get; }

        internal Pending(TexturePublication parent, ImageSource[] snapshot, CancellationToken token)
        {
            this.parent = parent;
            requests = snapshot.Select(s => s.Request).ToArray();
            missing = snapshot.Where(s => !parent.Output.Resources.Contains(s.Identity)).ToArray();
            stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            loads = missing.Select(s => parent.Loader.LoadAsync(s, stop.Token)).ToArray();
            Ready = Task.WhenAll(loads);
        }

        internal void Commit()
        {
            parent.Check();
            ObjectDisposedException.ThrowIf(disposed != 0 || parent.current != this, this);
            if (!Ready.IsCompleted) throw new InvalidOperationException("Decode still pending");
            try
            {
                Ready.GetAwaiter().GetResult();
                stop.Token.ThrowIfCancellationRequested();
                var cache = parent.Output.Resources;
                if (cache.Matches(requests)) return;
                var decoded = new Dictionary<Asset, Pixels>();
                for (int i = 0; i < loads.Length; i++)
                    decoded.Add(missing[i].Request.Key, loads[i].Result.Value);
                // Pressure or a resize may have evicted idle hits while a
                // decode was pending. Reject that batch before recording GPU work.
                if (requests.Any(r => !decoded.ContainsKey(r.Key) && !cache.Contains(ImageSource.IdentityOf(r))))
                    throw new InvalidOperationException("Evicted during load, retry snapshot");
                parent.Output.Replace(requests, decoded, stop.Token);
            }
            catch (ResourceLimit)
            {
                parent.Loader.CancelPrefetch();
                parent.Output.Resources.Trim(0);
                throw;
            }
            finally { Dispose(); }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            stop.Cancel();
            // Always release successful siblings of a failed or cancelled load.
            if (Ready.IsCompleted) Release();
            else _ = Ready.ContinueWith(_ => Release(), TaskScheduler.Default);
        }

        private void Release()
        {
            _ = Ready.Exception;
            foreach (var task in loads) if (task.IsCompletedSuccessfully) task.Result.Dispose();
            stop.Dispose();
        }
    }

    private ISceneOutput Output => output;
    private ImageLoader Loader => loader;
}
