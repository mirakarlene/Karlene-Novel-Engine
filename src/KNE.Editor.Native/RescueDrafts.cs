// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace KNE;

internal sealed partial class Workspace
{
    internal string RescueDrafts()
    {
        var documents=session.Tabs.Select(t=>t.Document).OfType<Document>().Where(d=>d.Dirty).ToArray();
        if (documents.Length==0) return "Несохранённых документов нет.";
        var folder=Path.Combine(ProfileRoot,"Recovery",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"));
        var errors=new List<string>();
        // Numbered subdirectories keep duplicate names separate and never
        // interpret a project-supplied path as a recovery destination.
        for (int i=0;i<documents.Length;i++)
        {
            var doc=documents[i];
            try
            {
                string target=Directory.CreateDirectory(Path.Combine(folder,i.ToString("D3"))).FullName;
                File.WriteAllText(Path.Combine(target,"draft"+Path.GetExtension(doc.Path)),
                    doc.Graph?.Source??doc.View.Buffer.Text);
                // Invalid inspector input has no graph representation yet.
                // Keep it next to the last serializable revision for repair.
                File.WriteAllText(Path.Combine(target,"source.json"),JsonSerializer.Serialize(new
                {
                    Project=session.Project?.Root,doc.Path,Node=doc.Graph?.Canvas.Selected,
                    Error=doc.Graph?.PropertyError,
                    Fields=doc.Graph?.PropertyError==null ? null : doc.Graph.Inspector.Fields.Select(f=>new {f.Key,f.Name,f.Value})
                }));
            }
            catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add(doc.Path+" · "+ex.Message);
            }
        }
        return "Папка аварийных копий: "+folder+(errors.Count==0 ? "" : "\nОшибки записи:\n"+string.Join("\n",errors));
    }
}
