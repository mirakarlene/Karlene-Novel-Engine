// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using System.Diagnostics;
using System.IO;

using static KNE.LuaValues;

namespace KNE;

public sealed partial class LuaRuntime
{
    public bool IsReplaying => replaying;
    public IReadOnlyList<string> PluginScreens => gameExtensions != null
        ? requestedScreen is { } id ? [id] : [] : pluginHost?.Api.ActiveScreens ?? [];

    /// <summary>Request a modal for the next yielded story frame. The player resolves its registration.</summary>
    public void ShowExtensionForLua(string id)
    {
        if (gameExtensions == null || string.IsNullOrWhiteSpace(id) || requestedScreen != null)
            throw new InvalidOperationException("Недоступный или повторный экран расширения.");
        requestedScreen = id;
    }
    public Task NotifyPluginInputAsync(PluginInput input, CancellationToken cancellationToken = default) => RunAsync(() =>
    {
        if (!initialized || !pluginsEnabled) return;
        history.Execute("plugin_event_input", input: input);
    }, cancellationToken, "Событие ввода плагина");
    private void PublishPluginInputEvent(PluginInput input) => PublishPluginEvent(input.Kind == "key" ? "on_key_press" : "on_mouse_click", new { input.Kind, input.Key, input.X, input.Y });
    public async Task<bool> InterceptInputAsync(PluginInput input, CancellationToken cancellationToken = default)
    {
        bool handled = false;
        await RunAsync(() =>
        {
            if (!initialized || !pluginsEnabled) return;
            handled = history.Execute("plugin_input", input: input);
        }, cancellationToken, "Ввод плагина").ConfigureAwait(false);
        return handled;
    }
    private void InitializePluginApi(StartupPhases phases)
    {
        if (pluginsEnabled && gameExtensions == null) new LuaPluginModule(pluginHost!.Api, lua!, project.Engine.Security.Restricted).Install();
        Register(nameof(PluginBlockForLua), "kne_plugin_block_bridge");
        Register(nameof(PluginDialogueForLua), "kne_plugin_dialogue");
        Register(nameof(PluginNodeForLua), "kne_plugin_node_bridge");
        lua!.InstallPluginApi();
        if (gameExtensions != null)
        {
            ApplyExecutionPolicy();
            InstallHook();
            Register(nameof(PluginSceneForLua), "kne_plugin_scene");
            return;
        }
        pluginHost!.Api.BindingsChanged = () =>
        {
            lua["kne_sdk_node_hooks"] = pluginHost.Api.HasNodeHooks;
            lua["kne_sdk_dialogue_hooks"] = pluginHost.Api.HasDialogueListeners;
        };
        pluginHost.Api.BindingsChanged();
        ApplyExecutionPolicy(); InstallHook();
        if (pluginsEnabled)
        {
            phases.Begin("Автозагрузка плагинов");
            pluginHost.Load(() => new PluginContext(this), executionToken, project.ApplicationPlugins, deferOptIn: true, trace: phases.Children);
        }
        if (pluginHost!.Api.GameTexture is { } texture) lua.DoString("background(" + LuaQuote(texture) + ")", "KNE plugin texture");
        Register(nameof(PluginSceneForLua), "kne_plugin_scene");
    }
    internal void LoadLuaPluginManifest(string relative, string source) => lua!.DoString(source, "@" + relative);

    public string[] PluginBlockForLua(string id, string json)
    {
        try
        {
            if (!pluginsEnabled) throw new InvalidOperationException("Плагины отключены: " + id);
            if (gameExtensions != null)
            {
                // E-v2 contains exactly one audited block with one output.
                int port = gameExtensions.ExecuteBlockAsync(id, JsonElement.Parse(json), 1, executionToken)
                    .GetAwaiter().GetResult();
                return [port.ToString(System.Globalization.CultureInfo.InvariantCulture), ""];
            }
            using var context = new PluginContext(this);
            int output = pluginHost!.Api.Execute(id, context, json);
            var definition = pluginHost.Api.Blocks.Single(b => b.Id == id);
            if (output < 1 || output > (definition.Outputs?.Length ?? 1))
            {
                if (output == 0 && definition.Outputs is { Length: 0 }) return ["0", ""];
                throw new InvalidOperationException("Блок плагина вернул недопустимый номер выхода: " + output);
            }
            return [output.ToString(System.Globalization.CultureInfo.InvariantCulture), ""];
        }
        catch (Exception error) when (error is not OperationCanceledException) { CapturePluginError(error); return ["0", "Ошибка блока плагина «" + id + "»: " + error.Message]; }
    }
    public string PluginNodeForLua(string kind, string id)
    {
        try
        {
            if (pluginsEnabled && kind is not ("Dialogue" or "AutoDialogue" or "EffectDialogue"))
            {
                using var context = new PluginContext(this); pluginHost!.Api.Hook(new(context, kind, id));
            }
            return "";
        }
        catch (Exception error) when (error is not OperationCanceledException) { CapturePluginError(error); return "Ошибка hook плагина: " + error.Message; }
    }
    public string[] PluginDialogueForLua(string text, string speaker)
    {
        try
        {
            if (!pluginsEnabled) return [text, speaker, ""];
            using var context = new PluginContext(this);
            var execution = new PluginExecution(context, "Dialogue", currentScriptFrame?.BlockId ?? "", text, speaker);
            pluginHost!.Api.Hook(execution);
            if (execution.Text == null || execution.Speaker == null || execution.Text.Length > 16000) throw new ArgumentException("Hook вернул некорректную реплику.");
            PublishPluginEvent("on_text_displayed", new { Text = execution.Text, Speaker = execution.Speaker });
            return [execution.Text, execution.Speaker, ""];
        }
        catch (Exception error) when (error is not OperationCanceledException) { CapturePluginError(error); return ["", "", "Ошибка hook реплики: " + error.Message]; }
    }
    public string PluginSceneForLua(string scene)
    {
        try { PublishPluginEvent("on_scene_start", new { Scene = scene }); return ""; }
        catch (Exception error) when (error is not OperationCanceledException) { return "Ошибка события сцены плагина: " + error.Message; }
    }
    private void PublishPluginEvent(string name, object? data = null)
    {
        if (!pluginsEnabled || pluginHost == null || replaying && name is "on_save" or "on_load") return;
        using var context = new PluginContext(this);
        try
        {
            var payload = JsonSerializer.SerializeToElement(data);
            if (gameExtensions != null)
                gameExtensions.PublishAsync(name,payload,executionToken).GetAwaiter().GetResult();
            else pluginHost.Api.Publish(name,payload,context);
        }
        catch (Exception error) { CapturePluginError(error); throw; }
    }
    private void CapturePluginError(Exception error)
    {
        pluginOperationFailed = true;
        for (Exception? cause = error; cause != null; cause = cause.InnerException)
            foreach (var frame in new StackTrace(cause, true).GetFrames() ?? [])
            {
                string? source = frame.GetFileName();
                if (source == null || frame.GetFileLineNumber() <= 0) continue;
                try
                {
                    bool applicationSource = project.ApplicationPlugins.Contains(source, StringComparer.OrdinalIgnoreCase);
                    if (Path.IsPathRooted(source) && !applicationSource) continue;
                    string full = applicationSource ? source : PathSafety.ResolveRelative(project.Path, source);
                    if (!File.Exists(full)) continue;
                    RecordScriptError(source, frame.GetFileLineNumber(), error.ToString(), error.Message); pluginFailureCaptured = true; return;
                }
                catch (Exception invalid) when (invalid is IOException or ArgumentException or UnauthorizedAccessException) { }
            }
    }
}
