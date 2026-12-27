// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

// WPF still uses host types for shaders, effects and screen elements.
// Reuse conversions for unchanged parts of an immutable publication.
internal sealed class WpfPreviewReceiver(ProjectInfo project, ScenePreview surface,
    Action<RuntimeWindowSettings> applyViewport) : IPreviewReceiver
{
    private RuntimeSnapshot? previous;
    private StoryFrame story = StoryFrame.Empty;
    private SceneVisuals visuals = SceneVisuals.Empty;

    public Task PrepareAsync(PreviewFrame frame, CancellationToken token)
    {
        var next = frame.Snapshot;
        if (!ReferenceEquals(previous?.Story, next.Story)) story = SessionProjection.ToHost(next.Story);
        if (!ReferenceEquals(previous?.Visuals, next.Visuals)) visuals = SessionProjection.ToHost(next.Visuals);
        previous = next;
        return surface.PrepareImagesAsync(project, visuals, token);
    }

    public void Present(PreviewFrame frame)
    {
        applyViewport(frame.Snapshot.Window);
        surface.DisplayFrame(project, frame, story, visuals);
    }

    public void Complete() => surface.StopChoicePresentation();

    public void Reset()
    {
        previous = null;
        story = StoryFrame.Empty;
        visuals = SceneVisuals.Empty;
        surface.ResetPresentation();
    }

    public async ValueTask DisposeAsync()
    {
        surface.Stop();
        await surface.WaitForShaderShutdownAsync();
    }
}
