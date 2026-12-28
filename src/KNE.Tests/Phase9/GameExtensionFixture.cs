// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using KNE.Tests.Compatibility;

namespace KNE.Tests.Phase9;

// Derive a separate inventory from the immutable A input. The original E
// exercises v1 and its manifest must never be discovered by this profile.
internal static class GameExtensionFixture
{
    internal static void Prepare(CompatibilityProject copy)
    {
        Directory.CreateDirectory(Path.Combine(copy.Root,"plugins"));
        void Put(string name,string text) => File.WriteAllText(Path.Combine(copy.Root,name),text.Replace("\r\n","\n"));
        Put("engine/game.json","""
            {"main_menu":true,"auto_save":false,"rollback_depth":4,"debug_enabled":false}
            """);
        Put("game/scenes/main.krl","""
            function main()
                set_text_speed(0)
                state.port = kne_execute_plugin_block("count","{}")
                kne_show_extension("profile")
                d(nil, state.order .. ":" .. state.port)
                kne_show_extension("card")
                state.route = kne_choice([[{"prompt":"Продолжить?","options":[{"text":"Дальше"},{"text":"Позже"}],"timer":{"seconds":4,"default_option":2,"timer_display":"bar"}}]])
                d(nil, "route=" .. state.route)
                restart_game()
            end
            """);
        Put("plugins/logic.kneplugin.json","""
            {"apiVersion":2,"id":"logic","source":"plugins/logic.lua","roles":["Editor","Worker"],"permissions":["Blocks"],"loadOnDemand":true,"contributions":[{"id":"count","kind":"Block"}]}
            """);
        Put("plugins/logic.lua","""
            function kne_invoke(id,action,payload)
                if id ~= "count" or action ~= "execute" then error("unexpected call") end
                kne_set_state('{"port":1}')
                return "1"
            end
            """);
        Put("plugins/form.kneplugin.json","""
            {"apiVersion":2,"id":"form","source":"plugins/form.lua","roles":["Player"],"permissions":["UserInterface"],"loadOnDemand":true,"contributions":[{"id":"profile","title":"Профиль игрока","kind":"GameScreen","view":"Declarative"}]}
            """);
        Put("plugins/form.lua","""
            function kne_invoke(id,action,payload)
                if action == "invoke" then
                    kne_set_state(payload)
                    return "{}"
                end
                local caption = kne_get_state()=="null" and "Введите имя" or "Имя сохранено"
                local rows = '[{"id":"status","kind":"Text","text":"' .. caption .. '"},{"id":"name","kind":"Input","text":""},{"id":"save","kind":"Action","text":"Сохранить"}'
                for i=1,12 do rows=rows .. ',{"id":"tip' .. i .. '","kind":"Text","text":"Подсказка ' .. i .. '"}' end
                return rows .. ',{"id":"last","kind":"Action","text":"Подтвердить изменение имени игрока"}]'
            end
            """);
        Put("plugins/card.kneplugin.json","""
            {"apiVersion":2,"id":"card","source":"plugins/Card.cs","roles":["Player"],"permissions":["ExecuteCode","UserInterface"],"lidaraCoreVersion":"0.5.0.0","contributions":[{"id":"card","title":"Карточка","kind":"GameScreen","view":"Lidara"}]}
            """);
        Put("plugins/Card.cs","""
            using System;
            using System.Text.Json;
            using System.Threading;
            using System.Threading.Tasks;
            using KNE.Plugins.Sdk;
            using KNE.Plugins.Sdk.Lidara;
            using Lidara.UI.Core;
            public sealed class CardProvider : ILidaraViewProvider
            {
                private bool disposed;
                public UiElement CreateView(ExtensionEvent e)
                {
                    e.Context!.State=JsonElement.Parse("true");
                    return UiElement.Create<Card,CardProvider>("custom-card",this);
                }
                public ValueTask<JsonElement> InvokeAsync(ExtensionEvent e,CancellationToken token) => throw new NotSupportedException();
                public void Dispose() => disposed=true;
                public sealed class Card : UiComponent<CardProvider>
                {
                    private CardProvider? owner;
                    protected override void OnParametersChanged() => owner=Parameters;
                    protected override UiVisual Describe() => new(new(Padding:36),
                        Semantics:new("text","Карточка игрока"),Fill:0xff302940,
                        Text:new("Карточка игрока · Esc для возврата",28,0xffffffff));
                    protected override void OnDetached()
                    {
                        if (owner!.disposed) throw new InvalidOperationException("Late detach");
                        owner=null;
                    }
                }
            }
            """);
    }
}
