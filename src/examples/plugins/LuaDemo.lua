function kne_invoke(id, action, payload)
    if action == "describe" then
        return '[{"id":"name","kind":"Input","text":""},{"id":"save","kind":"Action","text":"Сохранить"}]'
    end
    if action == "invoke" then
        kne_set_state(payload)
        return "{}"
    end
    error("Unknown action")
end
