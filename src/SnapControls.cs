using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;

namespace Korovai {
    internal sealed class BrushPrefs {
        internal int Thickness=3,ColorIndex;
        internal static BrushPrefs Load(string folder) {
            var p=new BrushPrefs();
            try {
                string file=Path.Combine(folder,"brush.txt");
                if(File.Exists(file)) {
                    var pair=File.ReadAllText(file).Split(',');
                    int size,index;
                    if(pair.Length==2 && int.TryParse(pair[0],out size) && size>=1 && size<=16 &&
                       int.TryParse(pair[1],out index) && index>=0 && index<Palette.Length) {
                        p.Thickness=size;p.ColorIndex=index;
                    }
                }
            } catch(IOException){} catch(UnauthorizedAccessException){}
            return p;
        }
        internal void Save(string folder) {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"brush.txt"),Thickness+","+ColorIndex);
        }
        internal static readonly Color[] Palette={Selection.Red,Color.FromArgb(35,111,240),Color.FromArgb(26,153,96),
            Color.FromArgb(255,188,34),Color.White,Selection.Black};
    }

    internal class PaperStrip : FlowLayoutPanel {
        internal static GraphicsPath Round(float x,float y,float w,float h,float radius) {
            var path=new GraphicsPath();
            float d=radius*2;
            path.AddArc(x,y,d,d,180,90);path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        internal PaperStrip(){
            SetStyle(ControlStyles.SupportsTransparentBackColor|ControlStyles.ResizeRedraw,true);
            DoubleBuffered=true;
            // A native window region clips curved edges to whole pixels.
            BackColor=Color.Transparent;
        }
        internal static void Smooth(Graphics target,Size size,Action<Graphics> paint) {
            if(size.Width<=0 || size.Height<=0)return;
            const int factor=4;
            using(var layer=new Bitmap(size.Width*factor,size.Height*factor,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
                using(var g=Graphics.FromImage(layer)) {
                    g.ScaleTransform(factor,factor);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    paint(g);
                }
                var state=target.Save();
                target.InterpolationMode=InterpolationMode.HighQualityBilinear;
                target.PixelOffsetMode=PixelOffsetMode.Half;
                target.DrawImage(layer,new Rectangle(Point.Empty,size),0,0,layer.Width,layer.Height,GraphicsUnit.Pixel);
                target.Restore(state);
            }
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if(Width<3 || Height<3)return;
            Smooth(e.Graphics,ClientSize,g=>{
                float radius=Math.Min(11*e.Graphics.DpiX/96f,(Math.Min(Width,Height)-1)/2f);
                using(var p=Round(.5f,.5f,Width-1,Height-1,radius))
                using(var fill=new SolidBrush(Selection.Paper))
                using(var line=new Pen(Color.FromArgb(180,172,157))){
                    g.FillPath(fill,p);g.DrawPath(line,p);
                }
            });
        }
    }

    // Glyphs share a 24-unit grid and rounded strokes at every DPI.
    internal sealed class SnapButton : Button {
        internal string Glyph;
        internal bool Selected,Primary;
        internal int Thickness;
        internal Color Sample;
        bool hover;
        internal SnapButton() {DoubleBuffered=true;TabStop=false;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.Clear(Selection.Paper);
            Color ink=Primary || Selected?Color.White:Selection.Black;
            if(Selected || Primary || hover) {
                var bg=Primary?(hover?Color.FromArgb(202,43,30):Selection.Red):
                    Selected?Selection.Black:Color.FromArgb(229,223,211);
                using(var fill=new SolidBrush(bg))
                using(var path=PaperStrip.Round(0,0,Width-1,Height-1,Height*.21f))g.FillPath(fill,path);
            }
            bool label=!string.IsNullOrEmpty(Text);
            float scale=Height/36f;
            var state=g.Save();
            g.TranslateTransform((label?9*scale:Width/2f-11*scale),Height/2f-11*scale);
            g.ScaleTransform(22*scale/24,22*scale/24);
            using(var p=new Pen(ink,1.9f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            using(var b=new SolidBrush(ink)) {
                switch(Glyph) {
                    case "Move":
                        g.DrawLine(p,2,12,22,12);g.DrawLine(p,12,2,12,22);
                        for(int i=0;i<4;i++){
                            g.DrawLines(p,new[]{new Point(9,5),new Point(12,2),new Point(15,5)});
                            g.TranslateTransform(12,12);g.RotateTransform(90);g.TranslateTransform(-12,-12);
                        }break;
                    case "Arrow":
                        g.DrawLine(p,4,20,20,4);g.DrawLine(p,9,4,20,4);g.DrawLine(p,20,4,20,15);break;
                    case "Box":
                        using(var path=PaperStrip.Round(2.5f,4.5f,19,15,2))g.DrawPath(p,path);break;
                    case "Pen":
                        g.DrawPolygon(p,new[]{new Point(3,21),new Point(4,15),new Point(16,3),new Point(21,8),new Point(9,20)});
                        g.DrawLine(p,13,6,18,11);g.DrawLine(p,4,15,9,20);break;
                    case "Text":
                        g.DrawLines(p,new[]{new Point(4,8),new Point(4,4),new Point(20,4),new Point(20,8)});
                        g.DrawLine(p,12,4,12,20);g.DrawLine(p,8,20,16,20);break;
                    case "Number":
                        g.DrawEllipse(p,2.5f,2.5f,19,19);
                        g.DrawLines(p,new[]{new Point(10,10),new Point(13,8),new Point(13,16)});
                        g.DrawLine(p,10,16,15,16);break;
                    case "Mosaic":
                        for(int i=0;i<9;i++)if(i!=1 && i!=5)g.FillRectangle(b,3+i%3*6.6f,3+i/3*6.6f,5,5);
                        break;
                    case "Cover":
                        g.DrawArc(p,7,3,10,12,180,180);
                        using(var path=PaperStrip.Round(4,9,16,12,2))g.FillPath(b,path);
                        using(var key=new SolidBrush(Selected?Selection.Black:Selection.Paper))g.FillEllipse(key,10,13,4,4);break;
                    case "Color":
                        using(var fill=new SolidBrush(Sample))g.FillEllipse(fill,3,3,18,18);
                        if(Sample==Color.White)g.DrawEllipse(p,3,3,18,18);break;
                    case "Weight":
                        float w=Math.Max(2,Thickness);
                        using(var line=new Pen(b,w){StartCap=LineCap.Round,EndCap=LineCap.Round})
                            g.DrawLine(line,3+w/2,12,21-w/2,12);break;
                    case "Undo":
                        g.DrawLines(p,new[]{new Point(9,4),new Point(3,10),new Point(9,16)});
                        g.DrawBezier(p,3,10,14,10,20,8,21,20);break;
                    case "Save":
                        g.DrawLine(p,12,3,12,15);g.DrawLines(p,new[]{new Point(7,10),new Point(12,15),new Point(17,10)});
                        g.DrawLines(p,new[]{new Point(3,15),new Point(3,20),new Point(21,20),new Point(21,15)});break;
                    case "Copy":
                        using(var path=PaperStrip.Round(8,8,13,13,2))g.DrawPath(p,path);
                        g.DrawLines(p,new[]{new Point(4,16),new Point(3,16),new Point(3,3),new Point(16,3),new Point(16,4)});break;
                    case "Close":g.DrawLine(p,6,6,18,18);g.DrawLine(p,18,6,6,18);break;
                    case "Mic":
                        using(var path=PaperStrip.Round(9,2,6,13,3))g.DrawPath(p,path);
                        g.DrawArc(p,5,5,14,14,0,180);g.DrawLine(p,12,19,12,22);break;
                    case "Audio":
                        g.DrawPolygon(p,new[]{new Point(3,9),new Point(7,9),new Point(12,4),new Point(12,20),new Point(7,15),new Point(3,15)});
                        g.DrawArc(p,11,7,7,10,-65,130);g.DrawArc(p,10,4,12,16,-60,120);break;
                    case "Pointer":
                        g.DrawPolygon(p,new[]{new Point(4,3),new Point(19,13),new Point(13,14),new Point(17,20),new Point(14,22),new Point(10,15),new Point(5,19)});break;
                    case "Record":g.FillEllipse(b,5,5,14,14);break;
                }
            }
            g.Restore(state);
            if(label)TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(36*scale),0,Width-(int)(37*scale),Height),ink,
                TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        }
    }

    internal sealed class StrokeSlider : Control {
        internal int Value=3;
        internal Action<int> Changed;
        int LeftEdge {get{return Height/2;}}
        int Span {get{return Width-Height*2;}}
        internal StrokeSlider(){
            DoubleBuffered=true;BackColor=Selection.Paper;Cursor=Cursors.Hand;
            AccessibleName="Толщина линии";AccessibleRole=AccessibleRole.Slider;
        }
        void Adjust(int x){Changed(1+(int)Math.Round(15*Math.Max(0,Math.Min(1,(x-LeftEdge)/(double)Span))));}
        protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left){Capture=true;Adjust(e.X);}}
        protected override void OnMouseMove(MouseEventArgs e){if(Capture)Adjust(e.X);}
        protected override void OnMouseUp(MouseEventArgs e){Capture=false;}
        protected override void OnPaint(PaintEventArgs e){
            PaperStrip.Smooth(e.Graphics,ClientSize,g=>{
                float y=Height*.5f,x=LeftEdge+(Value-1)*Span/15f;
                float radius=Height*.2f;
                using(var p=new Pen(Color.FromArgb(206,199,187),Height/12f)){
                    p.StartCap=p.EndCap=LineCap.Round;
                    g.DrawLine(p,LeftEdge,y,LeftEdge+Span,y);
                    p.Color=Selection.Red;g.DrawLine(p,LeftEdge,y,x,y);
                }
                using(var fill=new SolidBrush(Selection.Red))g.FillEllipse(fill,x-radius,y-radius,radius*2,radius*2);
                g.FillEllipse(Brushes.White,x-radius/3,y-radius/3,2*radius/3,2*radius/3);
            });
            TextRenderer.DrawText(e.Graphics,Value.ToString(),Font,new Rectangle(Width-Height,0,Height,Height),Selection.Black,
                TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
        }
    }
}
