// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace KNE.Graphics.Backends;

internal readonly record struct TargetSpec(uint Width, uint Height, uint Format, uint Usage, int Samples = 1);
internal readonly record struct ResourceStats(long Textures, long Targets, long Idle, long PeakTextures,
    long PeakTargets, int Owners, int Uploads, long UploadedBytes, int TargetCreates, int TargetHits, int Evictions);

// One cache per device generation. All entries are used on the owner thread.
// Idle entries share one LRU even when the hard allocation limits differ.
internal sealed class DeviceResources : IDisposable
{
    internal sealed class Entry<T>(T value, long bytes, Action release) : IDisposable
    {
        internal readonly T Value = value;
        internal readonly long Bytes = bytes;
        private Action? dispose = release;
        public void Dispose() => Interlocked.Exchange(ref dispose, null)?.Invoke();
    }

    private sealed class Item(object key, IDisposable resource, long bytes, bool target)
    {
        internal readonly object Key = key;
        internal readonly IDisposable Resource = resource;
        internal readonly long Bytes = bytes;
        internal readonly bool Target = target;
        internal LinkedListNode<Item>? Idle;
    }

    // Headless resource accounting must not initialize a graphics binding.
    private TransitionPictures? pictures;
    internal TransitionPictures Pictures => pictures ??= new();
    internal void BeginFrame(DrawingFrame frame)
    {
        if (frame.Transition == null) ClearPictures();
        // Drop the previous plan even when this publication no longer
        // uses filters. The pool can keep its unpinned storage.
        if (sourceFrame is { } old && (frame.Transition != null ||
            old.Id.Session != frame.Id.Session || old.Id.Surface != frame.Id.Surface ||
            old.Id.Publication != frame.Id.Publication)) ForgetSource();
    }

    internal void ClearPictures(long? surface = null)
    {
        if (pictures != null && (surface == null || surface == pictures.Owner)) pictures.Clear();
    }
    private readonly MemoryLimits limits;
    private readonly Dictionary<TextureRequest, Item> textures = [];
    private readonly List<Item> targets = [];
    private readonly LinkedList<Item> idle = [];
    // A cached source stays evictable. Borrowing its surface for any other
    // pass invalidates the contents even when the dimensions are identical.
    private Item? sourceItem;
    private DrawingFrame? sourceFrame;
    internal int SourceHits { get; private set; }
    private Dictionary<Asset, TextureRequest> binding = [];
    private long textureBytes, targetBytes, optional, peakTextures, peakTargets, uploadBytes;
    private int uploads, creates, hits, evictions;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private bool closed;
    internal const int MaxTextures = 1024;

    internal static TextureRequest[] Describe(IReadOnlyDictionary<Asset, Pixels> pixels) =>
        pixels.Select(p => p.Value.Source is { } source
            ? source with { Key = p.Key, ContentRevision = source.Key.Revision }
            : new TextureRequest(p.Key, (int)p.Value.Width, (int)p.Value.Height, default)).ToArray();
    internal ResourceStats Stats => new(textureBytes, targetBytes, optional, peakTextures, peakTargets,
        textures.Count + targets.Count - idle.Count, uploads, uploadBytes, creates, hits, evictions);

    internal DeviceResources(MemoryLimits? settings)
    {
        limits = settings ?? new();
        limits.Validate();
    }

    private void Check()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("GPU owner thread");
    }

    internal bool Matches(TextureRequest[] requests)
    {
        Check();
        return requests.Length > 0 && binding.Count == requests.Length &&
            requests.All(r => binding.TryGetValue(r.Key, out var bound) && bound == ImageSource.IdentityOf(r));
    }

    internal bool Contains(TextureRequest identity)
    {
        Check();
        return textures.ContainsKey(identity);
    }

    // Reject a frame from another snapshot before touching acquire or the GL framebuffer.
    internal void Validate(FramePlan frame)
    {
        foreach (var request in frame.Textures)
            if (!binding.TryGetValue(request.Key, out var bound) || bound != ImageSource.IdentityOf(request))
                throw new InvalidDataException("Stale or missing texture: " + request.Key.Id);
    }

    private void MakeRoom(long bytes, bool target)
    {
        long allowed = target ? limits.Targets : limits.Textures;
        while (true)
        {
            long used = target ? targetBytes : textureBytes;
            if (bytes > 0 && bytes <= allowed - used && (target || textures.Count < MaxTextures)) return;
            var victim = idle.FirstOrDefault(x => x.Target == target);
            if (victim == null)
            {
                if (!target && textures.Count >= MaxTextures)
                    throw new ResourceLimit("texture descriptors", textures.Count + 1, MaxTextures);
                throw new ResourceLimit(target ? "targets" : "textures", checked(used + bytes), allowed);
            }
            Remove(victim);
        }
    }

    // Only the oldest idle texture may donate its allocation. A miss must
    // not bypass cheaper LRU entries, touch a target, or evict a later hit
    // in the same replacement (all hits have already been pinned).
    internal bool TryRecycleTexture<T>(long bytes, Predicate<T> detach)
    {
        Check();
        if (bytes <= limits.Optional - optional ||
            idle.First?.Value is not { Target: false } victim || victim.Bytes != bytes ||
            victim.Resource is not Entry<T> entry || !detach(entry.Value)) return false;
        // The donor has relinquished memory ownership. Destroy its view and
        // image synchronously before the caller binds the replacement.
        Remove(victim);
        return true;
    }

    // Vulkan knows the aligned allocation only after querying the image.
    internal void CheckAllocation(long bytes, bool target) => MakeRoom(bytes, target);

    private void Pin(Item item)
    {
        if (item == sourceItem) ForgetSource();
        if (item.Idle == null) return;
        idle.Remove(item.Idle);
        item.Idle = null;
        optional -= item.Bytes;
    }

    private void ForgetSource()
    {
        sourceItem = null;
        sourceFrame = null;
    }

    private void Return(Item item)
    {
        item.Idle = idle.AddLast(item);
        optional += item.Bytes;
    }

    private void Remove(Item item)
    {
        Pin(item);
        if (item.Target) { targets.Remove(item); targetBytes -= item.Bytes; }
        else { textures.Remove((TextureRequest)item.Key); textureBytes -= item.Bytes; }
        item.Resource.Dispose();
        evictions++;
    }

    internal void Trim(long? budget = null)
    {
        Check();
        long threshold = budget ?? limits.Optional;
        ArgumentOutOfRangeException.ThrowIfNegative(threshold);
        while (optional > threshold && idle.First != null) Remove(idle.First.Value);
    }

    // Only the owner calls this after retiring previous submissions. Active
    // textures remain pinned until the entire replacement succeeds. Pin all
    // cache hits first so a miss cannot evict a later hit in this same batch.
    internal Dictionary<Asset,T> Replace<T>(IReadOnlyList<TextureRequest> requests,
        IReadOnlyDictionary<Asset, Pixels> decoded, Func<Pixels, Entry<T>> upload, CancellationToken token)
    {
        Check();
        token.ThrowIfCancellationRequested();
        if (requests.Count == 0) throw new InvalidDataException("Missing fallback texture");
        if (requests.Count > MaxTextures) throw new ResourceLimit("texture descriptors", requests.Count, MaxTextures);
        var next = requests.ToDictionary(r => r.Key, ImageSource.IdentityOf);
        var first = requests[0].Key;
        if (next.Keys.Any(k => k.Project != first.Project || k.Revision != first.Revision))
            throw new InvalidDataException("Mixed resource snapshots");
        var acquired = new List<Item>();
        var fresh = new List<Item>();
        var result = new Dictionary<Asset,T>();
        try
        {
            foreach (var id in next.Values)
                if (textures.TryGetValue(id, out var found) && found.Idle != null)
                {
                    Pin(found);
                    acquired.Add(found);
                }
            foreach (var (asset, id) in next)
            {
                if (!textures.TryGetValue(id, out var item))
                {
                    token.ThrowIfCancellationRequested();
                    var p = decoded[asset];
                    if (p.Source is { } source && source != id) throw new InvalidDataException("Stale decode");
                    var (w, h) = ImageSource.Dimensions(id);
                    if (p.Width != w || p.Height != h || p.Rgba.Length != checked(w * h * 4))
                        throw new InvalidDataException("Invalid RGBA dimensions");
                    MakeRoom(p.Rgba.Length, false);
                    var resource = upload(p);
                    item = new(id, resource, resource.Bytes, false);
                    fresh.Add(item);
                    textures.Add(id, item);
                    textureBytes += resource.Bytes;
                    peakTextures = Math.Max(peakTextures, textureBytes);
                    uploads++;
                    uploadBytes += p.Rgba.Length;
                }
                result.Add(asset, ((Entry<T>)item.Resource).Value);
            }
            token.ThrowIfCancellationRequested();
        }
        catch
        {
            foreach (var item in fresh) Remove(item);
            foreach (var item in acquired) Return(item);
            Trim();
            throw;
        }

        foreach (var old in binding.Values.Except(next.Values)) Return(textures[old]);
        binding = next;
        ForgetSource();
        Trim();
        return result;
    }

    internal T Rent<T>(TargetSpec key, Func<Entry<T>> create)
    {
        Check();
        var found = idle.FirstOrDefault(i => i.Target && i.Key.Equals(key));
        if (found != null)
        {
            Pin(found);
            hits++;
            return ((Entry<T>)found.Resource).Value;
        }
        MakeRoom(checked((long)key.Width * key.Height * 4 * key.Samples), true);
        var resource = create();
        targets.Add(new(key, resource, resource.Bytes, true));
        targetBytes += resource.Bytes;
        peakTargets = Math.Max(peakTargets, targetBytes);
        creates++;
        return resource.Value;
    }

    // Ganesh owns synchronization and retains references until queued
    // draws finish. A scratch surface may be reused on this same context
    // after its last snapshot is released. Native targets stay pinned.
    internal Entry<SKSurface> Scratch(GRContext context, SKImageInfo info)
        => Scratch(context, info, null, out _);

    internal Entry<SKSurface> Scratch(GRContext context, SKImageInfo info, DrawingFrame? frame, out bool cached)
    {
        long bytes = checked(4L * info.Width * info.Height);
        var key = new TargetSpec((uint)info.Width,(uint)info.Height,(uint)info.ColorType,uint.MaxValue);
        // Time belongs to the filter. All time-dependent input (including
        // text reveal, animation and scrolling) is already in the commands.
        cached = frame != null && sourceItem?.Idle != null && sourceItem.Key.Equals(key) &&
            sourceFrame is {} previous && previous.Id.Session == frame.Id.Session &&
            previous.Id.Surface == frame.Id.Surface && previous.Id.Publication == frame.Id.Publication &&
            previous.Projection == frame.Projection && previous.Plan.Project == frame.Plan.Project &&
            previous.Plan.Revision == frame.Plan.Revision &&
            (previous.Plan == frame.Plan || previous.Commands.AsSpan().SequenceEqual(frame.Commands.AsSpan()));
        if (cached)
        {
            var item = sourceItem!;
            var reuse = ((Entry<SKSurface>)item.Resource).Value;
            Pin(item);
            // This lease reads the existing contents. Preserve the tag
            // cleared by the general-purpose (writable) Pin path.
            sourceItem = item;
            sourceFrame = frame;
            hits++;
            SourceHits++;
            return Lease(item,reuse);
        }
        var surface = Rent<SKSurface>(key, () =>
        {
            var value = SKSurface.Create(context,false,info)
                ?? throw new OutputFault("filter",$"GPU surface {info.Width}x{info.Height}");
            return new(value,bytes,value.Dispose);
        });
        foreach (var target in targets)
            if (target.Resource is Entry<SKSurface> slot && ReferenceEquals(slot.Value,surface))
                return Lease(target,surface);
        throw new InvalidOperationException("Missing scratch target");

        Entry<SKSurface> Lease(Item item,SKSurface value) => new(value,bytes,() => { Return(item); Trim(); });
    }

    internal void RememberSource(DrawingFrame frame, SKSurface surface)
    {
        // Publish only after the input has been completely drawn.
        foreach (var item in targets)
            if (item.Resource is Entry<SKSurface> entry && entry.Value == surface)
            {
                sourceItem = item;
                sourceFrame = frame;
                return;
            }
    }

    internal void ReleaseScratch()
    {
        ClearPictures();
        foreach (var item in targets.Where(t => t.Resource is Entry<SKSurface>).ToArray()) Remove(item);
    }

    // Only after device completion AND detachment of Skia and framebuffers.
    internal void RetireTargets()
    {
        ClearPictures();
        Check();
        foreach (var target in targets)
            if (target.Idle == null) Return(target);
        Trim();
    }

    public void Dispose()
    {
        if (closed) return;
        Check();
        ForgetSource();
        ClearPictures();
        foreach (var item in targets.Concat(textures.Values).ToArray()) Remove(item);
        binding.Clear();
        closed = true;
    }
}
