// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Graphics.Abstractions;

public enum OutputMode { Auto, Vulkan, OpenGL }
public enum OutputLoss { Outdated, Surface, Device }
public sealed class OutputFault(string stage, string message, OutputLoss loss = OutputLoss.Device,
    Exception? cause = null) : Exception(message, cause)
{
    public string Stage { get; } = stage;
    public OutputLoss Loss { get; } = loss;
}

// Borrowed window services. Native tokens cross only this bootstrap boundary,
// never a frame, resource id or gameplay snapshot.
public interface IExplicitWindow
{
    nint Extensions(out uint count);
    ulong CreateSurface(nint instance);
    void DestroySurface(nint instance, ulong surface);
}

public interface IContextWindow
{
    nint CreateContext();
    void DestroyContext(nint context);
    bool Bind(nint context);
    nint Resolve(string name);
    (int R, int G, int B, int A, int Samples, bool DoubleBuffered) Format();
    int SetInterval(int interval);
    void Swap();
}
