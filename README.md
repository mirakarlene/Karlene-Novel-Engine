# Karlene Novel Engine

Karlene Novel Engine (KNE) — конструктор визуальных новелл для Windows с редактором сценариев, предпросмотром сцен и экспортом автономных игр.

- Двусторонняя работа с Lua/KRL и блок-схемами `.knegraph`. Сцену можно редактировать визуально и просматривать генерируемый код.
- Визуальный редактор шейдеров `.kneshader` с превью и экспортом GLSL и HLSL.
- Редактор Lidara.UI с выводом через SDL3, Vulkan и OpenGL. Текст и примитивы рисует SkiaSharp.

В ветке миграции `KNE.exe` уже открывает новый редактор. Часть команд временно отключена. [Список доступных операций и запуск контрольной версии WPF](docs/architecture/phase-9-editor.md). Скриншоты ниже показывают контрольную версию.

![Главный экран Karlene Novel Engine в акварельной теме](docs/images/editor-watercolor.png)

| Блок-схема сцены | Сгенерированный код той же сцены |
| --- | --- |
| ![Блок-схема KNE](docs/images/scene-graph.png) | ![Код сцены](docs/images/scene-code.png) |

![Редактор шейдеров .kneshader](docs/images/shader-editor.png)

## Запуск

Скачайте архив Windows x64, распакуйте его целиком и запускайте `KNE.exe` из распакованной папки. Day-сборка включает .NET Desktop Runtime 11. Для игры в режиме Framework-Dependent игроку нужен .NET Desktop Runtime 11 x64. Для экспорта игры из редактора установите .NET 11 SDK. [Релизы KNE](https://github.com/mirakarlene/Karlene-Novel-Engine/releases)

- **Windows x64.** Запустите `KNE.exe`.
- **Wine на Linux или macOS.** Откройте распакованную папку в терминале и выполните `WINEPREFIX="$HOME/.wine-kne" wine ./KNE.exe`. При сбое из-за отсутствия Arial установите его командой `WINEPREFIX="$HOME/.wine-kne" winetricks arial`.
- **Proton на Linux и Steam Deck.** Добавьте `KNE.exe` в Steam как стороннюю игру, укажите папку с EXE в качестве рабочей и выберите Proton в свойствах ярлыка на вкладке «Совместимость».

Для запуска из исходников выполните `dotnet run --project KNE.Editor.Native/KNE.Editor.Native.csproj` из каталога `src` в Windows с .NET 11 SDK.

## Документация

Справка по блокам открывается в редакторе через «Помощь» и доступна без интернета. Day-архив также содержит папку `docs` с [руководством пользователя](docs/user-guide.md) и [документацией Plugin API](docs/plugin-api.md).

Для разработчиков — [план миграции на модульную архитектуру и общий рендерер](docs/architecture/README.md).

## Лицензия / License

Copyright (C) 2026 Mira Karlene, YotPhiligan, Anily Karlene

**Русский.** Конструктор и рантайм распространяются по GNU GPL версии 3 или более поздней. При распространении KNE или его форка получателям нужно предоставить доступ к соответствующим исходникам на условиях GPL.

Игра, экспортированная из KNE, запускается без установки конструктора. Runtime Library Exception позволяет распространять её независимый код и контент под любой лицензией, включая проприетарную, без раскрытия исходников игры. Включённый в игру код KNE и изменения этого кода остаются под GPL. К релизному экспорту KNE прикладывает `runtime-source/KNE-Runtime-Source.zip` с исходниками KNE, использованными при сборке, и текстами лицензии. Распространяйте этот архив вместе с игрой. [GPL](LICENSE) · [Runtime Library Exception](LICENSE-EXCEPTION)

**English.** The editor and runtime are licensed under the GNU GPL version 3 or later. When you distribute KNE or a fork, you must make its Corresponding Source available to recipients under the GPL.

An exported game runs without the KNE editor installed. The Runtime Library Exception lets you distribute the game's independent code and content under any license, including a proprietary license, without disclosing the game's source code. The bundled KNE code and changes to it remain under the GPL. KNE includes a separate `runtime-source/KNE-Runtime-Source.zip` with the KNE sources used for the build and the license texts. Distribute this archive alongside the game. [GPL](LICENSE) · [Runtime Library Exception](LICENSE-EXCEPTION)

## Участие в проекте

Создание Pull Requests намеренно доступно только участникам репозитория (Only collaborators can create PRs). Развитие ядра KNE ведётся под единым архитектурным руководством Mira Karlene. Предложения и сообщения об ошибках принимаются через [Issues](https://github.com/mirakarlene/Karlene-Novel-Engine/issues). Альтернативные идеи приветствуются в форках на условиях GPLv3.

PR в `main` и сборки InDev, Nighty и Day используют общий профиль тестов без GPU. Для проверки OpenGL, Vulkan и Direct3D 11 выберите **Actions → Windows GPU tests → Run workflow** на ветке `main`. Для этого нужен выделенный Windows x64 runner с меткой `kne-gpu`, подходящими драйверами и интерактивной сессией обычного пользователя. Локально после сборки решения в Release запустите `./tools/Invoke-KneTests.ps1 -Profile GPU` из `src` в PowerShell 7 без прав администратора.
