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
        TextureBrush texture;
        readonly Rectangle desktop;
        readonly List<Mark> marks=new List<Mark>();
        readonly Stack<Mark> redo=new Stack<Mark>();
        readonly PaperStrip bar=new PaperStrip();
        PaperStrip options;
        StrokeSlider slider;
        SnapButton swatch,weight;
        readonly ToolTip tips=new ToolTip{InitialDelay=240,ReshowDelay=100};
        readonly List<SnapButton> tools=new List<SnapButton>();
        readonly TextBox editor=new TextBox();
        readonly bool video;
        readonly float scale;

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
            var bitmap=new Bitmap(rect.Width,rect.Height,PixelFormat.Format32bppRgb);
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
            SetStyle(ControlStyles.Opaque,true);DoubleBuffered=true;KeyPreview=true;TopMost=true;ShowInTaskbar=false;
            BackColor=Black;Cursor=Cursors.Cross;Bounds=bounds;
            Font=new Font("Segoe UI",Px(14),FontStyle.Regular,GraphicsUnit.Pixel);
            editor.Visible=false;editor.BorderStyle=BorderStyle.FixedSingle;
            editor.BackColor=Paper;editor.MaxLength=512;Controls.Add(editor);
            monitor=MonitorAt(new Point(MousePosition.X-bounds.X,MousePosition.Y-bounds.Y));
            Shown+=(s,e)=>{Activate();BeginInvoke((Action)BuildBar);};
        }
        internal BrushPrefs BrushSettings {get{return new BrushPrefs{Thickness=stroke,ColorIndex=color};}}
        internal void SetBrush(BrushPrefs prefs) {stroke=prefs.Thickness;color=prefs.ColorIndex;}
        protected override void Dispose(bool disposing) {
            if(disposing){tips.Dispose();if(texture!=null)texture.Dispose();if(bar.Parent==null)bar.Dispose();}
            base.Dispose(disposing);
        }
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int length);
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            int disable=1;
            DwmSetWindowAttribute(Handle,3,ref disable,4);
        }
        protected override CreateParams CreateParams {
            get {var p=base.CreateParams;p.ExStyle|=0x80;return p;}
        }
        void BuildBar(){
            if(IsDisposed || bar.Parent!=null)return;
            bar.SuspendLayout();
            bar.AutoSize=true;bar.AutoSizeMode=AutoSizeMode.GrowAndShrink;
            bar.Padding=new Padding(Px(6));bar.Visible=false;bar.Cursor=Cursors.Default;
            Controls.Add(bar);
            if(video) {
                var mic=ActionButton("Mic","Микрофон","Микрофон Windows",null);
                var sound=ActionButton("Audio","Звук ПК","Звук компьютера",null);
                var cursor=ActionButton("Pointer","Курсор","Курсор и нажатия",null);
                mic.Click+=(s,e)=>{Mic=!Mic;Tick(mic,Mic);};
                sound.Click+=(s,e)=>{Sound=!Sound;Tick(sound,Sound);};
                cursor.Click+=(s,e)=>{Pointer=!Pointer;Tick(cursor,Pointer);};
                Tick(mic,Mic);Tick(sound,Sound);Tick(cursor,Pointer);
                Divide();
                ActionButton("Record","Записать","Записать  ·  Enter",Accept,true);
            } else {
                string[] help={"Переместить область","Стрелка","Рамка","Карандаш","Текст","Номер","Мозаика","Закрыть чёрным"};
                for(int i=0;i<help.Length;i++){
                    var mode=(InkTool)i;
                    tools.Add(ActionButton(mode.ToString(),"",help[i]+"  ·  "+(i+1),()=>Pick(mode)));
                }
                tools[(int)tool].Selected=true;
                Divide();
                swatch=ActionButton("Color","","Цвет",()=>ShowOptions(false));
                swatch.Sample=BrushPrefs.Palette[color];
                weight=ActionButton("Weight","","Толщина линии  ·  Колесо мыши",()=>ShowOptions(true));
                weight.Thickness=stroke;
                Divide();
                ActionButton("Undo","","Отменить  ·  Ctrl + Z",Undo);
                ActionButton("Save","","Сохранить PNG  ·  Ctrl + S",Save);
                ActionButton("Copy","Копировать","Копировать  ·  Enter или Ctrl + C",Accept,true);
            }
            ActionButton("Close","","Закрыть  ·  Esc",Close);
            bar.ResumeLayout(true);
        }
        void Divide() {
            bar.Controls.Add(new Control{Width=1,Height=Px(22),BackColor=Color.FromArgb(204,197,184),Margin=new Padding(Px(5),Px(8),Px(5),0)});
        }
        int Px(int size){return (int)Math.Round(size*scale);}
        static void Tick(SnapButton b,bool value){b.Selected=value;b.Invalidate();}
        SnapButton ActionButton(string glyph,string text,string tip,Action action,bool primary=false) {
            var b=new SnapButton{Glyph=glyph,Primary=primary,Text=text,Font=Font,
                Width=text.Length==0?Px(36):TextRenderer.MeasureText(text,Font).Width+Px(48),
                Height=Px(36),Margin=new Padding(Px(1)),Cursor=Cursors.Hand,AccessibleName=tip};
            if(action!=null)b.Click+=(s,e)=>{CommitText();if(glyph!="Weight" && glyph!="Color")CloseOptions();action();};
            bar.Controls.Add(b);tips.SetToolTip(b,tip);return b;
        }
        void Pick(InkTool next) {
            CommitText();CloseOptions();tool=next;
            for(int i=0;i<tools.Count;i++)Tick(tools[i],i==(int)tool);
            Focus();
        }
        void CloseOptions(){
            if(options!=null){options.Dispose();options=null;slider=null;}
        }
        void ShowOptions(bool size){
            bool same=options!=null && (slider!=null)==size;
            CloseOptions();
            if(same)return;
            options=new PaperStrip{Padding=new Padding(Px(5)),AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                WrapContents=false,Cursor=Cursors.Default};
            if(size){
                slider=new StrokeSlider{Value=stroke,Changed=SetWeight,Size=new Size(Px(215),Px(36)),Margin=Padding.Empty};
                options.Controls.Add(slider);
            }else {
                for(int i=0;i<BrushPrefs.Palette.Length;i++){
                    int choice=i;
                    var sample=new SnapButton{Sample=BrushPrefs.Palette[i],Glyph="Color",Selected=i==color,
                        Size=new Size(Px(32),Px(32)),Margin=new Padding(1),Cursor=Cursors.Hand};
                    sample.Click+=(s,e)=>{color=choice;swatch.Sample=sample.Sample;swatch.Invalidate();CloseOptions();Focus();};
                    options.Controls.Add(sample);
                }
            }
            Controls.Add(options);
            var anchor=size?weight:swatch;
            int x=bar.Left+anchor.Left+anchor.Width/2-options.Width/2;
            int y=bar.Bottom+Px(6);
            if(y+options.Height>monitor.Bottom)y=bar.Top-Px(6)-options.Height;
            options.Location=new Point(Math.Max(monitor.Left,Math.Min(x,monitor.Right-options.Width)),y);
            options.BringToFront();
        }
        void SetWeight(int n){
            stroke=Math.Max(1,Math.Min(16,n));
            if(weight!=null){weight.Thickness=stroke;weight.Invalidate();}
            if(slider!=null){slider.Value=stroke;slider.Invalidate();}
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            if(!video && !area.IsEmpty && !dragging && !editor.Visible){
                SetWeight(stroke+Math.Sign(e.Delta)*Math.Max(1,Math.Abs(e.Delta)/120));
                if(slider==null)ShowOptions(true);
            }else base.OnMouseWheel(e);
        }
        Rectangle MonitorAt(Point p) {
            var screen=Screen.FromPoint(new Point(p.X+desktop.X,p.Y+desktop.Y)).Bounds;
            screen.Offset(-desktop.X,-desktop.Y);return screen;
        }
        void PositionBar() {
            BuildBar();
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
        // WinForms exposes only the bounding box in PaintEventArgs. Keep the real
        // update strips so a diagonal drag doesn't repaint the whole selection.
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetUpdateRgn(IntPtr window,IntPtr region,bool erase);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x,int y,int r,int b);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        RectangleF[] strips;
        protected override void WndProc(ref Message m) {
            if(m.Msg!=15 || !dragging || m.WParam!=IntPtr.Zero){base.WndProc(ref m);return;}
            IntPtr handle=CreateRectRgn(0,0,0,0);
            try {
                if(handle!=IntPtr.Zero && GetUpdateRgn(m.HWnd,handle,false)==3) {
                    using(var region=Region.FromHrgn(handle))
                    using(var identity=new Matrix())strips=region.GetRegionScans(identity);
                }
                base.WndProc(ref m);
            } finally {
                strips=null;
                if(handle!=IntPtr.Zero)DeleteObject(handle);
            }
        }
        Rectangle Plaque(Rectangle r) {
            return new Rectangle(r.Left,r.Top>=monitor.Top+Px(30)?r.Top-Px(29):r.Top+3,Px(115),Px(26));
        }
        Rectangle Guide {
            get{return new Rectangle(monitor.Left+(monitor.Width-Px(620))/2,monitor.Top+Px(34),Px(620),Px(44));}
        }
        internal static Region Damage(Rectangle before,Rectangle after) {
            var outer=Rectangle.Inflate(before,5,5);
            var result=new Region(outer);
            result.Union(Rectangle.Inflate(after,5,5));
            var common=Rectangle.Intersect(before,after);
            if(common.Width>10 && common.Height>10)result.Exclude(Rectangle.Inflate(common,-5,-5));
            return result;
        }
        void RedrawChange(Rectangle before) {
            if(before==area)return;
            using(var damage=Damage(before,area)) {
                if(!before.IsEmpty)damage.Union(Plaque(before));
                if(!area.IsEmpty)damage.Union(Plaque(area));
                if(video && (before.IsEmpty || area.IsEmpty))damage.Union(Guide);
                Invalidate(damage);
            }
        }
        void Backdrop(Graphics g,Rectangle clip,Brush shade) {
            if(clip.Width<=0 || clip.Height<=0)return;
            if(clip==ClientRectangle)g.DrawImageUnscaled(image,0,0);
            else {
                if(texture==null)texture=new TextureBrush(image,WrapMode.Clamp);
                g.FillRectangle(texture,clip);
            }
            if(area.Contains(clip))return;
            if(!area.IntersectsWith(clip)){g.FillRectangle(shade,clip);return;}
            var clear=Rectangle.Intersect(clip,area);
            if(clear.Top>clip.Top)g.FillRectangle(shade,clip.X,clip.Y,clip.Width,clear.Top-clip.Top);
            if(clear.Bottom<clip.Bottom)g.FillRectangle(shade,clip.X,clear.Bottom,clip.Width,clip.Bottom-clear.Bottom);
            if(clear.Left>clip.Left)g.FillRectangle(shade,clip.Left,clear.Top,clear.Left-clip.Left,clear.Height);
            if(clear.Right<clip.Right)g.FillRectangle(shade,clear.Right,clear.Top,clip.Right-clear.Right,clear.Height);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            using(var shade=new SolidBrush(Color.FromArgb(116,0,0,0))) {
                if(strips==null || strips.Length>40)Backdrop(g,e.ClipRectangle,shade);
                else foreach(var part in strips)Backdrop(g,Rectangle.Round(part),shade);
            }
            if(area.IsEmpty){
                if(!video)return;
                const string msg="k.record     Выделите область   ·   Двойной щелчок — весь экран   ·   Esc — отмена";
                var box=Guide;
                using(var fill=new SolidBrush(Paper))g.FillRectangle(fill,box);
                TextRenderer.DrawText(g,msg,Font,box,Black,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                return;
            }
            if(marks.Count>0 || draft!=null) {
                var saved=g.Save();g.SetClip(area,CombineMode.Intersect);
                foreach(var mark in marks)mark.Draw(g,image);
                if(draft!=null && !editor.Visible)draft.Draw(g,image);
                g.Restore(saved);
            }
            using(var pen=new Pen(Red,2))g.DrawRectangle(pen,area);
            foreach(int x in new[]{area.Left,area.Right})
                foreach(int y in new[]{area.Top,area.Bottom})
                    g.FillRectangle(Brushes.White,x-3,y-3,7,7);
            string size=area.Width+" × "+area.Height;
            var plaque=Plaque(area);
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
            CloseOptions();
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
                draft=new Mark{Ink=BrushPrefs.Palette[color],Tool=tool,Width=stroke};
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
            dragging=true;Capture=true;bar.Visible=false;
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
            var before=area;
            if(selecting)area=Mark.Bounds(origin,p);
            else if(resize!=0)area=Mark.Bounds(
                new Point((resize&1)>0?p.X:initial.Left,(resize&4)>0?p.Y:initial.Top),
                new Point((resize&2)>0?p.X:initial.Right,(resize&8)>0?p.Y:initial.Bottom));
            else if(draft!=null) {
                Point last=draft.Points[draft.Points.Count-1];
                if(last==p)return;
                if(tool!=InkTool.Pen && draft.Points.Count>1)draft.Points.RemoveAt(1);
                draft.Points.Add(p);
                var changed=Mark.Bounds(last,p);
                if(tool!=InkTool.Pen)changed=Rectangle.Union(changed,Mark.Bounds(origin,p));
                int pad=tool==InkTool.Arrow?draft.Width*6:draft.Width+2;
                Invalidate(Rectangle.Inflate(changed,pad,pad));return;
            } else {
                area.Location=new Point(Math.Max(0,Math.Min(Width-area.Width,initial.X+p.X-origin.X)),
                    Math.Max(0,Math.Min(Height-area.Height,initial.Y+p.Y-origin.Y)));
            }
            RedrawChange(before);
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if(!dragging || e.Button!=MouseButtons.Left)return;
            OnMouseMove(e);dragging=false;Capture=false;
            if(area.Width<3 || area.Height<3) {
                if(!selecting){var small=area;area=initial;RedrawChange(small);}else {ResetArea();return;}
            }
            if(draft!=null)Commit();
            PositionBar();
        }
        void ResetArea() {
            CloseOptions();
            marks.Clear();redo.Clear();draft=null;dragging=false;Capture=false;
            editor.Visible=false;bar.Visible=false;var before=area;area=Rectangle.Empty;RedrawChange(before);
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
        internal void CopySelection() {
            if(!video && !IsDisposed && Visible && Enabled && DialogResult==DialogResult.None)Accept();
        }
        internal Action<Bitmap> CopyImage=ToClipboard;
        internal bool Copied {get;private set;}
        internal uint ImageSequence {get;private set;}
        static void ToClipboard(Bitmap bitmap) {
            var data=new DataObject();data.SetImage(bitmap);
            Clipboard.SetDataObject(data,true,8,30);
        }
        void Accept() {
            if(dragging || area.IsEmpty)return;
            CommitText();
            if(video) {
                if(area.Width<16 || area.Height<16){MessageBox.Show(this,"Выделите область хотя бы 16 × 16 пикселей.");return;}
            } else {
                try {
                    using(var bitmap=Render(image,area,marks))CopyImage(bitmap);
                    ImageSequence=Shortcut.GetClipboardSequenceNumber();
                    Copied=true;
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
            if(keys==Keys.Escape){if(options!=null)CloseOptions();else Close();return true;}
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
