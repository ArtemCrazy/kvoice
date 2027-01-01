using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Korovai {
    internal sealed partial class Panel {
        readonly DictationHistory history;
        readonly List<Tuple<TextBox,TextBox>> rows=new List<Tuple<TextBox,TextBox>>();
        bool switching;
        int previousVoice;
        Action swap;

        void InitTools() {
            Get<Button>("WordsTab").Click+=(s,e)=>Library(false);
            Get<Button>("HistoryTab").Click+=(s,e)=>Library(true);
            Get<Button>("AddRule").Click+=(s,e)=>AddRow(new Replacement(),true);
            Get<TextBox>("Example").TextChanged+=(s,e)=>Example();
            Get<Button>("ClearHistory").Click+=(s,e)=>{
                if(MessageBox.Show(Window,"Удалить все сохранённые диктовки?","Очистить историю",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)ClearHistory();
            };
            Get<CheckBox>("KeepHistory").Click+=(s,e)=>ShowHistory();
            var device=Get<ComboBox>("InputDevice");
            device.DropDownOpened+=(s,e)=>Devices(CurrentDevice);
            device.SelectionChanged+=(s,e)=>device.ToolTip=device.SelectedItem;
            foreach(string name in new[]{"StyleKey","StyleMod"})
                Get<ComboBox>(name).SelectionChanged+=(s,e)=>BindingsChanged();
            Get<Button>("Swap").Click+=(s,e)=>{if(swap!=null)swap();};
            Get<Button>("NewStyle").Click+=(s,e)=>{
                StoreStyle();
                selectedStyle=names.Length;
                Array.Resize(ref names,selectedStyle+1);
                Array.Resize(ref styleKeys,names.Length);
                Array.Resize(ref drafts,names.Length);
                names[selectedStyle]="Стиль "+(selectedStyle+1);
                drafts[selectedStyle]=Saved.DefaultPrompt(selectedStyle);
                ShowStyle();AiPage("StyleEditor");
                Get<TextBox>("StyleName").Focus();Get<TextBox>("StyleName").SelectAll();
            };
            Get<Button>("DeleteStyle").Click+=(s,e)=>{
                if(selectedStyle<Settings.Styles.Length)return;
                names=RemoveSelected(names);styleKeys=RemoveSelected(styleKeys);
                drafts=RemoveSelected(drafts);
                selectedStyle--;ShowStyle();AiPage("StylesHome");
            };
            Get<TextBox>("StyleName").TextChanged+=(s,e)=>{
                if(switching || filling)return;
                names[selectedStyle]=Get<TextBox>("StyleName").Text.Trim();
            };
        }
        T[] RemoveSelected<T>(T[] values) {return values.Where((v,i)=>i!=selectedStyle).ToArray();}
        internal string CurrentDevice {
            get {var combo=Get<ComboBox>("InputDevice");return combo.SelectedIndex<=0?"":(string)combo.SelectedItem;}
        }
        void Devices(string selected) {
            var inputs=Microphone.Devices().Keys.ToList();
            if(!string.IsNullOrEmpty(selected) && !inputs.Contains(selected))inputs.Add(selected);
            var combo=Get<ComboBox>("InputDevice");
            combo.ItemsSource=inputs;combo.SelectedIndex=string.IsNullOrEmpty(selected)?0:inputs.IndexOf(selected);
            combo.ToolTip=combo.SelectedItem;
        }
        void ResetTools() {
            Devices(Saved.InputDevice);
            Get<CheckBox>("KeepHistory").IsChecked=Saved.KeepHistory;
            Get<StackPanel>("Entries").Children.Clear();
            rows.Clear();Get<StackPanel>("Rules").Children.Clear();
            foreach(var r in Saved.Dictionary??new Replacement[0])AddRow(r,false);
            if(rows.Count==0)AddRow(new Replacement(),false);
            Get<TextBox>("Example").Text="";
            Get<TextBlock>("ExampleResult").Text="Введите фразу, чтобы увидеть результат замены.";
        }
        void AddRow(Replacement rule,bool focus) {
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,6)};
            var from=new TextBox{Width=185,Text=rule.From,MaxLength=160};
            var to=new TextBox{Width=185,Text=rule.To,MaxLength=512};
            var pair=Tuple.Create(from,to);
            rows.Add(pair);
            System.Windows.Automation.AutomationProperties.SetName(from,"Как звучит");
            System.Windows.Automation.AutomationProperties.SetName(to,"Как написать");
            row.Children.Add(from);row.Children.Add(new TextBlock{Text="→",Width=25,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
            row.Children.Add(to);
            var remove=new Button{Content="×",ToolTip="Убрать замену",Width=32,FontSize=18,Padding=new Thickness(0)};
            row.Children.Add(remove);
            Get<StackPanel>("Rules").Children.Add(row);
            remove.Click+=(s,e)=>{rows.Remove(pair);Get<StackPanel>("Rules").Children.Remove(row);Example();};
            from.TextChanged+=(s,e)=>Example();to.TextChanged+=(s,e)=>Example();
            if(focus){from.Focus();from.BringIntoView();}
        }
        Replacement[] ReadRules() {
            return rows.Select(r=>new Replacement{From=r.Item1.Text.Trim(),To=r.Item2.Text.Trim()})
                .Where(r=>r.From!="" || r.To!="").ToArray();
        }
        internal Lexicon CurrentLexicon() {return new Lexicon(ReadRules());}
        void Example() {
            if(filling)return;
            string example=Get<TextBox>("Example").Text;
            var output=Get<TextBlock>("ExampleResult");
            try {output.Text=example.Length==0?"Введите фразу, чтобы увидеть результат замены.":CurrentLexicon().Replace(example);}
            catch(ArgumentException ex){output.Text=ex.Message;}
            catch(TimeoutException){output.Text="Упростите правила замены.";}
        }
        internal string LatestDictation {get{return history.Items.FirstOrDefault();}}
        internal void Remember(string text) {
            try {history.Add(text);}
            catch {Status("Не удалось обновить историю.");return;}
            if(Get<StackPanel>("History").IsVisible)ShowHistory();
        }
        bool ClearHistory() {
            try {history.Clear();ShowHistory();return true;}
            catch {Status("Не удалось удалить файл истории.");return false;}
        }
        void ShowHistory() {
            var list=Get<StackPanel>("Entries");list.Children.Clear();
            bool enabled=Get<CheckBox>("KeepHistory").IsChecked==true;
            Get<TextBlock>("HistoryHint").Text=enabled?"Хранятся на этом компьютере. Нажмите на текст, чтобы скопировать.":
                Saved.KeepHistory?"После нажатия «Готово» история будет очищена и отключена.":"История отключена.";
            Get<Button>("ClearHistory").Visibility=history.Items.Any()?Visibility.Visible:Visibility.Collapsed;
            foreach(string value in history.Items) {
                var entry=new Button{HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(0,9,0,9),
                    ToolTip="Скопировать целиком",Content=new TextBlock{Text=value,Width=398,TextWrapping=TextWrapping.Wrap,MaxHeight=76,LineHeight=19,TextTrimming=TextTrimming.CharacterEllipsis}};
                entry.Click+=(s,e)=>{
                    try {System.Windows.Forms.Clipboard.SetDataObject(value,true,6,25);Status("Текст скопирован.");}
                    catch {Status("Буфер занят. Повторите попытку.");}
                };
                list.Children.Add(new Border{BorderBrush=(Brush)Window.Resources["Line"],BorderThickness=new Thickness(0,1,0,0),Child=entry});
            }
            if(enabled && !history.Items.Any())list.Children.Add(new TextBlock{Text="Здесь появится первая диктовка.",Margin=new Thickness(0,20,0,24)});
        }
        void StoreStyle() {
            drafts[selectedStyle]=Get<TextBox>("StylePrompt").Text;
            styleKeys[selectedStyle]=ReadKey("Style");
        }
        internal void EditStyle(int index) {
            StoreStyle();
            selectedStyle=index;
            ShowStyle();AiPage("StyleEditor");
        }
        void ShowStyle() {
            switching=true;
            Get<TextBox>("StyleName").Text=names[selectedStyle];
            Get<Button>("DeleteStyle").Visibility=selectedStyle<Settings.Styles.Length?Visibility.Collapsed:Visibility.Visible;
            ShowKey("Style",previousVoice=styleKeys[selectedStyle]);
            Get<TextBox>("StylePrompt").Text=drafts[selectedStyle];
            switching=false;BindingsChanged();
        }
        static string FormatKey(int key) {return key==0?"—":Shortcut.Label(key/256,key%256);}
        void ShowBindings() {
            var list=Get<StackPanel>("BindingsList");list.Children.Clear();
            for(int i=0;i<names.Length;i++) {
                var line=new DockPanel{Width=410};
                var arrow=new TextBlock{Text="›",FontSize=19,Foreground=muted,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,0,0)};
                DockPanel.SetDock(arrow,Dock.Right);line.Children.Add(arrow);
                var binding=new Border{Background=(Brush)Window.Resources["Line"],CornerRadius=new CornerRadius(4),
                    Padding=new Thickness(8,3,8,3),Child=new TextBlock{Text=styleKeys[i]==0?"Назначить":FormatKey(styleKeys[i]),FontSize=13}};
                DockPanel.SetDock(binding,Dock.Right);line.Children.Add(binding);
                line.Children.Add(new TextBlock{Text=names[i],FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
                int index=i;
                var item=new Button{Content=line,Padding=new Thickness(0,7,0,7)};
                System.Windows.Automation.AutomationProperties.SetName(item,names[i]+" · "+FormatKey(styleKeys[i]));
                item.Click+=(s,e)=>EditStyle(index);
                list.Children.Add(new Border{BorderThickness=new Thickness(0,1,0,0),BorderBrush=(Brush)Window.Resources["Line"],Child=item});
            }
        }
        void BindingsChanged() {
            if(filling || switching)return;
            StoreStyle();
            var button=Get<Button>("Swap");
            button.Visibility=Visibility.Collapsed;swap=null;
            int key=styleKeys[selectedStyle];
            if(key==0)return;
            int owner=Array.IndexOf(styleKeys,key);
            if(owner==selectedStyle)owner=Array.IndexOf(styleKeys,key,selectedStyle+1);
            if(owner<0)return;
            int old=previousVoice==key?0:previousVoice;
            button.Content=new TextBlock{Text=FormatKey(key)+" у «"+names[owner]+"» · "+(old==0?"Переназначить":"Поменять местами"),
                MaxWidth=412,TextWrapping=TextWrapping.Wrap};
            button.Visibility=Visibility.Visible;
            swap=()=>{styleKeys[owner]=old;ShowStyle();Status();};
        }
        bool ToolsModified(Settings next) {
            return next.KeepHistory!=Saved.KeepHistory || next.InputDevice!=Saved.InputDevice ||
                !next.Names.SequenceEqual(Saved.Names) ||
                !next.Dictionary.Select(x=>Tuple.Create(x.From,x.To)).SequenceEqual((Saved.Dictionary??new Replacement[0]).Select(x=>Tuple.Create(x.From,x.To)));
        }
        bool ValidateTools(Settings next) {
            try {new Lexicon(next.Dictionary);}
            catch(ArgumentException e){Library(false);Status(e.Message);return false;}
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<names.Length;i++) {
                if(names[i].Length>0 && used.Add(names[i]) && !string.IsNullOrWhiteSpace(drafts[i]))continue;
                Tab(true);EditStyle(i);
                Status("У каждого стиля должны быть уникальное название и инструкция.");return false;
            }
            return true;
        }
    }
}
