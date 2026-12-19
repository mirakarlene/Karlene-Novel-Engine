-- Сгенерировано из блок-схемы KNE.
function legacy()
    local __kne_run
    __kne_run = function(__kne_node, __kne_stop)
        while __kne_node and __kne_node ~= __kne_stop do
            if __kne_node == "check" then
                if kne_runtime_node then kne_runtime_node("check") end
                if kne_plugin_node then kne_plugin_node("Branching", "check") end
                kne_editor_node("check")
                if state["door"] == 1 then __kne_node = "out" else __kne_node = "end" end
            elseif __kne_node == "end" then
                if kne_runtime_node then kne_runtime_node("end") end
                if kne_plugin_node then kne_plugin_node("End", "end") end
                kne_editor_node("end")
                clear_shaders(false)
                kne_editor_pause()
                __kne_node = nil
            elseif __kne_node == "note" then
                if kne_runtime_node then kne_runtime_node("note") end
                if kne_plugin_node then kne_plugin_node("Comment", "note") end
                kne_editor_node("note")
                kne_editor_pause()
                __kne_node = nil
            elseif __kne_node == "out" then
                if kne_runtime_node then kne_runtime_node("out") end
                if kne_plugin_node then kne_plugin_node("ConsoleWrite", "out") end
                kne_editor_node("out")
                console_write("ok")
                __kne_node = "end"
            elseif __kne_node == "start" then
                if kne_runtime_node then kne_runtime_node("start") end
                if kne_plugin_node then kne_plugin_node("Start", "start") end
                kne_editor_node("start")
                kne_editor_pause()
                __kne_node = "check"
            else
                error('Неизвестный блок')
            end
        end
    end
    __kne_run("start", nil)
end
