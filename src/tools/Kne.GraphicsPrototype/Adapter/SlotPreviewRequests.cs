// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


namespace Kne.GraphicsPrototype.Adapter;

// Decode on the loader, publish on the window thread. A replacement can
// invalidate a request after decoding finishes but before GPU upload.
public sealed class SlotPreviewRequests<T> : IDisposable where T : class
{
    private readonly Dictionary<string,Task<T?>> requests = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? lifetime = new();

    public Task<T?> Start(string slot,Func<CancellationToken,Task<T?>> read)
    {
        ObjectDisposedException.ThrowIf(lifetime == null,this);
        var token = lifetime.Token;
        async Task<T?> Decode()
        {
            try { return await read(token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            { return null; }
        }
        // Each read gets a unique identity, even for cached tasks or a
        // synchronously completed decoder.
        var request = Task.Run(Decode);
        requests[slot] = request;
        return request;
    }

    public T? Take(string slot,Task<T?> completed)
    {
        if (!completed.IsCompletedSuccessfully || requests.GetValueOrDefault(slot) != completed) return null;
        requests.Remove(slot);
        return completed.Result;
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(lifetime == null,this);
        Dispose();
        lifetime = new();
    }

    public void Dispose()
    {
        requests.Clear();
        var source = lifetime;
        lifetime = null;
        source?.Cancel();
        source?.Dispose();
    }
}
