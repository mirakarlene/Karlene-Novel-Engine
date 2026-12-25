// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Kne.GraphicsPrototype.WindowProbe;

// One queue per test case. Never change process-wide loader settings.
internal sealed class FaultPlan(CancellationToken token, Queue<string> faults, OutputMode mode, AllocationLog log, CaptureBuffer buffer, bool validation, bool exactSize = false)
    : OutputDiagnostics(mode, log, buffer, validation, exactSize)
{
    private bool Take(string name)
    {
        token.ThrowIfCancellationRequested();
        if (!faults.TryPeek(out var fault) || fault != $"{Mode}/{name}") return false;
        Console.WriteLine($"injected={faults.Dequeue()}");
        return true;
    }

    internal override void OnStep(string name)
    {
        if (Take(name)) throw new OutputFault(name, "injected");
    }

    internal override OutputLoss? Loss(string stage)
    {
        if (stage == "submitted")
            return Take(Mode == OutputMode.Vulkan ? "device-lost" : "context-lost") ? OutputLoss.Device : null;
        if (Take(stage + "-outdated")) return OutputLoss.Outdated;
        if (Take(stage + "-surface")) return OutputLoss.Surface;
        return null;
    }

    internal override bool Refresh(string stage) => Take(stage + "-suboptimal");
}
