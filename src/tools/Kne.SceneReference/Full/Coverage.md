# Карта потребителей снимка 6.0

Владелец данных — игровая сессия. При публикации снимка получатель меняет перечисленные части представления. В таблице отмечены контрольные точки и границы доказательства. «7» означает будущий интерактивный UI. Пустое значение в записи проверяет только отсутствие дополнительной команды. Проверка Replay.cs сверяет состав карты с открытыми свойствами экземпляров, включая вычисляемые. Поля вложенных объектов сохраняются целиком.

| Контракт | Свойства | Потребитель и обновление | Слой и проверка |
| --- | --- | --- | --- |
| RuntimeSnapshot | Window Story Visuals | Получатель публикации сверяет окно, историю и сцену по версии | Все шаги, повтор lines без нового действия |
| RuntimeSnapshot | DialogueJournal Variables | История и отладчик читают данные текущего шага | Без самостоятельного рисунка, ответ 2 и restore |
| RuntimeSnapshot | PluginScreens | Хост расширений меняет доступные экраны | В C пусто, D/E и совместимость SDK отдельно, 7 |
| RuntimeWindowSettings | Title Background | Хост меняет заголовок и базовую заливку | Окно C и подложка меню |
| RuntimeWindowSettings | Width Height | Хост пересчитывает проекцию при изменении клиента | Два размера, прямое и обратное преобразование |
| StorySnapshot | Kind Identity PresentationId CanAdvance Completed | Контроллер меняет режим и решает, нужно ли повторять событие | Без рисунка, от dialogue до menu и повтор версии 6 |
| StorySnapshot | Speaker Text Character SpeakerColorOverride TextEffect | Диалог перестраивает имя, строку и стили | dialogue и motion, отдельная текстовая проба, переопределение цвета и динамика остаются для 7 |
| StorySnapshot | Reveal VisiblePrefix VisibleSuffix EraseProgress | Текст обновляет видимый диапазон | controls с тремя длинами, интерактивное стирание для 7 |
| StorySnapshot | Options ChoiceOptions ChoicePlacement ChoiceTextAlignment ChoiceTimer | Блок выбора пересоздаёт подписи и области ответа | choice и попадание по индексу 2, таймер и варианты выравнивания отдельно для 7 |
| StorySnapshot | Input InputFeedback | Контроллер запроса меняет фокус и сообщение | В C отсутствуют, ввод B, интерактивный слой 7 |
| StorySnapshot | Triggers HasBackgroundTasks NeedsTick RemainingSeconds IsSkippable WaitForKey | Планировщик решает, ждать ли такт или ввод | Без собственной геометрии, ветвление и ожидания A/B |
| StorySnapshot | EndAction EndScreen | Навигация обрабатывает конец один раз | menu, закрытие сессии, отдельный экран для 7 |
| SceneSnapshot | Background BackgroundsCleared Character Position | Кеш разрешает путь и ревизию, сцена меняет изображения | Фон и спрайт в dialogue, motion, after, очистка menu и замена файла |
| SceneSnapshot | BackgroundMotion CharacterMotion BackgroundAnimation CharacterAnimation | Представление пересчитывает локальные трансформации по времени | motion и restore, конечное смещение спрайта, прочие анимации отдельно |
| SceneSnapshot | Camera Shake Flash | Композиция меняет преобразование и вспышку | Камера motion, тряска и вспышка не активны |
| SceneSnapshot | OverlayScreen ScreenVersion ScreenOpacity ScreenLayer ScreenTexts | Экран получает разрешённый текст и меняет положение в стеке | settings с прозрачностью 0,4 под диалогом и над ним |
| SceneSnapshot | Scene Title | Визит меняет политику перехода и титр | lighthouse и 46 переходов, титр пуст |
| SceneSnapshot | Shaders ShaderSuppressions | Эффекты читают активные пути в порядке исполнения и исключения | lines, phase125, strong, restore, after, скрытые потоки проверяются отдельно |
| SceneSnapshot | UiConfigurations UiVersion Fonts | Представление обновляет конфигурацию и метрики при изменении | Геометрия текста, шрифты controls, пользовательские переопределения для 7 |
| SceneSnapshot | FpsVisible Watermark InputVisible GlobalTimer | Слой интерфейса меняет служебные элементы | В C не активированы, для 7 |
| SceneSnapshot | Music LoopMusic MusicVersion Sound SoundVersion AudioChannels MasterVolume | Аудиослужба применяет изменения каналов и громкости по версиям | Без команды рисования, тишина на повторе, воспроизведение звука вне 6.0 |
