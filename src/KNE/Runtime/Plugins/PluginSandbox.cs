// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text;
using NLua;

namespace KNE;

internal static class PluginSandbox
{
    internal const string Strict = "strict", Limited = "limited", Trusted = "trusted";
    internal static string Normalize(string? mode) => mode is Strict or Trusted ? mode : Limited;
    internal static bool IsRestricted(string? mode) => mode is Strict or Limited;

    internal static PluginPermission LuaRights(string mode, PluginPermission? requested)
    {
        var rights = requested ?? (PluginPermission.Blocks | PluginPermission.UserInterface | PluginPermission.ExecuteCode);
        return mode == Strict ? rights & ~(PluginPermission.FileSystem | PluginPermission.Network) : rights;
    }
}

/// <summary>Owns the private Lua state and capability bindings of one restricted plugin.</summary>
internal sealed class LuaPluginSandbox : IDisposable
{
    private readonly Lua lua = new();
    private readonly LuaFunction startBudget, clearBudget;
    private readonly PluginPermission permissions;
    private readonly string storage;
    private const int MaximumTextBytes = 256 * 1024;

    internal LuaPluginSandbox(PluginApi api, string source, PluginPermission permissions)
    {
        this.permissions = permissions;
        var folder = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(source.ToUpperInvariant())));
        storage = PathSafety.ResolveRelative(api.ProjectDirectory, ".kne/plugin-data/" + folder);
        try
        {
            lua.State.Encoding = Encoding.UTF8;
            var bindings = new LuaBindings(lua);
            new LuaPluginModule(api, bindings, restricted: true, sandbox: this).Install();
            bindings.ApplyPolicy(restricted: true);
            lua.DoString("""
                local hook, raise = debug.sethook, error
                function kne_begin_budget()
                    hook(function() raise("Превышен лимит инструкций плагина", 0) end, "", 2000000)
                end
                function kne_end_budget() hook() end
                debug, coroutine, pcall, xpcall = nil, nil, nil, nil
                """, "KNE plugin sandbox");
            startBudget = lua.GetFunction("kne_begin_budget");
            clearBudget = lua.GetFunction("kne_end_budget");
            lua["kne_begin_budget"] = lua["kne_end_budget"] = null;
        }
        catch
        {
            lua.Dispose();
            throw;
        }
    }

    internal void Load(string code, string path) => Run(() => lua.DoString(code, "@" + path));

    internal object[] Call(string name, params object[] args) => Run(() =>
    {
        using var function = lua.GetFunction(name) ?? throw new InvalidOperationException("Функция плагина не найдена: " + name);
        return function.Call(args);
    });

    private T Run<T>(Func<T> action)
    {
        startBudget.Call();
        try { return action(); }
        finally { clearBudget.Call(); }
    }

    internal void Demand(PluginPermission permission)
    {
        if (!permissions.HasFlag(permission))
            throw new InvalidOperationException("Операция запрещена песочницей или не указана в правах плагина.");
    }

    internal string ReadText(string root, string path)
    {
        Demand(PluginPermission.FileSystem);
        string data = PathSafety.ResolveRelative(storage, path);
        string file = File.Exists(data) ? data : PathSafety.ResolveRelative(root, path);
        if (new FileInfo(file).Length > MaximumTextBytes) throw new InvalidDataException("Текстовый файл больше 256 КБ.");
        return File.ReadAllText(file, new UTF8Encoding(false, true));
    }

    internal void WriteText(string path, string text)
    {
        Demand(PluginPermission.FileSystem);
        if (Encoding.UTF8.GetByteCount(text) > MaximumTextBytes) throw new InvalidDataException("Текстовый файл больше 256 КБ.");
        string file = PathSafety.ResolveRelative(storage, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text, new UTF8Encoding(false, true));
    }

    public void Dispose()
    {
        clearBudget.Dispose();
        startBudget.Dispose();
        lua.Dispose();
    }
}
