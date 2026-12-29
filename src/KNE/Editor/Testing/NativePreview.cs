// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;

namespace KNE;

internal sealed class NativePreview(string root, EditorSelection selection, bool scene, PlayerApi api) : IStandalonePreview
{
    private readonly CancellationTokenSource opening = new();
    private ProjectPlaytest? game;
    private Task? closed;
    public string ProjectPath => root;
    public event Action Closed = delegate { };

    public async Task OpenAsync()
    {
        try
        {
            // The original graph crosses the pipe, not executable editor output.
            string draft = JsonSerializer.Serialize(new
            {
                File = Path.GetRelativePath(root, selection.FilePath).Replace('\\', '/'),
                Source = selection.GraphJson ?? selection.Source, selection.Line, selection.NodeId,
                selection.Function, Scene = scene
            });
            game = await ProjectPlaytest.OpenNativeAsync(root, api, draft, opening.Token);
            closed = ObserveAsync(game);
        }
        catch
        {
            Closed();
            throw;
        }
    }

    private async Task ObserveAsync(ProjectPlaytest process)
    {
        try { await process.WaitAsync(); }
        finally { game = null; process.Dispose(); Closed(); }
    }

    public async Task CloseAsync()
    {
        opening.Cancel();
        game?.Send("close");
        if (closed != null) await closed;
    }
}
