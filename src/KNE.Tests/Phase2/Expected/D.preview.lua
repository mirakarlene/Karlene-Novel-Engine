-- Сгенерировано из блок-схемы KNE.
function main()
    local __kne_run
    __kne_run = function(__kne_node, __kne_stop)
        while __kne_node and __kne_node ~= __kne_stop do
            if __kne_node == "answer" then
                if kne_runtime_node then kne_runtime_node("answer") end
                if kne_plugin_node then kne_plugin_node("Choice", "answer") end
                kne_editor_node("answer")
                local answer = choice("Маршрут?", {"Начало", "Середина"})
                __kne_node = ({"line1", "line101"})[answer]
            elseif __kne_node == "end" then
                if kne_runtime_node then kne_runtime_node("end") end
                if kne_plugin_node then kne_plugin_node("End", "end") end
                kne_editor_node("end")
                clear_shaders(false)
                kne_editor_pause()
                __kne_node = nil
            elseif __kne_node == "line1" then
                if kne_runtime_node then kne_runtime_node("line1") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line1") end
                kne_editor_node("line1")
                d(nil, "Строка 1")
                __kne_node = "line2"
            elseif __kne_node == "line10" then
                if kne_runtime_node then kne_runtime_node("line10") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line10") end
                kne_editor_node("line10")
                d(nil, "Строка 10")
                __kne_node = "line11"
            elseif __kne_node == "line100" then
                if kne_runtime_node then kne_runtime_node("line100") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line100") end
                kne_editor_node("line100")
                d(nil, "Строка 100")
                __kne_node = "line101"
            elseif __kne_node == "line101" then
                if kne_runtime_node then kne_runtime_node("line101") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line101") end
                kne_editor_node("line101")
                d(nil, "Строка 101")
                __kne_node = "line102"
            elseif __kne_node == "line102" then
                if kne_runtime_node then kne_runtime_node("line102") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line102") end
                kne_editor_node("line102")
                d(nil, "Строка 102")
                __kne_node = "line103"
            elseif __kne_node == "line103" then
                if kne_runtime_node then kne_runtime_node("line103") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line103") end
                kne_editor_node("line103")
                d(nil, "Строка 103")
                __kne_node = "line104"
            elseif __kne_node == "line104" then
                if kne_runtime_node then kne_runtime_node("line104") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line104") end
                kne_editor_node("line104")
                d(nil, "Строка 104")
                __kne_node = "line105"
            elseif __kne_node == "line105" then
                if kne_runtime_node then kne_runtime_node("line105") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line105") end
                kne_editor_node("line105")
                d(nil, "Строка 105")
                __kne_node = "line106"
            elseif __kne_node == "line106" then
                if kne_runtime_node then kne_runtime_node("line106") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line106") end
                kne_editor_node("line106")
                d(nil, "Строка 106")
                __kne_node = "line107"
            elseif __kne_node == "line107" then
                if kne_runtime_node then kne_runtime_node("line107") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line107") end
                kne_editor_node("line107")
                d(nil, "Строка 107")
                __kne_node = "line108"
            elseif __kne_node == "line108" then
                if kne_runtime_node then kne_runtime_node("line108") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line108") end
                kne_editor_node("line108")
                d(nil, "Строка 108")
                __kne_node = "line109"
            elseif __kne_node == "line109" then
                if kne_runtime_node then kne_runtime_node("line109") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line109") end
                kne_editor_node("line109")
                d(nil, "Строка 109")
                __kne_node = "line110"
            elseif __kne_node == "line11" then
                if kne_runtime_node then kne_runtime_node("line11") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line11") end
                kne_editor_node("line11")
                d(nil, "Строка 11")
                __kne_node = "line12"
            elseif __kne_node == "line110" then
                if kne_runtime_node then kne_runtime_node("line110") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line110") end
                kne_editor_node("line110")
                d(nil, "Строка 110")
                __kne_node = "line111"
            elseif __kne_node == "line111" then
                if kne_runtime_node then kne_runtime_node("line111") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line111") end
                kne_editor_node("line111")
                d(nil, "Строка 111")
                __kne_node = "line112"
            elseif __kne_node == "line112" then
                if kne_runtime_node then kne_runtime_node("line112") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line112") end
                kne_editor_node("line112")
                d(nil, "Строка 112")
                __kne_node = "line113"
            elseif __kne_node == "line113" then
                if kne_runtime_node then kne_runtime_node("line113") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line113") end
                kne_editor_node("line113")
                d(nil, "Строка 113")
                __kne_node = "line114"
            elseif __kne_node == "line114" then
                if kne_runtime_node then kne_runtime_node("line114") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line114") end
                kne_editor_node("line114")
                d(nil, "Строка 114")
                __kne_node = "line115"
            elseif __kne_node == "line115" then
                if kne_runtime_node then kne_runtime_node("line115") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line115") end
                kne_editor_node("line115")
                d(nil, "Строка 115")
                __kne_node = "line116"
            elseif __kne_node == "line116" then
                if kne_runtime_node then kne_runtime_node("line116") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line116") end
                kne_editor_node("line116")
                d(nil, "Строка 116")
                __kne_node = "line117"
            elseif __kne_node == "line117" then
                if kne_runtime_node then kne_runtime_node("line117") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line117") end
                kne_editor_node("line117")
                d(nil, "Строка 117")
                __kne_node = "line118"
            elseif __kne_node == "line118" then
                if kne_runtime_node then kne_runtime_node("line118") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line118") end
                kne_editor_node("line118")
                d(nil, "Строка 118")
                __kne_node = "line119"
            elseif __kne_node == "line119" then
                if kne_runtime_node then kne_runtime_node("line119") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line119") end
                kne_editor_node("line119")
                d(nil, "Строка 119")
                __kne_node = "line120"
            elseif __kne_node == "line12" then
                if kne_runtime_node then kne_runtime_node("line12") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line12") end
                kne_editor_node("line12")
                d(nil, "Строка 12")
                __kne_node = "line13"
            elseif __kne_node == "line120" then
                if kne_runtime_node then kne_runtime_node("line120") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line120") end
                kne_editor_node("line120")
                d(nil, "Строка 120")
                __kne_node = "line121"
            elseif __kne_node == "line121" then
                if kne_runtime_node then kne_runtime_node("line121") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line121") end
                kne_editor_node("line121")
                d(nil, "Строка 121")
                __kne_node = "line122"
            elseif __kne_node == "line122" then
                if kne_runtime_node then kne_runtime_node("line122") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line122") end
                kne_editor_node("line122")
                d(nil, "Строка 122")
                __kne_node = "line123"
            elseif __kne_node == "line123" then
                if kne_runtime_node then kne_runtime_node("line123") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line123") end
                kne_editor_node("line123")
                d(nil, "Строка 123")
                __kne_node = "line124"
            elseif __kne_node == "line124" then
                if kne_runtime_node then kne_runtime_node("line124") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line124") end
                kne_editor_node("line124")
                d(nil, "Строка 124")
                __kne_node = "line125"
            elseif __kne_node == "line125" then
                if kne_runtime_node then kne_runtime_node("line125") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line125") end
                kne_editor_node("line125")
                d(nil, "Строка 125")
                __kne_node = "line126"
            elseif __kne_node == "line126" then
                if kne_runtime_node then kne_runtime_node("line126") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line126") end
                kne_editor_node("line126")
                d(nil, "Строка 126")
                __kne_node = "line127"
            elseif __kne_node == "line127" then
                if kne_runtime_node then kne_runtime_node("line127") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line127") end
                kne_editor_node("line127")
                d(nil, "Строка 127")
                __kne_node = "line128"
            elseif __kne_node == "line128" then
                if kne_runtime_node then kne_runtime_node("line128") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line128") end
                kne_editor_node("line128")
                d(nil, "Строка 128")
                __kne_node = "line129"
            elseif __kne_node == "line129" then
                if kne_runtime_node then kne_runtime_node("line129") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line129") end
                kne_editor_node("line129")
                d(nil, "Строка 129")
                __kne_node = "line130"
            elseif __kne_node == "line13" then
                if kne_runtime_node then kne_runtime_node("line13") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line13") end
                kne_editor_node("line13")
                d(nil, "Строка 13")
                __kne_node = "line14"
            elseif __kne_node == "line130" then
                if kne_runtime_node then kne_runtime_node("line130") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line130") end
                kne_editor_node("line130")
                d(nil, "Строка 130")
                __kne_node = "line131"
            elseif __kne_node == "line131" then
                if kne_runtime_node then kne_runtime_node("line131") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line131") end
                kne_editor_node("line131")
                d(nil, "Строка 131")
                __kne_node = "line132"
            elseif __kne_node == "line132" then
                if kne_runtime_node then kne_runtime_node("line132") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line132") end
                kne_editor_node("line132")
                d(nil, "Строка 132")
                __kne_node = "line133"
            elseif __kne_node == "line133" then
                if kne_runtime_node then kne_runtime_node("line133") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line133") end
                kne_editor_node("line133")
                d(nil, "Строка 133")
                __kne_node = "line134"
            elseif __kne_node == "line134" then
                if kne_runtime_node then kne_runtime_node("line134") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line134") end
                kne_editor_node("line134")
                d(nil, "Строка 134")
                __kne_node = "line135"
            elseif __kne_node == "line135" then
                if kne_runtime_node then kne_runtime_node("line135") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line135") end
                kne_editor_node("line135")
                d(nil, "Строка 135")
                __kne_node = "line136"
            elseif __kne_node == "line136" then
                if kne_runtime_node then kne_runtime_node("line136") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line136") end
                kne_editor_node("line136")
                d(nil, "Строка 136")
                __kne_node = "line137"
            elseif __kne_node == "line137" then
                if kne_runtime_node then kne_runtime_node("line137") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line137") end
                kne_editor_node("line137")
                d(nil, "Строка 137")
                __kne_node = "line138"
            elseif __kne_node == "line138" then
                if kne_runtime_node then kne_runtime_node("line138") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line138") end
                kne_editor_node("line138")
                d(nil, "Строка 138")
                __kne_node = "line139"
            elseif __kne_node == "line139" then
                if kne_runtime_node then kne_runtime_node("line139") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line139") end
                kne_editor_node("line139")
                d(nil, "Строка 139")
                __kne_node = "line140"
            elseif __kne_node == "line14" then
                if kne_runtime_node then kne_runtime_node("line14") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line14") end
                kne_editor_node("line14")
                d(nil, "Строка 14")
                __kne_node = "line15"
            elseif __kne_node == "line140" then
                if kne_runtime_node then kne_runtime_node("line140") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line140") end
                kne_editor_node("line140")
                d(nil, "Строка 140")
                __kne_node = "line141"
            elseif __kne_node == "line141" then
                if kne_runtime_node then kne_runtime_node("line141") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line141") end
                kne_editor_node("line141")
                d(nil, "Строка 141")
                __kne_node = "line142"
            elseif __kne_node == "line142" then
                if kne_runtime_node then kne_runtime_node("line142") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line142") end
                kne_editor_node("line142")
                d(nil, "Строка 142")
                __kne_node = "line143"
            elseif __kne_node == "line143" then
                if kne_runtime_node then kne_runtime_node("line143") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line143") end
                kne_editor_node("line143")
                d(nil, "Строка 143")
                __kne_node = "line144"
            elseif __kne_node == "line144" then
                if kne_runtime_node then kne_runtime_node("line144") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line144") end
                kne_editor_node("line144")
                d(nil, "Строка 144")
                __kne_node = "line145"
            elseif __kne_node == "line145" then
                if kne_runtime_node then kne_runtime_node("line145") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line145") end
                kne_editor_node("line145")
                d(nil, "Строка 145")
                __kne_node = "line146"
            elseif __kne_node == "line146" then
                if kne_runtime_node then kne_runtime_node("line146") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line146") end
                kne_editor_node("line146")
                d(nil, "Строка 146")
                __kne_node = "line147"
            elseif __kne_node == "line147" then
                if kne_runtime_node then kne_runtime_node("line147") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line147") end
                kne_editor_node("line147")
                d(nil, "Строка 147")
                __kne_node = "line148"
            elseif __kne_node == "line148" then
                if kne_runtime_node then kne_runtime_node("line148") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line148") end
                kne_editor_node("line148")
                d(nil, "Строка 148")
                __kne_node = "line149"
            elseif __kne_node == "line149" then
                if kne_runtime_node then kne_runtime_node("line149") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line149") end
                kne_editor_node("line149")
                d(nil, "Строка 149")
                __kne_node = "line150"
            elseif __kne_node == "line15" then
                if kne_runtime_node then kne_runtime_node("line15") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line15") end
                kne_editor_node("line15")
                d(nil, "Строка 15")
                __kne_node = "line16"
            elseif __kne_node == "line150" then
                if kne_runtime_node then kne_runtime_node("line150") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line150") end
                kne_editor_node("line150")
                d(nil, "Строка 150")
                __kne_node = "line151"
            elseif __kne_node == "line151" then
                if kne_runtime_node then kne_runtime_node("line151") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line151") end
                kne_editor_node("line151")
                d(nil, "Строка 151")
                __kne_node = "line152"
            elseif __kne_node == "line152" then
                if kne_runtime_node then kne_runtime_node("line152") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line152") end
                kne_editor_node("line152")
                d(nil, "Строка 152")
                __kne_node = "line153"
            elseif __kne_node == "line153" then
                if kne_runtime_node then kne_runtime_node("line153") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line153") end
                kne_editor_node("line153")
                d(nil, "Строка 153")
                __kne_node = "line154"
            elseif __kne_node == "line154" then
                if kne_runtime_node then kne_runtime_node("line154") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line154") end
                kne_editor_node("line154")
                d(nil, "Строка 154")
                __kne_node = "line155"
            elseif __kne_node == "line155" then
                if kne_runtime_node then kne_runtime_node("line155") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line155") end
                kne_editor_node("line155")
                d(nil, "Строка 155")
                __kne_node = "line156"
            elseif __kne_node == "line156" then
                if kne_runtime_node then kne_runtime_node("line156") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line156") end
                kne_editor_node("line156")
                d(nil, "Строка 156")
                __kne_node = "line157"
            elseif __kne_node == "line157" then
                if kne_runtime_node then kne_runtime_node("line157") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line157") end
                kne_editor_node("line157")
                d(nil, "Строка 157")
                __kne_node = "line158"
            elseif __kne_node == "line158" then
                if kne_runtime_node then kne_runtime_node("line158") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line158") end
                kne_editor_node("line158")
                d(nil, "Строка 158")
                __kne_node = "line159"
            elseif __kne_node == "line159" then
                if kne_runtime_node then kne_runtime_node("line159") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line159") end
                kne_editor_node("line159")
                d(nil, "Строка 159")
                __kne_node = "line160"
            elseif __kne_node == "line16" then
                if kne_runtime_node then kne_runtime_node("line16") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line16") end
                kne_editor_node("line16")
                d(nil, "Строка 16")
                __kne_node = "line17"
            elseif __kne_node == "line160" then
                if kne_runtime_node then kne_runtime_node("line160") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line160") end
                kne_editor_node("line160")
                d(nil, "Строка 160")
                __kne_node = "line161"
            elseif __kne_node == "line161" then
                if kne_runtime_node then kne_runtime_node("line161") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line161") end
                kne_editor_node("line161")
                d(nil, "Строка 161")
                __kne_node = "line162"
            elseif __kne_node == "line162" then
                if kne_runtime_node then kne_runtime_node("line162") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line162") end
                kne_editor_node("line162")
                d(nil, "Строка 162")
                __kne_node = "line163"
            elseif __kne_node == "line163" then
                if kne_runtime_node then kne_runtime_node("line163") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line163") end
                kne_editor_node("line163")
                d(nil, "Строка 163")
                __kne_node = "line164"
            elseif __kne_node == "line164" then
                if kne_runtime_node then kne_runtime_node("line164") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line164") end
                kne_editor_node("line164")
                d(nil, "Строка 164")
                __kne_node = "line165"
            elseif __kne_node == "line165" then
                if kne_runtime_node then kne_runtime_node("line165") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line165") end
                kne_editor_node("line165")
                d(nil, "Строка 165")
                __kne_node = "line166"
            elseif __kne_node == "line166" then
                if kne_runtime_node then kne_runtime_node("line166") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line166") end
                kne_editor_node("line166")
                d(nil, "Строка 166")
                __kne_node = "line167"
            elseif __kne_node == "line167" then
                if kne_runtime_node then kne_runtime_node("line167") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line167") end
                kne_editor_node("line167")
                d(nil, "Строка 167")
                __kne_node = "line168"
            elseif __kne_node == "line168" then
                if kne_runtime_node then kne_runtime_node("line168") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line168") end
                kne_editor_node("line168")
                d(nil, "Строка 168")
                __kne_node = "line169"
            elseif __kne_node == "line169" then
                if kne_runtime_node then kne_runtime_node("line169") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line169") end
                kne_editor_node("line169")
                d(nil, "Строка 169")
                __kne_node = "line170"
            elseif __kne_node == "line17" then
                if kne_runtime_node then kne_runtime_node("line17") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line17") end
                kne_editor_node("line17")
                d(nil, "Строка 17")
                __kne_node = "line18"
            elseif __kne_node == "line170" then
                if kne_runtime_node then kne_runtime_node("line170") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line170") end
                kne_editor_node("line170")
                d(nil, "Строка 170")
                __kne_node = "line171"
            elseif __kne_node == "line171" then
                if kne_runtime_node then kne_runtime_node("line171") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line171") end
                kne_editor_node("line171")
                d(nil, "Строка 171")
                __kne_node = "line172"
            elseif __kne_node == "line172" then
                if kne_runtime_node then kne_runtime_node("line172") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line172") end
                kne_editor_node("line172")
                d(nil, "Строка 172")
                __kne_node = "line173"
            elseif __kne_node == "line173" then
                if kne_runtime_node then kne_runtime_node("line173") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line173") end
                kne_editor_node("line173")
                d(nil, "Строка 173")
                __kne_node = "line174"
            elseif __kne_node == "line174" then
                if kne_runtime_node then kne_runtime_node("line174") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line174") end
                kne_editor_node("line174")
                d(nil, "Строка 174")
                __kne_node = "line175"
            elseif __kne_node == "line175" then
                if kne_runtime_node then kne_runtime_node("line175") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line175") end
                kne_editor_node("line175")
                d(nil, "Строка 175")
                __kne_node = "line176"
            elseif __kne_node == "line176" then
                if kne_runtime_node then kne_runtime_node("line176") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line176") end
                kne_editor_node("line176")
                d(nil, "Строка 176")
                __kne_node = "line177"
            elseif __kne_node == "line177" then
                if kne_runtime_node then kne_runtime_node("line177") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line177") end
                kne_editor_node("line177")
                d(nil, "Строка 177")
                __kne_node = "line178"
            elseif __kne_node == "line178" then
                if kne_runtime_node then kne_runtime_node("line178") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line178") end
                kne_editor_node("line178")
                d(nil, "Строка 178")
                __kne_node = "line179"
            elseif __kne_node == "line179" then
                if kne_runtime_node then kne_runtime_node("line179") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line179") end
                kne_editor_node("line179")
                d(nil, "Строка 179")
                __kne_node = "line180"
            elseif __kne_node == "line18" then
                if kne_runtime_node then kne_runtime_node("line18") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line18") end
                kne_editor_node("line18")
                d(nil, "Строка 18")
                __kne_node = "line19"
            elseif __kne_node == "line180" then
                if kne_runtime_node then kne_runtime_node("line180") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line180") end
                kne_editor_node("line180")
                d(nil, "Строка 180")
                __kne_node = "line181"
            elseif __kne_node == "line181" then
                if kne_runtime_node then kne_runtime_node("line181") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line181") end
                kne_editor_node("line181")
                d(nil, "Строка 181")
                __kne_node = "line182"
            elseif __kne_node == "line182" then
                if kne_runtime_node then kne_runtime_node("line182") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line182") end
                kne_editor_node("line182")
                d(nil, "Строка 182")
                __kne_node = "line183"
            elseif __kne_node == "line183" then
                if kne_runtime_node then kne_runtime_node("line183") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line183") end
                kne_editor_node("line183")
                d(nil, "Строка 183")
                __kne_node = "line184"
            elseif __kne_node == "line184" then
                if kne_runtime_node then kne_runtime_node("line184") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line184") end
                kne_editor_node("line184")
                d(nil, "Строка 184")
                __kne_node = "line185"
            elseif __kne_node == "line185" then
                if kne_runtime_node then kne_runtime_node("line185") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line185") end
                kne_editor_node("line185")
                d(nil, "Строка 185")
                __kne_node = "line186"
            elseif __kne_node == "line186" then
                if kne_runtime_node then kne_runtime_node("line186") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line186") end
                kne_editor_node("line186")
                d(nil, "Строка 186")
                __kne_node = "line187"
            elseif __kne_node == "line187" then
                if kne_runtime_node then kne_runtime_node("line187") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line187") end
                kne_editor_node("line187")
                d(nil, "Строка 187")
                __kne_node = "line188"
            elseif __kne_node == "line188" then
                if kne_runtime_node then kne_runtime_node("line188") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line188") end
                kne_editor_node("line188")
                d(nil, "Строка 188")
                __kne_node = "line189"
            elseif __kne_node == "line189" then
                if kne_runtime_node then kne_runtime_node("line189") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line189") end
                kne_editor_node("line189")
                d(nil, "Строка 189")
                __kne_node = "line190"
            elseif __kne_node == "line19" then
                if kne_runtime_node then kne_runtime_node("line19") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line19") end
                kne_editor_node("line19")
                d(nil, "Строка 19")
                __kne_node = "line20"
            elseif __kne_node == "line190" then
                if kne_runtime_node then kne_runtime_node("line190") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line190") end
                kne_editor_node("line190")
                d(nil, "Строка 190")
                __kne_node = "line191"
            elseif __kne_node == "line191" then
                if kne_runtime_node then kne_runtime_node("line191") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line191") end
                kne_editor_node("line191")
                d(nil, "Строка 191")
                __kne_node = "line192"
            elseif __kne_node == "line192" then
                if kne_runtime_node then kne_runtime_node("line192") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line192") end
                kne_editor_node("line192")
                d(nil, "Строка 192")
                __kne_node = "line193"
            elseif __kne_node == "line193" then
                if kne_runtime_node then kne_runtime_node("line193") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line193") end
                kne_editor_node("line193")
                d(nil, "Строка 193")
                __kne_node = "line194"
            elseif __kne_node == "line194" then
                if kne_runtime_node then kne_runtime_node("line194") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line194") end
                kne_editor_node("line194")
                d(nil, "Строка 194")
                __kne_node = "line195"
            elseif __kne_node == "line195" then
                if kne_runtime_node then kne_runtime_node("line195") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line195") end
                kne_editor_node("line195")
                d(nil, "Строка 195")
                __kne_node = "line196"
            elseif __kne_node == "line196" then
                if kne_runtime_node then kne_runtime_node("line196") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line196") end
                kne_editor_node("line196")
                d(nil, "Строка 196")
                __kne_node = "line197"
            elseif __kne_node == "line197" then
                if kne_runtime_node then kne_runtime_node("line197") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line197") end
                kne_editor_node("line197")
                d(nil, "Строка 197")
                __kne_node = "line198"
            elseif __kne_node == "line198" then
                if kne_runtime_node then kne_runtime_node("line198") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line198") end
                kne_editor_node("line198")
                d(nil, "Строка 198")
                __kne_node = "line199"
            elseif __kne_node == "line199" then
                if kne_runtime_node then kne_runtime_node("line199") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line199") end
                kne_editor_node("line199")
                d(nil, "Строка 199")
                __kne_node = "line200"
            elseif __kne_node == "line2" then
                if kne_runtime_node then kne_runtime_node("line2") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line2") end
                kne_editor_node("line2")
                d(nil, "Строка 2")
                __kne_node = "line3"
            elseif __kne_node == "line20" then
                if kne_runtime_node then kne_runtime_node("line20") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line20") end
                kne_editor_node("line20")
                d(nil, "Строка 20")
                __kne_node = "line21"
            elseif __kne_node == "line200" then
                if kne_runtime_node then kne_runtime_node("line200") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line200") end
                kne_editor_node("line200")
                d(nil, "Строка 200")
                __kne_node = "end"
            elseif __kne_node == "line21" then
                if kne_runtime_node then kne_runtime_node("line21") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line21") end
                kne_editor_node("line21")
                d(nil, "Строка 21")
                __kne_node = "line22"
            elseif __kne_node == "line22" then
                if kne_runtime_node then kne_runtime_node("line22") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line22") end
                kne_editor_node("line22")
                d(nil, "Строка 22")
                __kne_node = "line23"
            elseif __kne_node == "line23" then
                if kne_runtime_node then kne_runtime_node("line23") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line23") end
                kne_editor_node("line23")
                d(nil, "Строка 23")
                __kne_node = "line24"
            elseif __kne_node == "line24" then
                if kne_runtime_node then kne_runtime_node("line24") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line24") end
                kne_editor_node("line24")
                d(nil, "Строка 24")
                __kne_node = "line25"
            elseif __kne_node == "line25" then
                if kne_runtime_node then kne_runtime_node("line25") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line25") end
                kne_editor_node("line25")
                d(nil, "Строка 25")
                __kne_node = "line26"
            elseif __kne_node == "line26" then
                if kne_runtime_node then kne_runtime_node("line26") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line26") end
                kne_editor_node("line26")
                d(nil, "Строка 26")
                __kne_node = "line27"
            elseif __kne_node == "line27" then
                if kne_runtime_node then kne_runtime_node("line27") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line27") end
                kne_editor_node("line27")
                d(nil, "Строка 27")
                __kne_node = "line28"
            elseif __kne_node == "line28" then
                if kne_runtime_node then kne_runtime_node("line28") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line28") end
                kne_editor_node("line28")
                d(nil, "Строка 28")
                __kne_node = "line29"
            elseif __kne_node == "line29" then
                if kne_runtime_node then kne_runtime_node("line29") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line29") end
                kne_editor_node("line29")
                d(nil, "Строка 29")
                __kne_node = "line30"
            elseif __kne_node == "line3" then
                if kne_runtime_node then kne_runtime_node("line3") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line3") end
                kne_editor_node("line3")
                d(nil, "Строка 3")
                __kne_node = "line4"
            elseif __kne_node == "line30" then
                if kne_runtime_node then kne_runtime_node("line30") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line30") end
                kne_editor_node("line30")
                d(nil, "Строка 30")
                __kne_node = "line31"
            elseif __kne_node == "line31" then
                if kne_runtime_node then kne_runtime_node("line31") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line31") end
                kne_editor_node("line31")
                d(nil, "Строка 31")
                __kne_node = "line32"
            elseif __kne_node == "line32" then
                if kne_runtime_node then kne_runtime_node("line32") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line32") end
                kne_editor_node("line32")
                d(nil, "Строка 32")
                __kne_node = "line33"
            elseif __kne_node == "line33" then
                if kne_runtime_node then kne_runtime_node("line33") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line33") end
                kne_editor_node("line33")
                d(nil, "Строка 33")
                __kne_node = "line34"
            elseif __kne_node == "line34" then
                if kne_runtime_node then kne_runtime_node("line34") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line34") end
                kne_editor_node("line34")
                d(nil, "Строка 34")
                __kne_node = "line35"
            elseif __kne_node == "line35" then
                if kne_runtime_node then kne_runtime_node("line35") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line35") end
                kne_editor_node("line35")
                d(nil, "Строка 35")
                __kne_node = "line36"
            elseif __kne_node == "line36" then
                if kne_runtime_node then kne_runtime_node("line36") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line36") end
                kne_editor_node("line36")
                d(nil, "Строка 36")
                __kne_node = "line37"
            elseif __kne_node == "line37" then
                if kne_runtime_node then kne_runtime_node("line37") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line37") end
                kne_editor_node("line37")
                d(nil, "Строка 37")
                __kne_node = "line38"
            elseif __kne_node == "line38" then
                if kne_runtime_node then kne_runtime_node("line38") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line38") end
                kne_editor_node("line38")
                d(nil, "Строка 38")
                __kne_node = "line39"
            elseif __kne_node == "line39" then
                if kne_runtime_node then kne_runtime_node("line39") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line39") end
                kne_editor_node("line39")
                d(nil, "Строка 39")
                __kne_node = "line40"
            elseif __kne_node == "line4" then
                if kne_runtime_node then kne_runtime_node("line4") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line4") end
                kne_editor_node("line4")
                d(nil, "Строка 4")
                __kne_node = "line5"
            elseif __kne_node == "line40" then
                if kne_runtime_node then kne_runtime_node("line40") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line40") end
                kne_editor_node("line40")
                d(nil, "Строка 40")
                __kne_node = "line41"
            elseif __kne_node == "line41" then
                if kne_runtime_node then kne_runtime_node("line41") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line41") end
                kne_editor_node("line41")
                d(nil, "Строка 41")
                __kne_node = "line42"
            elseif __kne_node == "line42" then
                if kne_runtime_node then kne_runtime_node("line42") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line42") end
                kne_editor_node("line42")
                d(nil, "Строка 42")
                __kne_node = "line43"
            elseif __kne_node == "line43" then
                if kne_runtime_node then kne_runtime_node("line43") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line43") end
                kne_editor_node("line43")
                d(nil, "Строка 43")
                __kne_node = "line44"
            elseif __kne_node == "line44" then
                if kne_runtime_node then kne_runtime_node("line44") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line44") end
                kne_editor_node("line44")
                d(nil, "Строка 44")
                __kne_node = "line45"
            elseif __kne_node == "line45" then
                if kne_runtime_node then kne_runtime_node("line45") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line45") end
                kne_editor_node("line45")
                d(nil, "Строка 45")
                __kne_node = "line46"
            elseif __kne_node == "line46" then
                if kne_runtime_node then kne_runtime_node("line46") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line46") end
                kne_editor_node("line46")
                d(nil, "Строка 46")
                __kne_node = "line47"
            elseif __kne_node == "line47" then
                if kne_runtime_node then kne_runtime_node("line47") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line47") end
                kne_editor_node("line47")
                d(nil, "Строка 47")
                __kne_node = "line48"
            elseif __kne_node == "line48" then
                if kne_runtime_node then kne_runtime_node("line48") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line48") end
                kne_editor_node("line48")
                d(nil, "Строка 48")
                __kne_node = "line49"
            elseif __kne_node == "line49" then
                if kne_runtime_node then kne_runtime_node("line49") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line49") end
                kne_editor_node("line49")
                d(nil, "Строка 49")
                __kne_node = "line50"
            elseif __kne_node == "line5" then
                if kne_runtime_node then kne_runtime_node("line5") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line5") end
                kne_editor_node("line5")
                d(nil, "Строка 5")
                __kne_node = "line6"
            elseif __kne_node == "line50" then
                if kne_runtime_node then kne_runtime_node("line50") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line50") end
                kne_editor_node("line50")
                d(nil, "Строка 50")
                __kne_node = "line51"
            elseif __kne_node == "line51" then
                if kne_runtime_node then kne_runtime_node("line51") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line51") end
                kne_editor_node("line51")
                d(nil, "Строка 51")
                __kne_node = "line52"
            elseif __kne_node == "line52" then
                if kne_runtime_node then kne_runtime_node("line52") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line52") end
                kne_editor_node("line52")
                d(nil, "Строка 52")
                __kne_node = "line53"
            elseif __kne_node == "line53" then
                if kne_runtime_node then kne_runtime_node("line53") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line53") end
                kne_editor_node("line53")
                d(nil, "Строка 53")
                __kne_node = "line54"
            elseif __kne_node == "line54" then
                if kne_runtime_node then kne_runtime_node("line54") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line54") end
                kne_editor_node("line54")
                d(nil, "Строка 54")
                __kne_node = "line55"
            elseif __kne_node == "line55" then
                if kne_runtime_node then kne_runtime_node("line55") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line55") end
                kne_editor_node("line55")
                d(nil, "Строка 55")
                __kne_node = "line56"
            elseif __kne_node == "line56" then
                if kne_runtime_node then kne_runtime_node("line56") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line56") end
                kne_editor_node("line56")
                d(nil, "Строка 56")
                __kne_node = "line57"
            elseif __kne_node == "line57" then
                if kne_runtime_node then kne_runtime_node("line57") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line57") end
                kne_editor_node("line57")
                d(nil, "Строка 57")
                __kne_node = "line58"
            elseif __kne_node == "line58" then
                if kne_runtime_node then kne_runtime_node("line58") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line58") end
                kne_editor_node("line58")
                d(nil, "Строка 58")
                __kne_node = "line59"
            elseif __kne_node == "line59" then
                if kne_runtime_node then kne_runtime_node("line59") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line59") end
                kne_editor_node("line59")
                d(nil, "Строка 59")
                __kne_node = "line60"
            elseif __kne_node == "line6" then
                if kne_runtime_node then kne_runtime_node("line6") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line6") end
                kne_editor_node("line6")
                d(nil, "Строка 6")
                __kne_node = "line7"
            elseif __kne_node == "line60" then
                if kne_runtime_node then kne_runtime_node("line60") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line60") end
                kne_editor_node("line60")
                d(nil, "Строка 60")
                __kne_node = "line61"
            elseif __kne_node == "line61" then
                if kne_runtime_node then kne_runtime_node("line61") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line61") end
                kne_editor_node("line61")
                d(nil, "Строка 61")
                __kne_node = "line62"
            elseif __kne_node == "line62" then
                if kne_runtime_node then kne_runtime_node("line62") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line62") end
                kne_editor_node("line62")
                d(nil, "Строка 62")
                __kne_node = "line63"
            elseif __kne_node == "line63" then
                if kne_runtime_node then kne_runtime_node("line63") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line63") end
                kne_editor_node("line63")
                d(nil, "Строка 63")
                __kne_node = "line64"
            elseif __kne_node == "line64" then
                if kne_runtime_node then kne_runtime_node("line64") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line64") end
                kne_editor_node("line64")
                d(nil, "Строка 64")
                __kne_node = "line65"
            elseif __kne_node == "line65" then
                if kne_runtime_node then kne_runtime_node("line65") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line65") end
                kne_editor_node("line65")
                d(nil, "Строка 65")
                __kne_node = "line66"
            elseif __kne_node == "line66" then
                if kne_runtime_node then kne_runtime_node("line66") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line66") end
                kne_editor_node("line66")
                d(nil, "Строка 66")
                __kne_node = "line67"
            elseif __kne_node == "line67" then
                if kne_runtime_node then kne_runtime_node("line67") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line67") end
                kne_editor_node("line67")
                d(nil, "Строка 67")
                __kne_node = "line68"
            elseif __kne_node == "line68" then
                if kne_runtime_node then kne_runtime_node("line68") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line68") end
                kne_editor_node("line68")
                d(nil, "Строка 68")
                __kne_node = "line69"
            elseif __kne_node == "line69" then
                if kne_runtime_node then kne_runtime_node("line69") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line69") end
                kne_editor_node("line69")
                d(nil, "Строка 69")
                __kne_node = "line70"
            elseif __kne_node == "line7" then
                if kne_runtime_node then kne_runtime_node("line7") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line7") end
                kne_editor_node("line7")
                d(nil, "Строка 7")
                __kne_node = "line8"
            elseif __kne_node == "line70" then
                if kne_runtime_node then kne_runtime_node("line70") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line70") end
                kne_editor_node("line70")
                d(nil, "Строка 70")
                __kne_node = "line71"
            elseif __kne_node == "line71" then
                if kne_runtime_node then kne_runtime_node("line71") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line71") end
                kne_editor_node("line71")
                d(nil, "Строка 71")
                __kne_node = "line72"
            elseif __kne_node == "line72" then
                if kne_runtime_node then kne_runtime_node("line72") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line72") end
                kne_editor_node("line72")
                d(nil, "Строка 72")
                __kne_node = "line73"
            elseif __kne_node == "line73" then
                if kne_runtime_node then kne_runtime_node("line73") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line73") end
                kne_editor_node("line73")
                d(nil, "Строка 73")
                __kne_node = "line74"
            elseif __kne_node == "line74" then
                if kne_runtime_node then kne_runtime_node("line74") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line74") end
                kne_editor_node("line74")
                d(nil, "Строка 74")
                __kne_node = "line75"
            elseif __kne_node == "line75" then
                if kne_runtime_node then kne_runtime_node("line75") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line75") end
                kne_editor_node("line75")
                d(nil, "Строка 75")
                __kne_node = "line76"
            elseif __kne_node == "line76" then
                if kne_runtime_node then kne_runtime_node("line76") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line76") end
                kne_editor_node("line76")
                d(nil, "Строка 76")
                __kne_node = "line77"
            elseif __kne_node == "line77" then
                if kne_runtime_node then kne_runtime_node("line77") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line77") end
                kne_editor_node("line77")
                d(nil, "Строка 77")
                __kne_node = "line78"
            elseif __kne_node == "line78" then
                if kne_runtime_node then kne_runtime_node("line78") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line78") end
                kne_editor_node("line78")
                d(nil, "Строка 78")
                __kne_node = "line79"
            elseif __kne_node == "line79" then
                if kne_runtime_node then kne_runtime_node("line79") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line79") end
                kne_editor_node("line79")
                d(nil, "Строка 79")
                __kne_node = "line80"
            elseif __kne_node == "line8" then
                if kne_runtime_node then kne_runtime_node("line8") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line8") end
                kne_editor_node("line8")
                d(nil, "Строка 8")
                __kne_node = "line9"
            elseif __kne_node == "line80" then
                if kne_runtime_node then kne_runtime_node("line80") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line80") end
                kne_editor_node("line80")
                d(nil, "Строка 80")
                __kne_node = "line81"
            elseif __kne_node == "line81" then
                if kne_runtime_node then kne_runtime_node("line81") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line81") end
                kne_editor_node("line81")
                d(nil, "Строка 81")
                __kne_node = "line82"
            elseif __kne_node == "line82" then
                if kne_runtime_node then kne_runtime_node("line82") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line82") end
                kne_editor_node("line82")
                d(nil, "Строка 82")
                __kne_node = "line83"
            elseif __kne_node == "line83" then
                if kne_runtime_node then kne_runtime_node("line83") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line83") end
                kne_editor_node("line83")
                d(nil, "Строка 83")
                __kne_node = "line84"
            elseif __kne_node == "line84" then
                if kne_runtime_node then kne_runtime_node("line84") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line84") end
                kne_editor_node("line84")
                d(nil, "Строка 84")
                __kne_node = "line85"
            elseif __kne_node == "line85" then
                if kne_runtime_node then kne_runtime_node("line85") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line85") end
                kne_editor_node("line85")
                d(nil, "Строка 85")
                __kne_node = "line86"
            elseif __kne_node == "line86" then
                if kne_runtime_node then kne_runtime_node("line86") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line86") end
                kne_editor_node("line86")
                d(nil, "Строка 86")
                __kne_node = "line87"
            elseif __kne_node == "line87" then
                if kne_runtime_node then kne_runtime_node("line87") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line87") end
                kne_editor_node("line87")
                d(nil, "Строка 87")
                __kne_node = "line88"
            elseif __kne_node == "line88" then
                if kne_runtime_node then kne_runtime_node("line88") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line88") end
                kne_editor_node("line88")
                d(nil, "Строка 88")
                __kne_node = "line89"
            elseif __kne_node == "line89" then
                if kne_runtime_node then kne_runtime_node("line89") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line89") end
                kne_editor_node("line89")
                d(nil, "Строка 89")
                __kne_node = "line90"
            elseif __kne_node == "line9" then
                if kne_runtime_node then kne_runtime_node("line9") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line9") end
                kne_editor_node("line9")
                d(nil, "Строка 9")
                __kne_node = "line10"
            elseif __kne_node == "line90" then
                if kne_runtime_node then kne_runtime_node("line90") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line90") end
                kne_editor_node("line90")
                d(nil, "Строка 90")
                __kne_node = "line91"
            elseif __kne_node == "line91" then
                if kne_runtime_node then kne_runtime_node("line91") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line91") end
                kne_editor_node("line91")
                d(nil, "Строка 91")
                __kne_node = "line92"
            elseif __kne_node == "line92" then
                if kne_runtime_node then kne_runtime_node("line92") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line92") end
                kne_editor_node("line92")
                d(nil, "Строка 92")
                __kne_node = "line93"
            elseif __kne_node == "line93" then
                if kne_runtime_node then kne_runtime_node("line93") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line93") end
                kne_editor_node("line93")
                d(nil, "Строка 93")
                __kne_node = "line94"
            elseif __kne_node == "line94" then
                if kne_runtime_node then kne_runtime_node("line94") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line94") end
                kne_editor_node("line94")
                d(nil, "Строка 94")
                __kne_node = "line95"
            elseif __kne_node == "line95" then
                if kne_runtime_node then kne_runtime_node("line95") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line95") end
                kne_editor_node("line95")
                d(nil, "Строка 95")
                __kne_node = "line96"
            elseif __kne_node == "line96" then
                if kne_runtime_node then kne_runtime_node("line96") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line96") end
                kne_editor_node("line96")
                d(nil, "Строка 96")
                __kne_node = "line97"
            elseif __kne_node == "line97" then
                if kne_runtime_node then kne_runtime_node("line97") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line97") end
                kne_editor_node("line97")
                d(nil, "Строка 97")
                __kne_node = "line98"
            elseif __kne_node == "line98" then
                if kne_runtime_node then kne_runtime_node("line98") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line98") end
                kne_editor_node("line98")
                d(nil, "Строка 98")
                __kne_node = "line99"
            elseif __kne_node == "line99" then
                if kne_runtime_node then kne_runtime_node("line99") end
                if kne_plugin_node then kne_plugin_node("Dialogue", "line99") end
                kne_editor_node("line99")
                d(nil, "Строка 99")
                __kne_node = "line100"
            elseif __kne_node == "start" then
                if kne_runtime_node then kne_runtime_node("start") end
                if kne_plugin_node then kne_plugin_node("Start", "start") end
                kne_editor_node("start")
                kne_editor_pause()
                __kne_node = "answer"
            else
                error('Неизвестный блок')
            end
        end
    end
    __kne_run("start", nil)
end
