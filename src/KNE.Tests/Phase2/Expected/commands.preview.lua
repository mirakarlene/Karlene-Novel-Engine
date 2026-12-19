-- Сгенерировано из блок-схемы KNE.
function commands()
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
            elseif __kne_node == "make" then
                if kne_runtime_node then kne_runtime_node("make") end
                if kne_plugin_node then kne_plugin_node("CreateList", "make") end
                kne_editor_node("make")
                create_list("inventory",{1,2})
                __kne_node = "end"
            elseif __kne_node == "math" then
                if kne_runtime_node then kne_runtime_node("math") end
                if kne_plugin_node then kne_plugin_node("Formula", "math") end
                kne_editor_node("math")
                do local __kne_f0 = kne_math_op('mul', kne_math_value(state["score"], "score"), 3); state["score"] = __kne_f0 end
                __kne_node = "make"
            elseif __kne_node == "set" then
                if kne_runtime_node then kne_runtime_node("set") end
                if kne_plugin_node then kne_plugin_node("SetVariable", "set") end
                kne_editor_node("set")
                state["score"] = 2
                kne_editor_pause()
                __kne_node = "math"
            elseif __kne_node == "start" then
                if kne_runtime_node then kne_runtime_node("start") end
                if kne_plugin_node then kne_plugin_node("Start", "start") end
                kne_editor_node("start")
                kne_editor_pause()
                __kne_node = "set"
            else
                error('Неизвестный блок')
            end
        end
    end
    __kne_run("start", nil)
end
