function main()
    state.roll = math.random(100,999)
    state.route = kne_choice([[{"prompt":"Выход","options":[{"text":""},{"text":"Дальше"}],"timer":{"seconds":2,"default_option":2}}]])
    text_input([[{"variable":"answer","prompt":"Имя"}]])
    persistent.last = state.answer
    d(nil, state.origin .. ':' .. state.route .. ':' .. state.answer)
    call(chapter)
end
