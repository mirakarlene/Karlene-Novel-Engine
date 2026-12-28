// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace KNE;

public partial class MainWindow
{
    private readonly EditorPreviewLauncher previews;
    private readonly Action<string> presentAnalysisReport;
    private async void OpenTestingWindow(bool sceneTest)
    {
        if (currentProject is not { } project || closed) return;
        try
        {
            var editor = ActiveEditor;
            await previews.OpenAsync(project, editor, sceneTest, settings.Theme,
                () => !closed && ReferenceEquals(project, currentProject) && ReferenceEquals(editor, ActiveEditor), lifetime.Token);
        }
        catch (OperationCanceledException) when (closed || lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!closed) OperationStatus.Text = "Тестирование: " + error.Message; }
    }

    private void BtnExit_Click(object sender, RoutedEventArgs e) => Close();
    private async void BtnSaveAll_Click(object sender, RoutedEventArgs e) =>
        await RunOperationAsync(SaveAllEditorsAsync, "Сохранение проекта…");

    private async void BtnImportFile_Click(object sender, RoutedEventArgs e) => await ImportFileAsync();

    private Task ImportFileAsync() => RunProjectOperationAsync("Импорт файла…", async (project, token) =>
    {
        if (PickProjectFormat(import: true) is not { } format) return;
        if (format.Extension is ".rpy" or ".docx")
        {
            await ImportScriptAsync(project, format.Extension, token);
            return;
        }
        string gameRoot = PathSafety.ResolveRelative(project.Path, "game");
        if (format.IsDirectory)
        {
            var folder = new OpenFolderDialog { Title = "Выберите папку для импорта" };
            if (folder.ShowDialog(this) != true) return;
            string name = Path.GetFileName(PathSafety.NormalizeDirectory(folder.FolderName));
            string? target = PickNamedDestination(gameRoot, gameRoot, name.Length > 0 ? name : "Папка", "");
            if (target == null) return;
            await ProjectDirectories.CopyAsync(project.Path, folder.FolderName, target, token);
            await FinishImportAsync(project);
            return;
        }
        var source = new OpenFileDialog { Title = "Выберите файл для импорта", Filter = format.Filter };
        if (source.ShowDialog(this) != true) return;
        string extension = Path.GetExtension(source.FileName);
        if (!format.Accepts(extension))
            throw new InvalidDataException("Выберите файл для импорта через плитку «" + format.Title + "».");
        string? destination = PickNamedDestination(gameRoot, gameRoot, Path.GetFileNameWithoutExtension(source.FileName), extension);
        if (destination == null) return;
        await ProjectImport.CopyFileAsync(project.Path, source.FileName, destination, token);
        await FinishImportAsync(project);
    });

    private async Task ImportScriptAsync(ProjectInfo project, string extension, CancellationToken token)
    {
        string? path;
        if (windows.ScriptSource is {} pick) path = pick(this, extension);
        else
        {
            var source = new OpenFileDialog { Title = "Экспериментальный импорт " + extension, Filter = $"Сценарий (*{extension})|*{extension}" };
            path = source.ShowDialog(this) == true ? source.FileName : null;
        }
        if (path == null) return;
        if (!Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Выберите исходный файл формата " + extension + ".");
        string prefix = "import_" + Guid.NewGuid().ToString("N")[..8];
        OperationStatus.Text = "Преобразование сценария…";
        var conversion = await ScriptImportConverter.FromPathAsync(path, prefix, token);
        token.ThrowIfCancellationRequested();
        var review = new ImportReviewWindow(conversion, Path.GetFileName(path)) { Owner = this };
        EditorTheme.Apply(review, settings.Theme);
        if (review.ShowDialog() != true) { OperationStatus.Text = "Импорт отменён."; return; }
        string gameRoot = PathSafety.ResolveRelative(project.Path, "game");
        string? target = windows.ScriptTarget is {} select ? select(this, path) :
            PickNamedDestination(gameRoot, Path.Combine(gameRoot, "scenes"), Path.GetFileNameWithoutExtension(path), ".krl");
        if (target == null) { OperationStatus.Text = "Импорт отменён."; return; }
        await ProjectImport.WriteScriptAsync(project.Path, target, review.EditedCode, token);
        await FinishImportAsync(project);
        await OpenScriptAsync(target);
    }

    private async Task FinishImportAsync(ProjectInfo project)
    {
        // The atomic publish has succeeded. Finish refreshing the workspace even
        // if the user pressed Escape while the final rename was completing.
        activeOperation = null;
        if (await OpenProjectAsync(project.Path)) OperationStatus.Text = "Импорт завершён.";
    }

    public Task<string?> AnalyzeCurrentProjectAsync() => currentProject == null
        ? Task.FromResult<string?>(null) : AnalyzeAndReportAsync(currentProject, lifetime.Token);

    private async Task<string?> AnalyzeAndReportAsync(ProjectInfo project, CancellationToken token,
        Action<ProjectAnalysisResult,string>? show = null, Action<string,string>? observe = null)
    {
        await SaveAllEditorsAsync();
        var result = await ProjectAnalyzer.AnalyzeSourcesAsync(project.Path, token, observe);
        string report = await ProjectAnalyzer.SaveReportAsync(project.Path, result, token);
        token.ThrowIfCancellationRequested();
        if (show == null) presentAnalysisReport(report);
        else show(result, report);
        OperationStatus.Text = $"Анализ завершён: ошибок {result.ErrorCount}, предупреждений {result.WarningCount}, сообщений {result.InformationCount}. Отчёт: {report}";
        return report;
    }

    private Task AnalyzeProjectAsync() => RunProjectOperationAsync("Анализ проекта без запуска…",
        (project, token) => AnalyzeAndReportAsync(project, token));

    private async void BtnAnalyzeProject_Click(object sender, RoutedEventArgs e) => await AnalyzeProjectAsync();
}
