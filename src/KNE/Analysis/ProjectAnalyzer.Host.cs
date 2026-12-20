// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text;

namespace KNE;

public static partial class ProjectAnalyzer
{
    public static async Task<string> SaveReportAsync(string projectRoot, ProjectAnalysisResult result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        cancellationToken.ThrowIfCancellationRequested();
        string root = PathSafety.NormalizeDirectory(projectRoot);
        string directory = PathSafety.ResolveRelative(root, "reports");
        Directory.CreateDirectory(directory);
        PathSafety.RejectLinks(directory);
        string name = "project-analysis-" + result.OccurredAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".txt";
        string target = PathSafety.ResolveRelative(root, "reports/" + name);
        string temporary = PathSafety.ResolveRelative(root, "reports/.analysis-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, result.ToText(), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target);
            return target;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
