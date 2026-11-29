using System.Windows;
using System.Windows.Controls;

namespace KNE;

public partial class TutorialsPage : UserControl
{
    internal sealed record Topic(string Title, string Level, string Formats, int Minutes, string Outcome)
    {
        public string EstimatedDuration => $"Около {Minutes} мин";
        public string AccessibleName => $"{Title}. {Level}. {Formats}. {EstimatedDuration}. {Outcome}";
    }
    private static readonly Topic[] codeTopics =
    [
        new("Структура проекта", "Начинающий", "KRL · Lua", 5, "Найти сценарии, ресурсы и настройки проекта."),
        new("Первая сцена на KRL", "Базовый", "KRL", 10, "Написать сцену с репликами и запустить её."),
        new("Выборы и переходы в коде", "Продвинутый", "KRL", 15, "Направить игрока в разные сцены в зависимости от ответа."),
        new("Функции и модули Lua", "Опытный", "Lua", 20, "Вынести игровую логику в функции и подключить модуль Lua."),
        new("Связь Lua и KRL", "Дополнительное", "KRL · Lua", 15, "Запустить Lua-скрипт из сценария KRL.")
    ];
    private static readonly Topic[] graphTopics =
    [
        new("Структура проекта", "Начинающий", "knegraph · kneshader · VLua", 5, "Найти схемы сцен, шейдеров и модулей."),
        new("Первая сцена в блок-схеме", "Базовый", "knegraph", 10, "Соединить блоки сцены и проверить реплику в игре."),
        new("Выборы и переходы между блоками", "Продвинутый", "knegraph", 15, "Собрать ветки диалога с разными продолжениями."),
        new("Эффекты сцены с шейдерами", "Опытный", "knegraph · kneshader", 20, "Подключить эффект к нужному слою сцены."),
        new("Связь сцены с модулем VLua", "Дополнительное", "knegraph · VLua", 15, "Вызвать модуль VLua из блока сценария.")
    ];

    public TutorialsPage()
    {
        InitializeComponent();
        TraditionalMode.IsChecked = true;
    }

    public event RoutedEventHandler? BackRequested;

    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, e);

    private void Mode_Checked(object sender, RoutedEventArgs e) =>
        TutorialList.ItemsSource = ReferenceEquals(sender, VisualNodesMode) ? graphTopics : codeTopics;

    private void Tutorial_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Topic topic })
            KneMessageBox.Show(Window.GetWindow(this), "Туториал будет добавлен позже.", topic.Title);
    }
}
