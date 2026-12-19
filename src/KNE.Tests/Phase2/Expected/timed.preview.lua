-- Сгенерировано из блок-схемы KNE.
function timed()
    local __kne_run
    __kne_run = function(__kne_node, __kne_stop)
        while __kne_node and __kne_node ~= __kne_stop do
            if __kne_node == "ask" then
                if kne_runtime_node then kne_runtime_node("ask") end
                if kne_plugin_node then kne_plugin_node("TimedChoice", "ask") end
                kne_editor_node("ask")
                local answer = kne_choice("{\013\010  \"prompt\": \"\\u0412\\u043E\\u043F\\u0440\\u043E\\u0441 \\u0022\\u0434\\u0430\\u0022?\\n{b}\\u2026{/b}\",\013\010  \"options\": [\013\010    {\013\010      \"text\": \"\",\013\010      \"lock\": null\013\010    },\013\010    {\013\010      \"text\": \"\\u041E\\u0442\\u0432\\u0435\\u0442\",\013\010      \"lock\": {\013\010        \"variable\": \"locked\",\013\010        \"operator\": 0,\013\010        \"value\": \"true\",\013\010        \"value_type\": \"boolean\",\013\010        \"compare_variable\": \"\",\013\010        \"effect\": \"dim\",\013\010        \"show_hint\": false,\013\010        \"hint\": \"\",\013\010        \"hint_placement\": \"side\"\013\010      }\013\010    }\013\010  ],\013\010  \"timer\": {\013\010    \"seconds\": 10,\013\010    \"default_option\": 1,\013\010    \"timer_display\": \"bar\"\013\010  }\013\010}")
                __kne_node = ({"empty", "line"})[answer]
            elseif __kne_node == "empty" then
                if kne_runtime_node then kne_runtime_node("empty") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "empty") end
                kne_editor_node("empty")
                d(nil, "Пустой")
                __kne_node = "end"
            elseif __kne_node == "end" then
                if kne_runtime_node then kne_runtime_node("end") end
                if kne_plugin_node then kne_plugin_node("End", "end") end
                kne_editor_node("end")
                clear_shaders(false); kne_end("menu", "")
                kne_editor_pause()
                __kne_node = nil
            elseif __kne_node == "line" then
                if kne_runtime_node then kne_runtime_node("line") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line") end
                kne_editor_node("line")
                d(nil, "Путь C:\\test")
                __kne_node = "end"
            elseif __kne_node == "start" then
                if kne_runtime_node then kne_runtime_node("start") end
                if kne_plugin_node then kne_plugin_node("Start", "start") end
                kne_editor_node("start")
                kne_editor_pause()
                __kne_node = "ask"
            else
                error('Неизвестный блок')
            end
        end
    end
    __kne_run("start", nil)
end
