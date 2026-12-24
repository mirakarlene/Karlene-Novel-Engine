// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;

namespace Kne.EditorProbe;

internal static class Fixtures
{
    internal static ChoiceDocument Create(bool timed=true)
    {
        var graph = new GraphDocument
        {
            Nodes = [
                new() { Id="start",Kind=ScriptNodeKind.Start, Next="choice" },
                new() { Id="choice",Kind=timed ? ScriptNodeKind.TimedChoice : ScriptNodeKind.Choice,
                    ChoiceSettings=timed ? new() { DefaultOption=3 } : null,
                    Options=[new() { Text="Да" }, new() { Text="Нет" },new() { Target="dialogue" }] },
                new() { Id="dialogue",Kind=ScriptNodeKind.Dialogue, Text="Строка" }]
        };
        return new(GraphDocument.Parse(graph.Serialize()));
    }

    internal static GraphNode[] Source(int count)
    {
        var graph = new GraphDocument
        {
            Nodes = [
                new() { Id="start",Kind=ScriptNodeKind.Start,X=40,Y=60,Next="dialogue" },
                new() { Id="dialogue",Kind=ScriptNodeKind.Dialogue,X=330,Y=60,Text="Добро пожаловать!",Next="end" },
                new() { Id="end",Kind=ScriptNodeKind.End,X=620,Y=60 }]
        };
        // Same coordinates as the WPF fixture. The second half of the 2000
        // case exists only as a stress source, never as an oversized project.
        GraphNode Line(int i) => new() { Id="line"+i,Kind=ScriptNodeKind.Dialogue,
            X=40+i%40*320,Y=300+i/40*220,Text="Строка "+i };
        int limit = GraphDocumentData.ExtendedBlockLimit;
        for (int i=3;i<limit;i++) graph.Nodes.Add(Line(i));
        var first = GraphDocument.Parse(graph.Serialize());
        return [..first.Nodes,..Enumerable.Range(limit,count-limit).Select(Line)];
    }
}
