-- Сгенерировано из блок-схемы KNE.
function chapter()
    local __kne_run
    __kne_run = function(__kne_node, __kne_stop)
        while __kne_node and __kne_node ~= __kne_stop do
            if __kne_node == "end" then
                if kne_runtime_node then kne_runtime_node("end") end
                if kne_plugin_node then kne_plugin_node("End", "end") end
                kne_editor_node("end")
                clear_shaders(false)
                kne_editor_pause()
                __kne_node = nil
            elseif __kne_node == "line" then
                if kne_runtime_node then kne_runtime_node("line") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line") end
                kne_editor_node("line")
                d(nil, "Граф")
                __kne_node = "end"
            elseif __kne_node == "start" then
                if kne_runtime_node then kne_runtime_node("start") end
                if kne_plugin_node then kne_plugin_node("Start", "start") end
                kne_editor_node("start")
                kne_editor_pause()
                __kne_node = "line"
            else
                error('Неизвестный блок')
            end
        end
    end
    __kne_run("start", nil)
end
