// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Collections.Immutable;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Editor.UI;
using KNE.Editor.Sdl;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Rendering;
using Lidara.UI.Core;
using Microsoft.Win32;

namespace KNE.Tests.Phase9;

// Owned by the same SDL video thread as the graph. The original editor
// keeps its WPF inspector. There is no game, Lua worker or asset scan.
internal sealed class CanvasShaderPreview : IDisposable
{
    private readonly SceneWindow window;
    private readonly WindowEvents events;
    private readonly ProjectInfo project;
    private readonly ScriptEditor editor;
    private readonly ScriptDocument document;
    private readonly CancellationTokenSource lifetime;
    private readonly ShaderPreviewRevision revisions;
    private readonly List<(int Slot,int Component)> slots=[];
    private ProgramAsset? program;
    private SceneImage? image;
    private UiRect picture;
    private FramePlan? plan;
    private long frame,texture;
    private bool disposed;
    internal ShaderPanel Panel { get; }
    internal string? ErrorNode { get; private set; }
    internal CompiledShaderGraph? Compiled { get; private set; }
    internal bool Closed => disposed;
    internal string? Failure { get; private set; }
    internal KNE.Graphics.Backends.DeviceResources Resources=>window.Device.Resources;
    internal int Publications { get; private set; }

    internal CanvasShaderPreview(SceneDisplay display,OutputMode api,ProjectInfo project,ScriptEditor editor,
        CanvasInk ink,UiViewport view,bool show)
    {
        this.project=project;
        this.editor=editor;
        document=editor.Document!;
        lifetime=CancellationTokenSource.CreateLinkedTokenSource(editor.DocumentLifetime);
        revisions=new(lifetime.Token);
        window=display.Open(api,"Предпросмотр шейдера · "+Path.GetFileName(document.FilePath),
            view.PixelWidth,view.PixelHeight,default,hidden:true);
        try
        {
            events=window.Observe(()=>{});
            window.MinimumSize((int)(700*view.Projection.Scale),(int)(500*view.Projection.Scale));
            Panel=new(view,Choose,Go,Adjust);
            window.Layer.CanvasContent=c=>ink.DrawParameters(c,Panel,picture);
            if (show) window.Show();
        }
        catch { window.Dispose(); lifetime.Dispose(); throw; }
    }

    private void Go()
    {
        if (ErrorNode!=null && editor.Document==document && !lifetime.IsCancellationRequested)
            editor.NavigateToBlock(ErrorNode);
    }

    internal Task CompileAsync()
    {
        // Serialize on the UI thread, then validate the exact same draft
        // and includes for the portable GLSL and the GPU kernel.
        string json=document.Graph!.Serialize(), path=document.FilePath;
        string key=Path.GetRelativePath(project.Path,path).Replace('\\','/');
        return revisions.RunAsync(token=>Task.Run(()=>
        {
            var files=ImmutableDictionary.CreateBuilder<string,string>(StringComparer.OrdinalIgnoreCase);
            files.Add(key,json);
            var compiled=ShaderGraphCompiler.CompileSnapshot(VisualScript.Parse(json),project.Path,path,null,files);
            token.ThrowIfCancellationRequested();
            var prepared=new ProjectShaderCache().Prepare(SceneResources.Empty,
                SceneSnapshot.Empty with { Shaders=[key] },files.ToImmutable());
            return (compiled,prepared.Resources.Programs[key]);
        },token),pair=>
        {
            (Compiled,program)=pair;
            ErrorNode=Failure=null;
            slots.Clear();
            var fields=new List<ShaderField>();
            for (int i=0;i<Compiled.Parameters.Count;i++)
            {
                var p=Compiled.Parameters[i];
                for (int j=0;j<p.Values.Length;j++)
                {
                    slots.Add((i,j));
                    string suffix=p.Values.Length==1 ? "" : " · "+(p.Kind==ScriptNodeKind.ShaderColor ? "RGBA" : "XYZW")[j];
                    fields.Add(new(p.Name+suffix,p.Minimum,p.Maximum,p.Values[j]));
                }
            }
            Panel.Set(fields.ToArray(),Path.GetFileName(path),false);
            if (image==null) SetSource(ShaderPreviewWindow.Sample());
            else Replan();
            Publications++;
        },error=>
        {
            program=null; Compiled=null; plan=null;
            Failure=error.Message;
            ErrorNode=ShaderPreviewRevision.Node(error);
            Panel.Set([],Failure,ErrorNode!=null);
        });
    }

    private void Choose()
    {
        var dialog=new OpenFileDialog { InitialDirectory=project.Path,Filter="Изображения|"+SceneResourceFilters.ImagePattern };
        if (dialog.ShowDialog()!=true) return;
        try
        {
            var cache=new SceneAssetCache();
            cache.Configure(project.Engine.Performance.Graphics);
            SetSource(cache.Load(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or InvalidDataException)
        { Panel.Set(Panel.Fields.ToArray(),ex.Message,false); }
    }

    internal void SetSource(BitmapSource source)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        int w=source.PixelWidth,h=source.PixelHeight;
        var pixels=new byte[checked(w*h*4)];
        new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0).CopyPixels(pixels,w*4,0);
        for (int i=0;i<pixels.Length;i+=4) (pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);
        var next=new SceneImage(new("preview-"+(++texture),0),w,h,pixels);
        window.ReplaceImages([next]);
        image=next;
        Replan();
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

    internal void Pump()
    {
        if (disposed) return;
        if (editor.Document!=document || lifetime.IsCancellationRequested) { Dispose(); return; }
        bool close=false,resize=false;
        events.Drain(e=>
        {
            switch(e.Action)
            {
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
            var (w,h)=SceneWindow.Size(metrics);
            if (w==0 || h==0) return;
            window.Rebuild(metrics,OutputLoss.Outdated);
            Panel.Resize(new(w,h,metrics.DpiX*96));
            Replan();
        }
    }

    internal byte[]? Draw(TimeSpan time,bool capture=false)
    {
        if (disposed || lifetime.IsCancellationRequested) return null;
        var view=Panel.View;
        double d=view.Projection.Scale;
        var projection=plan==null ? new Projection(0,0,1,1) :
            new Projection(picture.X*d,picture.Y*d,picture.Width*d/1280,picture.Height*d/720);
        Rect full=new(0,0,view.PixelWidth,view.PixelHeight);
        var content=plan ?? FramePlan.Compose([new(full,full,new Rectangle(0xff000000))],ResourceTable.Empty);
        var drawing=new DrawingFrame(new(1,1,1,++frame),projection,time,content)
            { Width=view.PixelWidth,Height=view.PixelHeight };
        byte[]? pixels=null;
        if (capture) window.Device.Capture=data=>pixels=data.ToArray();
        try { window.Present(drawing); }
        finally { window.Device.Capture=null; }
        return pixels;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        lifetime.Cancel();
        events.Dispose();
        Panel.Dispose();
        window.Dispose();
        lifetime.Dispose();
        program=null; image=null; plan=null;
    }
}
#endif
