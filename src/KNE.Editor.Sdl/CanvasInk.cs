// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using Lidara.UI.Core;
using SkiaSharp;

namespace KNE.Editor.Sdl;

// Both hosts draw the very same visible frame. Nothing in this pass visits
// editor controls, scans the document, or rasterizes a bitmap on the CPU.
internal sealed partial class CanvasInk(FlowCanvas graph, SKColor surface, SKColor text, SKColor muted) : IDisposable
{
    private readonly SKPaint ink=new() {IsAntialias=true};
    private readonly SKPath path=new();
    private readonly SKTypeface regular=SKTypeface.FromFamilyName("Segoe UI");
    private readonly SKTypeface bold=SKTypeface.FromFamilyName("Segoe UI",SKFontStyle.Bold);
    private readonly SKFont font=new();
    private static readonly SKColor[] Palette=new[]{"#F06AA6", "#F6AD55", "#F4E285", "#58CFA0", "#55BEF0", "#7C5CFF", "#D275E5"}.Select(v=>SKColor.Parse(v)).ToArray();

    public void Draw(SKCanvas c)
    {
        using var state=new SKAutoCanvasRestore(c);
        var p=graph.View.Pixels;
        c.Translate((float)p.X,(float)p.Y);
        c.Scale((float)p.Scale);
        foreach (var command in graph.Frame.Commands)
        {
            var n=graph.Frame.Nodes[command.Node];
            var (kind,i,j)=graph.Part(n);
            if (kind==PartKind.Wire)
            {
                var w=graph.Link(i);
                float x=(float)w.X,y=(float)w.Y,end=(float)w.Right,bottom=(float)w.Bottom,d=(float)w.Bend;
                path.Rewind();
                path.MoveTo(x,y);
                path.CubicTo(x+d,y,end-d,bottom,end,bottom);
                Stroke(new SKColor(w.Color).WithAlpha(204),2.2f);
                c.DrawPath(path,ink);
                path.Rewind();
                path.MoveTo(end-10,bottom-5);
                path.LineTo(end,bottom);
                path.LineTo(end-10,bottom+5);
                path.Close();
                Fill(new(w.Color));
                c.DrawPath(path,ink);
                continue;
            }

            var b=graph.Block(i);
            var (left,top)=p.ToLocal(n.Bounds.X,n.Bounds.Y);
            var box=SKRect.Create((float)left,(float)top,(float)(n.Bounds.Width/p.Scale),(float)(n.Bounds.Height/p.Scale));
            var color=new SKColor(b.Color);
            switch (kind)
            {
                case PartKind.Card:
                    Fill(surface);
                    c.DrawRoundRect(box,11,11,ink);
                    Fill(color);
                    var head=box;
                    head.Bottom=head.Top+33.5f;
                    using (var gradient=b.ShaderHeader ? SKShader.CreateLinearGradient(head.Location,
                        new(head.Right,head.Bottom),Palette,null,SKShaderTileMode.Clamp) : null)
                    {
                        ink.Shader=gradient;
                        c.DrawRoundRect(head,9,9,ink);
                        c.DrawRect(head.Left,head.Top+12,head.Width,head.Height-12,ink);
                        ink.Shader=null;
                    }
                    Stroke(n.Semantics.Selected==true ? SKColors.DarkOrange : color,n.Semantics.Selected==true ? 2.5f : 1.5f);
                    box.Inflate(-.75f,-.75f);
                    c.DrawRoundRect(box,11,11,ink);
                    if (n.Id==graph.Root.Input.Focused)
                    {
                        box.Inflate(-3,-3);
                        Stroke(text,1);
                        c.DrawRoundRect(box,8,8,ink);
                    }
                    break;
                case PartKind.Input:
                case PartKind.Output:
                    Fill(SKColors.White);
                    c.DrawOval(box,ink);
                    Stroke(new SKColor(b.PortColor),2);
                    box.Inflate(-1,-1);
                    c.DrawOval(box,ink);
                    c.DrawLine(box.MidX-2,box.MidY-5,box.MidX+3,box.MidY,ink);
                    c.DrawLine(box.MidX+3,box.MidY,box.MidX-2,box.MidY+5,ink);
                    break;
                case PartKind.Title:
                    Label(c,box,b.Title,b.DarkTitle ? SKColors.Black : SKColors.White,12,true);
                    break;
                case PartKind.Summary:
                    Label(c,box,b.Summary,text,12,wrap:true);
                    break;
                case PartKind.InputLabel:
                    Label(c,box,b.Inputs[j],muted,11);
                    break;
                case PartKind.OutputLabel:
                    Label(c,box,b.Outputs[j].Label,muted,11,right:true);
                    break;
            }
        }
    }

    private void Label(SKCanvas c, SKRect box, string value, SKColor color, float size,
        bool heading=false, bool right=false, bool wrap=false,int lines=2)
    {
        if (value.Length==0) return;
        using var clip=new SKAutoCanvasRestore(c);
        c.ClipRect(box);
        font.Typeface=heading ? bold : regular;
        font.Size=size;
        Fill(color);
        float y=wrap ? box.Top+12 : box.MidY+4;
        // Card summaries use two lines. Diagnostics can wrap in a taller area.
        for (int line=0;line<(wrap ? lines : 1) && value.Length>0;line++,y+=16)
        {
            string label=value;
            if (font.MeasureText(value)>box.Width)
            {
                bool split=wrap && line+1<lines;
                // Search only at grapheme boundaries. A long inspector
                // value must not require measuring every shorter suffix.
                var starts=System.Globalization.StringInfo.ParseCombiningCharacters(value);
                int lo=0,hi=starts.Length;
                while (lo+1<hi)
                {
                    int mid=(lo+hi)/2;
                    if (font.MeasureText(value[..starts[mid]]+(split ? "" : "…"))<=box.Width) lo=mid;
                    else hi=mid;
                }
                int length=starts[lo];
                if (split && value.LastIndexOf(' ',length) is >0 and var space) length=space;
                label=value[..length]+(split ? "" : "…");
                value=value[length..].TrimStart();
            }
            else value="";
            c.DrawText(label,right ? box.Right : box.Left+(heading ? 2 : 0),y,
                right ? SKTextAlign.Right : SKTextAlign.Left,font,ink);
        }
    }

    private void Fill(SKColor color) { ink.Style=SKPaintStyle.Fill; ink.Color=color; }
    private void Stroke(SKColor color,float width)
    {
        ink.Style=SKPaintStyle.Stroke; ink.StrokeWidth=width; ink.Color=color;
    }
    public void Dispose()
    {
        font.Dispose(); bold.Dispose(); regular.Dispose(); path.Dispose(); ink.Dispose();
    }
}
