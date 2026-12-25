# Игровая роль и владелец сессии · 8.1

[План этапа 8](phase-8.md) · [Исходная серия 8.0](phase-8-baseline.md) · [Карта зависимостей](dependencies.md)

На `c853bd6` запуск из редактора и экспортированный плеер используют один [внутренний договор](../../src/KNE/Player/IPlayerHost.cs). Единственная реализация — WPF. Выбор оболочки и допуск проектов остаются задачей 8.2. Командная строка, протокол редактора, XAML и SDK плагинов сохранены.

## Кто отвечает за запуск и завершение

- [App](../../src/KNE/App.xaml.cs) выбирает фабрику через `RoleShell` с неизвестным перечнем расширений. Режим `OnExplicitShutdown` удерживает диспетчер до выхода из игровой роли даже без главного окна. При восстановлении после ошибки завершением по-прежнему управляет обработчик восстановления.
- [PlayerRoles](../../src/KNE/PlayerRoles.cs) передаёт проект, область показа в формате редактора, хранилище и параметры запуска. Завершение `ShowAsync` означает готовность. После отмены или освобождения владельца сигнал готовности не отправляется. Роль ждёт `WhenReleased` перед возвратом. В `--verify-player` владелец создаётся и освобождается без показа, затем отдельная сессия проверяет старт и восстановление.
- [Адаптер WPF](../../src/KNE/Player/WpfPlayerHost.cs) разбирает координаты, принимает окна от `PlayerWindowFactory` и отслеживает их через `Closed`. При перезапуске команды получают только окна текущего запуска, выбранные через `Application.MainWindow`. Если замена не удалась, получателем снова становится прежнее окно. Хост завершает `WhenReleased` после освобождения всех принятых окон в любом порядке. Привязка SDK остаётся в WPF.
- Чтение одного канала редактора начинается до окончания загрузки проекта. `close` и конец потока могут отменить запуск до первого кадра. `performance` и `clear-cache` ждут владельца, сохраняя порядок команд. При закрытии со стороны игры ожидание чтения прерывается, даже если системный ввод остаётся открытым. Ошибка старта передаётся обработчику после очистки.

## Проверка на Windows x64

| Проверка | Результат |
| --- | --- |
| [Целевая серия](phase-8-owner-tests.csv) | 183 из 183, без пропусков. Все 165 случаев 8.0, ещё 10 проверок запуска и 8 [проверок без WPF](../../src/KNE.Tests/Phase8/PlayerRoleTests.cs). |
| Жизненный цикл | Отмена во время загрузки, позднее создание, закрытие до готовности, задержка освобождения и ошибка запуска. В отдельных процессах проверены возврат при закрытии канала, выход при открытом канале, перезапуск и экспорт `framework_dependent`. |
| [Контрольные записи](phase-8/records.csv) | Две серии, ширины 640 и 1280. В каждой совпали с 8.0 все 52 PNG и оба потока событий после нормализации LF. Воспроизведение прошло 26 точек и шесть отрицательных проверок на каждой ширине. |
| Архитектура | Повторная сборка карты из архива Git совпала с [индексом](baseline/index.tsv). Состав 13 нетривиальных компонент сохранился, крупнейшая содержит 133 типа. Фабрика роли отделена от фабрики перезапуска окна. Таблица из 7 379 записей API и перенаправления не изменились. Проверки совместимости этапов 2–4 прошли. |

Проверка ограничена поведением WPF. Другие режимы публикации и производительность на этом шаге повторно не измерялись. Для возврата к прямой привязке WPF исходное состояние до 8.1 хранится в `9e321ae`.

## Повторение

Из `src` в PowerShell 7 на свободном интерактивном рабочем столе с [окружением 8.0](phase-8-baseline.md). Для повторного прогона используйте новый каталог вывода.

```powershell
$out = 'artifacts/owner81'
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
) -join '|'
dotnet test KNE.Tests -c Release --no-build --filter $filter --logger 'trx;LogFileName=owner.trx' --results-directory $out
dotnet run --project tools/Kne.DependencyMap -c Release --no-build -- "$out/map" --verify
foreach ($phase in 2,3,4) {
    & ./tools/Test-KnePhase2Api.ps1 -Candidate "$out/map" -Phase $phase
}
& ./tools/Kne.UiReference/Run.ps1 -Revision c853bd6 -Output "$out/ui" -Mode reference
dotnet run --file tools/Kne.UiReference/Replay.cs -- "$out/ui/a" "$out/ui/b"
foreach ($row in Import-Csv ../docs/architecture/phase-8/records.csv) {
    foreach ($side in 'a','b') {
        $path = (Resolve-Path "$out/ui/$side/$($row.file)").Path
        $hash = if ($path.EndsWith('.png')) { (Get-FileHash $path).Hash } else {
            $lf = [IO.File]::ReadAllText($path).Replace("`r`n", "`n")
            [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($lf)))
        }
        if ($hash -cne $row.first -or $hash -cne $row.second) { throw $path }
    }
}
```
