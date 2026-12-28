// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace KNE;

public partial class TutorialsPage : UserControl
{
    internal sealed record Topic : TutorialTopic
    {
        internal Topic(TutorialTopic source) : base(source) { }
        public IEnumerable<FormatLabel> FormatLabels => Labels.Select(label=>new FormatLabel(label.Name,label.Format));
    }

    internal sealed record FormatLabel(string Name, ProjectFileFormat Format)
    {
        public FrameworkElement Icon => ProjectFileFormats.Icon(Format);
    }
    private static readonly Topic[] codeTopics = TutorialCatalog.Code.Select(item=>new Topic(item)).ToArray();
    private static readonly Topic[] graphTopics = TutorialCatalog.Graph.Select(item=>new Topic(item)).ToArray();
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
            KneMessageBox.Show(Window.GetWindow(this), TutorialCatalog.UnavailableMessage, selected.Title);
    }
}
