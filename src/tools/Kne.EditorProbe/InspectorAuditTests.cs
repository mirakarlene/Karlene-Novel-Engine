// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Reflection;
using System.Text.Json;
using KNE;
using KNE.Editor.UI;
using Lidara.UI.Skia;
using Xunit;

namespace Kne.EditorProbe;

public sealed class InspectorAuditTests
{
    private sealed class ComparisonAttribute : FactAttribute
    {
        public ComparisonAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KNE_INSPECTOR_AUDIT")))
                Skip="Run CompareInspectors.ps1 with a published editor and a fresh WPF reference.";
        }
    }

    [Comparison]
    public void ReadControlGraphs()
    {
        string directory=Environment.GetEnvironmentVariable("KNE_INSPECTOR_AUDIT")!;
        // The control host and the shipping editor both use the assembly
        // name KNE. Never load the WPF host into this test process.
        var assembly=Assembly.LoadFrom(Environment.GetEnvironmentVariable("KNE_AUDIT_EDITOR")!);
        var type=assembly.GetType("KNE.GraphSession",true)!;
        var ctor=type.GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single();
        using var metrics=new SkiaReceiver(()=>null);
        using var panel=new BrowserPanel(new(),metrics,_=>{});
        using var sample=new InspectorPanel(metrics,(_,_)=>{},_=>{},(_,_)=>{});
        var result=new List<Entry>();
        var missing=new List<string>();
        foreach (var file in new[]{"scene.knegraph","effect.kneshader","module.vlua"})
        {
            string path=Path.Combine(directory,file);
            var expected=JsonSerializer.Deserialize<Dictionary<string,string[]>>(File.ReadAllText(path+".json"))!;
            var source=File.ReadAllText(path);
            var graph=GraphDocument.Parse(source);
            var preferences=Activator.CreateInstance(assembly.GetType("KNE.EditorPreferences",true)!);
            using var session=(IDisposable)ctor.Invoke([panel,file,source,preferences,directory]);
            var inspector=(InspectorPanel)type.GetProperty("Inspector")!.GetValue(session)!;
            var canvas=(FlowCanvas)type.GetProperty("Canvas")!.GetValue(session)!;
            canvas.Update(new(new(640,420,96),new(0,0,1)));
            Assert.Equal(graph.Nodes.Count,expected.Count);
            // A readable saved node need not be offered for insertion. Ask
            // the actual groups instead of assuming CanPlace implies both.
            var groups=(CanvasEntry[])type.GetField("Groups",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
            var query=type.GetMethod("Query",BindingFlags.Instance|BindingFlags.NonPublic)!;
            string[] ids=graph.IsVisualLua ? ["lua"] : graph.IsShader ? ["shaders"] : groups.Select(g=>g.Id).ToArray();
            var offered=ids.SelectMany(id=>(CanvasEntry[])query.Invoke(session,[id,""])!).Select(c=>c.Id).ToHashSet();
            foreach (var node in graph.Nodes)
            {
                type.GetMethod("Select")!.Invoke(session,[new[]{node.Id}]);
                Assert.Equal(node.Id,canvas.Selected);
                var fields=inspector.Fields;
                Assert.Contains(fields,f=>f.Key=="caption-title");
                VerifyLayout(sample,fields,result.Count);
                string[] controls=fields.Where(f=>f.Kind is not (InspectorKind.Caption or InspectorKind.Divider))
                    .Select(f=>f.Kind.ToString().ToLowerInvariant()+"/"+f.Key).ToArray();
                var wpf=expected[node.Id].Where(k=>k is not ("button/ApplyPropertiesButton" or "button/DeleteBlockButton")).ToArray();
                string kind=node.Lua?.Operation??node.Kind.ToString();
                if (!offered.Contains(kind)) missing.Add(file+"/"+kind);
                result.Add(new(file,kind,node.Category,wpf,controls));
            }
        }
        File.WriteAllText(Path.Combine(directory,"inspectors.json"),JsonSerializer.Serialize(result));
        File.WriteAllLines(Path.Combine(directory,"absent-from-library.txt"),missing);
        Assert.Equal(372,result.Count);
        // Composite controls have a different logical tree. Pin the exact
        // field names and order on both sides for every reviewed exception.
        var differences=result.Where(e=>!Roles(e.Wpf).SequenceEqual(Roles(e.Native))).ToList();
        string baseline=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"InspectorDifferences.json"));
        var reviewed=JsonSerializer.Deserialize<Entry[]>(baseline)!;
        Assert.Equal(reviewed.Select(e=>JsonSerializer.Serialize(e)),differences.Select(e=>JsonSerializer.Serialize(e)));
        Assert.Equal(new[]{"effect.kneshader/IncludeCs","effect.kneshader/IncludeLua","effect.kneshader/Script",
            "module.vlua/Comment","module.vlua/Start"},missing.Order(StringComparer.Ordinal));
    }

    private static void VerifyLayout(InspectorPanel sample,IReadOnlyCollection<InspectorField> fields,int revision)
    {
        // Isolate both property layouts here. The SDL probe separately
        // exercises the real toolbar and the available document height.
        foreach (int dpi in new[] {96,144})
        foreach (var (w,h,detached) in new[]{(1100,700,false),(1500,950,false),(320,320,true),(420,580,true)})
        {
            sample.Resize(new(w*dpi/96,h*dpi/96,dpi),detached);
            sample.Set(revision,fields);
            var active=sample.Frame.Nodes.Where(n=>n.Visible.Width>0 && n.Visible.Height>0 &&
                fields.Any(f=>f.Key==n.Key && !f.Disabled && f.Kind is not (InspectorKind.Caption or InspectorKind.Divider))).ToArray();
            if (fields.Any(f=>!f.Disabled && f.Kind is not (InspectorKind.Caption or InspectorKind.Divider)))
                Assert.NotEmpty(active);
            for (int i=0;i<active.Length;i++)
            {
                var a=active[i].Visible;
                Assert.InRange(a.X,detached ? 0 : (w-210)*dpi/96d,w*dpi/96d-a.Width);
                foreach (var other in active.Take(i))
                {
                    var b=other.Visible;
                    Assert.True(a.X>=b.X+b.Width || b.X>=a.X+a.Width || a.Y>=b.Y+b.Height || b.Y>=a.Y+a.Height,
                        $"{active[i].Key} overlaps {other.Key} at {w}x{h} {dpi} DPI");
                }
            }
        }
    }

    private static IEnumerable<string> Roles(string[] controls)
    {
        return controls.Select(c=>c[..c.IndexOf('/')]);
    }

    private sealed record Entry(string File,string Kind,string Group,string[] Wpf,string[] Native);
}
