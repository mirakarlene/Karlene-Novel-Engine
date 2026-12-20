// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.Text;

namespace KNE;

public enum LuaBlockShape { Statement, If, Body, Loop, Function, Continue }

public sealed record LuaBlockSpec(string Id, string Category, string Code, LuaBlockShape Shape, string? Symbol)
{
    public bool HasBody => Shape is LuaBlockShape.If or LuaBlockShape.Body or LuaBlockShape.Loop or LuaBlockShape.Function;

    public LuaBlockSettings CreateSettings() => new()
    {
        Operation = Id,
        Code = "\n" + Code + "\n",
        Close = HasBody ? "\nend\n" : "",
        Otherwise = Shape == LuaBlockShape.If ? "\nelse\n" : ""
    };
}

public static class LuaCommands
{
    // Escape bytes that Lua treats specially; JSON escaping is not Lua escaping (e.g. \uXXXX).
    public static string Quote(string value)
    {
        // Most labels and node IDs need only the surrounding quotes. Avoid allocating
        // a builder for every reference in the generated control flow.
        if (!value.AsSpan().ContainsAny(Escapes)) return string.Concat("\"", value, "\"");
        var result = new StringBuilder("\"");
        foreach (char c in value)
        {
            if (c is '\\' or '"') result.Append('\\').Append(c);
            else if (char.IsControl(c))
                result.Append('\\').Append(((int)c).ToString("D3", CultureInfo.InvariantCulture));
            else result.Append(c);
        }

        return result.Append('"').ToString();
    }

    private static readonly System.Buffers.SearchValues<char> Escapes = System.Buffers.SearchValues.Create(
        string.Concat(Enumerable.Range(0, 160).Select(i => (char)i).Where(c => char.IsControl(c) || c is '"' or '\\')));

    public static IReadOnlyDictionary<string, LuaBlockSpec> Blocks { get; } = Build().AsReadOnly();
    public static IReadOnlyDictionary<string, string> Symbols { get; } = Blocks.Values.Where(block => block.Symbol != null)
        .ToDictionary(block => block.Symbol!, block => block.Id, StringComparer.Ordinal).AsReadOnly();

    private static Dictionary<string, LuaBlockSpec> Build()
    {
        var result = new Dictionary<string, LuaBlockSpec>(StringComparer.Ordinal);
        void Add(string category, string id, string code, LuaBlockShape shape = LuaBlockShape.Statement, string? symbol = null) =>
            result.Add(id, new(id, category, code, shape, symbol));

        Add("lua_flow", "sequence", "do", LuaBlockShape.Body);
        Add("lua_flow", "if", "if true then", LuaBlockShape.If);
        Add("lua_flow", "while", "while false do", LuaBlockShape.Loop);
        Add("lua_flow", "for_numeric", "for i = 1, 3 do", LuaBlockShape.Loop);
        Add("lua_flow", "for_in", "for k, v in pairs({}) do", LuaBlockShape.Loop);
        Add("lua_flow", "break", "break");
        Add("lua_flow", "continue", "", LuaBlockShape.Continue);
        Add("lua_flow", "return", "return");
        Add("lua_flow", "call", "print('Lua')");
        Add("lua_flow", "pcall", "local ok, result = pcall(print, 'Lua')", symbol: "pcall");
        Add("lua_flow", "xpcall", "local ok, result = xpcall(print, debug.traceback, 'Lua')", symbol: "xpcall");
        Add("lua_flow", "krl_sync", "call_scene('chapter')", symbol: "call_scene");
        Add("lua_flow", "krl_async", "local task = kne_async({function() call_scene('chapter') end})");
        Add("lua_raw", "raw", "-- Lua 5.4");
        Add("lua_variables", "local", "local value = 0");
        Add("lua_variables", "assign", "value = 0");
        Add("lua_variables", "multi", "a, b = b, a");
        Add("lua_variables", "global", "local value = _ENV['global_name']");
        Add("lua_variables", "index", "local value = items['key']");
        Add("lua_tables", "table", "local items = { key = 'value' }");
        Add("lua_tables", "array", "local items = { 'a', 'b' }");
        Add("lua_tables", "insert", "table.insert(items, 'value')", symbol: "table.insert");
        Add("lua_tables", "remove", "local removed = table.remove(items, 1)", symbol: "table.remove");
        Add("lua_tables", "table_length", "local count = #items");
        Add("lua_tables", "pairs", "for k, v in pairs(items) do", LuaBlockShape.Loop);
        Add("lua_tables", "ipairs", "for i, v in ipairs(items) do", LuaBlockShape.Loop);
        Add("lua_tables", "setmetatable", "setmetatable(items, {})", symbol: "setmetatable");
        Add("lua_tables", "getmetatable", "local meta = getmetatable(items)", symbol: "getmetatable");
        Add("lua_functions", "function", "function example(value)", LuaBlockShape.Function);
        Add("lua_functions", "anonymous", "local callback = function(value)", LuaBlockShape.Function);
        Add("lua_functions", "co_create", "local thread = coroutine.create(callback)", symbol: "coroutine.create");
        Add("lua_functions", "co_yield", "coroutine.yield(value)", symbol: "coroutine.yield");
        Add("lua_functions", "co_resume", "local ok, result = coroutine.resume(thread, value)", symbol: "coroutine.resume");
        Add("lua_functions", "require", "local module = require('module')", symbol: "require");
        Add("lua_functions", "varargs", "local arguments = table.pack(...)");
        Add("lua_operators", "math", "local value = a + b");
        Add("lua_operators", "logical", "local value = a and not b");
        Add("lua_operators", "comparison", "local equal = a == b");
        Add("lua_operators", "concat", "local value = a .. b");
        Add("lua_operators", "length", "local count = #text");
        Add("lua_operators", "negative", "local value = -a");
        Add("lua_operators", "bitwise", "local value = a & b");
        Add("lua_types", "number", "local value = 42");
        Add("lua_types", "string", "local value = 'текст'");
        Add("lua_types", "boolean", "local value = true");
        Add("lua_types", "nil", "local value = nil");
        Add("lua_types", "table_ref", "local alias = items");
        Add("lua_types", "function_ref", "local alias = print");
        Add("lua_meta", "set_meta", "getmetatable(items).__tostring = callback");
        Add("lua_meta", "get_meta", "local method = getmetatable(items).__tostring");
        Add("lua_meta", "get_env", "local environment = _ENV");
        Add("lua_meta", "set_env", "local _ENV = environment");
        Add("lua_meta", "get_info", "local info = debug.getinfo(1)", symbol: "debug.getinfo");
        Add("lua_libraries", "print", "print('Lua')", symbol: "print");
        Add("lua_libraries", "type", "local result = type(value)", symbol: "type");
        Add("lua_libraries", "tostring", "local result = tostring(value)", symbol: "tostring");
        Add("lua_libraries", "tonumber", "local result = tonumber('42')", symbol: "tonumber");
        Add("lua_libraries", "select", "local result = select('#', ...)", symbol: "select");
        Add("lua_libraries", "table.unpack", "local result = table.unpack(items)", symbol: "table.unpack");
        Add("lua_libraries", "rawget", "local result = rawget(items, 'key')", symbol: "rawget");
        Add("lua_libraries", "rawset", "rawset(items, 'key', value)", symbol: "rawset");
        Add("lua_libraries", "error", "error('Lua error')", symbol: "error");
        Add("lua_libraries", "assert", "assert(true)", symbol: "assert");
        Add("lua_libraries", "math.random", "local result = math.random(1, 10)", symbol: "math.random");
        Add("lua_libraries", "math.floor", "local result = math.floor(3.5)", symbol: "math.floor");
        Add("lua_libraries", "math.ceil", "local result = math.ceil(3.5)", symbol: "math.ceil");
        Add("lua_libraries", "math.abs", "local result = math.abs(-3)", symbol: "math.abs");
        Add("lua_libraries", "math.sin", "local result = math.sin(0)", symbol: "math.sin");
        Add("lua_libraries", "math.cos", "local result = math.cos(0)", symbol: "math.cos");
        Add("lua_libraries", "math.tan", "local result = math.tan(0)", symbol: "math.tan");
        Add("lua_libraries", "math.log", "local result = math.log(10)", symbol: "math.log");
        Add("lua_libraries", "math.sqrt", "local result = math.sqrt(9)", symbol: "math.sqrt");
        Add("lua_libraries", "math.min", "local result = math.min(1, 2)", symbol: "math.min");
        Add("lua_libraries", "math.max", "local result = math.max(1, 2)", symbol: "math.max");
        Add("lua_libraries", "math.exp", "local result = math.exp(1)", symbol: "math.exp");
        Add("lua_libraries", "math.fmod", "local result = math.fmod(5, 2)", symbol: "math.fmod");
        Add("lua_libraries", "math.modf", "local result = math.modf(5.2)", symbol: "math.modf");
        Add("lua_libraries", "math.atan", "local result = math.atan(1)", symbol: "math.atan");
        Add("lua_libraries", "math.deg", "local result = math.deg(math.pi)", symbol: "math.deg");
        Add("lua_libraries", "math.rad", "local result = math.rad(180)", symbol: "math.rad");
        Add("lua_libraries", "math.tointeger", "local result = math.tointeger(3)", symbol: "math.tointeger");
        Add("lua_libraries", "math.type", "local result = math.type(3)", symbol: "math.type");
        Add("lua_libraries", "math.ult", "local result = math.ult(1, 2)", symbol: "math.ult");
        Add("lua_libraries", "string.find", "local result = string.find('Lua', 'ua')", symbol: "string.find");
        Add("lua_libraries", "string.gsub", "local result = string.gsub('Lua', 'ua', 'UA')", symbol: "string.gsub");
        Add("lua_libraries", "string.format", "local result = string.format('%s', 'Lua')", symbol: "string.format");
        Add("lua_libraries", "string.sub", "local result = string.sub('Lua', 1, 2)", symbol: "string.sub");
        Add("lua_libraries", "string.rep", "local result = string.rep('Lua', 2)", symbol: "string.rep");
        Add("lua_libraries", "string.byte", "local result = string.byte('A')", symbol: "string.byte");
        Add("lua_libraries", "string.char", "local result = string.char(65)", symbol: "string.char");
        Add("lua_libraries", "string.match", "local result = string.match('Lua', '%a+')", symbol: "string.match");
        Add("lua_libraries", "string.gmatch", "local result = string.gmatch('Lua', '%a+')", symbol: "string.gmatch");
        Add("lua_libraries", "io.open", "local result = io.open('text.txt', 'r')", symbol: "io.open");
        Add("lua_libraries", "io.read", "local result = io.read('*l')", symbol: "io.read");
        Add("lua_libraries", "io.write", "io.write('Lua')", symbol: "io.write");
        Add("lua_libraries", "io.close", "io.close(file)", symbol: "io.close");
        Add("lua_libraries", "io.lines", "local result = io.lines('text.txt')", symbol: "io.lines");
        Add("lua_libraries", "os.time", "local result = os.time()", symbol: "os.time");
        Add("lua_libraries", "os.date", "local result = os.date('%Y-%m-%d')", symbol: "os.date");
        Add("lua_libraries", "os.clock", "local result = os.clock()", symbol: "os.clock");
        Add("lua_libraries", "os.execute", "local result = os.execute()", symbol: "os.execute");
        Add("lua_libraries", "os.getenv", "local result = os.getenv('LANG')", symbol: "os.getenv");
        Add("lua_libraries", "utf8.len", "local result = utf8.len('Lua')", symbol: "utf8.len");
        Add("lua_libraries", "utf8.codes", "local result = utf8.codes('Lua')", symbol: "utf8.codes");
        Add("lua_libraries", "utf8.char", "local result = utf8.char(65)", symbol: "utf8.char");
        Add("lua_libraries", "collectgarbage", "local result = collectgarbage('count')", symbol: "collectgarbage");
        Add("lua_libraries", "math.huge", "local value = math.huge", symbol: "math.huge");
        Add("lua_libraries", "math.pi", "local value = math.pi", symbol: "math.pi");
        Add("lua_libraries", "math.maxinteger", "local value = math.maxinteger", symbol: "math.maxinteger");
        Add("lua_libraries", "math.mininteger", "local value = math.mininteger", symbol: "math.mininteger");
        Add("lua_libraries", "utf8.charpattern", "local value = utf8.charpattern", symbol: "utf8.charpattern");
        Add("lua_meta", "__add", "getmetatable(items).__add = handler");
        Add("lua_meta", "__sub", "getmetatable(items).__sub = handler");
        Add("lua_meta", "__mul", "getmetatable(items).__mul = handler");
        Add("lua_meta", "__div", "getmetatable(items).__div = handler");
        Add("lua_meta", "__mod", "getmetatable(items).__mod = handler");
        Add("lua_meta", "__pow", "getmetatable(items).__pow = handler");
        Add("lua_meta", "__unm", "getmetatable(items).__unm = handler");
        Add("lua_meta", "__idiv", "getmetatable(items).__idiv = handler");
        Add("lua_meta", "__band", "getmetatable(items).__band = handler");
        Add("lua_meta", "__bor", "getmetatable(items).__bor = handler");
        Add("lua_meta", "__bxor", "getmetatable(items).__bxor = handler");
        Add("lua_meta", "__bnot", "getmetatable(items).__bnot = handler");
        Add("lua_meta", "__shl", "getmetatable(items).__shl = handler");
        Add("lua_meta", "__shr", "getmetatable(items).__shr = handler");
        Add("lua_meta", "__eq", "getmetatable(items).__eq = handler");
        Add("lua_meta", "__lt", "getmetatable(items).__lt = handler");
        Add("lua_meta", "__le", "getmetatable(items).__le = handler");
        Add("lua_meta", "__call", "getmetatable(items).__call = handler");
        Add("lua_meta", "__gc", "getmetatable(items).__gc = handler");
        Add("lua_meta", "__close", "getmetatable(items).__close = handler");
        Add("lua_meta", "__tostring", "getmetatable(items).__tostring = handler");
        Add("lua_meta", "__len", "getmetatable(items).__len = handler");
        Add("lua_meta", "__index", "getmetatable(items).__index = handler");
        Add("lua_meta", "__newindex", "getmetatable(items).__newindex = handler");
        Add("lua_meta", "__concat", "getmetatable(items).__concat = handler");
        Add("lua_meta", "__pairs", "getmetatable(items).__pairs = handler");
        Add("lua_meta", "__metatable", "getmetatable(items).__metatable = handler");
        Add("lua_meta", "__mode", "getmetatable(items).__mode = 'kv'");
        Add("lua_meta", "__name", "getmetatable(items).__name = 'Items'");
        return result;
    }
}
