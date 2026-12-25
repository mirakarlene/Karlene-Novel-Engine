# 8.0. Эталоны штатного WPF-плеера

25 декабря 2026 года · `migration/modular-kne` · [план](phase-8.md) · [матрица](phase-8-checks.md) · [условия измерений](phase-8/machine.json)

Базовая ревизия игры `4e28d0b`. Оболочка WPF, .NET SDK 11.0.101, среда выполнения 11.0.1, Release x64. В этом шаге штатный выбор плеера и содержимое поставки сохраняются. Новые средства измерения работают только с временной копией.

## Контрольные входы

| Задача | Вход и способ проверки |
| --- | --- |
| Запуск и возврат | [A](../../src/KNE.Tests/Compatibility/Fixtures/A/) проверяет порядок двух скриптов init. В каждой записи после десятого возврата ожидается ещё одна подготовка без старта игры. Итого 11 пар inspect/prepare и 10 пар start/advance |
| Минимальная игра с выбором | [Тест окна](../../src/KNE.Tests/Phase8/PlayerReferenceTests.cs) дополняет временную копию A. За два старта используются разные выходы и имена. Проверяются пустая подпись, ответ в текущей сессии, история и возврат в доступное меню |
| Ввод, время, слот | [B](../../src/KNE.Tests/Compatibility/Fixtures/B/) в замерах заканчивается на первом выборе. [Отдельное воспроизведение](../../src/KNE.Tests/Compatibility/ReplayTests.cs) доходит до таймера, ввода, persistent, графа, восстановления старого слота и отката |
| Шейдер | [C](../../src/KNE.Tests/Compatibility/Fixtures/C/) используется с реальным фоном и спрайтом. В Cmotion на копии заменяется ShaderInvert на ShaderScanlines. [Полная запись сцены](phase-6/references/) сохраняет слой, выбор, смену шейдера, восстановление и возврат |
| Ограничения | [Роли и отказы](../../src/KNE.Tests/Phase4/RoleCompositionTests.cs) проверяют WPF-расширение E, неполный набор, несовместимую версию, отмену и отказ экрана после команды. Проверки реальной фабрики Lidara.UI появятся с ней на следующих шагах |

[Действия A–E](phase-8/sessions.json) повторяют существующие маршруты [сессий](../../src/KNE.Tests/Phase3/Baseline/). Окна, Lua и замеры производительности проверяются раздельно. Прохождение нескольких тестов не доказывает, что автономный плеер выполнил все действия за один старт.

### Интерфейс

[Две независимые записи](phase-8/records.csv) сопоставляются с [исходными кадрами](phase-7/references/) на ширинах 640 и 1280. Повторно хранить идентичные PNG не требуется. На каждую ширину приходится 26 состояний, включая игровые экраны, локальный предпросмотр и редакторские контроли. Для JSONL нормализуются только переводы строк. Воспроизведение отклоняет пропуск события, лишнюю команду, неверную публикацию, геометрию, выделение и шрифт. Условия этой пробы описаны [отдельно](phase-8/ui.json). Системный ввод и озвучивание в неё не входят.

## Как читать пары

[Журнал запусков](phase-8/runs.tsv) содержит идентификаторы процессов, отпечатки входов, размеры окна и DPI. На каждом из трёх проектов выполнено пять пар для каждого из двух способов запуска. В нечётном раунде первым идёт самостоятельный экспорт `framework_dependent`, в чётном первым запускается проект из редактора (`vm`). Обе половины пары используют один код, новый процесс и раздельные данные. `first` и `repeat` обозначают порядок. Системные и драйверные кеши не сбрасывались.

[Сценарий замеров](../../src/tools/Kne.Baseline/Run-PlayerReference.ps1) в архиве перенаправляет локальные каталоги KNE в отдельный профиль. Исходная версия точек входа плеера сохраняется. Кеши профиля не переносятся между запусками. Нагрузка включает измеритель, обработку событий и захват Windows Graphics Capture. Для Cmotion предусмотрены секунда простоя, первое применение эффекта, две секунды прогрева и десять секунд движения.

- `process_visible` означает обнаружение видимого окна WPF, `process_menu` — обнаружение доступной кнопки старта. Они не измеряют физическое появление меню на дисплее. `process_line` у B отмечает достижение выбора в сессии.
- `shader_publish` и `shader_visible` отсчитываются от команды перехода к эффекту до публикации и до первого изменения в захвате после неё. Интервалы изменений и публикаций хранятся отдельно. Время подготовки редактора не входит во время запуска процесса плеера.
- `combined_private` суммирует Private Bytes плеера и worker на одной контрольной точке. Редактор учтён отдельно. Указанные значения видеопамяти относятся к процессу плеера. Пустое значение датчика не заменяется нулём.
- В [парах](phase-8/pairs.csv) разность вычислена как `repeat − first`. В [границах](phase-8/bounds.csv) приведены медианы двух позиций, медиана разностей и максимальная абсолютная разность среди пяти пар. Превышение последней или ухудшение во всех пяти парах требует разбора. Порог не разрешает терять действия или кадры. Перед сравнением на другой машине, при изменении датчика или профиля нужно снять A/A заново.

## Результаты

Целевые тесты профиля GPU прошли без пропусков, 165 из 165. Проверены [тесты совместимости](phase-8/tests.csv), включая полную последовательность с выбором и историей в одном WPF-окне, и воспроизведение записей A–E. Сырые данные основной серии содержат 60 запусков, 4 160 значений метрик и 980 сопоставленных запросов IPC. В каждом из 20 запусков A проверены десять возвратов. В запусках Cmotion зарегистрированы OpenGL и путь `bitmap`. Экран 3840 × 2160, 120 Гц, масштаб 150 %, видеокарта RTX 5070 Ti. В таблице приведены медианы пяти первых и пяти повторных запусков.

| Метрика | Экспорт | Из редактора |
| --- | ---: | ---: |
| A, процесс → доступное меню, мс | 700,3 / 700,2 | 783,0 / 775,0 |
| A, старт → реплика, мс | 76,5 / 73,3 | 75,5 / 72,9 |
| A, Private Bytes при открытии меню, МиБ | 173,4 / 172,5 | 173,5 / 173,1 |
| A, Private Bytes после десяти возвратов, МиБ | 193,1 / 192,6 | 192,5 / 193,7 |
| B, процесс → выбор, мс | 754,2 / 745,4 | 759,9 / 796,4 |
| Cmotion, первая публикация шейдера, мс | 528,6 / 509,6 | 567,7 / 552,5 |
| Cmotion, команда → первое видимое изменение, мс | 603,5 / 604,4 | 643,4 / 624,6 |
| Cmotion, Private Bytes с первым эффектом, МиБ | 358,2 / 358,3 | 358,3 / 358,9 |
| Cmotion, Private Bytes в конце движения, МиБ | 489,9 / 491,3 | 490,0 / 489,0 |
| Cmotion, выделенная память GPU при первом эффекте, МиБ | 103,9 / 103,9 | 103,9 / 103,9 |
| Cmotion, общая память GPU при первом эффекте, МиБ | 35,9 / 35,9 | 35,9 / 35,9 |
| Cmotion, изменения изображения в секунду | 22,54 / 22,97 | 22,58 / 22,35 |
| Cmotion, p95 интервала публикаций, мс | 52,37 / 50,33 | 49,17 / 51,48 |
| Cmotion, p95 интервала видимых изменений, мс | 74,99 / 66,67 | 64,38 / 75,00 |
| Cmotion, растеризация WPF на публикацию, мс | 38,21 / 37,10 | 38,39 / 38,65 |

В [SceneShaderPresenter](../../src/KNE/Rendering/SceneShaderPresenter.cs) измерение `shader.wpf.rasterize` охватывает `capture.Render(target)`. В основной серии это самая дорогая часть повторного захвата. На `CopyPixels` пришлось около 0,3 мс, на чтение из GPU около 4 мс на публикацию. В каждую сторону передавалось около 8 МиБ. Общий интервал захвата включает растеризацию и копирование, поэтому складывать его с ними нельзя. При сравнении с общей GPU-целью нужно проверить исчезновение этих операций по счётчикам и сопоставить видимые изменения. Разность двух снимков памяти за десять секунд не доказывает утечку.

### Проверка порядка и решение

В основной серии из редактора p95 видимых изменений во второй позиции был хуже во всех пяти парах. В [независимом повторе](phase-8/control.csv) на тех же исполняемых файлах без чередования с экспортом разности составили +8,33, −16,66, −10,62, +8,03 и +0,015 мс. Медиана парной разности +0,015 мс. Медианы позиций 75,01 и 66,67 мс. Порядок вычисления важен. Устойчивый знак не воспроизвёлся, причина разброса не установлена. Сохраняем [сырой повтор](phase-8/control.zip) отдельно. Ни одна пара исходной серии не заменена. Перед выводами о преимуществе кандидата повторить A/A и прямой и обратный порядок на одной ревизии.

Исходные проверки 8.0 позволяют переходить к выделению владельца окна на шаге 8.1. Работу Lidara.UI в штатной роли на этом шаге не проверяли. Отдельно остаются физический ввод, системный IME, озвучивание, второй монитор, другие классы GPU, Wine, Proton и остальные профили поставки. Проверка целостности отвергла изменённый `pairs.csv` до распаковки. Оба отчёта воспроизведены без запуска игры. Для полных профилей CI и GPU потребуется отдельный прогон.

## Воспроизведение

Из `src` в PowerShell 7.4+ на Windows с .NET 11. Для повторного анализа сохранённого пакета достаточно SDK, восстановленных зависимостей и новой папки вывода. WPF, редактор и графический драйвер при этом не запускаются.

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$p = 'tools/Kne.Baseline'
& "$p/PlayerReference.ps1" -Package ../docs/architecture/phase-8 -Output artifacts/check-80
dotnet run --file tools/Kne.SceneReference/Full/Replay.cs -- ../docs/architecture/phase-6/references
```

Для новой записи нужны [условия стенда](../../src/tools/Kne.Baseline/README.md), свободный интерактивный рабочий стол, MSVC x64 и Windows SDK. Запускать по очереди, без параллельной нагрузки, в отдельном процессе PowerShell без настроек эксперимента. Тесты брать из ревизии со сценарием этапа 8.0. Для проверки исторической базы параметры `-Revision` указывают на исходный код игры до добавления проверок. Для другого замера передать одну и ту же новую ревизию в обе пробы. Папка `$out` должна быть новой.

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$out = (New-Item -ItemType Directory artifacts/new-80).FullName
$p = 'tools/Kne.Baseline'
$rev = '4e28d0b'
& tools/Kne.UiReference/Run.ps1 -Revision $rev -Output "$out/ui" -Mode reference
& "$p/Run-PlayerReference.ps1" -Revision $rev -Output "$out/series"
$control = (New-Item -ItemType Directory "$out/control").FullName
Push-Location "$out/series/tree/src"
try {
    $env:KNE_REFERENCE_HOME = "$control/build-profile"
    $env:KNE_WGC_ALL = '1'
    & "./$p/bin/Release/net11.0-windows/Kne.Baseline.exe" "$control/Cmotion" Cmotion vm 5 10
    dotnet run --file "$p/Report.cs" -- (Get-Content "$out/series/report/revision.txt") "$control/report" "$control/Cmotion"
} finally {
    Pop-Location
    Remove-Item Env:KNE_REFERENCE_HOME, Env:KNE_WGC_ALL
}
$env:KNE_TEST_PROFILE = 'GPU'
$env:KNE_GPU_TEST = '1'
$filter = 'FullyQualifiedName~KNE.Tests.Phase8.|FullyQualifiedName~KNE.Tests.Phase3.SessionTests|FullyQualifiedName~KNE.Tests.Phase3.PublicSessionTests|FullyQualifiedName~KNE.Tests.Phase4.RoleCompositionTests|FullyQualifiedName~KNE.Tests.Phase4.PresentationTests|FullyQualifiedName~KNE.Tests.Phase4.WpfAdapterTests|FullyQualifiedName~KNE.Tests.Phase4.OverlayTests|FullyQualifiedName~KNE.Tests.Phase4.LaunchTests.DispatchInputs|FullyQualifiedName~KNE.Tests.Phase4.LaunchTests.FailedWindow|FullyQualifiedName~KNE.Tests.Compatibility.ReplayTests|FullyQualifiedName~KNE.Tests.Compatibility.PlayerTests|FullyQualifiedName~KNE.Tests.Phase6.FrameSessionTests|FullyQualifiedName~KNE.Tests.GameplayRollbackPolicyTests|FullyQualifiedName~KNE.Tests.GameSaveTests|FullyQualifiedName~KNE.Tests.ChoicePresentationTests|FullyQualifiedName~KNE.Tests.AccessibilityPresentationTests|FullyQualifiedName~KNE.Tests.TextInputPresentationTests|FullyQualifiedName~KNE.Tests.GameplayUiTests'
dotnet test KNE.Tests -c Release --filter $filter --logger 'trx;LogFileName=routes.trx' --results-directory $out
& "$p/PlayerReference.ps1" -Package "$out/package" -Series "$out/series" -Control "$out/control" -Ui "$out/ui" -Tests "$out/routes.trx"
& "$p/PlayerReference.ps1" -Package "$out/package" -Output "$out/replay"
```

Пакет содержит [контрольные суммы](phase-8/SHA256SUMS), [сырые события](phase-8/raw.zip), [перечень тестов](phase-8/tests.csv) и компактные таблицы. Извлечение и расчёт выполняются в новом каталоге. Временные сборки, копии проектов, полные TRX и дубликаты PNG не входят в пакет.
