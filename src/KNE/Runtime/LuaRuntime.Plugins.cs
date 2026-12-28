// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.IO;
using System.Text;
using NLua;

using static KNE.LuaValues;

namespace KNE;

public sealed partial class LuaRuntime
{
    internal static PluginHost CreateWorkerPlugins(ProjectInfo project, LuaRuntime runtime, Action<string, string> load) =>
        new(project.Path, false, runtime, project.PluginSandboxMode, project.DisabledApplicationPlugins,
            project.Engine.Security, load);

    internal Func<ProjectInfo, LuaRuntime, Action<string, string>, PluginHost> CreatePlugins { get; init; } =
        CreateWorkerPlugins;
    private PluginHost? pluginHost;
    private ExtensionSession? gameExtensions;
    private string? requestedScreen;
    private StartupTrace? initScriptTrace;

    private void InitializePlugins()
    {
        pluginHost = CreatePlugins(project, this, LoadLuaPluginManifest);
#if KNE_LIDARA_HOST
        if (GameExtensionProfile.Matches(project, executionToken))
        {
            GameExtensionProfile.Demand(project,pluginsEnabled,executionToken);
            // The Lua bridge is synchronous on the worker's serialized lane.
            // A v2 session owns separate VMs. Do not bind v1 include_cs here.
            gameExtensions = GameExtensionProfile.OpenAsync(pluginHost,project,executionToken).GetAwaiter().GetResult();
            Register(nameof(ShowExtensionForLua),"kne_show_extension");
            return;
        }
#endif
        lua!["kne_plugins_enabled"] = pluginsEnabled;
        lua!.BindPlugins(new(ReadPluginForLua, ExecuteCSharpPlugin, MarkPluginFailure), project.Engine.Security.Restricted);
        lua!.InstallPlugins();
    }

    /// <summary>Marks a plugin error before the Lua coroutine converts it into script error data.</summary>
    public void MarkPluginFailure() => pluginOperationFailed = true;

    private void DisposePlugins()
    {
        gameExtensions = null;
        requestedScreen = null;
        var previous = pluginHost;
        pluginHost = null;
        previous?.Dispose();
    }

    /// <summary>Reads bounded project-owned plugin source; errors cross the Lua coroutine boundary as data.</summary>
    /// <param name="relative">Project-relative source path.</param>
    /// <param name="kind">lua, cs, or script.</param>
    /// <returns>Source, canonical relative path, error text and optional managed-load status.</returns>
    public string[] ReadPluginForLua(string relative, string kind)
    {
        try
        {
            if (!pluginsEnabled) return ["", "", "Сторонние плагины отключены в этом запуске движка.", ""];
            PluginPrivileges.EnsureUserProcess();
            EngineDiagnostics.Trace("Чтение плагина", relative);
            string requested = PathSafety.ResolveRelative(project.Path, relative);
            string full = kind == "vlua" ? requested : PathSafety.EnsureInside(project.Path, VisualLua.ResolveTwin(requested));
            string extension = Path.GetExtension(full).ToLowerInvariant();
            bool allowed = kind switch { "vlua" => extension == ".vlua", "lua" => ScriptDocument.IsLuaPath(full), "cs" => extension == ".cs", "script" => ScriptDocument.IsLuaPath(full) || extension is ".krl" or ".cs", _ => false };
            if (!allowed) throw new ArgumentException("Поддерживаются .lua, .vlua, .krl и .cs. Расширение должно соответствовать блоку.");
            if (pluginHost?.IsDisabled(full) == true) throw new ArgumentException("Плагин отключён в настройках KNE.");
            string canonical = Path.GetRelativePath(project.Path, full).Replace('\\', '/');
            if (pluginHost?.LoadDeferred(full, () => new PluginContext(this), initScriptTrace) == true) return ["", canonical, "", "loaded"];
            if (PluginSandbox.IsRestricted(project.PluginSandboxMode) && pluginHost?.Manages(full) == true)
                throw new ArgumentException("Этот модуль загружается менеджером плагинов в отдельной песочнице.");
            using var read = initScriptTrace?.Stage("Диск · подключение " + Path.GetFileName(full));
            string source = VisualLua.ReadProjectSource(full);
            return [extension == ".krl" ? LuaSource.Prepare(source) : source, canonical, "", ""];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or DecoderFallbackException)
        { return ["", "", error.Message, ""]; }
        catch (PluginFailureException error)
        { CapturePluginError(error); return ["", "", error.Message, ""]; }
    }

    /// <summary>Compiles and invokes one C# plugin inside the existing serialized game operation.</summary>
    /// <param name="relative">Canonical project-relative C# path.</param>
    /// <param name="source">Source just read by the plugin bridge.</param>
    /// <returns>An empty string on success or a script-safe failure message.</returns>
    public string ExecuteCSharpPlugin(string relative, string source)
    {
        if (!pluginsEnabled) return "Сторонние плагины отключены в этом запуске движка.";
        if (project.Engine.Security.Restricted) return "C#-плагины запрещены ограниченной политикой проекта.";
        if (PluginSandbox.IsRestricted(project.PluginSandboxMode)) return "Для C#-плагинов нужен доверенный режим.";
        EngineDiagnostics.Trace("Выполнение C#-плагина", relative);
        using var context = new PluginContext(this);
        try
        {
            PluginPrivileges.EnsureUserProcess();
            if (pluginHost == null) throw new InvalidOperationException("Плагины ещё не инициализированы.");
            pluginHost.Execute(relative, source, context, initScriptTrace);
            return "";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            pluginOperationFailed = true;
            PluginSourceException? sourceError = null;
            for (Exception? cause = error; cause != null; cause = cause.InnerException)
                if (cause is PluginSourceException found) { sourceError = found; break; }
            RecordScriptError(sourceError?.File ?? relative, sourceError?.Line ?? 0, error.ToString(), error.Message);
            pluginFailureCaptured = true;
            return error.Message;
        }
    }

    private sealed class PluginContext(LuaRuntime owner) : IPluginContext, IDisposable
    {
        public PluginApi Api { get { Guard(); return owner.pluginHost!.Api; } }
        public System.Text.Json.JsonElement GetJson(string name)
        {
            Guard(); ValidateName(name);
            using var state = owner.lua!["state"] as LuaTable ?? throw new InvalidOperationException("state должен быть таблицей.");
            object? value = state[name];
            if (value is LuaTable table) { using (table) return System.Text.Json.JsonSerializer.SerializeToElement(ReadState(table, 0, allowArray: true)); }
            return System.Text.Json.JsonSerializer.SerializeToElement(Scalar(value));
        }
        public void SetJson(string name, System.Text.Json.JsonElement value)
        {
            Guard(); ValidateName(name);
            if (value.GetRawText().Length > 1024 * 1024) throw new ArgumentException("Структура плагина больше 1 МБ.");
            owner.lua!.DoString("state[" + LuaQuote(name) + "]=" + StateLiteral(value), "Plugin state");
        }
        public int InvokeLua(string function, string parametersJson)
        {
            Guard(); if (!LuaSource.IsIdentifier(function)) throw new ArgumentException("Требуется имя Lua-функции.");
            using var callback = owner.lua![function] as LuaFunction ?? throw new InvalidOperationException("Не найдена Lua-функция: " + function);
            return Convert.ToInt32(callback.Call(parametersJson).FirstOrDefault(), CultureInfo.InvariantCulture);
        }
        private readonly int thread = Environment.CurrentManagedThreadId;
        private bool active = true;
        public string ProjectDirectory { get { Guard(); return owner.project.Path; } }
        public CancellationToken CancellationToken { get { Guard(); return owner.executionToken; } }
        public object? Get(string name)
        {
            Guard();
            ValidateName(name);
            using var state = owner.lua!["state"] as LuaTable ?? throw new InvalidOperationException("state должен быть таблицей.");
            object? value = state[name];
            if (value is LuaTable table) { table.Dispose(); throw new ArgumentException("C#-плагинам доступны только скалярные значения state."); }
            if (value is LuaFunction function) { function.Dispose(); throw new ArgumentException("C#-плагинам недоступны Lua-функции."); }
            return Scalar(value);
        }
        public void Set(string name, object? value)
        {
            Guard();
            ValidateName(name);
            value = Scalar(value);
            using var state = owner.lua!["state"] as LuaTable ?? throw new InvalidOperationException("state должен быть таблицей.");
            state[name] = value;
        }
        public void Log(string message)
        {
            Guard();
            ArgumentNullException.ThrowIfNull(message);
            if (message.Length > 10000) throw new ArgumentException("Сообщение плагина длиннее 10000 символов.");
            owner.PrintToUI(message);
        }
        private static void ValidateName(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (name.Length > 256 || name.Any(char.IsControl)) throw new ArgumentException("Недопустимое имя переменной state.");
        }
        private static object? Scalar(object? value)
        {
            if (value is null or bool or string) return value;
            if (value is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal)
            {
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsFinite(number)) return number;
            }
            throw new ArgumentException("Значение плагина: строка, bool, конечное число или null.");
        }
        private void Guard()
        {
            ObjectDisposedException.ThrowIf(!active, this);
            if (Environment.CurrentManagedThreadId != thread) throw new InvalidOperationException("Контекст плагина доступен только в потоке Execute().");
            owner.executionToken.ThrowIfCancellationRequested();
            if (owner.ShouldStop()) throw new TimeoutException("Превышено время выполнения плагина.");
        }
        public void Dispose() => active = false;
    }
}
