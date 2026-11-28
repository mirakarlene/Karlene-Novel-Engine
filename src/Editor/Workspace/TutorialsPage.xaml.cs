using System.Windows;
using System.Windows.Controls;

namespace KNE;

public partial class TutorialsPage : UserControl
{
    internal sealed record Topic(string Title, string Level, string Formats)
    {
        public string AccessibleName => $"{Title}. {Level}. {Formats}";
    }
    private static readonly Topic[] codeTopics =
    [
        new("Структура проекта", "Начинающий", "KRL · Lua"),
        new("Первая сцена на KRL", "Базовый", "KRL"),
        new("Выборы и переходы в коде", "Продвинутый", "KRL"),
        new("Функции и модули Lua", "Опытный", "Lua"),
        new("Связь Lua и KRL", "Дополнительное", "KRL · Lua")
    ];
    private static readonly Topic[] graphTopics =
    [
        new("Структура проекта", "Начинающий", "knegraph · kneshader · VLua"),
        new("Первая сцена в блок-схеме", "Базовый", "knegraph"),
        new("Выборы и переходы между блоками", "Продвинутый", "knegraph"),
        new("Эффекты сцены с шейдерами", "Опытный", "knegraph · kneshader"),
        new("Связь сцены с модулем VLua", "Дополнительное", "knegraph · VLua")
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
