using System;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

namespace Korovai {
    // Only the region picker takes focus. Never wait for the entire movie to finish.
    internal sealed class DictationSelection {
        TaskCompletionSource<bool> pending;
        internal bool Selecting {get{return pending!=null;}}
        internal bool KeepVoiceTarget {get;private set;}
        internal bool PreserveClipboard {get;private set;}
        uint imageSequence;
        bool pasteSeen;
        IntPtr pasteWindow,pasteFocus;
        internal uint PastedImage {get;private set;}
        internal bool WatchingPaste {get{return PreserveClipboard && !Selecting && imageSequence!=0;}}
        void ResetPaste(uint sequence) {
            imageSequence=sequence;
            pasteSeen=false;
            pasteWindow=pasteFocus=IntPtr.Zero;
            PastedImage=0;
        }
        // Ctrl+V can open an attachment editor, replacing both native handles.
        // Remember the request separately from permission to type in a field.
        internal void PastePressed(uint sequence,IntPtr window,IntPtr focus) {
            if(!WatchingPaste || pasteSeen)return;
            pasteSeen=true;
            if(sequence==imageSequence && window!=IntPtr.Zero && focus!=IntPtr.Zero) {
                pasteWindow=window;pasteFocus=focus;
            }
        }
        internal bool UsePastedImage(uint sequence,IntPtr window,IntPtr focus) {
            if(!WatchingPaste || sequence!=imageSequence || window==IntPtr.Zero ||
                window!=pasteWindow || focus!=pasteFocus)return false;
            PastedImage=sequence;
            PreserveClipboard=false;
            KeepVoiceTarget=false;
            return true;
        }
        internal bool CopyOnlyAfterPaste() {
            if(!WatchingPaste || !pasteSeen)return false;
            // No verified destination. Only replace this particular screenshot,
            // never paste into the new window or go back to the old one.
            PastedImage=imageSequence;
            PreserveClipboard=false;
            return true;
        }
        internal static bool CanOpen(bool busy,bool recording,bool preview) {
            return !busy || (recording && !preview);
        }
        internal void StartVoice() {ResetPaste(0);PreserveClipboard=false;KeepVoiceTarget=Selecting;}
        internal void Begin() {
            KeepVoiceTarget=true;
            pending=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        internal Task WaitForClose() {return Selecting?pending.Task:Task.FromResult(false);}
        internal void Finish(bool copied,uint sequence=0) {
            var done=pending;
            pending=null;
            if(copied)ResetPaste(sequence);
            PreserveClipboard|=copied;
            done.SetResult(copied);
        }
    }
    internal sealed class ScreenTools {
        bool choosing;
        internal bool Active {get{return choosing || movie!=null;}}
        internal bool Copied {get;private set;}
        internal uint ImageSequence {get;private set;}
        Selection selecting;
        BrushPrefs prefs;
        internal void CopySelection() {
            var current=selecting;
            if(current!=null && current.Visible && current.Enabled)
                current.BeginInvoke((Action)current.CopySelection);
        }
        internal DialogResult Choose(Selection pick) {
            selecting=pick;
            try {return pick.ShowDialog();}
            finally {selecting=null;}
        }
        internal ScreenMovie Movie {get{return movie;}}
        ScreenMovie movie;
        internal bool Recording {get{return movie!=null && !movie.Stopping;}}
        internal void Stop(){if(movie!=null)movie.Stopping=true;}
        internal static string Folder {
            get {
                string parent=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if(string.IsNullOrEmpty(parent))parent=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Videos");
                return Directory.CreateDirectory(Path.Combine(parent,"k.voice")).FullName;
            }
        }
        static void Explore(string file) {
            string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            Process.Start(new ProcessStartInfo(exe,(file!=null?"/select,":"")+"\""+(file??Folder)+"\""){UseShellExecute=false});
        }
        internal void OpenFolder() {
            try {Explore(null);}catch(Exception){MessageBox.Show("Не удалось открыть папку с видео.","k.tools");}
        }
        internal async Task SelectRegion(bool video,Settings settings,bool fromTray) {
            if(Active)return;
            Copied=false;
            ImageSequence=0;
            choosing=true;
            try {
                // Only a tray click needs to wait for the popup to disappear.
                if(fromTray)await Task.Delay(140);
                else await Task.Yield();
                string encoder=video?ScreenMovie.FindEncoder():null;
                if(video && encoder==null) {
                    MessageBox.Show("Для видео нужен FFmpeg с поддержкой H.264. Положите ffmpeg.exe рядом с программой или добавьте его в PATH и перезапустите k.tools.","k.record");
                    return;
                }
                var bounds=SystemInformation.VirtualScreen;
                ScreenMovie next;
                using(var image=Selection.Grab(bounds))
                using(var pick=new Selection(image,bounds,video,settings)) {
                    if(!video)pick.SetBrush(prefs??(prefs=BrushPrefs.Load(Settings.Home)));
                    try {if(Choose(pick)!=DialogResult.OK || !video)return;}
                    finally {
                        if(!video) {
                            Copied=pick.Copied;
                            ImageSequence=pick.ImageSequence;
                            var nextBrush=pick.BrushSettings;
                            if(prefs.Thickness!=nextBrush.Thickness || prefs.ColorIndex!=nextBrush.ColorIndex) {
                                prefs=nextBrush;
                                try {prefs.Save(Settings.Home);}
                                catch(IOException){}catch(UnauthorizedAccessException){}
                            }
                        }
                    }
                    next=new ScreenMovie{Area=ScreenMovie.Even(pick.RegionPixels),Encoder=encoder,
                        Sound=pick.Sound,Mic=pick.Mic,Pointer=pick.Pointer,
                        Destination=Path.Combine(Folder,"k.record "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff")+".mp4")};
                }
                movie=next;
            } catch(Exception e) {
                MessageBox.Show((video?"Не удалось выбрать область видео. ":"Не удалось сделать снимок. ")+e.Message,
                    video?"k.record":"k.snap",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            } finally {choosing=false;}
        }
        internal async Task<string> Record() {
            var next=movie;
            try {
                await Task.Delay(180);
                if(next.Stopping)return null;
                using(var hud=new RecorderBar(next)) {
                    hud.Show();
                    try {await Task.Run(()=>next.Run());}
                    finally {hud.Hide();}
                }
                return next.Destination;
            } finally {movie=null;}
        }
        internal void ShowVideo(string file) {
            try {Explore(file);}
            catch(Exception){MessageBox.Show("Файл сохранён в "+file,"k.record");}
        }
    }

    internal sealed class RecorderBar : Form {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window,uint mode);
        readonly Timer timer=new Timer{Interval=120};
        readonly ScreenMovie movie;
        readonly Button pause,stop;
        readonly Label time;
        bool dragging;
        Point offset;
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get {var p=base.CreateParams;p.ExStyle|=0x08000000;return p;} // WS_EX_NOACTIVATE
        }
        internal RecorderBar(ScreenMovie source) {
            movie=source;
            FormBorderStyle=FormBorderStyle.None;TopMost=true;ShowInTaskbar=false;
            BackColor=Selection.Black;ForeColor=Selection.Paper;StartPosition=FormStartPosition.Manual;
            Font=new Font("Segoe UI",10,FontStyle.Bold);
            var size=new Size(336,46);
            ClientSize=size;
            var area=Screen.FromRectangle(source.Area).WorkingArea;
            int y=source.Area.Top-area.Top>=size.Height+20?source.Area.Top-size.Height-10:Math.Min(area.Bottom-size.Height-10,source.Area.Bottom+10);
            Location=new Point(Math.Max(area.Left,Math.Min(area.Right-size.Width,source.Area.Left+(source.Area.Width-size.Width)/2)),y);
            time=new Label{Bounds=new Rectangle(4,0,124,46),Text="Запуск…",TextAlign=ContentAlignment.MiddleCenter,Cursor=Cursors.SizeAll};
            time.MouseDown+=(s,e)=>{dragging=true;offset=e.Location;};
            time.MouseUp+=(s,e)=>dragging=false;
            time.MouseMove+=(s,e)=>{if(dragging)Location=new Point(Left+e.X-offset.X,Top+e.Y-offset.Y);};
            Controls.Add(time);
            pause=Add("Пауза",129,Selection.Paper,Selection.Black);
            pause.Enabled=false;
            pause.Click+=(s,e)=>{movie.Clock.Pause();RefreshTime();};
            stop=Add("■  Стоп",232,Selection.Red,Color.White);
            stop.Click+=(s,e)=>{movie.Stopping=true;RefreshTime();};
            FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;movie.Stopping=true;}};
            timer.Tick+=(s,e)=>RefreshTime();
            Shown+=(s,e)=>{SetWindowDisplayAffinity(Handle,0x11);timer.Start();};
        }
        Button Add(string text,int x,Color back,Color front) {
            var button=new Button{Text=text,Bounds=new Rectangle(x,6,98,34),BackColor=back,
                ForeColor=front,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
            button.FlatAppearance.BorderSize=0;Controls.Add(button);return button;
        }
        void RefreshTime() {
            pause.Enabled=movie.Ready && !movie.Stopping;
            stop.Enabled=!movie.Stopping;
            pause.Text=movie.Clock.Paused?"Продолжить":"Пауза";
            var t=TimeSpan.FromTicks(movie.Clock.Ticks);
            time.ForeColor=movie.Clock.Paused?Selection.Paper:Color.Salmon;
            time.Text=movie.Stopping?"Сохранение…":!movie.Ready?"Запуск…":
                (movie.Clock.Paused?"Ⅱ  ":"●  ")+((int)t.TotalHours).ToString("00")+t.ToString(@"\:mm\:ss");
        }
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }
}
