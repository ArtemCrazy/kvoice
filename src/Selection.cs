using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.IO;

namespace Korovai {
    internal enum InkTool { Move, Arrow, Box, Pen, Text, Number, Mosaic, Cover }

    // All points are in physical desktop pixels relative to the frozen bitmap.
    internal sealed class Mark {
        internal InkTool Tool;
        internal Color Ink;
        internal int Width;
        internal List<Point> Points=new List<Point>();
        internal string Text;
        internal static Rectangle Bounds(Point a,Point b) {
            return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
        }
        internal void Draw(Graphics g,Bitmap source) {
            var a=Points[0];var b=Points[Points.Count-1];
            var rect=Bounds(a,b);
            var saved=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(Ink,Width))
            using(var brush=new SolidBrush(Ink)) {
                pen.LineJoin=LineJoin.Round;
                switch(Tool) {
                    case InkTool.Arrow:
                        if(a!=b)using(var head=new AdjustableArrowCap(4,5,true)){
                            pen.CustomEndCap=head;g.DrawLine(pen,a,b);
                        }
                        break;
                    case InkTool.Box:g.DrawRectangle(pen,rect);break;
                    case InkTool.Pen:
                        pen.StartCap=pen.EndCap=LineCap.Round;
                        if(Points.Count>1)g.DrawLines(pen,Points.ToArray());
                        else g.FillEllipse(brush,a.X-Width/2,a.Y-Width/2,Width,Width);
                        break;
                    case InkTool.Number:
                    case InkTool.Text:
                        bool number=Tool==InkTool.Number;
                        int r=Width*4+3;
                        using(var font=new Font("Segoe UI",number?r:Width*3+11,FontStyle.Bold,GraphicsUnit.Pixel))
                        using(var center=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}) {
                            if(number) {
                                g.FillEllipse(brush,a.X-r,a.Y-r,2*r,2*r);
                                g.DrawString(Text,font,Ink.GetBrightness()>.75f?Brushes.Black:Brushes.White,a,center);
                            } else if(!string.IsNullOrEmpty(Text)){
                                g.DrawString(Text,font,Ink.GetBrightness()<.3f?Brushes.White:Brushes.Black,a.X+1,a.Y+1);
                                g.DrawString(Text,font,brush,a);
                            }
                        }
                        break;
                    case InkTool.Cover:
                        g.SmoothingMode=SmoothingMode.None;
                        g.FillRectangle(Brushes.Black,rect);
                        break;
                    case InkTool.Mosaic:
                        if(rect.Width<1 || rect.Height<1)break;
                        using(var small=new Bitmap(Math.Max(1,rect.Width/14),Math.Max(1,rect.Height/14))) {
                            using(var reduced=Graphics.FromImage(small)) {
                                reduced.InterpolationMode=InterpolationMode.HighQualityBilinear;
                                reduced.DrawImage(source,new Rectangle(Point.Empty,small.Size),rect,GraphicsUnit.Pixel);
                            }
                            g.SmoothingMode=SmoothingMode.None;
                            g.InterpolationMode=InterpolationMode.NearestNeighbor;
                            g.PixelOffsetMode=PixelOffsetMode.Half;
                            g.DrawImage(small,rect,new Rectangle(Point.Empty,small.Size),GraphicsUnit.Pixel);
                        }
                        break;
                }
            }
            g.Restore(saved);
        }
    }

    internal sealed class Selection : Form {
        internal static readonly Color Paper=Color.FromArgb(243,239,230), Black=Color.FromArgb(18,18,18), Red=Color.FromArgb(231,59,44);
        readonly Bitmap image;
        readonly Rectangle desktop;
        readonly List<Mark> marks=new List<Mark>();
        readonly Stack<Mark> redo=new Stack<Mark>();
        readonly FlowLayoutPanel bar=new FlowLayoutPanel();
        readonly ToolTip tips=new ToolTip{InitialDelay=240,ReshowDelay=100};
        readonly List<Button> tools=new List<Button>();
        readonly TextBox editor=new TextBox();
        readonly bool video;
        readonly float scale;
        readonly Color[] palette={Red,Color.FromArgb(35,111,240),Color.FromArgb(26,153,96),Color.Gold,Color.White,Black};
        int color,stroke=3;
        InkTool tool;
        Point origin;
        Rectangle area,initial,monitor;
        Mark draft;
        int resize;
        bool dragging,selecting;
        internal bool Mic,Sound,Pointer;
        internal Rectangle RegionPixels {get{return new Rectangle(area.X+desktop.X,area.Y+desktop.Y,area.Width,area.Height);}}
        internal static Bitmap Grab(Rectangle rect) {
            var bitmap=new Bitmap(rect.Width,rect.Height,PixelFormat.Format24bppRgb);
            try {
                using(var g=Graphics.FromImage(bitmap))g.CopyFromScreen(rect.Location,Point.Empty,rect.Size);
                return bitmap;
            } catch {bitmap.Dispose();throw;}
        }
        internal Selection(Bitmap frozen,Rectangle bounds,bool movie,Settings settings) {
            desktop=bounds;image=frozen;video=movie;
            Mic=settings.CaptureMic;Sound=settings.CaptureSound;Pointer=settings.ShowPointer;
            AutoScaleMode=AutoScaleMode.None;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))scale=Math.Max(1,g.DpiX/96);
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            Text=movie?"k.record":"k.snap";
            DoubleBuffered=true;KeyPreview=true;TopMost=true;ShowInTaskbar=false;
            BackColor=Black;Cursor=Cursors.Cross;Bounds=bounds;
            Font=new Font("Segoe UI",Px(14),FontStyle.Regular,GraphicsUnit.Pixel);
            bar.AutoSize=true;bar.AutoSizeMode=AutoSizeMode.GrowAndShrink;
            bar.BackColor=Paper;bar.Padding=new Padding(Px(5));bar.Visible=false;
            bar.Cursor=Cursors.Default;
            Controls.Add(bar);
            if(video) {
                var mic=ActionButton("Микрофон","Записывать микрофон Windows",null);
                var sound=ActionButton("Звук ПК","Записывать звук компьютера",null);
                var cursor=ActionButton("Курсор","Показывать курсор и клики",null);
                mic.Click+=(s,e)=>{Mic=!Mic;Tick(mic,Mic);};
                sound.Click+=(s,e)=>{Sound=!Sound;Tick(sound,Sound);};
                cursor.Click+=(s,e)=>{Pointer=!Pointer;Tick(cursor,Pointer);};
                Tick(mic,Mic);Tick(sound,Sound);Tick(cursor,Pointer);
                ActionButton("●  Записать","Enter",Accept,true);
            } else {
                string[] labels={"✥","↗","□","✎","T","①","▦","■"};
                string[] help={"Переместить область","Стрелка","Рамка","Карандаш","Текст","Номер","Мозаика","Закрыть чёрным"};
                for(int i=0;i<labels.Length;i++){
                    var mode=(InkTool)i;
                    var b=ActionButton(labels[i],help[i]+"  ·  "+(i+1),()=>Pick(mode));
                    b.Font=new Font("Segoe UI Symbol",Px(21),FontStyle.Regular,GraphicsUnit.Pixel);
                    b.Width=Px(36);tools.Add(b);
                }
                Pick(InkTool.Move);
                var swatch=ActionButton("●","Цвет",null);
                swatch.Font=new Font("Segoe UI",Px(24),FontStyle.Bold,GraphicsUnit.Pixel);
                swatch.Width=Px(39);swatch.ForeColor=palette[0];
                swatch.Click+=(s,e)=>{
                    color=(color+1)%palette.Length;swatch.ForeColor=palette[color];
                    swatch.BackColor=color==4?Black:Paper;
                };
                var weight=ActionButton("3","Толщина линии",null);
                weight.Click+=(s,e)=>{stroke=stroke==3?5:stroke==5?8:stroke==8?1:3;weight.Text=stroke.ToString();};
                ActionButton("↶","Отменить  ·  Ctrl + Z",Undo);
                ActionButton("PNG","Сохранить  ·  Ctrl + S",Save);
                ActionButton("Копировать","Enter  ·  Ctrl + C",Accept,true);
            }
            ActionButton("×","Отменить  ·  Esc",Close);
            editor.Visible=false;editor.BorderStyle=BorderStyle.FixedSingle;
            editor.BackColor=Paper;editor.MaxLength=512;Controls.Add(editor);
            Shown+=(s,e)=>{Bounds=bounds;Activate();monitor=MonitorAt(PointToClient(MousePosition));Invalidate();};
            FormClosed+=(s,e)=>tips.Dispose();
        }
        int Px(int size){return (int)Math.Round(size*scale);}
        static void Tick(Button button,bool on){
            button.BackColor=on?Black:Paper;button.ForeColor=on?Paper:Black;
            button.Text=(on?"✓ ":"○ ")+button.Text.Substring(2);
        }
        Button ActionButton(string text,string tip,Action action,bool primary=false) {
            var b=new Button{FlatStyle=FlatStyle.Flat,TabStop=false,Text=action==null && video?"○ "+text:text,
                Font=Font,Width=Px(Math.Max(36,text.Length*9+(video?34:18))),Height=Px(36),
                ForeColor=primary?Color.White:Black,BackColor=primary?Red:Paper,Margin=new Padding(Px(1)),
                Cursor=Cursors.Hand,AccessibleName=tip};
            b.FlatAppearance.BorderSize=0;
            if(action!=null)b.Click+=(s,e)=>action();
            bar.Controls.Add(b);tips.SetToolTip(b,tip);return b;
        }
        void Pick(InkTool next) {
            CommitText();tool=next;
            for(int i=0;i<tools.Count;i++){
                tools[i].BackColor=i==(int)tool?Black:Paper;
                tools[i].ForeColor=i==(int)tool?Paper:Black;
            }
            Focus();
        }
        Rectangle MonitorAt(Point p) {
            var screen=Screen.FromPoint(new Point(p.X+desktop.X,p.Y+desktop.Y)).Bounds;
            screen.Offset(-desktop.X,-desktop.Y);return screen;
        }
        void PositionBar() {
            monitor=MonitorAt(new Point(area.Left+area.Width/2,area.Top+area.Height/2));
            bar.MaximumSize=new Size(monitor.Width,0);
            bar.Visible=true;
            int y=area.Bottom+Px(12);
            if(y+bar.Height>monitor.Bottom)y=area.Top-bar.Height-Px(12);
            if(y<monitor.Top)y=monitor.Bottom-bar.Height-Px(12);
            bar.Location=new Point(Math.Max(monitor.Left,Math.Min(monitor.Right-bar.Width,area.Right-bar.Width)),y);
            bar.BringToFront();
        }
        internal static Bitmap Render(Bitmap source,Rectangle region,IEnumerable<Mark> items) {
            var result=source.Clone(region,PixelFormat.Format24bppRgb);
            using(var g=Graphics.FromImage(result)) {
                g.TranslateTransform(-region.X,-region.Y);
                foreach(var mark in items)mark.Draw(g,source);
            }
            return result;
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.DrawImageUnscaled(image,0,0);
            using(var shade=new SolidBrush(Color.FromArgb(116,0,0,0))) {
                var clip=g.Save();g.ExcludeClip(area);g.FillRectangle(shade,ClientRectangle);g.Restore(clip);
            }
            if(area.IsEmpty){
                string msg=(video?"k.record":"k.snap")+"     Выделите область   ·   Двойной щелчок — весь экран   ·   Esc — отмена";
                var box=new Rectangle(monitor.Left+(monitor.Width-Px(620))/2,monitor.Top+Px(34),Px(620),Px(44));
                using(var fill=new SolidBrush(Paper))g.FillRectangle(fill,box);
                TextRenderer.DrawText(g,msg,Font,box,Black,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                return;
            }
            var saved=g.Save();g.SetClip(area,CombineMode.Intersect);
            foreach(var mark in marks)mark.Draw(g,image);
            if(draft!=null && !editor.Visible)draft.Draw(g,image);
            g.Restore(saved);
            using(var pen=new Pen(Red,2))g.DrawRectangle(pen,area);
            foreach(int x in new[]{area.Left,area.Right})
                foreach(int y in new[]{area.Top,area.Bottom})
                    g.FillRectangle(Brushes.White,x-3,y-3,7,7);
            string size=area.Width+" × "+area.Height;
            var plaque=new Rectangle(area.Left,area.Top>=monitor.Top+Px(30)?area.Top-Px(29):area.Top+3,Px(115),Px(26));
            g.FillRectangle(Brushes.Black,plaque);
            TextRenderer.DrawText(g,size,Font,plaque,Paper,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }
        int Edge(Point p) {
            if(area.IsEmpty || !Rectangle.Inflate(area,6,6).Contains(p))return 0;
            int x=Math.Abs(area.Left-p.X)<6?1:Math.Abs(area.Right-p.X)<6?2:0;
            int y=Math.Abs(area.Top-p.Y)<6?4:Math.Abs(area.Bottom-p.Y)<6?8:0;
            return x|y;
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            if(e.Button==MouseButtons.Right){if(area.IsEmpty)Close();else ResetArea();return;}
            if(e.Button!=MouseButtons.Left)return;
            if(editor.Visible){CommitText();return;}
            if(e.Clicks==2 && (tool==InkTool.Move || area.IsEmpty)){
                ResetArea();area=MonitorAt(e.Location);PositionBar();Invalidate();return;
            }
            origin=e.Location; initial=area;resize=Edge(origin);
            selecting=resize==0 && !area.Contains(origin);
            if(selecting){ResetArea();monitor=MonitorAt(origin);}
            else if(resize==0 && tool!=InkTool.Move) {
                draft=new Mark{Ink=palette[color],Tool=tool,Width=Px(stroke)};
                draft.Points.Add(origin);
                if(tool==InkTool.Text) {
                    editor.Font=new Font("Segoe UI",draft.Width*3+11,FontStyle.Bold,GraphicsUnit.Pixel);
                    editor.ForeColor=draft.Ink==Color.White?Black:draft.Ink;
                    editor.Width=Math.Min(Px(500),Math.Max(Px(110),area.Right-origin.X));
                    editor.Location=new Point(Math.Max(0,Math.Min(origin.X,Width-editor.Width)),Math.Min(origin.Y,Height-editor.Height));
                    editor.Text="";editor.Visible=true;editor.BringToFront();editor.Focus();return;
                }
                if(tool==InkTool.Number){
                    draft.Text=(marks.FindAll(m=>m.Tool==InkTool.Number).Count+1).ToString();
                    Commit();return;
                }
            }
            dragging=true;Capture=true;bar.Visible=false;Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            if(!dragging) {
                int edge=Edge(e.Location);
                Cursor=edge==5 || edge==10?Cursors.SizeNWSE:edge==6 || edge==9?Cursors.SizeNESW:
                    edge>3?Cursors.SizeNS:edge>0?Cursors.SizeWE:
                    tool==InkTool.Move && area.Contains(e.Location)?Cursors.SizeAll:Cursors.Cross;
                return;
            }
            var p=new Point(Math.Min(Width,Math.Max(0,e.X)),Math.Min(Height,Math.Max(0,e.Y)));
            if(selecting)area=Mark.Bounds(origin,p);
            else if(resize!=0)area=Mark.Bounds(
                new Point((resize&1)>0?p.X:initial.Left,(resize&4)>0?p.Y:initial.Top),
                new Point((resize&2)>0?p.X:initial.Right,(resize&8)>0?p.Y:initial.Bottom));
            else if(draft!=null) {
                if(tool!=InkTool.Pen && draft.Points.Count>1)draft.Points.RemoveAt(1);
                draft.Points.Add(p);
            } else {
                area.Location=new Point(Math.Max(0,Math.Min(Width-area.Width,initial.X+p.X-origin.X)),
                    Math.Max(0,Math.Min(Height-area.Height,initial.Y+p.Y-origin.Y)));
            }
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if(!dragging || e.Button!=MouseButtons.Left)return;
            OnMouseMove(e);dragging=false;Capture=false;
            if(area.Width<3 || area.Height<3) {
                if(!selecting)area=initial;else {ResetArea();return;}
            }
            if(draft!=null)Commit();
            PositionBar();Invalidate();
        }
        void ResetArea() {
            marks.Clear();redo.Clear();draft=null;dragging=false;Capture=false;
            editor.Visible=false;bar.Visible=false;area=Rectangle.Empty;Invalidate();
        }
        void Commit() {marks.Add(draft);draft=null;redo.Clear();Invalidate();}
        void CommitText() {
            if(!editor.Visible)return;
            editor.Visible=false;
            if(!string.IsNullOrWhiteSpace(editor.Text)){draft.Text=editor.Text;Commit();}
            else draft=null;
            Focus();
        }
        void Undo() {
            CommitText();
            if(marks.Count==0)return;
            redo.Push(marks[marks.Count-1]);marks.RemoveAt(marks.Count-1);Invalidate();
        }
        void Accept() {
            if(dragging || area.IsEmpty)return;
            CommitText();
            if(video) {
                if(area.Width<16 || area.Height<16){MessageBox.Show(this,"Выделите область хотя бы 16 × 16 пикселей.");return;}
            } else {
                try {
                    using(var bitmap=Render(image,area,marks)){
                        var data=new DataObject();data.SetImage(bitmap);
                        Clipboard.SetDataObject(data,true,8,30);
                    }
                }catch(Exception){MessageBox.Show(this,"Не удалось скопировать. Сохраните снимок через Ctrl + S.");return;}
            }
            DialogResult=DialogResult.OK;
        }
        void Save() {
            if(video || area.IsEmpty || dragging)return;
            CommitText();
            using(var dlg=new SaveFileDialog{Filter="Изображение PNG|*.png",FileName="k.snap "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")+".png",InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)}) {
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                try {using(var bmp=Render(image,area,marks))bmp.Save(dlg.FileName,ImageFormat.Png);DialogResult=DialogResult.OK;}
                catch(Exception){MessageBox.Show(this,"Не удалось сохранить файл. Выберите другую папку.");}
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keys) {
            if(editor.Visible) {
                if(keys==Keys.Enter){CommitText();return true;}
                if(keys==Keys.Escape){editor.Text="";CommitText();return true;}
                return base.ProcessCmdKey(ref msg,keys);
            }
            if(keys==Keys.Escape){Close();return true;}
            if(dragging)return true;
            if(keys==(Keys.Control|Keys.A)){ResetArea();area=MonitorAt(PointToClient(MousePosition));PositionBar();Invalidate();return true;}
            if(keys==Keys.Enter || (!video && keys==(Keys.Control|Keys.C))){Accept();return true;}
            if(!video){
                if(keys==(Keys.Control|Keys.S)){Save();return true;}
                if(keys==(Keys.Control|Keys.Z)){Undo();return true;}
                if(keys==(Keys.Control|Keys.Y)){if(redo.Count>0)marks.Add(redo.Pop());Invalidate();return true;}
                if(keys>=Keys.D1 && keys<=Keys.D8){Pick((InkTool)(keys-Keys.D1));return true;}
            }
            return base.ProcessCmdKey(ref msg,keys);
        }
    }
}
