// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using NLua;

namespace KNE;

/// <summary>Owns one native state. The caller serializes access and joins active calls before disposal.</summary>
public sealed partial class LuaMachine : LuaBindings, IDisposable
{
    private LuaMachine(Lua state) : base(state) { }

    public static LuaMachine Create(Func<string, IDisposable?>? trace = null)
    {
        Lua? state = null;
        try
        {
            using (trace?.Invoke("Создание VM и открытие стандартных библиотек"))
                state = new Lua();
            using (trace?.Invoke("Настройка UTF-8"))
                state.State.Encoding = Encoding.UTF8;
            return new LuaMachine(state);
        }
        catch
        {
            state?.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        var current = Interlocked.Exchange(ref state, null);
        if (current == null) return;
        // Do not call debug.sethook through a project-controlled Lua global at
        // shutdown. Suspended threads cannot resume after closing the state.
        try { current.State.SetHook(null!, (KeraLua.LuaHookMask)0, 0); }
        finally { current.Dispose(); }
    }
}
