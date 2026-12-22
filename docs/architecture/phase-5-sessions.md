# 5.8. Плеер и предпросмотр на живых сессиях

[План](phase-5.md) · [Протокол](phase-5-checks.md) · [Память](phase-5-memory.md) · [Материалы проверки](phase-5/sessions)

22 декабря 2026 года, ветка `migration/modular-kne`. База `12bf605`, управление временем жизни `67ad96a`, интеграция `6803862`. Подключён изолированный графический клиент к игровым сессиям KNE. Обычный запуск плеера, окна редактора и экспорт остаются на прежнем маршруте. Проверка охватывает контрольную сцену C. Переключение пользовательской оболочки по плану относится к этапу 8.

## Граница процессов

1. [Windows-стенд](../../src/KNE.Tests/Phase5/GraphicsTransport.cs) проверяет хеши файлов и создаёт две временные копии [C](../../src/KNE.Tests/Compatibility/Fixtures/C). У C заведомо нет плагинов. До выполнения игровых команд [RoleShell](../../src/KNE/Runtime/Plugins/RoleShell.cs) выбирает переносимую оболочку, графический клиент открывает два окна и подтверждает контрольный вывод текста и примитивов.
2. Плеер получает один ProcessGameSession через PlayerComposition. Стенд сверяет PID рабочего процесса при каждом ответе. Вторую копию запускает локальный LuaRuntime с параметрами интерактивного предпросмотра, без плагинов. Запуск Lua в тестовом процессе ограничен проверенной фикстурой. Изоляция пользовательских черновиков в редакторе сохранена.
3. [Транспорт 4.9](../../src/KNE.Tests/Phase4/PresentationTransport.cs) проверяет порядок запросов до передачи команд. На каждом источнике выполняются ровно Start, Advance, Advance. Абсолютные пути изображений проверяются относительно своей копии через PathSafety и ResourcePaths. В графический процесс передаются снимки с идентификаторами ресурсов. Тестовые изображения, тема и граф эффекта входят в комплект стенда.
4. [Графический клиент](../../src/tools/Kne.GraphicsPrototype/WindowProbe/SessionProbe.cs) сравнивает два живых потока с [записью 5.0](phase-5/references/C-1280/session.json). Отдельно проверяет идентичность фреймов, одноразовые эффекты, логические команды, время и проекцию. Повторный показ не обращается к Lua. В диагностических режимах клиент повторно рисует запись на каждой цели и сравнивает её с живым выводом. В обычном режиме auto чтение пикселей отключено после проверки готовности каждой цели.
5. Закрытие предпросмотра инвалидирует ожидающую публикацию. Проверка позднего ответа использует контролируемую задержку. Плеер после этого продолжает вывод. Перед завершением тест проверяет неизменность сценария предпросмотра, освобождение ресурсов и выход графического клиента и рабочего процесса. У графического клиента нет кода запуска Lua-worker.

## Результаты

Все четыре маршрута прошли. В каждом участвовали Windows-стенд, один визуальный процесс с двумя окнами и один Lua-worker. Строки в таблице ведут к отчётам о сессиях и завершении процессов.

| Маршрут | Плеер | Предпросмотр | Процессы |
| --- | --- | --- | --- |
| [vk](phase-5/sessions/vk/session-report.json) | Vulkan | Vulkan | [Завершены](phase-5/sessions/vk/transport.json) |
| [gl](phase-5/sessions/gl/session-report.json) | OpenGL | OpenGL | [Завершены](phase-5/sessions/gl/transport.json) |
| [reserve](phase-5/sessions/reserve/session-report.json) | Отказ текста Vulkan до Start, затем OpenGL | OpenGL | [Завершены](phase-5/sessions/reserve/transport.json) |
| [auto](phase-5/sessions/auto/session-report.json) | Vulkan, после подтверждения эффекта переход на OpenGL | Остался Vulkan | [Завершены](phase-5/sessions/auto/transport.json) |

Отказы введены программно. [Журнал auto](phase-5/sessions/auto/trace.txt) показывает отказ после отправки команд, отказ текста при повторной попытке Vulkan и успешный запуск GL. Плеер сохранил время 125 мс, предпросмотр продолжил с 375 мс. Это управляемые часы. Инверсия сцены C статична, визуальная проверка фаз движения относится к [5.6](phase-5-effects.md).

| Подтверждение | Эффекты | Команды | Плеер 1280 × 720 | Предпросмотр 960 × 540 |
| --- | --- | ---: | --- | --- |
| Start | Clear | 18 | [Диалог](phase-5/sessions/vk/dialogue.png) | [Диалог](phase-5/sessions/vk/preview-1.png) |
| Advance | None | 19 | [Инверсия](phase-5/sessions/vk/effect.png) | [Инверсия](phase-5/sessions/vk/preview-2.png) |
| Advance | Clear | 0 | [Очистка](phase-5/sessions/vk/menu.png) | [Очистка](phase-5/sessions/vk/preview-3.png) |

Размеры указаны в пикселях. Коэффициенты проекции 1 и 0,75. При возврате в меню проверяется завершение с очисткой сцены. Сам интерфейс главного меню здесь не реализован. [Логические команды](phase-5/sessions/input.json) совпали во всех режимах. Сопоставление Vulkan с [явным GL](phase-5/sessions/diff-gl.txt) и [резервным GL](phase-5/sessions/diff-reserve.txt) дало 12 проверок без отклонений выше 1 на канал. Обе пары кадров очистки совпали точно. Различия с WPF из [5.6](phase-5-effects.md) остаются открытыми.

Для отсутствующего обработчика экрана тест подаёт копию подтверждённого снимка с неизвестным экраном. Проверяет отказ до частичного показа и сохранность исходного состояния. [Проверки композиции](../../src/KNE.Tests/Phase4/RoleCompositionTests.cs) охватывают WPF-зависимость, неизвестный состав расширений и восстановление получателя. В живую сцену C сторонние плагины не добавлялись.

Прошли 31 тест графического стенда, 29 тестов получателя, композиции, независимых потребителей и экспорта KNE, 12 оконных тестов WPF и четыре [живых маршрута](../../src/KNE.Tests/Phase5/GraphicsSessionTests.cs). Оконные проверки включали закрытие ожидающего предпросмотра при смене вкладки и закрытие с активным шейдером. Это целевые наборы. Полный прогон решения и итоговая парная серия 5.9 сюда не входят.

## Воспроизведение и откат

Из `src` в отдельном PowerShell 7 на интерактивном рабочем столе Windows x64, с .NET 11 и Vulkan SDK. [Скрипт](../../src/tools/Kne.GraphicsPrototype/WindowProbe/Test-Sessions.ps1) включает живые тесты только для своего запуска. Для нестандартной установки SDK передать `-SdkBin`. Выходной каталог должен быть новым.

```powershell
$out = "artifacts/live-$([Guid]::NewGuid().ToString('N'))"
pwsh -NoProfile -File tools/Kne.GraphicsPrototype/WindowProbe/Test-Sessions.ps1 -Output $out
dotnet test tools/Kne.GraphicsPrototype/Tests/Kne.GraphicsPrototype.Tests.csproj -c Release
dotnet test KNE.Tests/KNE.Tests.csproj -c Release --filter 'FullyQualifiedName~Phase4.ReceiverTests|FullyQualifiedName~Phase4.RoleCompositionTests|FullyQualifiedName~Foundation_ConsoleConsumerRunsWithoutDesktopFramework|FullyQualifiedName~EmbeddedPlayer_ContainsAllEngineSourcesAndNoGameData'
$env:KNE_GPU_TEST = '1'
dotnet test KNE.Tests/KNE.Tests.csproj -c Release --filter 'FullyQualifiedName~Phase4.PresentationTests|FullyQualifiedName~Phase4.PreviewAdapterTests|FullyQualifiedName~Phase4.PreviewGpuTests'
```

Для отката убрать интеграцию 5.8 и её отчёты, вернуть стенд к `67ad96a` и повторить [проверки восстановления](phase-5-recovery.md#воспроизведение-и-откат). Проекты и сохранения не мигрируют.
