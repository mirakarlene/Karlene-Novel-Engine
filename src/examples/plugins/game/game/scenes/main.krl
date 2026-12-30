function main()
    set_text_speed(0)
    kne_execute_plugin_block('count','{}')
    d(nil,'Ready')
    kne_show_extension('profile')
    d(nil,'Done')
    kne_end('menu','')
end
