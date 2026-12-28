using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Korovai {
    internal sealed class Panel {
        internal readonly Window Window;
        internal Func<Settings,string> Apply;
        internal Action TryMic;
        readonly int[] styleKeys=new int[Settings.Styles.Length];
        readonly System.Windows.Threading.DispatcherTimer waveTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(32)};
        readonly double[] waveLevels=new double[29];
        Microphone preview;
        internal Settings Saved;
        bool filling;
        readonly string[] drafts=new string[Settings.Styles.Length];
        int selectedStyle;
        readonly int[] modifiers = { 1, 2, 6, 3, 5, 7, 4 };
        readonly System.Collections.Generic.List<int> keys = new System.Collections.Generic.List<int>();
        readonly Brush accent, ink, muted = Brushes.DimGray;
        readonly string[] languages={"ru","en","uk"};
        readonly string[] urls={"https://api.deepseek.com","https://api.openai.com/v1","https://openrouter.ai/api/v1","http://localhost:11434/v1",""};
        readonly string[] models={"deepseek-flash","gpt-4.1-mini","openai/gpt-4.1-mini","qwen3:8b",""};
        internal T Get<T>(string name) where T:class {return (T)Window.FindName(name);}
        internal Panel(Settings settings) {
            using(var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("settings.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            Saved = settings;
            Get<TextBlock>("Version").Text="Версия "+Updates.Current;
            accent = (Brush)Window.Resources["Red"];
            ink = (Brush)Window.Resources["Ink"];
            Get<ScrollViewer>("Scroll").MaxHeight = Math.Max(180,SystemParameters.WorkArea.Height - 225);
            Get<Grid>("Header").MouseLeftButtonDown += (s,e)=>{if(e.ButtonState==MouseButtonState.Pressed) Window.DragMove();};
            Get<Button>("Hide").Click += (s,e)=>Close();
            Get<Button>("BasicTab").Click += (s,e)=>Tab(false);
            Get<Button>("AiTab").Click += (s,e)=>Tab(true);
            Get<Button>("AboutTab").Click+=(s,e)=>Tab(false,true);
            Get<Button>("TryMic").Click+=(s,e)=>{if(TryMic!=null)TryMic();};
            Link("StudioLink","https://crazy.studio/");
            Link("AuthorLink","https://xn--80adwbuan.xn--p1ai/");
            Link("TelegramLink","https://t.me/artemkorovai");
            Link("MaxLink","https://max.ru/channel_korovai");
            Link("GithubLink","https://github.com/ArtemCrazy/kvoice");
            var modList=Get<ComboBox>("Modifier");
            var keyList=Get<ComboBox>("Key");
            modList.ItemsSource=new[]{"Alt","Ctrl","Ctrl + Shift","Ctrl + Alt","Alt + Shift","Ctrl + Alt + Shift","Shift"};
            foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 ") keys.Add(c);
            for(int f=112;f<=122;f++) keys.Add(f);
            keyList.ItemsSource=keys.ConvertAll(v=>Shortcut.Label(0,v));
            var styleMods=new System.Collections.Generic.List<string>{"Не назначено"};
            foreach(string modifier in modList.Items)styleMods.Add(modifier);
            Get<ComboBox>("StyleMod").ItemsSource=styleMods;
            Get<ComboBox>("StyleKey").ItemsSource=keys.ConvertAll(v=>Shortcut.Label(0,v));
            Get<ComboBox>("StyleMod").SelectionChanged+=(s,e)=>{
                Get<ComboBox>("StyleKey").IsEnabled=Get<ComboBox>("StyleMod").SelectedIndex>0;
            };
            modList.SelectionChanged+=(s,e)=>{if(!filling)Status();};
            keyList.SelectionChanged+=(s,e)=>{if(!filling)Status();};
            Get<Button>("Save").Click += (s,e)=>Save();
            Get<Button>("TestApi").Click += (s,e)=>TestApi();
            Get<ComboBox>("Language").ItemsSource=new[]{"Русский","English","Українська"};
            Get<ComboBox>("Language").IsSynchronizedWithCurrentItem=false;
            Get<ComboBox>("StyleChoice").ItemsSource=Settings.Styles;
            Get<ComboBox>("StyleChoice").SelectionChanged+=(s,e)=>{
                if(filling)return;
                int index=Get<ComboBox>("StyleChoice").SelectedIndex;
                if(index<0)return;
                drafts[selectedStyle]=Get<TextBox>("StylePrompt").Text;
                StoreStyleKey();
                selectedStyle=index;
                ShowStyleKey();
                Get<TextBox>("StylePrompt").Text=drafts[index];
                Status();
            };
            Get<Button>("RestorePrompt").Click+=(s,e)=>{
                Get<TextBox>("StylePrompt").Text=Settings.Templates[selectedStyle];
                Status();
            };
            Get<ComboBox>("Provider").ItemsSource=new[]{"DeepSeek","OpenAI","OpenRouter","Ollama","Другой"};
            Get<ComboBox>("Provider").IsSynchronizedWithCurrentItem=false;
            Get<ComboBox>("Provider").SelectionChanged += (s,e)=>{
                int index=Get<ComboBox>("Provider").SelectedIndex;
                if(filling || index<0) return;
                Get<TextBox>("Endpoint").Text=urls[index];
                Get<TextBox>("Model").Text=models[index];
                Get<PasswordBox>("Secret").Clear();
            };
            Get<TextBox>("Endpoint").TextChanged += (s,e)=>{
                if (!filling) Get<PasswordBox>("Secret").Clear();
            };
            Get<CheckBox>("Smart").Click += (s,e)=>Smart();
            Get<CheckBox>("Paste").Click += (s,e)=>Guide();
            Window.KeyDown += (s,e)=>{if(e.Key==Key.Escape) { e.Handled=true; Close(); }};
            Window.Closing += (s,e)=>{ e.Cancel=true; Close(); };
            var canvas=Get<Canvas>("Wave");
            for(int i=0;i<=70;i++) {
                double d=Math.Abs(35-i);
                if(d<8) continue;
                var line=new Rectangle{Width=3,RadiusX=2,RadiusY=2,Fill=accent,Tag=(int)d-8};
                Canvas.SetLeft(line,4+i*6); canvas.Children.Add(line);
            }
            waveTimer.Tick+=(s,e)=>Wave();
            Wave();
            Reset();
        }
        void Link(string name,string url) {
            Get<Button>(name).Click+=(s,e)=>{
                try {System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}
                catch {Status("Не удалось открыть ссылку.");}
            };
        }
        void Wave() {
            if(preview!=null) {
                Array.Copy(waveLevels,0,waveLevels,1,waveLevels.Length-1);
                double high=0;
                for(int i=0;i<Microphone.Bands;i++)high=Math.Max(high,preview.Level(i));
                waveLevels[0]=high;
            }
            foreach(Rectangle line in Get<Canvas>("Wave").Children){
                int i=(int)line.Tag;
                double value=preview==null ? .58*(.4+.6*Math.Abs(Math.Sin((i+1)*1.43)))*(.6+.4*Math.Cos(i*.56)) : waveLevels[i];
                line.Height=Math.Round(4+68*(1-i/31.0)*value);
                Canvas.SetTop(line,40-line.Height/2);
            }
        }
        internal void Preview(Microphone input,string text) {
            preview=input;
            bool active=input!=null;
            if(active){Array.Clear(waveLevels,0,waveLevels.Length);waveTimer.Start();}else waveTimer.Stop();
            Wave();
            Get<Ellipse>("MicCircle").Fill=active?accent:ink;
            Get<System.Windows.Shapes.Path>("MicIcon").Visibility=active?Visibility.Collapsed:Visibility.Visible;
            Get<Rectangle>("StopIcon").Visibility=active?Visibility.Visible:Visibility.Collapsed;
            Get<Button>("TryMic").ToolTip=active?"Остановить проверку":"Проверить микрофон";
            if(!Window.IsVisible)text=null;
            Get<ScrollViewer>("PreviewBox").Visibility=text==null?Visibility.Collapsed:Visibility.Visible;
            Get<TextBlock>("PreviewText").Text=text;
            Get<ScrollViewer>("PreviewBox").ScrollToTop();
        }
        void StoreStyleKey() {
            int mod=Get<ComboBox>("StyleMod").SelectedIndex;
            int key=Get<ComboBox>("StyleKey").SelectedIndex;
            styleKeys[selectedStyle]=mod>0 && key>=0 ? modifiers[mod-1]*256+keys[key] : 0;
        }
        void ShowStyleKey() {
            int code=styleKeys[selectedStyle];
            Get<ComboBox>("StyleMod").SelectedIndex=code==0?0:1+Array.IndexOf(modifiers,code/256);
            Get<ComboBox>("StyleKey").SelectedIndex=code==0?0:keys.IndexOf(code%256);
        }
        void Guide() {
            Get<TextBlock>("Guide").Text=
                "Нажмите один раз, чтобы начать запись. Нажмите ещё раз, чтобы " +
                (Get<CheckBox>("Paste").IsChecked==true ? "вставить" : "скопировать") + " текст.";
        }
        internal void Reset() {
            filling=true;
            Get<ComboBox>("Modifier").SelectedIndex=Array.IndexOf(modifiers,Saved.Mods);
            Get<ComboBox>("Key").SelectedIndex=keys.IndexOf(Saved.Key);
            Get<CheckBox>("AutoStart").IsChecked=Saved.AutoStart;
            Get<CheckBox>("AutoUpdate").IsChecked=Saved.AutoUpdate;
            Get<ComboBox>("Language").SelectedIndex=Array.IndexOf(languages,Saved.Language);
            Get<CheckBox>("Paste").IsChecked=Saved.Paste;
            Get<CheckBox>("Smart").IsChecked=Saved.Smart;
            Get<ComboBox>("StyleChoice").SelectedIndex=Saved.Style;
            for(int i=0;i<drafts.Length;i++)drafts[i]=Saved.Prompt(i);
            selectedStyle=Saved.Style;
            for(int i=0;i<styleKeys.Length;i++)styleKeys[i]=Saved.StyleKey(i);
            ShowStyleKey();
            Get<TextBox>("StylePrompt").Text=drafts[selectedStyle];
            Get<ComboBox>("Provider").SelectedIndex=Saved.Provider;
            Get<TextBox>("Endpoint").Text=Saved.Endpoint;
            Get<TextBox>("Model").Text=Saved.Model;
            Get<PasswordBox>("Secret").Password=Saved.GetKey();
            filling=false;
            Guide(); Smart(); Tab(false); Status();
        }
        internal void Show() {
            if(!Window.IsVisible) { Reset(); Window.Show(); }
            Window.Activate();
        }
        void Close() {
            if(preview!=null && TryMic!=null)TryMic();
            Preview(null,null);
            Window.Hide();
            Get<PasswordBox>("Secret").Clear();
        }
        void Smart() {
            bool enabled=Get<CheckBox>("Smart").IsChecked==true;
            Get<StackPanel>("Fields").IsEnabled=enabled;
            Get<StackPanel>("Fields").Opacity=enabled ? 1 : .62;
            Get<TextBlock>("AIHint").Text=enabled ?
                "Провайдер получит текст и инструкцию. Звук останется на ПК." :
                "Включите ИИ, чтобы настроить стиль и подключение.";
            Status();
        }
        internal void Status(string error=null) {
            var message=error ?? (Get<CheckBox>("Smart").IsChecked==true ? "ИИ  ·  По клавишам стилей" : "");
            Get<TextBlock>("Status").Text=message;
            var dot=Get<Ellipse>("Dot");
            dot.Visibility=message.Length==0 ? Visibility.Collapsed : Visibility.Visible;
            dot.Fill=error!=null ? accent : ink;
        }
        internal void Tab(bool ai,bool about=false) {
            if((ai || about) && preview!=null && TryMic!=null)TryMic();
            Get<StackPanel>("Basic").Visibility=ai || about ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("About").Visibility=about ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("AboutMark").BorderBrush=about ? accent : Brushes.Transparent;
            Get<Button>("AboutTab").Foreground=about ? ink : muted;
            Get<StackPanel>("AI").Visibility=ai ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("AiMark").BorderBrush=ai ? accent : Brushes.Transparent;
            Get<Border>("BasicMark").BorderBrush=ai || about ? Brushes.Transparent : accent;
            Get<Button>("AiTab").Foreground=ai ? ink : muted;
            Get<Button>("BasicTab").Foreground=ai || about ? muted : ink;
            Get<ScrollViewer>("Scroll").ScrollToTop();
        }
        string[] ReadPrompts() {
            drafts[selectedStyle]=Get<TextBox>("StylePrompt").Text;
            var values=new string[drafts.Length];
            for(int i=0;i<values.Length;i++) {
                var text=drafts[i].Trim();
                if(text.Length>0 && text!=Settings.Templates[i])values[i]=text;
            }
            return values;
        }
        Settings ReadFields() {
            StoreStyleKey();
            return new Settings {
                StyleKeys=(int[])styleKeys.Clone(),
                Prompts=ReadPrompts(),
                Mods=modifiers[Get<ComboBox>("Modifier").SelectedIndex],
                Key=keys[Get<ComboBox>("Key").SelectedIndex],
                Language=languages[Get<ComboBox>("Language").SelectedIndex],
                AutoStart=Get<CheckBox>("AutoStart").IsChecked==true,
                AutoUpdate=Get<CheckBox>("AutoUpdate").IsChecked==true,
                Paste=Get<CheckBox>("Paste").IsChecked==true,
                Smart=Get<CheckBox>("Smart").IsChecked==true,
                Style=Get<ComboBox>("StyleChoice").SelectedIndex,
                Provider=Get<ComboBox>("Provider").SelectedIndex,
                Endpoint=Get<TextBox>("Endpoint").Text.Trim(),
                Model=Get<TextBox>("Model").Text.Trim()
            };
        }
        internal bool Modified() {
            if(!Window.IsVisible)return false;
            var next=ReadFields();
            for(int i=0;i<styleKeys.Length;i++)if(styleKeys[i]!=Saved.StyleKey(i))return true;
            for(int i=0;i<drafts.Length;i++)if(drafts[i].Trim()!=Saved.Prompt(i))return true;
            return next.Mods!=Saved.Mods || next.Key!=Saved.Key || next.Language!=Saved.Language ||
                next.AutoStart!=Saved.AutoStart || next.AutoUpdate!=Saved.AutoUpdate || next.Paste!=Saved.Paste ||
                next.Smart!=Saved.Smart || next.Style!=Saved.Style || next.Provider!=Saved.Provider ||
                next.Endpoint!=Saved.Endpoint || next.Model!=Saved.Model || Get<PasswordBox>("Secret").Password!=Saved.GetKey();
        }
        internal bool Confirm(Updates release) {
            var dialog=new Window {Title="Обновление",Width=400,SizeToContent=SizeToContent.Height,
                Background=Window.Background,Resources=Window.Resources,ResizeMode=ResizeMode.NoResize,
                WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowInTaskbar=false};
            if(Window.IsVisible) {dialog.Owner=Window;dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;}
            var stack=new StackPanel{Margin=new Thickness(24)};
            stack.Children.Add(new TextBlock{Text="Доступна версия "+release.version,FontSize=21,FontWeight=FontWeights.SemiBold});
            stack.Children.Add(new TextBlock{Text=release.notes,FontSize=14,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,18)});
            stack.Children.Add(new TextBlock{Text="После установки диктовка перезапустится. Настройки сохранятся.",Style=(Style)Window.Resources["hint"]});
            var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};
            var later=new Button{Content="Позже",IsCancel=true,Margin=new Thickness(0,0,10,0)};
            var install=new Button{Content="Обновить",Style=(Style)Window.Resources["primary"]};
            install.Click+=(s,e)=>dialog.DialogResult=true;
            row.Children.Add(later);row.Children.Add(install);stack.Children.Add(row);dialog.Content=stack;
            return dialog.ShowDialog()==true;
        }
        bool ValidConnection(Settings next,string secret) {
            if(string.IsNullOrWhiteSpace(drafts[selectedStyle])){
                Tab(true); Status("Напишите инструкцию или верните исходную."); return false;
            }
            try {next.Address();}
            catch(ArgumentException ex){Tab(true);Status(ex.Message);return false;}
            if(next.Provider<3 && string.IsNullOrWhiteSpace(secret)) {
                Tab(true);Status("Добавьте ключ выбранного провайдера.");return false;
            }
            return true;
        }
        async void TestApi() {
            var next=ReadFields();
            string secret=Get<PasswordBox>("Secret").Password;
            if(!next.Smart || !ValidConnection(next,secret))return;
            var test=Get<Button>("TestApi");
            test.IsEnabled=false;
            Status("Проверяю подключение…");
            try {
                next.SetKey(secret);
                const string sample="добрый день подскажите пожалуйста когда вам удобно созвониться";
                string result=await next.Clean(sample);
                if(Window.IsVisible && next.Endpoint==Get<TextBox>("Endpoint").Text.Trim() &&
                   next.Model==Get<TextBox>("Model").Text.Trim() && next.Style==selectedStyle &&
                   next.Prompt(next.Style)==Get<TextBox>("StylePrompt").Text.Trim() && Get<CheckBox>("Smart").IsChecked==true) {
                    Status();
                    MessageBox.Show(Window,result.Length>500?result.Substring(0,500)+"…":result,
                        "Подключено · Пример правки",MessageBoxButton.OK,MessageBoxImage.Information);
                } else Status();
            } catch {Status("Проверьте адрес API, модель и ключ.");}
            finally {test.IsEnabled=true;}
        }
        void Save() {
            var next=ReadFields();
            string secret=Get<PasswordBox>("Secret").Password;
            if(next.Mods==2 && next.Key==86) {
                Tab(false); Status("Ctrl + V нужно для вставки. Выберите другое сочетание."); return;
            }
            if(next.Smart && !ValidConnection(next,secret))return;
            try {
                next.SetKey(secret);
                var error=Apply(next);
                if(error!=null) { Status(error); return; }
                Saved=next;
                Close();
            } catch(Exception) { Status("Не удалось сохранить настройки Windows."); }
        }
    }
}
