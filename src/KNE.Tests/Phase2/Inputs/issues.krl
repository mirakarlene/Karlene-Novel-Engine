function issues()
    state.unused = 42
    if true then d(nil, 'example') end
    call('missing')
    d(nil, 'example')
end
function recurse()
    recurse()
end
