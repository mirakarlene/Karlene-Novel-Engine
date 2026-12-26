# Как воспроизвести приёмку 8.9

[Решение и ограничения](../phase-8-results.md) · [Программа проверок](../phase-8-checks.md)

## Пересчёт без оборудования

PowerShell 7.4 или новее, из `src` ветки с этим отчётом. Нужен свежий каталог вывода. Пересчёт не запускает процессы игры. Наличие отчёта означает полноту записей. Проверяйте отдельно столбцы `failed` и `skipped`, предупреждения скрипта и решения по маршрутам.

```powershell
$kit = (Resolve-Path ../docs/architecture/phase-8-results).Path
$b = 'tools/Kne.Baseline'
$out = (New-Item -ItemType Directory "artifacts/replay89-$([guid]::NewGuid().ToString('N'))").FullName
foreach ($line in Get-Content "$kit/SHA256SUMS") {
    $sha,$path = $line -split '  ',2
    if ((Get-FileHash "$kit/$path").Hash -ne $sha) { throw $path }
}
& "$b/Replay-PlayerTests.ps1" -Package $kit -Output "$out/tests"
& "$b/Replay-PlayerPairs.ps1" -Package $kit -Output "$out/cost"
Expand-Archive "$kit/present/raw.zip" "$out/present-input"
& "$b/Measure-PlayerPresentation.ps1" -Source "$out/present-input" -Output "$out/present"
```

[Результаты тестов](tests.csv) включают пересекающиеся наборы. В `tests.zip` для каждого запуска и каждой сборки сохранены имена случаев, результат и длительность в тиках по 100 нс. Пустая длительность означает отсутствие значения в TRX. На CI у отключённой теории бывает одна строка, при включении на GPU у неё несколько наборов аргументов. Сопоставлять такие строки один к одному нельзя. Повторный запуск не отменяет предыдущую ошибку.

[Исходные ряды](raw.zip) собраны штатным экспортёром 8.8. Значения `shown`, `ready`, `response`, `selection`, `inspect`, `prepare` и интервалы приведены в мс. Память приведена в МиБ. Сопоставляйте образцы из одного раунда внутри одного проекта, порядка и роли. Отдельная запись `present` относится к движущейся реплике живого плеера. В [диалоге](graphics/dialogue.csv) и [игровых страницах](graphics/pages.csv) указаны число проверенных пикселей, максимум по каналам, число пикселей вне допуска 1 и первая координата. Значение −1 означает отсутствие отклонений.

## Новый прогон

Используйте чистую копию `191e9592edb1af0fdf559267e7e43fd7c6cd69b0`. Утилиты приёмки из ветки с отчётом вызываются через `$tools89`. Для прохождения нужны отдельный интерактивный рабочий стол Windows x64, обычная учётная запись, SDK .NET 11, инструменты C++ и Windows SDK с MakeAppx, Vulkan SDK с компилятором и слоем проверки, OpenGL и PresentMon 2.6.1 x64. Укажите фактические пути. Два номера адаптеров в примере относятся только к измеренной машине. Не запускайте одновременно другие измерения. Переменные окружения меняйте в пределах отдельного процесса.

```powershell
# Сначала из src ветки с отчётом
$tools89 = (Resolve-Path tools).Path
git worktree add --detach ../../accept89 191e9592edb1af0fdf559267e7e43fd7c6cd69b0
Set-Location ../../accept89/src
$b = 'tools/Kne.Baseline'
$w = 'tools/Kne.GraphicsPrototype/WindowProbe'
$out = (New-Item -ItemType Directory artifacts/accept89).FullName
$sdk = "$env:VULKAN_SDK/Bin"
$pm = (Get-Command PresentMon-2.6.1-x64.exe).Source
$env:SDL_WINDOW_ACTIVATE_WHEN_SHOWN = '0'
function Invoke-AcceptanceCase($name,$filter,$project='KNE.Tests') {
    $extra = if ($filter) { '--filter',$filter }
    dotnet test $project -c Release --no-build @extra --results-directory "$out/$name" --logger trx --logger 'console;verbosity=detailed'
    if ($LASTEXITCODE) { Write-Warning "Inspect $name and preserve this report before continuing" }
}
$checks = 'FullyQualifiedName~ProjectSaveStoreTests|FullyQualifiedName~ProjectBuildTests.Publish_RealPlayer|FullyQualifiedName~Phase4.GameLaunchTests|FullyQualifiedName~Phase8.ShellSelectionTests|FullyQualifiedName~EmbeddedPlayer_'
$regular = "$checks|FullyQualifiedName~Phase8.PlayerRoleTests|FullyQualifiedName~Phase4.LaunchTests"
$player = 'FullyQualifiedName~KNE.Tests.Phase8.&FullyQualifiedName!~LidaraPumpTests&FullyQualifiedName!~LidaraRecoveryTests&FullyQualifiedName!~Phase8.ExportTests'
dotnet build KNE.slnx -c Release -p:NuGetAudit=false
$env:KNE_TEST_PROFILE='CI'
$env:KNE_GPU_TEST='0'
$env:KNE_EXPORT_SMOKE=$null
Invoke-AcceptanceCase ci '' KNE.slnx
$env:KNE_TEST_PROFILE='GPU'
$env:KNE_GPU_TEST='1'
$env:KNE_EXPORT_SMOKE='1'
Invoke-AcceptanceCase regular $regular
dotnet run --project tools/Kne.DependencyMap -c Release --no-build -- "$out/map" --verify
foreach ($phase in 2,3,4) { pwsh -NoProfile -File tools/Test-KnePhase2Api.ps1 -Candidate "$out/map" -Phase $phase }
pwsh -NoProfile -File tools/Kne.UiReference/Verify.ps1
pwsh -NoProfile -File tools/Invoke-KneCompatibility.ps1 -Profile All
pwsh -NoProfile -File "$b/Build.ps1"
pwsh -NoProfile -File Lidara.UI/tools/Verify.ps1 -CompareCheckout -WindowsProbe -Report "$out/mit.json"
$env:KNE_PLAYTEST_OBSERVER=(Resolve-Path "$b/bin/Release/net11.0-windows/Observe.exe").Path
dotnet build KNE.Tests -c Release -p:KneLidaraPlaytest=true -p:NuGetAudit=false
Invoke-AcceptanceCase pump 'FullyQualifiedName~LidaraPumpTests'
Invoke-AcceptanceCase recovery 'FullyQualifiedName~LidaraRecoveryTests'
Invoke-AcceptanceCase player $player
Invoke-AcceptanceCase preview 'FullyQualifiedName~PreviewAdapterTests|FullyQualifiedName~PreviewGpuTests|FullyQualifiedName~EditorPreviewTests|FullyQualifiedName~RuntimePreviewDiagnosticsTests|FullyQualifiedName~ScenePreviewUiTests'
dotnet build KNE.Tests -c Release -p:KneLidaraExport=true -p:NuGetAudit=false
Invoke-AcceptanceCase export "$checks|FullyQualifiedName~Phase8.ExportTests"
$env:KNE_EXPORT_SMOKE=$null
pwsh -NoProfile -File "$w/Test-Ui.ps1" -Output "$out/ui" -SdkBin $sdk -RequireWpfParity
pwsh -NoProfile -File "$w/Test-Recovery.ps1" -Output "$out/recover" -SdkBin $sdk
pwsh -NoProfile -File "$w/Test-Recovery.ps1" -Output "$out/reopen" -SdkBin $sdk -Reopen
pwsh -NoProfile -File "$w/Test-Live.ps1" -Output "$out/live" -SdkBin $sdk -Observe
pwsh -NoProfile -File "$w/Test-UiStartup.ps1" -Output "$out/startup" -SdkBin $sdk -ComparePreparation
pwsh -NoProfile -File "$w/Test-Editor.ps1" -Output "$out/inspector" -SdkBin $sdk
dotnet run --file "$tools89/Probe-PlayerJournal.cs" -- "$PWD/KNE/bin/Release/net11.0-windows/KNE.dll"
dotnet build KNE.Tests -c Release -p:KneLidaraPlaytest=true -p:NuGetAudit=false
$env:KNE_EXPORT_SMOKE='1'
Invoke-AcceptanceCase repeat $player
foreach ($i in 1..3) { Invoke-AcceptanceCase "sound$i" 'FullyQualifiedName=KNE.Tests.Phase8.LidaraLaunchTests.Full' }
$env:KNE_TEST_TIMING='1'
Invoke-AcceptanceCase timing 'FullyQualifiedName~PresentationTimingSurvivesRecovery'
$env:KNE_TEST_TIMING=$null
$env:KNE_TEST_CADENCE='1'
Invoke-AcceptanceCase cadence 'FullyQualifiedName~PresentationModesSurviveRecovery'
$env:KNE_TEST_CADENCE=$null
$env:KNE_EXPORT_SMOKE=$null
```

Старый `Test-Recovery.ps1` останавливается на `auto-surface-switch`. Сохраните его отчёт и отдельно выполните исправленную проверку ниже. Для остальных ошибок сборки или подготовки нужно сначала проверить входы. Пропущенные маршруты остаются вне допуска.

```powershell
pwsh -NoProfile -File "$b/Run-PlayerPairs.ps1" -Output "$out/min" -Project A-min
pwsh -NoProfile -File "$b/Run-PlayerPairs.ps1" -Output "$out/full" -Project A-full
& "$b/Run-PlayerGraphics.ps1" -Suite Recovery -Output "$out/cycles" -ControlShaders "$out/recover" -Adapters 0,1
foreach ($s in 'Preparation','Motion') { pwsh -NoProfile -File "$b/Run-PlayerGraphics.ps1" -Output "$out/$s" -Suite $s }
& "$b/Export-PlayerPairs.ps1" -Minimal "$out/min" -Full "$out/full" -Motion "$out/motion" -Preparation "$out/preparation" -Recovery0 "$out/cycles" -Recovery1 "$out/cycles" -Output "$out/package"
pwsh -NoProfile -File "$b/Run-PlayerPresentation.ps1" -Output "$out/present" -PresentMon $pm
dotnet build KNE.slnx -c Release -p:NuGetAudit=false
$env:KNE_PLAYTEST_OBSERVER=$null
$env:KNE_EXPORT_SMOKE='1'
Invoke-AcceptanceCase rollback $regular
$env:KNE_EXPORT_SMOKE=$null
Invoke-AcceptanceCase gpu '' KNE.slnx
$env:KNE_EXPORT_SMOKE='1'
dotnet build KNE.Tests -c Release -p:KneLidaraExport=true -p:NuGetAudit=false
Invoke-AcceptanceCase export-repeat 'FullyQualifiedName~Phase8.ExportTests.PackagedGame&DisplayName~framework_dependent'
dotnet build KNE.slnx -c Release -p:NuGetAudit=false
Invoke-AcceptanceCase final 'FullyQualifiedName~Phase8.ShellSelectionTests|FullyQualifiedName~Phase8.PlayerRoleTests|FullyQualifiedName~Phase4.LaunchTests|FullyQualifiedName~Phase4.GameLaunchTests|FullyQualifiedName~EmbeddedPlayer_'
pwsh -NoProfile -File "$tools89/Kne.GraphicsPrototype/WindowProbe/Test-Recovery.ps1" -ProbeRoot (Resolve-Path $w).Path -SdkBin $sdk -Output "$out/checked"
& "$tools89/Kne.Baseline/Export-PlayerTests.ps1" -Source $out -Output "$out/test-package"
git status --short
```

Команды запускают окна и занимают рабочий стол. Сохраняйте журналы сборки, время и коды возврата отдельно. Флаг `NuGetAudit=false` использован только для воспроизводимой локальной сборки. Аудит зависимостей в результаты приёмки не входит.

## Проверка после тайм-аута

Отдельный прогон из `src` ветки с изменёнными тестами, в том же процессе PowerShell с функцией `Invoke-AcceptanceCase`. Он не входит в исходные TRX. После истечения времени [диагностическая проверка](../../../src/KNE.Tests/Phase8/PlayerJournalProbe.cs) запрашивает закрытие своего дочернего окна, ждёт до пяти секунд и сверяет номер процесса и чистое завершение. Она не повторяет последний ввод. Отрицательная разность времени означает, что в финальной версии журнала было событие с отметкой до фиксации тайм-аута. Отсутствие такой записи не указывает причину ошибочного действия.

```powershell
$env:KNE_TEST_PROFILE='GPU'
$env:KNE_GPU_TEST='1'
$env:KNE_EXPORT_SMOKE='1'
$env:SDL_WINDOW_ACTIVATE_WHEN_SHOWN='0'
$out = (New-Item -ItemType Directory artifacts/followup89).FullName
dotnet build KNE.Tests -c Release -p:KneLidaraPlaytest=true -p:KneLidaraExport=true -p:NuGetAudit=false
foreach ($i in 1..5) { Invoke-AcceptanceCase "trace$i" 'FullyQualifiedName=KNE.Tests.Phase8.LidaraLaunchTests.Full' }
Invoke-AcceptanceCase trace-export 'FullyQualifiedName~Phase8.ExportTests.PackagedGame&DisplayName~framework_dependent'
dotnet build KNE.Tests -c Release -p:NuGetAudit=false
Invoke-AcceptanceCase normal 'FullyQualifiedName~Phase8.ShellSelectionTests|FullyQualifiedName~Phase8.PlayerRoleTests|FullyQualifiedName~EngineDiagnosticsTests'
```
