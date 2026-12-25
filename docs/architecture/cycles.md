# Циклы и ограничения разделения

[Карта зависимостей](dependencies.md) · [Области](baseline/areas.tsv) · [Компоненты типов](baseline/cycles.tsv) · [Состав каждой компоненты](baseline/members.tsv) · [Места использования](baseline/edges.tsv)

## Как читать результаты

В [2.4](script-compiler.md) устранено направление `Language → Editor`. `FormulaLibrary` получает сцены из `ProjectGraphSource`. Хост по-прежнему проверяет файлы через `ScriptDocument` в существующем направлении `Projects → Editor`. Библиотека компилятора зависит только от Graph и Syntax. Число направлений для разделения уменьшилось с 33 до 32.

В [2.7](analysis-inputs.md) исчезли направления `Analysis → Editor` и `Projects → Analysis`. Проверки расширений перешли на `ScriptPaths`, поиск ссылок и токенизация находились в Language. Каталог переводов получает строки из `GameTextSource`. В плеере пять типов анализатора выделились в отдельную компоненту внутри Analysis. В редакторе они входили в крупнейшую компоненту.

В [2.8](analysis.md) пять типов правил вышли из компоненты редактора в `KNE.Analysis`. В плеере исчезла прежняя локальная компонента анализатора. Связь между правилами и хостом проходит через `AnalysisInput`. Реализация чтения, проверки Lua и разрешения фреймов остаётся в приложении.

На уровне проектов циклов нет. На уровне типов алгоритм Тарьяна объединяет в одну компоненту все типы, между которыми существуют пути в обе стороны. Это позволяет учесть все циклы, в том числе пересекающиеся. Идентификатор компоненты — первое имя по порядку строк. Он не указывает на причину цикла. Каждая строка `cycles.tsv` содержит владельца и пример внутренней связи. Разрыв одной связи может оставить другие циклы в той же компоненте.

В редакторе и плеере 10 областей приложения образуют одну компоненту. Библиотеки `Core`, `Scripting.Syntax`, `Scripting.Graph`, `Scripting.Compiler`, `Shaders.Compiler`, `KNE.Analysis`, `Diagnostics`, `KNE.Projects`, `Runtime.Core`, `Runtime.Contracts`, `Persistence`, `Scripting.Lua`, `Runtime.Ipc`, `Runtime.Presentation`, `Plugins.Contracts` и `Assets` находятся за её пределами. Для планирования проверяем порядок Host → Editor → Build → Player → Analysis → Rendering → Graphics → Runtime → Language → Projects → Infrastructure → Persistence → Assets → Core → Scripting.Lua → Runtime.Core → Runtime.Ipc → Plugins.Contracts → Runtime.Presentation → Runtime.Contracts → Diagnostics → KNE.Projects → KNE.Analysis → Shaders.Compiler → Scripting.Compiler → Scripting.Graph → Scripting.Syntax. В обеих сборках 25 из 162 направлений между областями с учётом шестнадцати направлений между библиотеками идут против этого порядка. Они помечены `cut` в `areas.tsv`. Если устранить все 25 направлений, остальные связи между областями станут ацикличными. Это один возможный набор разрывов. Порядок не предписывает будущим сборкам зависеть от всех последующих. В частности, входы редактора и игры должны стать независимыми.

После выделения [KNE.Projects](projects.md) исчезло направление `Infrastructure → Projects` внутри хоста. `UserSettingsStore` по-прежнему использует `ProjectConfiguration.JsonOptions`, но получает их из независимой библиотеки. В папке `Projects` остались загрузчик, настройки движка и операции с файлами.

После выделения [KNE.Assets](assets.md) проверки ресурсов обращаются к `PathSafety` через отдельную библиотеку. Число пар `Projects → Runtime` сократилось с десяти до семи. Состав циклических компонент типов не изменился. Для этого фильтр заставки создаётся в `ProjectLifecycleEditor`. Если поместить обращение к `ProjectLifecycle` в общие фильтры, они попадут в крупнейшую компоненту редактора.

В [пилоте DI](sessions.md) к крупнейшей компоненте каждого хоста добавились пять типов плеера. `GameSessionOwner`, `SessionRequest`, `PlayerSessions`, `PlayerComposition` и `PlayerComposition.SessionInput` связаны с существующими `IGameSession`, `ProjectInfo` и `ProcessGameSession`. Число компонент и обратных направлений между областями осталось прежним. Для последующего отделения плеера предстоит разорвать обратные связи контрактов с приложением.

В [4.3](runtime-presentation.md) добавилось направление `Runtime.Presentation → Runtime.Contracts`. Библиотека не образует циклов. Расчёт времени раскрытия текста теперь принадлежит `DialogueReveal` в Runtime.Contracts. Плеер и Lua используют его без обратной зависимости от представления.

В [4.2](launch-roles.md) удалены четыре обратных направления в Host. Синтаксический анализ, экспорт, автономная игра и запуск дочерних процессов используют `HostBinary`. При замене окна `GameWindow` передаёт преемника обработчику владельца. Host вышел из циклической компоненты областей.

В [4.5](editor-preview.md) устранено направление Rendering → Player. Владелец шейдеров передаёт функцию получения текущей трассировки. В Editor → Player остались две пары для имени файла лога и горячей клавиши консоли. Прямых обращений из редактора и рендеринга к `GameWindow` нет. Отделение команд открытия от фабрики сессий позволило избежать нового цикла с `SceneTestingWindow` и `ScenePreview`.

В [4.6](plugin-capabilities.md) появилось направление Runtime → Plugins.Contracts. После отделения чтения файлов от решения о допуске `PluginPreflight` не входит в циклические компоненты. В `PluginMetadata` осталась зависимость от хоста, в том числе через `PluginPrivileges → GameWindow`. Состав компонент совпадает со срезом 4.5. В [4.8](role-composition.md) добавилось направление Host → Plugins.Contracts для выбора оболочки. Новых направлений против порядка разбиения нет.

## Обратные направления

В первом столбце указана область, которой предстоит изменить зависимость. В `areas.tsv` есть конкретная пара типов и файл со строкой для каждого направления. При переносе сверьте все пары в `edges.tsv` и повторите анализ. В таблице приведён первый шаг для каждого направления.

| Владелец → цель | Зависимость | Первый шаг |
| --- | --- | --- |
| Graphics → Editor | GraphicsAtlas → WelcomeArtCache | Оставить подбор графики приветствия в редакторе, передавать слою уже подготовленные данные |
| Graphics → Player | GraphicsFrameClock → GameWindow | Передать политику учёта показанного кадра и убрать распознавание конкретного окна |
| Graphics → Rendering | SceneAssetCache → GameplayUiConfiguration | Собирать список ресурсов интерфейса в представлении. Кеш получает ключи и их версии |
| Infrastructure → Editor | UserSettingsStore → BlockAccessibility | Оставить хранение настроек в инфраструктуре, описания блоков и их доступности перенести к редактору |
| Infrastructure → Graphics | GraphMinimapSettings → GraphicsOption | Отделить данные настроек и допустимые значения от вспомогательного типа графического UI |
| Infrastructure → Runtime | EngineDiagnostics → GameErrorReport | Вынести общие поля отчёта. Детали ошибок игры и плагинов формировать у источника |
| Language → Graphics | CompiledShaderGraph → NativeGraphicsRenderer | Перенести генерацию HLSL и пару вершинного и фрагментного кода в адаптер компиляции шейдера |
| Language → Player | ScriptNode → VideoSkipShortcut | Формат сочетания клавиш перенести в контракт сценария, обработчик оставить в плеере |
| Language → Rendering | ScriptNode → GameplayUiStyle | Сохранить `GameplayUiStyle` в фасаде хоста. Переносимый узел использует `GameplayStyleData` |
| Language → Runtime | ScriptNode → CharacterProfile | Цвета и клавиши проверяет фасад хоста. Переносимый узел использует `CharacterData` и `TriggerData` |
| Player → Build | StandalonePlayer → GameBuildExporter | Выделить безопасную распаковку контента. Проверять обход путей и повторяющиеся записи |
| Player → Editor | GameConsoleShortcut → EditorHotkeys | Отделить разбор сочетаний. Позиции, метрики и запросы игроку передавать через контракты плеера |
| Projects → Build | ProjectSettingsTransaction → ProjectBuildMetadata | Формат метаданных отдать модели проекта, операции публикации оставить экспортёру |
| Projects → Editor | ProjectBrowserEntry → WindowsFileIcons | Передавать поставщика значков из платформенного адаптера |
| Projects → Graphics | EngineSettings → PerformanceSettingsStore | Выделить сериализуемые настройки производительности и адаптер загрузки |
| Projects → Language | ProjectInfo → VisualLua | Контракт project.json вынести первым. Выбор парного файла и чтение графов оставить в службе загрузки |
| Projects → Player | ProjectChangeMonitor → RuntimeStartupLog | Передавать правило обработки служебных файлов, сохранить видимость log.txt |
| Projects → Rendering | EngineSettings → ThemePalettes | Отделить значения палитры проекта от построения визуальных ресурсов |
| Projects → Runtime | EngineSettings → RuntimeWindowSettings | Отделить описание параметров окна от их применения в запущенной сессии |
| Rendering → Editor | SceneShaderPresenter → ScriptDocument | Передавать подготовленную программу шейдера. Поставщика темы задавать на уровне приложения |
| Runtime → Analysis | LuaRuntime → ProjectSystemScan | Передавать вызов системной проверки через службу хоста, сохранять формат отчёта |
| Runtime → Editor | ProcessGameSession → EditorPreviewSource | Отделить DTO предпросмотра, позиции и поиска от UI. Затем выделить общие правила чтения скриптов и адаптеры блоков плагинов |
| Runtime → Graphics | GameSaveStore → PerformanceSettingsStore | Передавать согласованную политику сохранений и снимок настроек сцены |
| Runtime → Player | GameSystemServices → StandalonePlayer | Передать данные запуска, интерфейс запросов и приёмник диагностики. Исключить прямой доступ к GameWindow |
| Runtime → Rendering | LuaRuntime → GameplayUiConfiguration | Возвращать данные игровых экранов. Их измерение и применение оставить представлению |

## Компоненты внутри областей

Крупнейшая компонента `KNE.AnimatedBackground` охватывает 133 типа в каждой сборке. В 4.8 в неё вошла `PlayerWindowFactory`. Она создаёт `GameWindow`, а окно использует ту же фабрику для перезапуска. На [шаге 8.1](phase-8-owner.md) отдельная `WpfPlayerHostFactory` оставила создание владельца за пределами этой компоненты. В [4.7](plugin-sdk.md) добавился `PlayerPluginBindings`. Путь от `GameWindow` через этот адаптер возвращается в окно через `IGameSession → SceneVisuals → GameplayUiConfiguration → GameplayUiStyle → EngineSettings → ThemePalettes → EditorTheme → PluginApi`. Второй путь проходит через `EngineDiagnostics → GameErrorReport → ProjectInfo → EngineSettings`. Для дальнейшего разделения нужны узкие вызовы уведомления о вводе и диагностики. `EditorPluginBindings` остался за пределами циклов. В [4.4](wpf-player.md) к прежним 127 добавились `GameWindow.WpfPlayerAdapter`, `SessionView`, `SessionSnapshotReader` и `SessionProjection`. Первые три типа появились при подключении представления. Четвёртый уже существовал в хосте. В 4.5 размер группы остался прежним. Окно и источник данных по-прежнему принадлежат хосту. Новые направления Player → Runtime.Presentation и Rendering → Runtime.Presentation не создают обратных ссылок. В [3.8](session-composition.md) и [3.9](phase-3-results.md) состав компонент сохранился. Создание клиентов теперь сосредоточено в `SessionRequest` в Runtime. В [3.7](runtime-ipc.md) из этой компоненты вышли `WorkerRequest` и `WorkerMessage`. В [3.6](scripting-lua.md) вынесены адаптер `LuaStoryExecutor` и регистрация защищённых вызовов. В [3.5](story-program.md) добавились два адаптера хоста, `ProjectProgramSource` и `ScriptCatalogInputs`. В [3.4](persistence.md) из неё вышел `PersistentGameStore`. В [3.3](runtime-core.md) добавился адаптер `LuaRuntime.LuaStoryExecutor`. Журнал выделен в Runtime.Core, его снимок и проверка структуры находятся в Runtime.Contracts. В [2.5](visual-lua.md) из неё вышли `VisualLua.Reader` и `LuaCommentAnchors`. В 2.4 из компоненты обоих хостов вышел `LogicCompiler`, добавился `VisualScript.HostCompiler`. В редакторе также добавился `ProjectGraphSource`. На 4.2 для обеих сборок совпали состав и размер этой группы. Пример связи для следующего разделения — `ProjectCompatibility → ScriptDocument`. Начинать выделение библиотек можно с групп, не требующих полного разрыва этой компоненты.

Остальные компоненты локальны для одной области. Их можно переносить вместе до появления реального требования разделять типы. После выделения синтаксиса группы `CalculationCompiler` и `KrlCodeEditor` вышли из крупнейшей компоненты редактора. В [KNE.Diagnostics](diagnostics.md) сохранилась взаимная связь `StartupTrace` и `StartupScope`. Этап создаёт трассу дочерних операций, а трасса открывает следующий этап. Обратная ссылка `Timing` на `RuntimeProfile` устранена. Завершение замера передаёт событие внутреннему провайдеру `RuntimeEvents`.

На 4.8 состав локальных компонент одинаков в KNE и Game. Раньше в редакторе некоторые из этих групп входили в крупнейшую компоненту.

| Владелец | Пример пары или группы | Граница переноса |
| --- | --- | --- |
| Player | OpenAlTrack ↔ CurrentDevice | Сохранить одного владельца устройства и потока |
| Editor | EditorWindowFactory ↔ MainWindow | Фабрика создаёт окно, которое использует её для подключения SDK и предпросмотра. При разделении передать окну только нужные операции |
| Editor | ScriptImportConverter ↔ RenPyParser | Переносить парсер со службой импорта |
| Runtime | TriggerSettings ↔ TriggerSignal | Данные уже в Graph. Сопоставление сигналов и разбор сочетаний WPF остаются у хоста |
| Editor | WindowsFileIcons ↔ IconHandle | Оставить владение нативным дескриптором в платформенном адаптере |
| Scripting.Graph | CalculationRules ↔ Parser | Оставить парсер с правилами проверки. В компилятор передавать разобранное выражение |
| Scripting.Compiler | VisualLuaDraft, Reader, LuaCommentAnchors | Парсер заполняет черновик, затем извлекаются комментарии. Все три типа принадлежат одной библиотеке. Обратных ссылок на приложение нет |
| KNE.Analysis | AnalysisRules, GraphRules, NarrativeAnalysis, ScriptIndex, VariableAnalysis | Оставить внутренние вызовы в библиотеке. Обратных ссылок на фасад нет |
| Language | KrlCodeEditor → BracketRenderer | Оставить интеграцию AvalonEdit и визуальные части в редакторе |
| Scripting.Lua | LuaBindings ↔ LuaMachine | Владелец VM наследует API заимствованного состояния. Обратная ссылка нужна для `nameof` в ошибке доступа после освобождения |
| Runtime.Ipc | WorkerProtocol, WorkerRequest, WorkerMessage | Кодек принимает вложенные типы сообщений. Типы и кодек остаются в одном проекте без ссылок на приложение |
| Editor | BlockLibraryPreferenceStore → BlockLibraryPreferences | Передавать снимок предпочтений без вызовов UI из хранилища |
| Editor | ProjectLifecycleEditor ↔ ProjectMetadataEditor | Общие проверки и привязки полей отделить от контролов |
| Editor | ProjectTranslationsWindow ↔ Row | Оставить модель строки с редактором переводов |
| Editor | ScriptEditor ↔ ChoiceDrag | Сохранить состояние перетаскивания в UI, в граф передавать операцию смены порядка |
| Editor | BlockAccessibility, CategoryHover, CategoryIcon, ShaderRainbow | Отделять оформление категорий вместе с обработчиками наведения |
| Editor | WelcomeAnimation ↔ WelcomeBubbles | Сохранить владение анимацией в представлении редактора |

Результат разделения проверять одновременно на двух уровнях. У нового проекта нет цикла ссылок MSBuild. У перенесённой группы типов нет обратного пути в приложении через конкретные классы, строки имён, XAML и загрузку ресурсов.
