// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text;
using System.Text.Json;
using KNE.Plugins.Sdk;
using NLua;

namespace KNE;

/// <summary>A private interpreter per module. Only data passes through guarded callbacks.</summary>
internal sealed class LuaExtension(string code, AdmittedExtension entry) : IExtensionStartup
{
    private readonly Lua vm = new();
    private LuaFunction? startBudget, endBudget;
    private IExtensionContext? context;
    private CancellationToken cancellation;
    private IExtensionContext Current => context ?? throw new InvalidOperationException("Вызов плагина завершён.");

    public void Initialize(IExtensionContext turn, CancellationToken token)
    {
        vm.State.Encoding = Encoding.UTF8;
        var bindings = new LuaBindings(vm);
        foreach (var name in new[] { nameof(Subscribe), nameof(ReadText), nameof(HttpGet), nameof(Cancelled),
                     nameof(GetState), nameof(SetState) })
            bindings.Register(this, name, "host_" + name, guarded: true);

        // Only the bootstrap can access load/debug. No fallback to _G, no
        // package loaders, protected calls, bytecode, CLR objects or coroutines.
        vm.DoString("""
            local hook, cancelled, raise = debug.sethook, host_Cancelled, error
            function begin_turn()
                local left = 200
                hook(function()
                    left = left - 1
                    if left <= 0 or cancelled() then raise("Лимит инструкций или отмена SDK v2", 0) end
                end, "", 10000)
            end
            function end_turn() hook() end
            local env = {
                assert=assert, error=error, ipairs=ipairs, next=next, pairs=pairs, select=select,
                tonumber=tonumber, tostring=tostring, type=type, math=math, string=string,
                table=table, utf8=utf8, kne_on=host_Subscribe, kne_read_text=host_ReadText,
                kne_http_get=host_HttpGet, kne_get_state=host_GetState,
                kne_set_state=function(json)
                    assert(type(json) == "string", "kne_set_state ожидает строку JSON")
                    host_SetState(json)
                end
            }
            -- Bind only once, after the module has defined its functions.
            -- Modules with no contributions for this role may be init-only.
            local callback
            function initialize(source, path, role, id, needsCallback)
                env.kne_role, env.kne_id = role, id
                assert(load(source, "@" .. path, "t", env))()
                if needsCallback then
                    assert(type(env.kne_invoke) == "function", "Не найдена функция kne_invoke")
                    callback = env.kne_invoke
                end
            end
            function invoke(id, action, payload)
                return callback(id, action, payload)
            end
            """, "KNE SDK v2");
        startBudget = vm.GetFunction("begin_turn");
        endBudget = vm.GetFunction("end_turn");
        Run(turn, token, "initialize", code, entry.Source, turn.Role.ToString(), turn.ExtensionId,
            !entry.Contributions.IsEmpty);
    }

    private object[] Run(IExtensionContext turn, CancellationToken token, string function, params object[] args)
    {
        token.ThrowIfCancellationRequested();
        using var entry = vm.GetFunction(function);
        context = turn;
        cancellation = token;
        try
        {
            startBudget!.Call();
            return entry.Call(args);
        }
        finally
        {
            context = null;
            cancellation = default;
            endBudget!.Call();
        }
    }

    public ValueTask<JsonElement> InvokeAsync(ExtensionEvent message, CancellationToken cancellationToken)
    {
        var values = Run(message.Context!, cancellationToken, "invoke",
            message.ContributionId, message.Action, message.Payload.GetRawText());
        if (values is not [string json] || Encoding.UTF8.GetByteCount(json) > 256 * 1024)
            throw new InvalidDataException("Расширение должно вернуть одну строку JSON до 256 КиБ.");
        using var document = JsonDocument.Parse(json);
        return ValueTask.FromResult(document.RootElement.Clone());
    }

    public bool Cancelled() => cancellation.IsCancellationRequested;
    public string GetState() => Current.State.GetRawText();
    public void SetState(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > ExtensionSnapshot.MaximumBytes)
            throw new InvalidDataException("Состояние расширения превышает 256 КиБ.");
        using var document = JsonDocument.Parse(json);
        Current.State = document.RootElement;
    }
    public void Subscribe(string contributionId, string name) => Current.Subscribe(contributionId, name);
    public string ReadText(string relativePath) => Current.ReadText(relativePath);
    public string HttpGet(string url) => Current.HttpGet(url);

    public void Dispose()
    {
        endBudget?.Dispose();
        startBudget?.Dispose();
        vm.Dispose();
    }
}
