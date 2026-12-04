// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace KNE;

public partial class TutorialsPage : UserControl
{
    internal enum TopicStatus { Unavailable, Available, Completed }
    internal sealed record Topic(string Title, string Level, string Formats, int Minutes,
        TopicStatus Status = TopicStatus.Unavailable, IReadOnlyList<BlockGroup>? Sections = null, string Description = "")
    {
        public string EstimatedDuration => $"Около {Minutes} мин";
        public bool CanStart => Status != TopicStatus.Unavailable;
        public bool Completed => Status == TopicStatus.Completed;
        public string StatusText => Status switch { TopicStatus.Available => "Доступно", TopicStatus.Completed => "Завершено", _ => "Недоступно" };
        public string LevelColor => Level switch
        {
            "Начинающий" => "#367ADB",
            "Базовый" => "#348865",
            "Продвинутый" => "#AA5F21",
            "Опытный" => "#AB4863",
            _ => "#8B5DC5"
        };
        public string AccessibleName => $"{Title}. {Level}. {Formats}. {EstimatedDuration}. {StatusText}";
        public IEnumerable<FormatLabel> FormatLabels => Formats.Split(" · ").Select(name =>
            new FormatLabel(name, ProjectFileFormats.ImportGroups.SelectMany(group => group)
                .First(format => format.Extension.Equals("." + name, StringComparison.OrdinalIgnoreCase))));
    }

    internal sealed record FormatLabel(string Name, ProjectFileFormat Format)
    {
        public FrameworkElement Icon => ProjectFileFormats.Icon(Format);
    }
    private static readonly BlockGroup[] narrativeSections = BlockLibrary.BuiltInGroups.Where(group => group.Id == "narrative").ToArray();
    private static readonly Topic[] codeTopics =
    [
        new("Искусство нарратива", "Начинающий", "KRL", 30, TopicStatus.Available, narrativeSections,
            "Самая вводная без перенасыщения водой часть знакомства с KNE, его системой файлов, правилами инициализации и базовыми методами заполнения текстовым контентом, но не слишком сухо"),
        new("Первая сцена на KRL", "Базовый", "KRL", 10),
        new("Выборы и переходы в коде", "Продвинутый", "KRL", 15),
        new("Функции и модули Lua", "Опытный", "Lua", 20),
        new("Связь Lua и KRL", "Дополнительное", "KRL · Lua", 15)
    ];
    private static readonly Topic[] graphTopics =
    [
        codeTopics[0] with { Formats = "knegraph" },
        new("Первая сцена в блок-схеме", "Базовый", "knegraph", 10),
        new("Выборы и переходы между блоками", "Продвинутый", "knegraph", 15),
        new("Эффекты сцены с шейдерами", "Опытный", "knegraph · kneshader", 20),
        new("Связь сцены с модулем VLua", "Дополнительное", "knegraph · VLua", 15)
    ];
    private Topic? selected;

    public TutorialsPage()
    {
        InitializeComponent();
        TraditionalMode.IsChecked = true;
    }

    public event RoutedEventHandler? BackRequested;

    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, e);

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        var topics = ReferenceEquals(sender, VisualNodesMode) ? graphTopics : codeTopics;
        if (selected != null) SelectTopic(topics[0]);
        TutorialList.ItemsSource = topics;
    }

    private void Tutorial_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Topic { CanStart: true } topic }) return;
        SelectTopic(topic);
    }

    private void SelectTopic(Topic topic)
    {
        selected = topic;
        TutorialTitle.Text = topic.Title;
        TutorialSections.ItemsSource = topic.Sections;
        TutorialDescription.Text = topic.Description;
        TutorialDetails.Visibility = Visibility.Visible;
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (selected != null)
            KneMessageBox.Show(Window.GetWindow(this), "Туториал будет добавлен позже.", selected.Title);
    }
}
