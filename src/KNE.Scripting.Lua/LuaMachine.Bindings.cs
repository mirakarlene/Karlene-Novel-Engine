// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using NLua;

namespace KNE;

public sealed record LuaDiagnosticsBindings(
    Action<string, int, string, string> RecordScriptError,
    Action<string, int, int, string, string> RecordScriptContext,
    Action<LuaTable> ReceiveVariables,
    Func<bool> ShouldPublishVariables,
    Func<string, bool> ErrorSnapshotNeeded,
    Func<string> SuspendFlowError,
    Action<string> RestoreFlowError);

public sealed record LuaDebuggerBindings(
    Func<string, int, string, bool> DebugShouldPause,
    Action<string, int, string> DebugWait);

public sealed record LuaPluginsBindings(
    Func<string, string, string[]> ReadPluginForLua,
    Func<string, string, string> ExecuteCSharpPlugin,
    Action MarkPluginFailure);

public sealed record LuaScriptBindings(
    Action<string> PrintToUI,
    Func<bool> ShouldStop,
    Func<string, string[]> SceneCodeForLua,
    Func<string, LuaTable, string> InvokeScriptApi,
    Action<bool> TransitionPending,
    Func<string, string?, string> ValidateEndAction,
    Func<string, string[]> SubsystemCodeForLua,
    Func<string, string> ValidateTriggerForLua,
    Func<string, string, bool> TriggerMatchesForLua,
    Func<string, bool> TriggerOnceForLua,
    Func<string, string[]> ShaderSourceForLua);

public sealed partial class LuaMachine
{
    // Keep the original callback signature (including optional arguments) on
    // both sides of the restricted bridge. No lookup by host type or assembly.
    private void Bind(Delegate callback, string name, bool guarded) =>
        RegisterCallback(callback.Target, callback.Method, name, guarded);

    public void BindScript(LuaDiagnosticsBindings diagnostics, LuaDebuggerBindings debugger,
        LuaScriptBindings script, bool guarded)
    {
        Bind(script.PrintToUI, "print_to_ui", guarded);
        Bind(script.ShouldStop, "kne_should_stop", guarded);
        Bind(script.SceneCodeForLua, "kne_scene_code_result", guarded);
        Bind(diagnostics.RecordScriptError, "kne_record_script_error", guarded);
        Bind(diagnostics.RecordScriptContext, "kne_record_script_context", guarded);
        Bind(script.InvokeScriptApi, "kne_script_api", guarded);
        Bind(diagnostics.ReceiveVariables, "kne_receive_variables", guarded);
        Bind(diagnostics.ShouldPublishVariables, "kne_should_publish_variables", guarded);
        Bind(script.TransitionPending, "kne_transition_pending", guarded);
        Bind(diagnostics.ErrorSnapshotNeeded, "kne_error_snapshot_needed", guarded);
        Bind(script.ValidateEndAction, "kne_validate_end", guarded);
        Bind(diagnostics.SuspendFlowError, "kne_suspend_flow_error", guarded);
        Bind(diagnostics.RestoreFlowError, "kne_restore_flow_error", guarded);
        Bind(script.SubsystemCodeForLua, "kne_subsystem_code_result", guarded);
        Bind(script.ValidateTriggerForLua, "kne_validate_trigger", guarded);
        Bind(script.TriggerMatchesForLua, "kne_trigger_matches", guarded);
        Bind(script.TriggerOnceForLua, "kne_trigger_once", guarded);
        Bind(script.ShaderSourceForLua, "kne_shader_source", guarded);
        Bind(debugger.DebugShouldPause, "kne_debug_should_pause", guarded);
        Bind(debugger.DebugWait, "kne_debug_wait", guarded);
    }

    public void BindPlugins(LuaPluginsBindings plugins, bool guarded)
    {
        Bind(plugins.ReadPluginForLua, "kne_plugin_source", guarded);
        Bind(plugins.ExecuteCSharpPlugin, "kne_plugin_csharp", guarded);
        Bind(plugins.MarkPluginFailure, "kne_mark_plugin_failure", guarded);
    }

    public void BindFiles(Func<string, string> read, Action<string, string> write, bool restricted)
    {
        Bind(read, "kne_read_file", guarded: true);
        Bind(write, "kne_write_file", guarded: true);
        DoString("kne = kne or {}; kne.read_file = kne_read_file; kne.write_file = kne_write_file", "KNE file API");
        ApplyPolicy(restricted);
    }
}
