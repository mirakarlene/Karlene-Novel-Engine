# Запись и проверка интерфейса WPF

[Результат 7.0](../../../docs/architecture/phase-7-baseline.md) · [Протокол](../../../docs/architecture/phase-7-checks.md)

Все команды выполняются из `src`. Проверка готовых записей требует PowerShell 7 и SDK .NET 11. GPU, сборка KNE и активный сеанс Windows при чтении не требуются. Код стенда остаётся под GPL. В будущие пакеты UI он не входит.

```powershell
$ui = 'tools/Kne.UiReference'
pwsh -NoProfile -File "$ui/Verify.ps1"
dotnet run --file "$ui/Replay.cs" -- ../docs/architecture/phase-7/references
```

Первая команда проверяет также хеши входов и результатов. Вторая применяет правила к последовательности, проверяет изображения и шесть испорченных копий в памяти для каждого размера. Второй аргумент после `--` позволяет передать другой комплект с такой же структурой. Для сравнения только основной пары можно использовать её два каталога без `inspection`. Первый аргумент определяет обязательные записи. Эталон никогда не изменяется во время сверки.

## Записать заново

Для повторения нужен полный Git с историей `b64269a` и `54b8baa`, Windows x64, PowerShell 7, .NET 11, установленный Segoe UI. Для побайтовой сверки использовать окружение и DPI из [манифеста](../../../docs/architecture/phase-7/manifest.json). Запускать последовательно на разблокированной системе без других нагрузочных тестов. Использовать короткий новый путь на диске с местом под три архива исходников и их сборки. `Run.ps1` готовит отдельную копию, добавляет пробу в тестовый проект и делает класс с WPF-помощниками частичным только там.

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$out = (New-Item -ItemType Directory artifacts/ui-70).FullName
$ui = 'tools/Kne.UiReference'
$p = 'tools/Kne.GraphicsPrototype/WindowProbe'
dotnet build KNE.slnx -c Release
dotnet run --file tools/Kne.GraphicsPrototype/UiBoundary.cs
dotnet run --file tools/Kne.SceneReference/Full/Replay.cs -- ../docs/architecture/phase-6/references
$env:KNE_TEST_PROFILE = 'CI'
$env:KNE_GPU_TEST = '0'
dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~EngineWindowTests|FullyQualifiedName~GameplayUiTests|FullyQualifiedName~ChoicePresentationTests|FullyQualifiedName~TextInputPresentationTests|FullyQualifiedName~ScenePreviewUiTests|FullyQualifiedName~AccessibilityUiTests|FullyQualifiedName~AccessibilityPresentationTests|FullyQualifiedName~InlineTextFormattingTests|FullyQualifiedName~GameplayRollbackPolicyTests|FullyQualifiedName~GameSaveTests|FullyQualifiedName~ScreenLayoutsTests|FullyQualifiedName~PluginSdkPresentationTests|FullyQualifiedName~Compatibility.PlayerTests.A_Menu|FullyQualifiedName~Compatibility.PlayerTests.C_Scene|FullyQualifiedName~Compatibility.ReplayTests|FullyQualifiedName~Compatibility.EditorTests|FullyQualifiedName~Compatibility.PluginTests.E_' --logger 'trx;LogFileName=ui.trx' --results-directory "$out"
pwsh -NoProfile -File "$ui/Run.ps1" -Output "$out/record" -Mode both
pwsh -NoProfile -File "$ui/Run.ps1" -Output "$out/inspect" -Mode inspect
dotnet run --file "$ui/Replay.cs" -- "$out/record/a" "$out/record/b"
pwsh -NoProfile -File "$ui/Measure.ps1" -Source "$out/record" -Output "$out/micro"
```

При проверке только поведения укажите `-Mode reference` и пропустите обработку стоимости. Вариант `timing` пишет только временные ряды. В варианте `inspect` клиент PowerShell читает свойства контролов по HWND и PID своего тестового процесса. В сценарии используется синтетический текст. Не подставляйте пользовательские проекты, сохранения и буфер обмена.

## Пустая цель и живой вывод

Проверить [условия 6.9г](../../../docs/architecture/phase-6-recheck.md). Нужны дискретная карта с Vulkan и OpenGL, Vulkan SDK с компилятором шейдеров и MSVC x64 с Windows SDK для Observe.exe. Обычный KNE должен быть закрыт. В различных процессах PowerShell заново задавать `$out`, `$ui`, `$p` и параметры обработки ошибок.

```powershell
pwsh -NoProfile -File tools/Kne.Baseline/Build.ps1
pwsh -NoProfile -File tools/Kne.SceneReference/Full/Run.ps1 -Revision 54b8baa -Mode timing -BuildOnly -Output "$out/wpf"
pwsh -NoProfile -File "$ui/Measure-Empty.ps1" -Output "$out/empty"
foreach ($s in 'aa','forward','reverse') {
    pwsh -NoProfile -File "$p/Test-Budget.ps1" -Series $s -EveryUpdate -Wpf "$out/wpf" -Output "$out/raw-$s"
    pwsh -NoProfile -File "$p/Measure-Budget.ps1" -Source "$out/raw-$s" -Output "$out/live/$s"
}
pwsh -NoProfile -File "$p/Compare-Budget.ps1" -Source "$out/live"
pwsh -NoProfile -File "$ui/Collect.ps1" -Source "$out/record" -Inspection "$out/inspect" -Trx "$out/ui.trx" -Wpf "$out/wpf" -Micro "$out/micro" -Empty "$out/empty" -Live "$out/live" -Output "$out/package"
pwsh -NoProfile -File "$ui/Verify.ps1" -Root "$out/package"
pwsh -NoProfile -File "$ui/Verify.ps1" -Candidate "$out/package/references"
```

Если раунд прервался из-за ошибки датчика, сохранить проблему, указать в отчёте номер и причину. Следующий вызов `Test-Budget` получает новый путь и `-FirstRound N`. Передать путь продолжения через `-Continuation` в `Measure-Budget`, чтобы заменить весь незаконченный раунд. Для отклонённого интервала WPF передать путь его `display.csv` в `Collect.ps1 -RejectedWpf`. Если проблема выявлена при обработке уже завершённой серии, повторять только целый повреждённый раунд через `-FirstRound N -Rounds N`. Скопировать в продолжение полные последующие раунды с их порядком из исходного `order.txt`. Для отклонённого интервала нативного клиента передавать `-RejectedGpu` с каталогом его `display.csv` и `budget.json`. Если нужны несколько путей, вызывать сценарий через `&` из PowerShell 7 с массивом строк. Не удалять корректные медленные прогоны.

`Collect.ps1` копирует только проверяемые артефакты. Содержимое исходных журналов, исполняемые файлы, пути машины и время QPC от начала работы системы в комплект не входят. Для чтения интервалов распаковать `*.csv.gz` в отдельную папку. Все времена в `micro` указаны в микросекундах, в таблицах живых прогонов явно указаны миллисекунды или отсчёты по 100 нс. Для повторного сравнения серий достаточно трёх папок с `runs.csv` и `capture.txt` в новой временной копии. Оценивать результаты на одной машине и по одному протоколу наблюдения.
