// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editing;
using KNE.Editor.UI;
using Lidara.UI.Core;

namespace KNE;

internal sealed partial class GraphSession : IGraphTab,ICanvasActions,IDisposable
{
    private readonly BrowserPanel panel;
    private readonly string projectRoot;
    private EditorPreferences preferences;
    private int Capacity => Script && preferences.ExtendedSceneBlockLimit ? GraphDocument.ExtendedBlockLimit : GraphDocument.DefaultBlockLimit;
    private readonly GraphHistory<string> history=new(s=>s.Length*2L);
    private GraphDocument graph;
    private long revision;
    private int expanded=-1;
    public FlowCanvas Canvas { get; }
    public CanvasGestures Gestures { get; }
    public InspectorPanel Inspector { get; private set; }
    private bool disposed;

    internal void HostInspector(BrowserPanel owner)
    {
        if (disposed || Inspector.Root==owner.Root) return;
        // A provider id belongs to just one window and one revision. Keep
        // the document and its field drafts, never reuse the old input root.
        Inspector.Cancel();
        Inspector.Dispose();
        Inspector=new(owner.Metrics,Edit,Invoke,MoveAnswer,owner);
        Inspector.Set(++revision,Fields());
        panel.Layout();
    }
    public UiEditor Function { get; private set; }
    public bool Script=>!graph.IsShader && !graph.IsVisualLua;
    public bool CanUndo=>history.UndoSnapshots.Count>0;
    public bool CanRedo=>history.RedoSnapshots.Count>0;
    internal string Source { get; private set; }
    private GraphNode? Selected=>graph.Nodes.Find(n=>n.Id==Canvas.Selected);

    internal GraphSession(BrowserPanel panel,string path,string source,EditorPreferences preferences,string projectRoot)
    {
        this.projectRoot=projectRoot;
        this.preferences=preferences;
        this.panel=panel;
        graph=GraphDocument.Parse(source);
        if (graph.IsShader!=ScriptPaths.IsShaderPath(path) || graph.IsVisualLua!=ScriptPaths.IsVisualLuaPath(path))
            throw new InvalidDataException("Тип графа не совпадает с расширением файла.");
        Source=graph.Serialize();
        Function=new(graph.FunctionName,singleLine:true);
        Canvas=new(Index());
        Gestures=new(Canvas,this);
        Inspector=new(panel.Metrics,Edit,Invoke,MoveAnswer,panel);
        Inspector.Set(revision,Fields());
    }

    internal void Configure(EditorPreferences settings)
    {
        preferences=settings;
        Overlay?.Dispose();
        Overlay=null;
        librarySize=default;
        Rebuild(true);
    }

    private string Summary(GraphNode node)
    {
        // Scene terminals describe an action even when their text is empty.
        // Lua and shader graphs keep their own code and resource summaries.
        if (Script && node.Kind == ScriptNodeKind.Start) return "Команда сцены";
        if (Script && node.Kind == ScriptNodeKind.End)
            return node.EndAction switch
            {
                ScriptEndAction.Menu => "Главное меню",
                ScriptEndAction.Screen => "Экран: " + node.Path,
                ScriptEndAction.Exit => "Закрыть игру",
                _ => "Завершить ветку / вернуться"
            };
        return node.Lua?.Code.Trim() ?? (node.Text.Length > 0 ? node.Text : node.Path);
    }

    private CanvasIndex Index()=>new(graph.Nodes.Select(n=>
    {
        var outputs=n.Outputs().Select((port,i)=>(port.Label,port.Target,n.TargetInput(i))).ToArray();
        bool data=graph.IsShader && ShaderCommands.IsShader(n.Kind) && n.Shader!=null;
        string[] inputs=data ? ShaderCommands.Inputs(n.Kind) : n.Plugin?.Inputs ??
            (n.Kind is ScriptNodeKind.Start or ScriptNodeKind.Initialization or ScriptNodeKind.Comment ? [] : ["Вход"]);
        var box=new UiRect(n.X,n.Y,n.Width,n.Height??Math.Max(136,88+Math.Max(inputs.Length,outputs.Length)*28));
        return new CanvasBlock(n.Id,box,Title(n),Summary(n),Color(n),
            panel.Style.Vision!="normal" ? Presentation(n).Foreground.R==0 :
                n.Kind==ScriptNodeKind.Start || data || CommandCatalog.IsCalculation(n.Kind),inputs,outputs)
        {
            Badge=panel.Style.Vision=="normal"?null:CategorySymbols.Paths[CategorySymbols.SymbolFor(Group(n))],
            Values=data,ShaderHeader=data,
            Sources=data?n.Shader!.Inputs.Select(p=>(Array.IndexOf(inputs,p.Key),p.Value.Node,p.Value.Output)).ToArray():[]
        };
    }).ToArray());

    // Pan and minimap drags change only the canvas origin. The inspector,
    // tabs and zoom slider keep their layout. UpdateMap freezes the transform
    // while the pointer is dragging the minimap itself.
    void ICanvasActions.Camera(UiTransform camera)
    {
        Canvas.Update(new(Canvas.View.Viewport,camera));
        Gestures.UpdateMap(Gestures.Map?.Area);
    }

    public void Camera(UiTransform camera)
    {
        Canvas.Update(new(Canvas.View.Viewport,camera));
        panel.Layout();
    }

    public void Zoom(double change,double x,double y)
    {
        var camera=Canvas.View.Camera;
        var (sx,sy)=camera.ToLocal(x,y);
        double scale=Math.Clamp(camera.Scale+change,.4,1.5);
        Camera(new(x-sx*scale,y-sy*scale,scale));
    }

    public void Select(string[] ids)
    {
        buttonIds=null;
        Canvas.SetSelection(ids);
        expanded=-1;
        ResetRecipe();
        properties.Reset();
        Inspector.Set(++revision,Fields());
        Canvas.Update(Canvas.View);
    }

    private void Rebuild(bool reset=false,string? focus=null)
    {
        Canvas.Replace(Index());
        Canvas.Update(Canvas.View);
        if (reset) { revision++; ResetRecipe(); properties.Reset(); }
        Inspector.Set(revision,Fields(),focus);
    }

    // Only commit a whole graph revision after validation. On failure keep
    // both history stacks and the previous save fingerprint untouched.
    private void Change(Action edit,bool reset=false,string? focus=null,string? field=null)
    {
        string before=Source;
        try
        {
            edit();
            string after=graph.Serialize();
            if (before==after) { if (field!=null) Rebuild(); return; }
            history.Remember(before);
            Source=after;
        }
        catch(Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException)
        {
            graph=GraphDocument.Parse(before);
            Function=new(graph.FunctionName,singleLine:true);
            panel.Status=ex.Message;
            if (field!=null) properties.Reject(field,ex.Message);
            else reset=true;
        }
        Rebuild(reset,focus);
    }

    public void History(bool redo)
    {
        void Restore(string source)
        {
            graph=GraphDocument.Parse(source);
            Function=new(graph.FunctionName,singleLine:true);
            Source=source;
            expanded=-1;
        }
        bool changed=redo ? history.Redo(()=>Source,Restore) : history.Undo(()=>Source,Restore);
        if (changed) Rebuild(true);
    }

    public void Rename()=>Change(()=>graph.FunctionName=Function.Value);
    public void Move(double dx,double dy)=>Change(()=>GraphEdits.Move(graph,GraphEdits.Positions(graph,Canvas.Selection),new(dx,dy)));
    public void Resize(string id,UiRect bounds)=>Change(()=>GraphEdits.Resize(graph.Nodes.First(n=>n.Id==id),
        new(bounds.X,bounds.Y),bounds.Width,bounds.Height));

    public void Connect(CanvasPort a,CanvasPort b)
    {
        if (b.Output>=0) (a,b)=(b,a);
        if (a.Output is not >=0 || b.Output>=0) return;
        var from=graph.Nodes.First(n=>n.Id==a.Id);
        var to=graph.Nodes.First(n=>n.Id==b.Id);
        int input=b.Output is {} row ? -1-row : 0;
        Change(()=>
        {
            if (graph.IsShader && to.Shader!=null && from.Shader!=null)
                to.Shader.Inputs[ShaderCommands.Inputs(to.Kind)[input]]=new(a.Id,a.Output.Value);
            else if (!graph.IsShader) from.SetOutput(a.Output.Value,b.Id,input);
        });
    }

    public void Disconnect(CanvasPort port)
    {
        var n=graph.Nodes.First(n=>n.Id==port.Id);
        if (port.Output is not {} index) return;
        Change(()=>
        {
            if (graph.IsShader && index<0 && n.Shader!=null) n.Shader.Inputs.Remove(ShaderCommands.Inputs(n.Kind)[-index-1]);
            else if (index>=0 && !graph.IsShader)
            {
                if (IsChoice(n) && index<n.Options.Count) ChoiceEdits.Disconnect(n,n.Options,index,()=>{});
                else n.SetOutput(index,null);
            }
        },true);
    }

    public void Dispose()
    {
        disposed=true;
        Overlay?.Dispose();
        Inspector.Dispose();
        Canvas.Dispose();
    }
}
