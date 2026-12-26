# Повторная проверка 8.9а

[Решение и разбор выбросов](../phase-8-input.md) · [Программа этапа 8](../phase-8-checks.md)

## Данные

- [tests.csv](tests.csv) перечисляет отдельные запуски из TRX. Первые два отказа pilot относятся к подсчёту файлов тестовым наблюдателем. Зачётные пары обозначены pair1…pair5. Длительности относятся к тесту целиком. Девять серий движения из Run-PlayerWake учитываются отдельно в [wake/runs.csv](wake/runs.csv).
- [input.csv](input.csv) извлечён из строк `probe` стандартного вывода Full в TRX. Первое поле — имя серии. Затем идут API, миллисекунды плеера, источник события, поколение сессии, версия истории, ревизия страницы, номер провайдера UI Automation, экран, идентификатор фокуса и позиция курсора. Для SDL указано состояние после обработки, для scope — при замене провайдера, для uia — после вызова, включая получение фокуса. Строка uia сама по себе не означает изменение значения. Проверки фактического текста выполняет тест.
- [journal.csv](journal.csv) получен из отдельной проверки публикации при открытом читателе. Используется тестовый каталог, рабочие журналы не нужны.
- В каталогах [wake](wake/runs.csv) и [display](display/runs.csv) хранятся обезличенные записи с контрольными суммами. Время QPC и соотношение событий сохранены. PID и адрес цепочки заменены единицей. В wake нет зарегистрированных пауз, поэтому pauses.csv пуст.

## Пересчёт без GPU

Запуск из src в PowerShell 7. Архивы [wake](wake/raw.zip) и [display](display/raw.zip) относятся к разным сериям. Вторая требует отдельного режима анализа.

```powershell
$ErrorActionPreference='Stop'
$root='../docs/architecture/phase-8-input'
foreach ($name in 'wake','display') {
    $base="$root/$name"
    if ((Get-FileHash "$base/raw.zip").Hash -ne (Get-Content "$base/raw.sha256")) { throw $name }
    $scratch="artifacts/replay89a-$name-$([guid]::NewGuid().ToString('N'))"
    Expand-Archive "$base/raw.zip" "$scratch/raw"
    & tools/Kne.Baseline/Measure-PlayerWake.ps1 -Source "$scratch/raw" -Output "$scratch/report" -DisplayRun:($name -eq 'display')
    foreach ($table in 'timings','tails','runs','pauses') {
        $expected=[IO.File]::ReadAllText("$base/$table.csv").Replace("`r`n","`n")
        $actual=[IO.File]::ReadAllText("$scratch/report/$table.csv").Replace("`r`n","`n")
        if ($actual -cne $expected) { throw "$name/$table" }
    }
}
```

## Живой прогон

Нужны свободный интерактивный рабочий стол Windows x64, звук, Vulkan, OpenGL и доступ к ETW. Укажите в `$pm` полный путь к [PresentMon 2.6.1 x64](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1). Работайте из src в отдельном сеансе PowerShell 7 без сторонних переменных KNE. Для исходных девяти прогонов использовался `1db0b84`, для повторной приёмки — плеер `57cb6dc`, для пересчёта — анализатор `34911a7`. Дальнейший запуск обеих серий на текущем коде даёт новую выборку.

```powershell
$out=(New-Item -ItemType Directory "artifacts/check89a-$([guid]::NewGuid().ToString('N'))").FullName
$env:KNE_TEST_PROFILE='GPU'
$env:KNE_GPU_TEST='1'
$env:SDL_WINDOW_ACTIVATE_WHEN_SHOWN='0'
& tools/Kne.Baseline/Run-PlayerWake.ps1 -Output "$out/wake" -PresentMon $pm
# Run-PlayerWake устанавливает переменные измерителя в текущем процессе.
$env:KNE_MOTION=$env:KNE_WAKE_PROFILE=$env:KNE_PRESENTMON=$null
$env:KNE_EXPORT_SMOKE='1'
dotnet build KNE.Tests -c Release -p:KneLidaraPlaytest=true -p:KneLidaraExport=true -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'build' }
dotnet run --file tools/Probe-PlayerJournal.cs -p:NuGetAudit=false -- "$PWD/KNE/bin/Release/net11.0-windows/KNE.dll"
function Invoke-PlayerCheck([string]$key,[string]$filter) {
    dotnet test KNE.Tests -c Release --no-build --results-directory "$out/$key" --logger trx --filter $filter
    if ($LASTEXITCODE) { throw $key }
}
foreach ($i in 1..5) { Invoke-PlayerCheck "pair$i" 'FullyQualifiedName=KNE.Tests.Phase8.LidaraLaunchTests.Full' }
Invoke-PlayerCheck routes 'FullyQualifiedName~Phase8.LidaraLaunchTests.RestartWithEditorPipe|FullyQualifiedName~Phase8.LidaraLaunchTests.Minimal|FullyQualifiedName~Phase8.LidaraLaunchTests.RequiredApiCannotBecomeWpf|FullyQualifiedName~Phase8.LidaraLaunchTests.ExplicitWpfDoesNotProbeSdl|FullyQualifiedName~Phase8.LidaraLaunchTests.SlowOpening|FullyQualifiedName~Phase8.LidaraPumpTests'
Invoke-PlayerCheck recovery 'FullyQualifiedName~RecoverOnLiveWorker'
Invoke-PlayerCheck dependent 'FullyQualifiedName~Phase8.ExportTests.PackagedGame&DisplayName~framework_dependent'
Invoke-PlayerCheck portable 'FullyQualifiedName~Phase8.ExportTests.PackagedGame&DisplayName~portable'
$env:KNE_EXPORT_SMOKE=$null
$env:KNE_MOTION="$out/display/timing90"
$env:KNE_PRESENTMON=$pm
$env:KNE_WAKE_PROFILE='timing'
$env:KNE_MOTION_SECONDS='90'
$env:KNE_CADENCE='FIFO-dwm'
$env:KNE_CADENCE_FPS='60'
$env:KNE_TRACK_SWITCH='1'
Invoke-PlayerCheck motion90 'FullyQualifiedName~LidaraLaunchTests.LiveVulkanMotion'
& tools/Kne.Baseline/Measure-PlayerWake.ps1 -Source "$out/display" -Output "$out/display/report" -DisplayRun -Archive
```

Для возврата к штатной конфигурации откройте новый PowerShell в src.

```powershell
$env:KNE_TEST_PROFILE='CI'
dotnet build KNE.slnx -c Release -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'build' }
dotnet test KNE.Tests -c Release --no-build --filter 'FullyQualifiedName~Phase8.ShellSelectionTests|FullyQualifiedName~Phase8.PlayerRoleTests|FullyQualifiedName~EngineDiagnosticsTests'
dotnet test tools/Kne.GraphicsPrototype/Tests -c Release --no-build
dotnet run --project tools/Kne.DependencyMap -c Release --no-build -- "artifacts/map-$([guid]::NewGuid().ToString('N'))" --verify
```
