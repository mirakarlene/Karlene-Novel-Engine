# Выбор игровой оболочки · 8.2

[План](phase-8.md) · [Владелец сессии](phase-8-owner.md) · [Матрица проверок](phase-8-checks.md) · [Карта зависимостей](dependencies.md)

На `d194265` единственное игровое окно в поставляемой сборке — WPF. Включение Lidara.UI запускает проверку совместимости. Автоматический режим пока возвращает управление WPF. При явном запросе Vulkan или OpenGL для Lidara.UI плеер сообщает о недоступности и завершается с кодом 1 до открытия игры. Рабочую фабрику подключаем после выделения вывода из стенда и проверки минимальной игры.

## Как выбрать режим

В настройках KNE откройте вторую страницу «Поведение и уведомления». Внизу блока «Поведение при запуске» расположены списки «Игровая оболочка» и «Графический API Lidara.UI». Сохраните изменения и заново запустите проект. Чтобы отключить эксперимент, выберите WPF и уберите разовые переопределения.

| Приоритет | Оболочка | API |
| --- | --- | --- |
| 1. Аргумент | `--player-shell=wpf` или `--player-shell=lidara` | `--player-api=auto`, `--player-api=vulkan` или `--player-api=opengl` |
| 2. Окружение процесса | `KNE_PLAYER_SHELL` | `KNE_PLAYER_API` |
| 3. Профиль KNE при запуске из редактора | `Editor.PlayerShell` | `Editor.PlayerApi` |
| 4. Без выбора | `wpf` | `auto` |

Значения переменных совпадают со значениями аргументов. [Разрешение конфликтов](../../src/KNE/Infrastructure/PlayerShellRequest.cs) выполняется отдельно для каждой колонки. Запрос API сам по себе оставляет WPF. Параметры проекта и `KNE_PLAYER_PRESENTATION` сохраняют прежнее назначение. Разовые параметры не записываются в профиль. Экспорт не читает выбор редактора. У worker и служебных процессов обе переменные удалены из дочернего окружения.

```powershell
# Канал управления редактора должен оставаться открытым.
.\KNE.exe --play-project 'C:\Мой проект' '0,0,1280,720' --player-shell=lidara --player-api=auto
# В каталоге экспорта используйте имя исполняемого файла проекта.
.\Game.exe --player-shell=wpf
```

В форме редактора флаги идут после трёх позиционных аргументов. Пространство `--player-` зарезервировано. Повтор, пропуск значения или неизвестный параметр эксперимента дают ошибку. Посторонний четвёртый аргумент сохраняет прежнюю диспетчеризацию. Служебные вызовы и `--verify-player` не участвуют в выборе.

## Проверка и передача владения

[PlayerRoles](../../src/KNE/PlayerRoles.cs) дожидается проекта и профиля пользователя. Обычный WPF пропускает инвентаризацию. Для Lidara.UI [проверка входов](../../src/KNE/Player/PlayerCompatibility.cs) выполняется в фоне. Для каждого файла вычисляется SHA-256 по байтам. Относительные пути с разделителем `/` и хеши образуют строки `путь пробел SHA256 LF`. Строки сортируются в порядке Ordinal, затем вычисляется SHA-256 по UTF-8. Используется обход загрузчика проекта с его исключениями для пользовательских данных. Корневой `log.txt` пропускается. Предупреждение обхода, свыше 32 файлов или файл больше 2 МиБ исключают проект из этой небольшой контрольной выборки. Эти ограничения не действуют на обычный запуск.

| Версия | Проверенные особенности | Решение для пробы |
| --- | --- | --- |
| A-min | Копия A, два init, меню, реплика, два ответа, возврат, `debug_enabled=false` | Допуск при отсутствии расширений и диагностики |
| A | Меню, диалог и возврат | WPF, доступна консоль |
| AChoice | Ветка A из 8.0 с пустым ответом и вводом | WPF, консоль и ввод |
| B | Таймер, ввод, persistent, вызов графа | WPF |
| C и Cmotion | Фон, спрайт, переход, форматированный текст, инверсия или движущийся шейдер | WPF |
| D | Большой граф с выбором | WPF |
| E | Экран SDK v1, включение кода из Lua | WPF даже с отключёнными плагинами |

A-min создаётся [временной копией](../../src/KNE.Tests/Phase8/ShellSelectionTests.cs) без изменения эталонов 8.0. Разрешение консоли по сочетанию клавиш учитывается даже при скрытой панели. Сценарии с произвольным Lua, видео, системные запросы и сторонние экраны не входят в допуск. Добавление или замена файла отменяют допуск версии. Реальная фабрика должна передавать каждую игровую операцию в `ReviewedGame.RequireAsync` до её выполнения. При неизвестной операции проверка запрашивает закрытие, ждёт освобождения и сообщает об ошибке.

Для приложения и проекта применяются политика безопасности, песочница и список отключённых исходников. Метаданные читаются однократно для пары ролей Player и Worker без загрузки DLL, выполнения Lua или регистрации SDK. Учитываются отложенные плагины. Неизвестный состав и пустой список различаются. Даже переносимое расширение пока исключает проект из пробы. Ошибочная схема или чужая роль прерывают выбор.

[Чистое решение и исполнение попыток](../../src/KNE/Player/PlayerShellSelection.cs) разделены. В автоматическом режиме каждый недоступный ресурс освобождается до следующей попытки в порядке Vulkan → OpenGL → WPF. В строгом режиме допустим только запрошенный API. Резерв возможен при отсутствии реализации или типизированном отказе подготовки поверхности. Отмена, возврат другого API, ошибка программы и исключение при фиксации владельца не повторяют запуск. После подготовки графики входы проверяются ещё раз. До передачи владельцу нет игровой сессии.

В журнале процесса `EngineDiagnostics` события «Игровая оболочка» содержат источник запуска, запрос и происхождение обеих настроек, маршрут, основание, результат и длительность в миллисекундах. `missing-implementation` означает отсутствие фабрики в сборке. Проб устройства в этом случае нет. Записи выбора отключены вместе с журналом старта релиза. В них не попадают пути, исходный код и значения переменных игры.

## Проверка

[Целевая серия](phase-8-selection-tests.csv) на Windows x64, SDK 11.0.101. Пройдено 268 тестов из 268 без пропусков, включая все 183 случая 8.1. Состав 13 нетривиальных компонент и 7 379 записей публичного API сохранился. В тестах с контролируемой фабрикой проверены порядок и освобождение ресурсов, отказ без резерва, отмена, ошибка после фиксации и повторная проверка изменённых входов. В отдельных процессах проверены A-min из редактора и экспорт E в режиме `framework_dependent` с выбором через аргумент и окружение. Наблюдатель подтвердил одно игровое окно, один worker, отсутствие переменных эксперимента у worker и наблюдателя процесса. Экспорт запускался из каталога публикации на машине разработки.

Страница настроек проверена при 1100×700 и 1500×950, снимки при 96 DPI. Проверены подписи, положение и сохранение значений, переход фокуса вперёд и назад и свойства AutomationPeer. Озвучивание диктором, реальные поверхности Lidara.UI и замеры производительности в этот шаг не входили.

Запуск из `src` в PowerShell 7 на интерактивном рабочем столе без повышения прав, с [окружением 8.0](phase-8-baseline.md).

```powershell
dotnet build KNE.slnx -c Release
$env:KNE_TEST_PROFILE = 'GPU'
$env:KNE_GPU_TEST = '1'
$env:KNE_EXPORT_SMOKE = '1'
$filter = @(
    'FullyQualifiedName~KNE.Tests.Phase8.'
    'FullyQualifiedName~KNE.Tests.Phase3.SessionTests'
    'FullyQualifiedName~KNE.Tests.Phase3.PublicSessionTests'
    'FullyQualifiedName~KNE.Tests.Phase4.RoleCompositionTests'
    'FullyQualifiedName~KNE.Tests.Phase4.PresentationTests'
    'FullyQualifiedName~KNE.Tests.Phase4.WpfAdapterTests'
    'FullyQualifiedName~KNE.Tests.Phase4.OverlayTests'
    'FullyQualifiedName~KNE.Tests.Compatibility.ReplayTests'
    'FullyQualifiedName~KNE.Tests.Compatibility.PlayerTests'
    'FullyQualifiedName~KNE.Tests.Phase6.FrameSessionTests'
    'FullyQualifiedName~KNE.Tests.GameplayRollbackPolicyTests'
    'FullyQualifiedName~KNE.Tests.GameSaveTests'
    'FullyQualifiedName~KNE.Tests.ChoicePresentationTests'
    'FullyQualifiedName~KNE.Tests.AccessibilityPresentationTests'
    'FullyQualifiedName~KNE.Tests.TextInputPresentationTests'
    'FullyQualifiedName~KNE.Tests.GameplayUiTests'
    'FullyQualifiedName~KNE.Tests.Phase4.LaunchTests'
    'FullyQualifiedName~KNE.Tests.Phase4.GameLaunchTests'
    'FullyQualifiedName~StartupErrorUiTests.EditorPlaytest'
    'FullyQualifiedName~WorkspaceLayoutRefinementsTests.SettingsPages'
    'FullyQualifiedName~KNE.Tests.Phase4.PluginPreflightTests'
    'FullyQualifiedName~KNE.Tests.Phase4.ShellPluginTests'
    'FullyQualifiedName~KNE.Tests.AccessibilityUiTests'
    'FullyQualifiedName~KNE.Tests.ProjectBrowserTests'
    'FullyQualifiedName~KNE.Tests.EngineWindowTests'
    'FullyQualifiedName~WorkspaceLayoutRefinementsTests.ShellOptions'
) -join '|'
dotnet test KNE.Tests -c Release --no-build --filter $filter --logger 'trx;LogFileName=selection.trx' --results-directory artifacts/selection
dotnet run --project tools/Kne.DependencyMap -c Release --no-build -- artifacts/selection/map --verify
foreach ($phase in 2,3,4) {
    & ./tools/Test-KnePhase2Api.ps1 -Candidate artifacts/selection/map -Phase $phase
}
```
