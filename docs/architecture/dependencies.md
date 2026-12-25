# Карта зависимостей KNE · этап 0.1

[План](README.md) · [Этап 0](phase-0.md) · [Первые библиотеки](phase-1.md) · [Циклы и способы разделения](cycles.md) · [Индекс данных](baseline/index.tsv)

Актуальный срез для [шага 8.2](phase-8-selection.md) по `d194265`. Release, Windows x64, SDK 11.0.101. [Исходная карта на .NET 10](https://github.com/mirakarlene/Karlene-Novel-Engine/tree/2c6dae855cdc8ea3a8cde48ea15e47a9c5aed8fe/docs/architecture/baseline) сохранена в истории. Карта фиксирует текущее устройство системы после выделения `KNE.Core`, `KNE.Scripting.Syntax`, `KNE.Diagnostics`, `KNE.Projects`, `KNE.Assets`, `KNE.Scripting.Graph`, `KNE.Scripting.Compiler`, `KNE.Shaders.Compiler`, `KNE.Analysis`, `KNE.Runtime.Contracts`, `KNE.Runtime.Core` и `KNE.Persistence`, а также `KNE.Scripting.Lua`, `KNE.Runtime.Ipc`, `KNE.Runtime.Presentation` и `KNE.Plugins.Contracts`. Номера строк относятся к этому срезу. Для новых ревизий нужно повторить анализ.

**Главное ограничение.** Для `Game.dll` и `KNE.dll` компилируется один набор исходников из 341 файла C# и 21 файла XAML. В него входят 117 файлов C# из Editor. Даже при запуске без редактора остаётся зависимость от его типов и ресурсов. Количество скомпилированных типов не показывает, сколько из них загружается в память или исполняется.

## Состав сборок

| Что проверено | Редактор | Плеер | Тесты |
| --- | ---: | ---: | ---: |
| Сборка | KNE | Game | KNE.Tests |
| Входные файлы C# проекта | 351 | 351 | 226 |
| Объявленные типы, включая вложенные | 504 | 503 | 292 |
| Публично доступные типы приложения | 180 | 180 | — |
| Прямые пакеты / всего разрешено | 18 / 44 | 18 / 44 | 3 / 56 |
| Пары типов с зависимостью | 2 838 | 2 831 | 3 272 |
| Из них с обращением к внутреннему API | 1 062 | 1 058 | 663 |
| Между областями приложения | 1 844 | 1 836 | — |
| Циклические компоненты типов | 13 | 13 | — |
| Типы в крупнейшей компоненте | 133 | 133 | — |

[KNE.Core](core.md) собирается отдельно из одного файла. В нём один публичный тип `KNE.PathSafety` и пять методов. [KNE.Scripting.Syntax](syntax.md) включает пять файлов с 16 типами, из них 13 публичных. Между типами 21 пара ссылок, четыре используют внутренний API. В этих двух библиотеках нет циклов. [KNE.Diagnostics](diagnostics.md) содержит два файла, девять типов, из них шесть публичных. Из 13 пар девять используют внутренний API. Внутри модуля есть одна взаимная связь `StartupTrace` и `StartupScope`. [KNE.Projects](projects.md) содержит один файл с пятью публичными типами, четырьмя парами ссылок и без циклов. Эти четыре библиотеки обходятся без пакетов и ссылок на другие проекты. [KNE.Assets](assets.md) содержит один публичный тип `KNE.ResourcePaths` и зависит только от `KNE.Core`. [KNE.Scripting.Graph](graph-document.md) содержит 57 типов в 25 файлах, из них 56 публичных. Внутри Graph 131 пара обращений и одна взаимная связь `CalculationRules` и вложенного парсера. Единственная зависимость от другой библиотеки KNE ведёт в Syntax. [KNE.Scripting.Compiler](script-compiler.md) после переноса [Visual Lua](visual-lua.md) содержит 11 файлов и 10 типов, из них восемь публичных. Внутри компилятора 14 пар обращений и одна циклическая группа из трёх типов. [KNE.Shaders.Compiler](shader-compiler.md) содержит пять публичных типов в одном файле, шесть внутренних пар обращений и ни одного цикла. На этапе 6.6 добавились ShaderKernel и метод CompileKernel для общего рендерера. [KNE.Analysis](analysis.md) содержит 30 типов в 12 файлах, из них 18 публичных. Внутри библиотеки 83 пары обращений и одна циклическая группа из пяти типов. [KNE.Runtime.Contracts](runtime-snapshots.md) содержит 39 публичных типов в девяти файлах, внутри библиотеки 41 пара обращений. В [KNE.Runtime.Core](runtime-core.md) десять публичных типов в пяти файлах и пять внутренних пар обращений. В [KNE.Persistence](persistence.md) семь типов в трёх файлах, из них шесть публичных. Внутри библиотеки девять пар обращений. В этих трёх библиотеках нет циклов. В [KNE.Scripting.Lua](scripting-lua.md) 16 типов в 13 файлах, из них десять публичных типов. Внутри библиотеки 16 пар обращений, шесть используют внутренний API. В [KNE.Runtime.Ipc](runtime-ipc.md) девять публичных типов в четырёх файлах и 19 внутренних пар обращений. В [KNE.Runtime.Presentation](runtime-presentation.md) девять публичных типов в двух файлах, 11 пар обращений внутри библиотеки и 15 к контрактам. [KNE.Plugins.Contracts](plugin-capabilities.md) содержит четыре публичных типа в одном файле, три пары внутренних обращений и не имеет внешних зависимостей за пределами .NET. Вместе с библиотеками каждому хосту доступны 379 публичных типов. [Перенаправления в метаданных](baseline/forwarders.tsv) и [обращения к библиотеке](baseline/module-uses.tsv) учитываются отдельно.

Пара — один источник → одна цель независимо от числа строк. Для тестов считаются только ссылки из тестов в KNE и шестнадцать библиотек. Внутренний доступ учитывает `internal` и `private protected` у символа или содержащего типа. Это список мест для ревизии области видимости. В нём есть вложенные типы и обращения внутри одной будущей библиотеки.

В `KNE.slnx` проект `KNE.Tests` ссылается на `KNE`, откуда транзитивно получает шестнадцать библиотек. `KNE` ссылается на `KNE.Core`, `KNE.Scripting.Syntax`, `KNE.Diagnostics`, `KNE.Projects`, `KNE.Assets`, `KNE.Scripting.Graph`, `KNE.Scripting.Compiler`, `KNE.Shaders.Compiler`, `KNE.Analysis`, `KNE.Runtime.Contracts`, `KNE.Runtime.Core`, `KNE.Persistence`, `KNE.Scripting.Lua`, `KNE.Runtime.Ipc`, `KNE.Runtime.Presentation` и `KNE.Plugins.Contracts` напрямую. Плеер собирается повторным использованием `KNE.csproj`. Инструмент построения карты располагается в `src/tools`, включён в решение и не входит в архив экспорта.

- [Входы MSBuild](baseline/build.tsv), [исходники](baseline/inputs.tsv), [пакеты с зависимостями](baseline/packages.tsv), [ссылки из метаданных PE](baseline/assemblies.tsv), [использование внешних сборок по файлам](baseline/external.tsv).
- [Типы, владельцы и части](baseline/types.tsv), [все пары с местом обращения](baseline/edges.tsv), [публичные типы и имена сборок](baseline/public-types.tsv), [публичные и защищённые члены](baseline/api.tsv). Снимок API включает сгенерированные члены объявленных типов. Совместимость двоичных плагинов нужно проверять отдельно.
- [Различия условной компиляции](baseline/conditions.tsv), [ресурсы и XAML](baseline/resources.tsv), [строковые URI](baseline/uris.tsv), [архив экспорта](baseline/archive.tsv), [рефлексия и динамическая загрузка](baseline/dynamic.tsv), [импорты из исходников](baseline/interop.tsv), [нативные файлы из пакетов](baseline/native.tsv).

## Матрица областей

Строка использует столбец. Диагональ показывает связи внутри области. Точка означает ноль. Два числа в ячейке означают редактор / плеер. `Host` — файлы в корне KNE, `Core`, `Scripting.Syntax`, `Scripting.Graph`, `Scripting.Compiler`, `Shaders.Compiler`, `KNE.Analysis`, `Diagnostics`, `KNE.Projects`, `Runtime.Contracts`, `Runtime.Core`, `Persistence`, `Scripting.Lua`, `Runtime.Ipc`, `Runtime.Presentation`, `Plugins.Contracts` и `Assets` — отдельные библиотеки, остальные области соответствуют папкам. `Projects` обозначает оставшуюся в приложении папку `KNE/Projects`. [Исходные значения с примерами](baseline/areas.tsv).

| Откуда ↓ / куда → | Host | Editor | Build | Player | Analysis | Rendering | Graphics | Runtime | Language | Projects | Infrastructure | Core | Scripting.Syntax | Diagnostics | KNE.Projects | Assets | Scripting.Graph | Scripting.Compiler | Shaders.Compiler | KNE.Analysis | Runtime.Contracts | Runtime.Core | Persistence | Scripting.Lua | Runtime.Ipc | Runtime.Presentation | Plugins.Contracts |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Host | 5 / 4 | 6 / 1 | · | 7 / 13 | 1 | · | · | 4 / 6 | · | 2 | 40 / 30 | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 1 / 0 |
| Editor | · | 260 | 15 | 2 | 10 | 29 | 49 | 94 | 46 | 112 | 39 | 14 | 13 | · | 15 | 3 | 61 | 6 | 1 | · | 14 | · | 1 | · | · | 9 | · |
| Build | · | · | 12 | 3 | · | · | 3 | 3 | · | 7 | 2 | 4 | · | · | 4 | · | · | · | · | · | · | · | · | · | · | · | · |
| Player | · | 5 | 1 | 75 / 77 | 1 | 18 | 15 | 54 | 2 | 36 | 21 | 5 | 2 | 9 | 3 | 1 | 4 | · | · | · | 17 | 2 | · | · | 4 | 11 | 7 |
| Analysis | · | · | · | · | 26 | · | 6 | 11 | 14 | 16 | 1 | 3 | 6 | · | 5 | 2 | 15 | 2 | · | 16 | 3 | · | · | · | 2 | · | · |
| Rendering | · | 3 | · | · | · | 40 | 25 | 22 | 5 | 21 | 1 | 2 | 10 | 6 | · | 3 | 9 | · | · | · | 15 | · | · | · | · | 4 | · |
| Graphics | · | 3 | · | 4 | · | 1 | 98 | 1 | 5 | 11 | 3 | 4 | 6 | 14 | · | 2 | 4 | · | · | · | · | · | · | · | · | · | · |
| Runtime | · | 34 | · | 11 | 1 | 5 | 12 | 273 | 25 | 59 | 11 | 18 | 18 | 31 | 13 | 2 | 41 | 3 | 1 | 3 | 106 | 10 | 6 | 15 | 27 | · | 14 |
| Language | · | · | · | 2 | · | 3 | 1 | 11 | 36 | 1 | 1 | 1 | 9 | · | · | · | 59 | 9 | 4 | · | · | · | · | · | · | · | · |
| Projects | · | 6 | 1 | 1 | · | 3 | 12 | 5 | 16 | 109 | 1 | 23 | 5 | 1 | 24 | 6 | 27 | · | · | 5 | 1 | · | · | · | · | · | · |
| Infrastructure | · | 4 | · | · | · | · | 3 | 5 | · | · | 60 | 3 | · | · | 1 | · | · | · | · | · | · | · | · | · | · | · | · |
| Core | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · |
| Scripting.Syntax | · | · | · | · | · | · | · | · | · | · | · | · | 21 | · | · | · | · | · | · | · | · | · | · | · | · | · | · |
| Diagnostics | · | · | · | · | · | · | · | · | · | · | · | · | · | 13 | · | · | · | · | · | · | · | · | · | · | · | · | · |
| KNE.Projects | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 4 | · | · | · | · | · | · | · | · | · | · | · | · |
| Assets | · | · | · | · | · | · | · | · | · | · | · | 1 | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · |
| Scripting.Graph | · | · | · | · | · | · | · | · | · | · | · | · | 9 | · | · | · | 131 | · | · | · | · | · | · | · | · | · | · |
| Scripting.Compiler | · | · | · | · | · | · | · | · | · | · | · | · | 11 | · | · | · | 74 | 14 | · | · | · | · | · | · | · | · | · |
| Shaders.Compiler | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 14 | · | 6 | · | · | · | · | · | · | · | · |
| KNE.Analysis | · | · | · | · | · | · | · | · | · | · | · | · | 20 | · | · | · | 40 | · | · | 83 | · | · | · | · | · | · | · |
| Runtime.Contracts | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 9 | · | · | · | 41 | · | · | · | · | · | · |
| Runtime.Core | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 15 | 5 | · | · | · | · | · |
| Persistence | · | · | · | · | · | · | · | · | · | · | · | 2 | · | · | 1 | · | · | · | · | · | 7 | · | 9 | · | · | · | · |
| Scripting.Lua | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 3 | 5 | · | 16 | · | · | · |
| Runtime.Ipc | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 2 | · | · | · | 19 | · | · |
| Runtime.Presentation | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 15 | · | · | · | · | 11 | · |
| Plugins.Contracts | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | 3 |

10 областей приложения входят в одну сильно связную компоненту. Из приложения Core получает ссылки из 10 областей, Scripting.Syntax из восьми, Diagnostics из пяти, Scripting.Lua из одной, Runtime.Ipc из трёх, Runtime.Contracts из шести, Runtime.Core и Persistence из двух каждая, KNE.Projects и Assets из семи каждая, Scripting.Graph из восьми, Scripting.Compiler из четырёх, Shaders.Compiler и KNE.Analysis из трёх каждая. Между библиотеками есть одна пара `Assets → Core`, девять пар `Scripting.Graph → Scripting.Syntax`, 74 пары `Scripting.Compiler → Scripting.Graph`, 11 пар `Scripting.Compiler → Scripting.Syntax`, 14 пар `Shaders.Compiler → Scripting.Graph`, 40 пар `KNE.Analysis → Scripting.Graph` и 20 пар `KNE.Analysis → Scripting.Syntax`. Девять пар связывают `Runtime.Contracts → Scripting.Graph`, ещё 15 — `Runtime.Core → Runtime.Contracts`. У Persistence две пары обращений к Core, семь к Runtime.Contracts и одна к KNE.Projects. У Scripting.Lua пять пар обращений к Runtime.Core и три к Runtime.Contracts. У Runtime.Ipc две пары обращений к Runtime.Contracts. Из Runtime.Presentation в Runtime.Contracts идут 15 пар. К Plugins.Contracts обращается Host и Runtime. Editor, Player и Rendering используют Runtime.Presentation для представления и координат. Обратных ссылок нет. Простое превращение каждой папки в проект создаст циклы `ProjectReference`. Например, `ProcessGameSession` использует `EditorPreviewSource`, а редактор запускает сессии. Сначала выделяем данные предпросмотра, оставляя создание и управление окнами в приложении.

## Библиотеки этапов 1–4

В [4.2](launch-roles.md) четыре группы исполнителей и `HostBinary` вошли в архив экспорта. `EditorRole` компилируется только для KNE. В сторону Host больше нет ссылок из других областей. Состав пакетов и связи с библиотеками сохранились.

В [4.3](runtime-presentation.md) расчёт видимых символов переехал в `DialogueReveal`. После [подключения плеера](wpf-player.md) и [предпросмотра](editor-preview.md) от каждого хоста в Runtime.Presentation идут 24 пары, из тестов ещё 26. Каждый хост обращается к Runtime.Contracts в 156 парах, к Runtime.Core в 12, к Persistence в семи, к Scripting.Lua в 15 и к Runtime.Ipc в 33. Для тестов соответственно 174, 15, девять, четыре и 34 пары. К [Plugins.Contracts](plugin-capabilities.md) из каждой роли идут 15 пар, из тестов десять. На Graph в каждом хосте приходится 220 пар, на Scripting.Compiler — 20, на Shaders.Compiler — шесть, на KNE.Analysis — 24. В тестах соответственно 397, девять, пять и 15. Список сцен для библиотеки формул читает `ProjectGraphSource` в области Projects.

Все типы из [последнего списка кандидатов](https://github.com/mirakarlene/Karlene-Novel-Engine/blob/3bbb5fa55af2114da7bcd1ff1fef2188b7e5b633/docs/architecture/baseline/candidates.tsv) перенесены. Фактических потребителей показывает [таблица обращений](baseline/module-uses.tsv). На `KNE.Assets` приходятся 19 пар в каждом хосте и четыре пары в тестах. `ResourcePaths` использует `PathSafety`.

В [пилоте DI](sessions.md) только `Player/PlayerSessions.cs` обращается к API контейнера. `Microsoft.Extensions.DependencyInjection` подключён к хосту, тесты получают пакет транзитивно.

## Границы, которые не видны в ProjectReference

| Граница | Обязательное условие при переносе |
| --- | --- |
| Составной тип | В каждой роли хоста 15 типов объявлены в нескольких исходных файлах. У `GameWindow` 27 частей, `ScriptEditor` 23, `MainWindow` 22, `LuaRuntime` 21, `PluginMetadata` две. Оставить все части одного типа и генерируемую часть XAML в одной сборке либо сначала выделить самостоятельный сервис |
| Роли процесса | [LaunchSelection](launch-selection.md) выбирает роль. [Исполнители](launch-roles.md) получают решения в прежних точках входа. `HostBinary` определяет исполняемый файл и сборку ресурсов. WPF-хост владеет завершением и принимает новое окно при перезапуске |
| IPC | [KNE.Runtime.Ipc](runtime-ipc.md) обменивается строками JSON в UTF-8 по потокам хоста и worker. Сохранять `WorkerRequest`, `WorkerMessage`, `SessionSnapshot`, корреляцию Id и вложенный ответ `system_result`. Проверять последовательность inspect_opening → prepare_opening → start, отмену и restore. Логи не должны повредить канал |
| Данные | Проверять неизвестные JSON-поля, версию формата, порядок init, сопоставление Lua/KRL с графом, значения перечислений, отпечаток, replay, откат и `GameCheckpoint`. Разделить интерфейс `IGameSession`, данные и `GameSaveStore` до переноса хранилища |
| Экспорт | `BuildSource.targets` упаковывает 501 файл и опись `kne-source.files` в `KNE.BuildSource.zip`. `GameBuildExporter` проверяет опись и создаёт `KnePlayer.props` в `src/KNE`. Для новой библиотеки нужно [зарегистрировать проект и его дополнительные входы](phase-1.md#11-сначала-научить-экспорт-собирать-несколько-проектов). В `Game.dll` остаются `KNE.Player.json`, а по профилю также ключ, кеш и архив игры. Сохранить раздельную поставку исходников движка и игровых данных |
| Ресурсы | `App.xaml` и `Player/GameWindow.xaml` используют `Editor/Themes/ScrollChrome.xaml`. Плеер и предпросмотр используют `Rendering/RuntimeTextInputStyles.xaml`. В C# есть абсолютные `/KNE;component/`. Перед сменой сборки проверить относительные URI, BAML, словари, локализацию и чтение встроенных ресурсов по типу владельца |
| Плагины | `PluginDescriptor` передаёт требования к оболочке. Разрешения и регистрация остаются у хоста. `CSharpPluginCompiler` добавляет ссылки на сборки `IKnePlugin`, `PluginDescriptor`, `PathSafety`, `LuaSource`, `ProjectConfiguration`, `ResourcePaths`, `ScriptNodeKind` и `ScriptCompiler` и загружает результат Roslyn через выгружаемый `AssemblyLoadContext`. `PluginDeclarations` читает версию сборки. `PluginEditorTab` и `PluginGameScreen` возвращают `FrameworkElement`. [Привязки WPF в 4.7](plugin-sdk.md) проверены отдельно для команд редактора и игровых экранов. WPF удерживает собственные типы контролов из расширений |
| Вызовы по имени | `LuaRuntime` и `LuaPluginModule` передают имена части методов в `LuaBindings.Register`. `LuaMachine.BindScript` получает делегаты. Инспектор стилей использует `GetProperty`. До переименований проверить строки, имена методов и сигнатуры на рабочих сценариях |
| Нативный код | 68 объявлений P/Invoke. Для графики используется SDL2, для аудио — SDL3, SDL3_mixer и OpenAL Soft. Проверять отдельно `lua54.dll`, `libSkiaSharp.dll`, `cimgui.dll` и `libveldrid-spirv.dll`. Перечень файлов пакетов отличается от списка системных импортов и реально загруженных DLL |
| Графика | `GraphicsSprite` содержит WPF Rect, `GraphicsFrame` использует Veldrid. Разделить данные сцены и представление. Проверять захват WPF, выгрузку GPU → CPU, D3DImage и запасной WriteableBitmap отдельно от выбора API. Измерения относятся к этапу 0.3 |
| Лицензии | Поставлять исходники движка с `LICENSE` и `LICENSE-EXCEPTION`. Новый самостоятельный UI под MIT не должен ссылаться на KNE и наследовать зависимости редактора. Проверять происхождение переносимых материалов |

## Проверка среза

- Повторная сборка шестнадцати библиотек, редактора, тестов и плеера в чистом каталоге дала такой же индекс SHA-256. Совпали все таблицы данных (22) и сам индекс. Из таблиц данных только подробный журнал внутренних обращений остаётся локальным.
- Для графа проверены отдельные и связанные циклы, однонаправленный мост между ними и обратный порядок обхода. Для обеих сборок проверены все значения матрицы 27 × 27 по `areas.tsv`.
- [Этап 2.0](graph-baseline.md) добавил три файла и 40 пар обращений из тестов. По сравнению с [этапом 1.7](sessions.md) API, зависимости между типами в обоих хостах и опись экспортируемых исходников не изменились.

## Воспроизведение

В Windows с .NET 11 SDK и Git из каталога `src` выполнить команды в PowerShell. Нужен доступ к пакетам NuGet или заполненный локальный кеш. Для каждого прогона указывать новый выходной каталог.

```powershell
dotnet run --project tools/Kne.DependencyMap -c Release -- --self-test
dotnet run --project tools/Kne.DependencyMap -c Release -- artifacts/architecture-01 --verify
```

[Инструмент](../../src/tools/Kne.DependencyMap/Program.cs) берёт **отслеживаемые файлы из HEAD** через git archive, собирает временную копию шестнадцати библиотек, редактора и тестов, извлекает реальный встроенный архив и вызывает `CreatePlayerProperties`. Для плеера используется `framework_dependent`, win-x64 и минимальный манифест для компиляции. Это проверка сборки. Игра не запускается. Необязательные зашифрованные ресурсы, MSIX, single-file, горячая загрузка и тестирование старых проектов требуют отдельных проверок.

Для каждого проекта MSBuild после Build отдаёт Compile, ReferencePathWithRefAssemblies, DefineConstants, LangVersion, ссылки и ресурсы. Инструмент разбирает фактический target из project.assets.json и читает метаданные готовых DLL. Roslyn привязывает имена с учётом XAML и сгенерированных файлов. При ошибках привязки анализ прерывается. Источники рёбер ограничены написанными в проекте файлами C#. Учитываются ссылки на именованные типы и владельцев членов, конструкторы, атрибуты, индексаторы и операторы. У обобщений используется исходное определение. Самоссылки исключены. Неявные вызовы компилятора, содержимое внешних плагинов и цели, вычисляемые во время исполнения, полностью статически не разрешаются.

`Build` обозначает вариант сборки или их объединение. `At` указывает один пример использования относительно `src/KNE.Assets`, `src/KNE.Core`, `src/KNE.Runtime.Core`, `src/KNE.Runtime.Presentation`, `src/KNE.Plugins.Contracts`, `src/KNE.Runtime.Ipc`, `src/KNE.Persistence`, `src/KNE.Scripting.Lua`, `src/KNE.Runtime.Contracts`, `src/KNE.Scripting.Syntax`, `src/KNE.Scripting.Graph`, `src/KNE.Scripting.Compiler`, `src/KNE.Shaders.Compiler`, `src/KNE.Analysis`, `src/KNE.Diagnostics`, `src/KNE.Projects`, `src/KNE` или `src/KNE.Tests`. `InternalAt` — один пример обращения, зависящего от видимости внутри сборки. Подробные места обращений сохраняются локально в `internal.tsv`. Индекс с SHA-256 фиксирует все таблицы, включая эту. Проверка `--verify` сравнивает набор файлов и строки с эталоном. Переносы CRLF/LF в рабочей копии не влияют на сравнение. Для исследования новой ревизии запускать без `--verify` и анализировать различия до изменения эталона. Изменение SDK, версии зависимости или позиции строки также может менять снимок.

Пример поиска потребителей конфигурации после переноса модели проекта из `src`.

```powershell
Import-Csv ../docs/architecture/baseline/edges.tsv -Delimiter "`t" |
    Where-Object Target -eq 'KNE.ProjectConfiguration' |
    Select-Object Build, Source, At, InternalAt
```
