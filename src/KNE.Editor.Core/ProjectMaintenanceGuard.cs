// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


namespace KNE.Editing;

/// <summary>Owned by the editor thread across project switches.</summary>
public sealed class ProjectMaintenanceGuard
{
    private readonly List<(string Root,Task Exit)> running=[];

    public void Track(string root,Task exit)
    {
        ArgumentNullException.ThrowIfNull(exit);
        running.RemoveAll(x=>x.Exit.IsCompletedSuccessfully);
        running.Add((Normalize(root),exit));
    }

    public void RequireIdle(string root,Task backups)
    {
        // A failed copy has stopped writing, but a failed wait does not
        // establish that the player exited. Only a confirmed exit is safe.
        if (!backups.IsCompleted)
            throw new IOException("Дождитесь завершения резервного копирования.");
        string path=Normalize(root);
        running.RemoveAll(x=>x.Exit.IsCompletedSuccessfully);
        if (running.Any(x=>StringComparer.OrdinalIgnoreCase.Equals(x.Root,path)))
            throw new IOException("Сначала закройте игру и окна предпросмотра проекта.");
    }

    private static string Normalize(string root)=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
}
