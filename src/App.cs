using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

[assembly: AssemblyTitle("k.tools")]
[assembly: AssemblyProduct("k.tools")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]
[assembly: AssemblyCopyright("GPL-3.0-or-later")]

namespace Korovai {
    internal sealed class Indicator {
        readonly Window window;
        readonly TextBlock caption;
        readonly System.Windows.Shapes.Rectangle[] bars=new System.Windows.Shapes.Rectangle[Microphone.Bands];
        readonly StackPanel meter=new StackPanel{Width=35,Height=24,Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,10,0)};
        readonly DispatcherTimer timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(30) };
        readonly Stopwatch elapsed = new Stopwatch();
        readonly DispatcherTimer dismiss=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2.4)};
        Microphone source;
        bool selecting,requested,temporary;
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmFlush();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window,uint mode);
        bool filming,excluded;
        internal void Filming(bool value) {
            filming=value;
            var handle=new WindowInteropHelper(window).EnsureHandle();
            excluded=SetWindowDisplayAffinity(handle,value?0x11u:0u) && value;
            // A layered window may not support exclusion on older Windows builds.
            if(filming && !excluded)window.Hide();
            else if(requested)ShowIndicator();
        }
        void ShowIndicator() {
            if(selecting)return;
            if(filming && !excluded)return;
            window.Top=SystemParameters.WorkArea.Bottom-(filming?130:76);
            window.Show();
            if(temporary) dismiss.Start();
        }
        internal void Selecting(bool value) {
            selecting=value;
            if(value)dismiss.Stop();
            if(value && window.IsVisible) {
                window.Hide();
                // Wait one compositor frame so the meter is absent from the captured pixels.
                DwmFlush();
            } else if(!value && requested)ShowIndicator();
        }
        internal Indicator() {
            dismiss.Tick+=(s,e)=>Hide();
            caption=new TextBlock{Foreground=Brushes.FloralWhite, VerticalAlignment=VerticalAlignment.Center,
                FontSize=14,FontWeight=FontWeights.SemiBold};
            caption.Typography.NumeralAlignment=FontNumeralAlignment.Tabular;
            var red=new SolidColorBrush(Color.FromRgb(238,72,56));
            for(int i=0;i<bars.Length;i++){
                bars[i]=new System.Windows.Shapes.Rectangle{Width=3,Height=4,RadiusX=1.5,RadiusY=1.5,
                    Margin=new Thickness(1,0,1,0),Fill=red,VerticalAlignment=VerticalAlignment.Center};
                meter.Children.Add(bars[i]);
            }
            var content=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            content.Children.Add(meter); content.Children.Add(caption);
            window=new Window{WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, AllowsTransparency=true,
                Background=Brushes.Transparent,Topmost=true,ShowInTaskbar=false,ShowActivated=false,Focusable=false,
                IsHitTestVisible=false,Width=216,Height=44,
                Content=new Border{Background=new SolidColorBrush(Color.FromRgb(18,18,18)),CornerRadius=new CornerRadius(22),Child=content}};
            window.SourceInitialized+=(s,e)=>{
                var h=new WindowInteropHelper(window).Handle;
                SetWindowLong(h,-20,GetWindowLong(h,-20)|0x080000A0);
            };
            timer.Tick+=(s,e)=>Refresh();
        }
        internal void Refresh() {
            if(source==null)return;
            caption.Text=elapsed.Elapsed.ToString(@"mm\:ss");
            for(int i=0;i<bars.Length;i++) {
                var bar=bars[i];
                double target=4+19*source.Level(i);
                bar.Height+=(target-bar.Height)*(target>bar.Height ? .82 : .42);
            }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int n);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int n,int value);
        internal void Start(Microphone mic) {
            dismiss.Stop();
            temporary=false;
            window.Width=130;
            var rect=SystemParameters.WorkArea;
            window.Left=rect.Left+(rect.Width-window.Width)/2;
            window.Top=rect.Bottom-76;
            foreach(var bar in bars)bar.Height=4;
            meter.Visibility=Visibility.Visible;
            caption.Margin=new Thickness(0);
            caption.Width=39;
            source=mic; elapsed.Restart(); caption.Text="00:00"; requested=true;
            ShowIndicator();
            timer.Start();
        }
        internal void Wait(string label) {
            dismiss.Stop();
            temporary=false;
            timer.Stop(); source=null;
            window.Left+=(window.Width-216)/2;
            window.Width=216;
            meter.Visibility=Visibility.Collapsed;
            // Centre the visible glyphs, accounting for Segoe UI's space above the line.
            caption.Margin=new Thickness(0,0,0,3);
            caption.Width=double.NaN;
            caption.Text=label;
        }
        internal void Opening() {
            Wait("Включаю микрофон…");
            var area=SystemParameters.WorkArea;
            window.Left=area.Left+(area.Width-window.Width)/2;
            requested=true;
            ShowIndicator();
        }
        internal void Message(string label,bool persistentHint=false) {
            Wait(label);
            temporary=true;
            dismiss.Interval=TimeSpan.FromSeconds(persistentHint?6:2.4);
            var area=SystemParameters.WorkArea;
            window.Width=Math.Min(area.Width-10,Math.Max(240,label.Length*8+65));
            window.Left=area.Left+(area.Width-window.Width)/2;
            window.Top=area.Bottom-76;
            requested=true;
            ShowIndicator();
        }
        internal void Hide() {requested=false;dismiss.Stop();timer.Stop(); window.Hide(); source=null;}
    }

    // Called only on the dispatcher. A pending buffer from a stopped recording
    // cannot play a cue for the next one.
    internal sealed class RecordingCue {
        bool played;
        internal bool Active {get{return played;}}
        internal static bool AllowTone(ScreenMovie movie) {return movie==null || !movie.CapturesAudio;}
        internal static bool AllowMute(ScreenMovie movie) {return movie==null || !movie.Sound;}
        string started;
        internal string Tooltip(string trigger,string stopped=null) {
            // NotifyIcon.Text on .NET Framework is limited to 63 characters.
            return "k.tools · "+trigger.Replace(" + ","+")+"\nСтарт "+started+
                (stopped==null?"":" · Стоп "+stopped);
        }
        internal bool Start(Microphone capture, Microphone current) {
            if(played || capture==null || capture!=current || capture.Stop.WaitOne(0))return false;
            played=true;
            started=Time();
            return true;
        }
        internal static string Time() {return DateTime.Now.ToString("HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);}
        internal bool Stop() {
            bool hadStart=played;
            played=false;
            return hadStart;
        }
    }
    internal sealed class App : Application {
        const string Title="k.tools";
        readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
        readonly Indicator indicator=new Indicator();
        readonly PlaybackMute sound=new PlaybackMute();
        readonly System.Media.SoundPlayer startTone=Tone("start.wav"), stopTone=Tone("stop.wav");
        static System.Media.SoundPlayer Tone(string name) {
            var player=new System.Media.SoundPlayer(Assembly.GetExecutingAssembly().GetManifestResourceStream(name));
            player.Load();
            return player;
        }
        static void Play(System.Media.SoundPlayer tone) {
            try {tone.Play();} catch(Exception) { /* No playback device. Dictation stays available. */ }
        }
        readonly RecordingCue cue=new RecordingCue();
        string trigger;
        async void StartCue(Microphone capture) {
            if(exiting || !cue.Start(capture,mic))return;
            diagnosis.Mark(VoiceStep.Audio);
            tray.Icon=recording;
            if(testingMic)panel.Preview(capture,"Говорите. Нажмите ещё раз для остановки.");
            else indicator.Start(capture);
            if(RecordingCue.AllowTone(screen.Movie))Play(startTone);
            tray.Text=cue.Tooltip(trigger);
            await Task.Delay(110);
            if(!exiting && mic==capture && RecordingCue.AllowMute(screen.Movie))sound.Begin();
        }
        void StopCue() {
            sound.Dispose();
            if(cue.Stop() && !exiting) {
                if(RecordingCue.AllowTone(screen.Movie))Play(stopTone);
                tray.Text=cue.Tooltip(trigger,RecordingCue.Time());
            }
        }
        Settings settings;
        Shortcut shortcut;
        readonly ScreenTools screen=new ScreenTools();
        readonly DictationSelection selection=new DictationSelection();
        readonly VoiceDiagnostics diagnosis=new VoiceDiagnostics(Settings.Home);
        readonly DispatcherTimer pasteWatch=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        void CheckImagePaste() {
            if(busy && selection.WatchingPaste && Shortcut.PasteDown) {
                selection.PastePressed(Shortcut.GetClipboardSequenceNumber(),Shortcut.GetForegroundWindow(),Shortcut.Focus());
                diagnosis.Mark(VoiceStep.ImagePaste);
            }
        }
        bool voiceDuringVideo;
        readonly DispatcherTimer textExpiry=new DispatcherTimer{Interval=TimeSpan.FromMinutes(2)};
        string pendingText;
        Panel panel;
        Task<Speech> loading;
        Microphone mic;
        bool busy, exiting;
        string missedShortcut;
        IntPtr target, focus, settingsWindow;
        Task<Shortcut.Field> field;
        Drawing.Icon normal, recording;
        [STAThread] static void Main(string[] args) {
            Updates.AfterRestart(args);
            bool owner;
            using(var mutex=new Mutex(true,@"Local\KorovaiDictation.Desktop.1",out owner))
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\KorovaiDictation.Show.1")) {
                if(!owner) {show.Set(); return;}
                try {
                    var app=new App{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    app.Startup+=(s,e)=>app.Start();
                    var listener=ThreadPool.RegisterWaitForSingleObject(show,(o,t)=>app.Dispatcher.BeginInvoke(
                        (Action)(()=>{if(app.panel!=null)app.panel.Show();})),null,Timeout.Infinite,false);
                    try {app.Run();} finally {app.sound.Dispose();listener.Unregister(null);app.tray.Dispose();}
                } catch(Exception ex) {
                    MessageBox.Show("Не удалось запустить приложение. "+ex.GetBaseException().Message,Title,MessageBoxButton.OK,MessageBoxImage.Error);
                }
            }
        }
        void Start() {
            System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.SystemDefault;
            string warning=null;
            try { settings=Settings.Load(); settings.GetKey(); }
            catch {settings=new Settings();warning="Не удалось прочитать настройки. AI отключён.";}
            bool first=!File.Exists(Settings.FileName);
            settings.AutoStart=StartupEntry.Enabled;
            panel=new Panel(settings);
            settingsWindow=new WindowInteropHelper(panel.Window).EnsureHandle();
            shortcut=new Shortcut(HwndSource.FromHwnd(settingsWindow),HandleShortcut);
            shortcut.Cancel=CancelRecording;
            pasteWatch.Tick+=(s,e)=>CheckImagePaste();
            var keyError=shortcut.Bind(settings);
            if(keyError!=null) {
                warning=keyError;
                int snap=settings.SnapKey, video=settings.VideoKey, layoutKey=settings.LayoutKey;
                int caseKey=settings.CaseKey;
                bool pause=settings.LayoutPause;
                settings.CaseKey=0;settings.LayoutPause=false;
                settings.SnapKey=settings.VideoKey=settings.LayoutKey=0;
                if(shortcut.Bind(settings)==null) {
                    settings.SnapKey=snap;
                    if(shortcut.Bind(settings)!=null)settings.SnapKey=0;
                    settings.VideoKey=video;
                    if(shortcut.Bind(settings)!=null)settings.VideoKey=0;
                    settings.LayoutKey=layoutKey;
                    if(shortcut.Bind(settings)!=null)settings.LayoutKey=0;
                    settings.CaseKey=caseKey;
                    if(shortcut.Bind(settings)!=null)settings.CaseKey=0;
                    settings.LayoutPause=pause;
                    if(shortcut.Bind(settings)!=null)settings.LayoutPause=false;
                } else if(settings.Smart)shortcut.Bind(settings.ForStyle(-1));
            }
            layout=new LayoutSwitch(()=>!exiting && !busy && !screen.Active,message=>indicator.Message(message,true));
            layout.Configure(settings);
            panel.Get<Button>("ResetLearning").Click+=(s,e)=>{
                try {layout.Learning.Reset();panel.Status("Исключения после отмены сброшены.");}
                catch(Exception){panel.Status("Не удалось сбросить обучение.");}
            };
            panel.TryMic=()=>Toggle(-2);
            panel.Get<Button>("OpenVideos").Click+=(s,e)=>screen.OpenFolder();
            panel.Apply=Apply;
            normal=Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            recording=new Drawing.Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("record.ico"));
            tray.Icon=normal;
            tray.ContextMenuStrip=new Forms.ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("Настройки",null,(s,e)=>panel.Show());
            tray.ContextMenuStrip.Items.Add("История диктовок",null,(s,e)=>{panel.Show();panel.Library(true);});
            textExpiry.Tick+=(s,e)=>{textExpiry.Stop();pendingText=null;};
            var copyText=tray.ContextMenuStrip.Items.Add("Скопировать последнюю диктовку",null,(s,e)=>{
                var value=pendingText ?? (settings.KeepHistory?panel.LatestDictation:null);
                if(value==null)return;
                try {
                    Forms.Clipboard.SetDataObject(value,true,6,25);
                    pendingText=null;textExpiry.Stop();
                } catch(Exception){Notify("Буфер обмена занят. Попробуйте ещё раз.");}
            });
            var toolSeparator=new Forms.ToolStripSeparator();
            tray.ContextMenuStrip.Items.Add(toolSeparator);
            var snapItem=tray.ContextMenuStrip.Items.Add("Скриншот",null,(s,e)=>OpenScreen(false,true));
            var videoItem=tray.ContextMenuStrip.Items.Add("Запись экрана",null,(s,e)=>OpenScreen(true,true));
            var folderItem=tray.ContextMenuStrip.Items.Add("Папка с видео",null,(s,e)=>screen.OpenFolder());
            tray.ContextMenuStrip.Opening+=(s,e)=>{
                toolSeparator.Visible=settings.SnapEnabled || settings.VideoEnabled;
                snapItem.Visible=settings.SnapEnabled;
                videoItem.Visible=folderItem.Visible=settings.VideoEnabled;
                snapItem.Text=ToolLabel("Скриншот",settings.SnapKey);
                videoItem.Text=ToolLabel(screen.Recording?"Остановить запись":"Запись экрана",settings.VideoKey);
                copyText.Visible=pendingText!=null || (settings.KeepHistory && panel.LatestDictation!=null);
                bool canOpen=!screen.Active && DictationSelection.CanOpen(busy,mic!=null,testingMic);
                snapItem.Enabled=canOpen;
                videoItem.Enabled=screen.Recording || canOpen;
            };
            tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
            updateItem=tray.ContextMenuStrip.Items.Add("Проверить обновления",null,(s,e)=>CheckUpdate(true));
            panel.Get<Button>("CheckUpdate").Click+=(s,e)=>CheckUpdate(true);
            tray.BalloonTipClicked+=(s,e)=>{if(available!=null)CheckUpdate(true);};
            tray.ContextMenuStrip.Items.Add("Выход",null,(s,e)=>Quit());
            tray.MouseClick+=(s,e)=>{ if(e.Button==Forms.MouseButtons.Left)panel.Show(); };
            tray.Text=Title+"   "+Shortcut.Label(settings.Mods,settings.Key);
            tray.Visible=true;
            if((first && !settings.AutoStart) || warning!=null) panel.Show();
            if(warning!=null) panel.Status(warning);
            LoadSpeech();
            updateTimer.Tick+=(s,e)=>CheckUpdate(false);
            updateTimer.Start();
            CheckUpdate(false);
        }
        readonly DispatcherTimer updateTimer=new DispatcherTimer {Interval=TimeSpan.FromDays(1)};
        Forms.ToolStripItem updateItem;
        Updates available;
        bool checking,manual,updateNotice;
        void UpdateLabel(string label) {
            panel.Get<Button>("CheckUpdate").Content=label;
            updateItem.Text=label;
        }
        async void CheckUpdate(bool requested) {
            if(exiting || (!requested && !settings.AutoUpdate))return;
            if(checking) {if(requested)manual=true;return;}
            checking=true; manual=requested;
            UpdateLabel("Проверяю…");
            try {
                if(available==null || !requested)available=await Updates.Check();
                if(exiting || (!manual && !settings.AutoUpdate))return;
                if(available==null) {
                    if(manual)UpdateMessage("У вас актуальная версия "+Updates.Current+".");
                    return;
                }
                if(!manual) {
                    updateNotice=true;
                    if(!busy)Announce();
                    return;
                }
                if(busy || screen.Active){UpdateMessage("Сначала завершите запись.");return;}
                if(panel.Modified()){UpdateMessage("Сохраните настройки кнопкой «Готово» перед обновлением.");return;}
                if(!panel.Confirm(available) || exiting)return;
                UpdateLabel("Скачиваю обновление…");
                byte[] package=await available.Download();
                if(exiting)return;
                if(busy || screen.Active || panel.Modified()) {
                    UpdateMessage("Завершите диктовку и сохраните настройки, затем нажмите «Обновить» ещё раз.");
                    return;
                }
                available.Install(package);
                Quit();
            } catch(InvalidDataException) {
                if(manual)UpdateMessage("Обновление не прошло проверку подлинности.");
            } catch(Exception) {
                if(manual)UpdateMessage("Не удалось обновить программу. Проверьте интернет и доступ к папке.");
            } finally {
                checking=false;
                if(!exiting)UpdateLabel(available==null?"Проверить обновления":"Обновить до "+available.version);
            }
        }
        void UpdateMessage(string text) {
            if(exiting)return;
            if(panel.Window.IsVisible)panel.Status(text);
            else Notify(text);
        }
        void Announce() {
            if(!exiting && settings.AutoUpdate && updateNotice && available!=null) {
                updateNotice=false;
                Notify("Доступна версия "+available.version+". Нажмите, чтобы посмотреть изменения.");
            }
        }
        async void LoadSpeech() {
            loading=Task.Run(()=>new Speech(Path.Combine(Settings.Home,"runtime")));
            try {await loading;}
            catch { if(!exiting) {panel.Show();panel.Status("Ошибка загрузки TinyASR. Перезапустите приложение.");} }
        }
        string Apply(Settings next) {
            if(screen.Active)return "Завершите снимок или запись экрана.";
            if(busy) return "Сначала завершите диктовку.";
            var keyError=shortcut.Bind(next);
            if(keyError!=null)return keyError;
            bool changed=next.AutoStart!=settings.AutoStart;
            try {
                if(changed) StartupEntry.Enabled=next.AutoStart;
                next.Save();
            } catch {
                shortcut.Bind(settings);
                if(changed) StartupEntry.Enabled=settings.AutoStart;
                return "Настройки не сохранены. Проверьте доступ к автозапуску.";
            }
            bool enabled=next.AutoUpdate && !settings.AutoUpdate;
            settings=next;
            layout.Configure(settings);
            if(enabled)CheckUpdate(false);
            tray.Text=Title+"   "+Shortcut.Label(next.Mods,next.Key);
            return null;
        }
        void Notify(string message) {
            if(!exiting) tray.ShowBalloonTip(3500,Title,message,Forms.ToolTipIcon.Info);
        }
        bool testingMic;
        static string ToolLabel(string name,int key) {
            return key==0?name:name+"     "+Shortcut.Label(key/256,key%256);
        }
        LayoutSwitch layout;
        void HandleShortcut(int style) {
            if(style==Shortcut.Switch || style==Shortcut.Pause || style==Shortcut.Case){layout.Run(false,style==Shortcut.Case);return;}
            if(style!=Shortcut.Snap && style!=Shortcut.Video){Toggle(style);return;}
            OpenScreen(style==Shortcut.Video,false);
        }
        async void OpenScreen(bool video,bool fromTray) {
            if(exiting)return;
            if(screen.Active) {
                if(video && screen.Recording)screen.Stop();
                if(!video && !fromTray)screen.CopySelection();
                return;
            }
            if(selection.Selecting || !DictationSelection.CanOpen(busy,mic!=null,testingMic))return;
            if(video)voiceDuringVideo=busy;
            if(!busy) {
                indicator.Hide();
                // A dictation can also start inside the region picker.
                target=Shortcut.GetForegroundWindow();focus=Shortcut.Focus();
                field=settings.Paste && target!=settingsWindow?Shortcut.Capture():null;
            }
            pasteWatch.Stop();
            selection.Begin();
            shortcut.DisableEscape();
            try {
                indicator.Selecting(true);
                await screen.SelectRegion(video,settings,fromTray);
            }
            finally {
                selection.Finish(screen.Copied,screen.ImageSequence);
                if(screen.Copied)diagnosis.ImageCopied();
                if(busy && settings.Paste && selection.WatchingPaste)pasteWatch.Start();
                if(!busy)field=null;
                if(screen.Movie!=null) {
                    if(screen.Movie.Sound)sound.Dispose();
                    indicator.Filming(true);
                }
                indicator.Selecting(false);
                if(mic!=null && !shortcut.EnableEscape())Notify("Для остановки диктовки нажмите её сочетание ещё раз.");
            }
            if(screen.Movie==null)return;
            bool restoreMute=screen.Movie.Sound;
            try {
                string file=await screen.Record();
                if(file==null || exiting)return;
                if(voiceDuringVideo || busy)Notify("Видео сохранено в папке «Видео → k.voice». "+Path.GetFileName(file));
                else screen.ShowVideo(file);
            } catch(Exception e) {
                if(busy)Notify("Ошибка видеозаписи. "+e.Message);
                else Forms.MessageBox.Show("Не удалось записать видео. "+e.Message,"k.record",
                    Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);
            } finally {
                indicator.Filming(false);
                if(!exiting && restoreMute && mic!=null && cue.Active)sound.Begin();
            }
        }
        volatile bool cancelled;
        void CancelRecording() {
            if(mic==null)return;
            pasteWatch.Stop();
            diagnosis.Mark(VoiceStep.Esc);
            cancelled=true;
            shortcut.DisableEscape();
            mic.Stop.Set();mic=null;
            StopCue();
            tray.Icon=normal;
            indicator.Hide();
        }
        async void Toggle(int style) {
            if(exiting || (screen.Active && style==-2))return;
            if(mic!=null) {
                if(style==-2 && !testingMic){panel.Status("Завершите запись горячей клавишей.");return;}
                diagnosis.Mark(VoiceStep.Stop);
                shortcut.DisableEscape();
                var stopWindow=Shortcut.GetForegroundWindow();
                var stopFocus=Shortcut.Focus();
                if(settings.Paste && selection.WatchingPaste && stopWindow!=settingsWindow &&
                    selection.UsePastedImage(Shortcut.GetClipboardSequenceNumber(),stopWindow,stopFocus))
                    pasteWatch.Stop();
                // If Alt briefly cleared native focus, require the exact original editor to return.
                if(!selection.KeepVoiceTarget && !Shortcut.Field.CanRecover(target,focus,stopWindow,stopFocus,field)) {
                    var startField=stopWindow==target && stopFocus==focus ? field : null;
                    target=stopWindow; focus=stopFocus;
                    field=!testingMic && settings.Paste && target!=settingsWindow ? Shortcut.CaptureStop(startField) : null;
                }
                mic.Stop.Set(); mic=null; StopCue();
                tray.Icon=normal;
                if(testingMic)panel.Preview(null,"Распознаю…");else indicator.Wait("Распознаю…");
                return;
            }
            if(busy) {
                if(style==-2){panel.Status("Дождитесь завершения диктовки.");return;}
                diagnosis.Begin(VoiceStep.Busy);
                // Never start the microphone later, once the user may have stopped expecting it.
                int key=style<0?settings.Mods*256+settings.Key:settings.StyleKey(style);
                missedShortcut=Shortcut.Label(key/256,key%256);
                indicator.Message("Ещё обрабатываю фразу. Новая запись не началась.",true);
                return;
            }
            if(loading==null || loading.IsFaulted) {diagnosis.Begin(VoiceStep.ModelUnavailable);Notify("Модель недоступна. Перезапустите приложение.");return;}
            busy=true;
            diagnosis.Begin();
            selection.StartVoice();
            if(screen.Active)voiceDuringVideo=true;
            testingMic=style==-2;
            int code=style<0?settings.Mods*256+settings.Key:settings.StyleKey(style);
            trigger=testingMic?"Проверка микрофона":Shortcut.Label(code/256,code%256);
            if(!selection.Selecting && !testingMic && settings.Paste) {
                target=Shortcut.GetForegroundWindow(); focus=Shortcut.Focus();
                if(target!=settingsWindow)field=Shortcut.Capture();
            }
            var selected=settings.ForStyle(style);
            cancelled=false;
            var capture=mic=new Microphone{Device=testingMic?panel.CurrentDevice:settings.InputDevice};
            if(!selection.Selecting && !shortcut.EnableEscape())Notify("Esc занят другой программой. Чтобы завершить запись, нажмите сочетание ещё раз.");
            if(testingMic)panel.Preview(null,"Включаю микрофон…");
            else indicator.Opening();
            string resultHint=null;
            bool persistentHint=false;
            bool received=false;
            try {
                var engineTask=loading;
                string raw=await Task.Run(()=>{
                    // Queue the start of speech in memory if this is a cold launch.
                    var first=new System.Collections.Generic.List<float[]>();
                    Speech engine=null;
                    try {
                        capture.Record((pcm,n)=>{
                            if(cancelled)return;
                            // The driver can open successfully and still deliver no input.
                            if(!received && n>0) {
                                received=true;
                                Dispatcher.BeginInvoke((Action)(()=>StartCue(capture)));
                            }
                            if(engine==null && !engineTask.IsCompleted && first.Count<80) {
                                var copy=new float[n]; Array.Copy(pcm,copy,n); first.Add(copy);return;
                            }
                            if(engine==null) {
                                engine=engineTask.GetAwaiter().GetResult(); engine.Begin(settings.Language);
                                foreach(var part in first) engine.Feed(part,part.Length);
                                first.Clear();
                            }
                            engine.Feed(pcm,n);
                        });
                        if(cancelled)return "";
                        if(engine==null) {
                            if(first.Count==0)return "";
                            engine=engineTask.GetAwaiter().GetResult();engine.Begin(settings.Language);
                            foreach(var part in first) engine.Feed(part,part.Length);
                        }
                        return engine.End();
                    } finally {
                        capture.Stop.Set();
                        if(engine!=null)engine.Cancel();
                    }
                });
                if(exiting || cancelled) return;
                if(received)diagnosis.Mark(VoiceStep.Audio);
                if(raw.Length==0) {
                    diagnosis.Mark(received?VoiceStep.NoSpeech:VoiceStep.NoAudio);
                    resultHint=received?"Речь не распознана. Повторите фразу.":"Запись не началась. Микрофон не передал звук.";
                    persistentHint=true;
                    return;
                }
                diagnosis.Mark(VoiceStep.Recognized);
                var lexicon=testingMic ? panel.CurrentLexicon() : new Lexicon(settings.Dictionary);
                string text=lexicon.Replace(raw);
                if(testingMic){diagnosis.Mark(VoiceStep.Preview);resultHint=text;return;}
                string failure=null;
                if(selected.Smart) {
                    diagnosis.Mark(VoiceStep.Editing);
                    indicator.Wait("Редактирую…");
                    try { text=await selected.Clean(text); }
                    catch(Exception e){failure=ApiError.Describe(e);}
                }
                await selection.WaitForClose();
                if(exiting) return;
                pasteWatch.Stop();
                // Ctrl+V may also happen while recognition or AI editing is finishing.
                if(settings.Paste && selection.WatchingPaste && target!=settingsWindow &&
                    Shortcut.SameEditor(target,focus))
                    selection.UsePastedImage(Shortcut.GetClipboardSequenceNumber(),target,focus);
                bool copyOnly=selection.CopyOnlyAfterPaste();
                indicator.Hide();
                pendingText=null;textExpiry.Stop();
                if(settings.KeepHistory)panel.Remember(text);
                bool inSettings=target==settingsWindow;
                bool paste=settings.Paste && !inSettings && !copyOnly;
                if(copyOnly)diagnosis.Mark(VoiceStep.PasteTargetLost);
                if(paste)diagnosis.Mark(selection.PreserveClipboard?VoiceStep.Typing:VoiceStep.TextPaste);
                string message=await Shortcut.Insert(text,paste,target,focus,field,selection.PreserveClipboard,selection.PastedImage);
                diagnosis.Mark(VoiceDiagnostics.Delivery(message,paste));
                persistentHint=message!=null && (paste || copyOnly);
                if(Shortcut.NeedsTrayCopy(message,selection.PreserveClipboard)) {
                    diagnosis.Mark(VoiceStep.TrayCopy);
                    pendingText=text;textExpiry.Stop();textExpiry.Start();
                    message=(selection.PreserveClipboard?"В буфере снимок. ":"Текст не скопирован. ")+
                        "В трее выберите «Скопировать последнюю диктовку».";
                    persistentHint=true;
                } else if(copyOnly)message=Shortcut.OtherField;
                else if(inSettings && panel.Window.IsVisible) panel.Status("Текст скопирован. Вставьте его через Ctrl + V.");
                if(failure!=null) {Notify(failure+" Использован текст без правок ИИ."); if(message==null)message=failure;}
                if(message!=null) resultHint=message;
            } catch(Exception ex) {
                diagnosis.Mark(VoiceStep.Failed);
                if(ex is ArgumentException)resultHint=ex.Message;
                else if(ex is InvalidOperationException)resultHint=(received?"":"Запись не началась. ")+ex.Message;
                else resultHint=received?"Диктовка не завершена. Проверьте микрофон и буфер обмена.":"Запись не началась. Проверьте микрофон.";
                persistentHint=true;
            }
            finally {
                diagnosis.End();
                pasteWatch.Stop();
                shortcut.DisableEscape();
                if(cue.Stop() && !exiting)tray.Text=cue.Tooltip(trigger,RecordingCue.Time());
                sound.Dispose();
                mic=null;field=null;capture.Stop.Dispose();
                if(!exiting) {
                    tray.Icon=normal;
                    if(cancelled)resultHint=testingMic?"Запись отменена.":null;
                    if(testingMic)panel.Preview(null,resultHint??"Проверка завершена.");
                    if(missedShortcut!=null && (testingMic || resultHint==null))
                        indicator.Message("Новая запись не началась. Нажмите "+missedShortcut+" ещё раз.",true);
                    else if(testingMic || resultHint==null) indicator.Hide();
                    else indicator.Message(resultHint,persistentHint);
                }
                missedShortcut=null;testingMic=false;busy=false;
                Announce();
            }
        }
        void Quit() {
            if(screen.Active){Notify("Сначала завершите снимок или запись экрана.");return;}
            exiting=true;
            layout.Configure(null);
            if(mic!=null)mic.Stop.Set();
            sound.Dispose();
            shortcut.Dispose(); tray.Visible=false;
            Shutdown();
        }
    }
}
