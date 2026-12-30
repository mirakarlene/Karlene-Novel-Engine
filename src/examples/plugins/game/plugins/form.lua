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
