// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;

namespace KNE;

// StoryHistory serializes turns through this adapter. The host owns the session
// gate and decodes presentation-specific actions, including plugin input.
public sealed class LuaStoryExecutor(
    LuaExecutionBudget budget,
    Action start,
    Func<string> signature,
    Func<StoryAction, StoryExecutionMode, PluginInput?, bool> turn,
    Func<string, JsonElement, SystemReplayEntry> system,
    Action detachPlugins) : IStoryExecutor, IDisposable
{
    public LuaMachine? Machine { get; private set; }
    public string FrameSignature => signature();
    public bool TimedOut => budget.ShouldStop();
    public void Start() => start();
    public SystemReplayEntry CallSystem(string operation, JsonElement arguments) => system(operation, arguments);

    public bool Execute(StoryAction action, StoryExecutionMode mode, PluginInput? liveInput)
    {
        if (mode == StoryExecutionMode.Replay) Machine!.InstallHook();
        return turn(action, mode, liveInput);
    }

    public void Replace(LuaMachine next)
    {
        if (Machine == next) return;
        try { Close(); }
        catch { next.Dispose(); throw; }
        Machine = next;
    }

    private void Close()
    {
        if (Machine is not { } current) return;
        // A plugin can still own Lua functions. Disconnect it while those
        // handles are valid, including on replay and failed initialization.
        try { detachPlugins(); }
        finally
        {
            Machine = null;
            current.Dispose();
        }
    }

    public void Dispose() => Close();
}
