function kne_invoke(id,action,payload)
    if id ~= "count" or action ~= "execute" then error("unexpected call") end
    kne_set_state('{"count":1}')
    return "1"
end
