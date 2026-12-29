// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Collections.Immutable;
using System.Diagnostics;
using KNE.Editor.Sdl;
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Rendering;
using Lidara.UI.Core;
using SkiaSharp;

namespace KNE;

internal sealed partial class Workspace
{
    private ShaderView? shader;

    private void PreviewShader(Document doc)
    {
        shader?.Dispose();
        shader=null;
        shader=new ShaderView(this,doc);
    }

    internal void UpdateShader()
    {
        if (shader==null) return;
        try
        {
            if (!ReferenceEquals(shader.Document,session.ActiveDocument)) shader.Dispose();
            else shader.Update();
        }
        catch(Exception error)
        {
            shader.Dispose();
            Panel.Status=error.Message;
            Panel.Layout();
        }
        if (shader.Closed) shader=null;
    }

    private sealed class ShaderView : IDisposable
    {
        private readonly Workspace owner;
        private readonly SceneWindow window;
        private readonly WindowEvents events;
        private readonly CanvasInk ink;
        private readonly EditorAutomation automation;
        private readonly ShaderPanel Panel;
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private readonly List<(int Slot,int Component)> slots=[];
        private readonly CancellationTokenSource lifetime=new();
        private Task<(ProgramAsset Program,ShaderCompilation Description)>? compiling;
        private string? source,errorNode;
        private bool disposed;
        private SceneImage? image;
        private FramePlan? plan;
        private UiRect picture;
        private ProgramAsset? program;
        private long frame,texture,drawn=-1;
        internal Document Document { get; }
        internal bool Closed=>disposed;

        internal ShaderView(Workspace owner,Document doc)
        {
            this.owner=owner;
            Document=doc;
            double scale=owner.Panel.View.Projection.Scale;
            var view=new UiViewport((int)Math.Round(980*scale),(int)Math.Round(680*scale),96*scale);
            window=owner.display.Open(owner.window.Api,"Предпросмотр шейдера · "+doc.Title,view.PixelWidth,view.PixelHeight,default,hidden:true);
            try
            {
                events=window.Observe(()=>{});
                window.MinimumSize((int)Math.Round(700*scale),(int)Math.Round(500*scale));
                Panel=new(view,Choose,Go,Adjust);
                ink=new(doc.Graph!.Canvas,new(0xff241e32),SKColors.White,new(0xffc7bed7));
                EditorCanvas.Attach(window,c=>ink.DrawParameters(c,Panel,picture));
                automation=new(window.NativeHandle,Panel.Root,()=>!disposed && owner.session.ActiveDocument==doc,
                    ()=>Panel.Root.TryPresent(),owner.post);
                window.Show();
            }
            catch
            {
                automation?.Dispose();
                Panel?.Dispose();
                ink?.Dispose();
                events?.Dispose();
                window.Dispose();
                throw;
            }
        }

        private void Go()
        {
            if (errorNode==null || source!=Document.Graph!.Source || owner.session.ActiveDocument!=Document) return;
            Document.Graph!.RevealNode(errorNode);
            owner.Panel.Layout();
            // The callback can be running inside a Lidara.UI input dispatch.
            owner.post(Dispose);
        }

        private static (ProgramAsset,ShaderCompilation) Compile(string root,string key,
            Dictionary<string,string> drafts,CancellationToken token)
        {
            // Freeze the exact input of the validation pass for the renderer.
            // Read only reachable includes. Open tabs take precedence over disk.
            var files=ImmutableDictionary.CreateBuilder<string,string>(StringComparer.OrdinalIgnoreCase);
            GraphDocument Read(string path)
            {
                token.ThrowIfCancellationRequested();
                if (!files.TryGetValue(path,out var text))
                {
                    if (!drafts.TryGetValue(path,out text))
                    {
                        var file=PathSafety.ResolveRelative(root,path);
                        if (new FileInfo(file).Length>2097152) throw new InvalidDataException("Шейдер больше 2 МиБ.");
                        text=File.ReadAllText(file);
                    }
                    files.Add(path,text);
                }
                return GraphDocument.Parse(text);
            }
            ShaderInclude Resolve(GraphNodeData node)
            {
                string child=node.Path.Replace('\\','/');
                if (child.StartsWith("$PROJECT/",StringComparison.Ordinal)) child=child[9..];
                if (!ScriptPaths.IsShaderPath(child) || child.StartsWith("plugins/",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Выберите .kneshader внутри проекта вне plugins.")
                        {Data={["KNE.Shader.NodeId"]=node.Id}};
                PathSafety.ResolveRelative(root,child);
                return new(child,()=>Read(child));
            }
            var description=ShaderCompiler.Compile(Read(key),key,Resolve,null,n=>GraphSession.Title((GraphNode)n));
            token.ThrowIfCancellationRequested();
            var prepared=new ProjectShaderCache().Prepare(SceneResources.Empty,
                SceneSnapshot.Empty with {Shaders=[key]},files.ToImmutable());
            return (prepared.Resources.Programs[key],description);
        }

        internal void Update()
        {
            Pump();
            if(disposed) return;
            // Use each graph's last valid revision. Document.Source also
            // validates unfinished inspector fields for saving and would
            // close the preview while a slider range is being typed.
            // Keep at most one compilation in flight. If a gesture changed the
            // graph in the meantime, discard its result before touching the GPU.
            if (compiling is {IsCompleted:true} task)
            {
                compiling=null;
                try
                {
                    var pair=task.GetAwaiter().GetResult();
                    if (source==Document.Graph!.Source) Publish(pair.Program,pair.Description);
                }
                catch(Exception error) when(error is not OutOfMemoryException)
                {
                    if (source==Document.Graph!.Source)
                    {
                        program=null;
                        plan=null;
                        errorNode=error.Data["KNE.Shader.NodeId"] as string;
                        Panel.Set([],error.Message,errorNode!=null);
                    }
                }
            }
            if (compiling==null && source!=Document.Graph!.Source)
            {
                source=Document.Graph!.Source;
                errorNode=null;
                var root=owner.Root;
                var drafts=owner.session.Tabs.Select(t=>t.Document!).Where(d=>ScriptPaths.IsShaderPath(d.Path))
                    .ToDictionary(d=>d.Path,d=>d.Graph!.Source,StringComparer.OrdinalIgnoreCase);
                var token=lifetime.Token;
                compiling=Task.Run(()=>Compile(root,Document.Path,drafts,token),token);
                Panel.Set([],"Подготовка шейдера…",false);
            }
            if (drawn!=Panel.Frame.Revision || program?.UsesTime==true)
            {
                Draw(clock.Elapsed);
                if (drawn!=Panel.Frame.Revision) automation.Publish();
                drawn=Panel.Frame.Revision;
            }
        }

        private void Publish(ProgramAsset asset,ShaderCompilation compiled)
        {
            program=asset;
            slots.Clear();
            var fields=new List<ShaderField>();
            for(int i=0;i<compiled.Parameters.Count;i++)
            {
                var p=compiled.Parameters[i];
                for(int j=0;j<p.Values.Length;j++)
                {
                    slots.Add((i,j));
                    string suffix=p.Values.Length==1?"":" · "+(p.Kind==ScriptNodeKind.ShaderColor?"RGBA":"XYZW")[j];
                    fields.Add(new(p.Name+suffix,p.Minimum,p.Maximum,p.Values[j]));
                }
            }
            Panel.Set(fields.ToArray(),Document.Title,false);
            if(image!=null) { Replan(); return; }
            const int w=512,h=320;
            var rgba=new byte[w*h*4];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++)
            {
                int i=(y*w+x)*4;
                rgba[i]=(byte)((x/32+y/32)%2==0?220:60);
                rgba[i+1]=(byte)(y*255/h);
                rgba[i+2]=(byte)(x*255/w);
                rgba[i+3]=255;
            }
            Replace(w,h,rgba);
        }

        private void Replace(int w,int h,byte[] pixels)
        {
            var next=new SceneImage(new("preview-"+(++texture),0),w,h,pixels);
            window.ReplaceImages([next]);
            image=next;
            Replan();
        }

        private void Choose()
        {
            if (owner.PickFile(window.NativeHandle,"Выбрать текстуру","Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.webp") is not {} path) return;
            try
            {
                using var codec=SKCodec.Create(path)??throw new InvalidDataException("Не удалось прочитать изображение.");
                var info=codec.Info;
                if ((long)info.Width*info.Height>16777216) throw new InvalidDataException("Текстура больше 16 Мп.");
                using var bitmap=SKBitmap.Decode(codec,new(info.Width,info.Height,SKColorType.Rgba8888,SKAlphaType.Premul))
                    ??throw new InvalidDataException("Не удалось декодировать изображение.");
                Replace(info.Width,info.Height,bitmap.Bytes);
            }
            catch(Exception e) when (e is IOException or InvalidDataException or ArgumentException)
            { Panel.Set(Panel.Fields.ToArray(),e.Message,false); }
        }

        private void Adjust(int index,double value)
        {
            if (program==null || program.Identity) return;
            var (slot,component)=slots[index];
            var uniform=program.Parameters[slot];
            var next=uniform with {Values=uniform.Values.SetItem(component,value)};
            program=program with {Parameters=program.Parameters.SetItem(slot,next)};
            Replan();
        }

        private void Replan()
        {
            drawn=-1;
            plan=null;
            if (image==null || program==null) return;
            var box=Panel.Picture;
            double scale=Math.Min(box.Width/image.Width,box.Height/image.Height);
            double w=image.Width*scale,h=image.Height*scale;
            picture=new(box.X+(box.Width-w)/2,box.Y+(box.Height-h)/2,w,h);
            // The common renderer filters the 1280x720 logical stage. Map it
            // to the fitted picture only, then draw the sidebar at client DPI.
            var table=ResourceTable.Empty with {Textures=ResourceTable.Empty.Textures.Add(image.Key,
                new(image.Key,image.Width,image.Height,default))};
            Rect r=new(0,0,1280,720);
            Draw original=new(r,r,new Image(image.Key));
            if (program.Kernel is not {} fx) plan=FramePlan.Compose([original],table);
            else
            {
                var filter=new ApplyProgram(fx.Key,EffectKernel.Entry,"scene",[],program.Parameters,program.UsesTime);
                table=table with {Programs=table.Programs.Add(fx.Key),Kernels=table.Kernels.Add(fx.Key,fx)};
                plan=FramePlan.Compose([original,new(r,r,filter,Blend:BlendMode.Replace)],table);
            }
        }

        private void Pump()
        {
            if (disposed) return;

            bool close=false,resize=false;
            events.Drain(e=>
            {
                switch(e.Action)
                {
                    case WindowAction.Repaint: drawn=-1; break;
                    case WindowAction.Close: close=true; break;
                    case WindowAction.Resize: resize=true; break;
                    case WindowAction.Blur: Panel.Cancel(); break;
                    case WindowAction.Press: Panel.Press(e.X,e.Y); break;
                    case WindowAction.Release: Panel.Release(e.X,e.Y); break;
                    case WindowAction.Move: Panel.Move(e.X); break;
                    case WindowAction.Wheel: Panel.Wheel(e.Steps); break;
                    case WindowAction.Key when e.Key==WindowKey.Escape: close=true; break;
                    case WindowAction.Key when Enum.TryParse<UiKey>(e.Key.ToString(),out var key):
                        if (!e.Repeat || key is UiKey.Left or UiKey.Right) Panel.Key(key,e.Shift);
                        break;
                }
            });
            if (close) { Dispose(); return; }
            if (resize || window.RefreshPending)
            {
                var metrics=window.Metrics();
                var (w,h)=EditorCanvas.Size(metrics);
                if (w==0 || h==0) return;
                window.Rebuild(metrics,OutputLoss.Outdated);
                Panel.Resize(new(w,h,metrics.DpiX*96));
                Replan();
                drawn=-1;
            }
        }

        private void Draw(TimeSpan time)
        {
            if (disposed) return;
            var view=Panel.View;
            double d=view.Projection.Scale;
            var projection=plan==null ? new Projection(0,0,1,1) :
                new Projection(picture.X*d,picture.Y*d,picture.Width*d/1280,picture.Height*d/720);
            Rect full=new(0,0,view.PixelWidth,view.PixelHeight);
            var content=plan ?? FramePlan.Compose([new(full,full,new Rectangle(0xff000000))],ResourceTable.Empty);
            var drawing=new DrawingFrame(new(1,1,1,++frame),projection,time,content)
                { Width=view.PixelWidth,Height=view.PixelHeight };
            EditorCanvas.TryPresent(window,drawing);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            lifetime.Cancel();
            // The producer has no UI continuation. Observe a late fault even
            // if closing the tab stopped polling before compilation completed.
            if (compiling!=null)
                _=compiling.ContinueWith(t=>{ _=t.Exception; },TaskContinuationOptions.OnlyOnFaulted);
            lifetime.Dispose();
            automation.Dispose();
            events.Dispose();
            Panel.Dispose();
            ink.Dispose();
            window.Dispose();
        }
    }
}
