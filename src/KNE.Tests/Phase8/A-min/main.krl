function main()
    set_text_speed(0)
    d(nil, state.order)
    state.route = kne_choice([[{"prompt":"Выход","options":[{"text":"Назад"},{"text":"Дальше"}]}]])
    kne_end('menu', '')
end
