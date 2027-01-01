using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Threading;

namespace Korovai {
    // Qt reports character offsets through its UI Automation text ranges. A change
    // in length lets us recover a missed event without keeping the contents of a chat.
    internal sealed class TelegramChanges {
        int length=-1;
        internal bool Update(bool sameField,int current,bool caretAtEnd) {
            bool grew=sameField && length>=0 && current>length && caretAtEnd;
            length=current;
            return grew;
        }
        internal void Reset() {length=-1;}
    }

    internal sealed class LayoutSwitch {
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int count,[Out] IntPtr[] layouts);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
        [StructLayout(LayoutKind.Sequential)] struct LastInput {internal int size;internal uint tick;}
        const string Unsupported="В этом поле нельзя изменить раскладку";
        const string Moved="Курсор переместился. Повторите команду";
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(25)};
        static readonly int ownPid=Process.GetCurrentProcess().Id;
        readonly Func<bool> available;
        readonly Action<string> hint;
        internal readonly LayoutLearning Learning=new LayoutLearning();
        readonly DispatcherTimer debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(75)};
        readonly DispatcherTimer watch=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
        readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        AutomationElement observed;
        readonly TelegramChanges telegram=new TelegramChanges();
        AutomationElement pending;
        bool updating,working,subscribed;
        int lastId=-1;
        int[] lastField;
        int lastTick;
        int manualId=-1,manualTick;
        int[] manualField;
        static bool AllowedProcess(IntPtr focus,Settings settings,bool auto=true) {
            int pid;
            GetWindowThreadProcessId(focus,out pid);
            if(pid==ownPid || pid<=0)return false;
            using(var process=Process.GetProcessById(pid)) {
                string name=process.ProcessName;
                if(LayoutRules.Listed("cmd,powershell,pwsh,WindowsTerminal,conhost,mintty,putty,1Password,KeePass,KeePassXC,Bitwarden",name,true)
                    || LayoutRules.Listed(settings.LayoutApps,name,true))return false;
                if(auto && LayoutRules.Listed("Code,devenv,rider64,idea64,pycharm64",name,true))return false;
                return true;
            }
        }
        static bool TelegramEditor(AutomationElement el) {
            return el.Current.FrameworkId=="Qt" && el.Current.ClassName.EndsWith("Ui::InputField::Inner",StringComparison.Ordinal);
        }
        static AutomationElement FocusedEditor() {
            var el=AutomationElement.FocusedElement;
            if(el==null || el.Current.IsPassword || !el.Current.IsEnabled)return null;
            // Telegram sometimes exposes its outer input widget as the focus owner.
            if(el.Current.FrameworkId=="Qt" && el.Current.ClassName.EndsWith("Ui::InputField",StringComparison.Ordinal)) {
                var inner=el.FindFirst(TreeScope.Children,
                    new PropertyCondition(AutomationElement.HasKeyboardFocusProperty,true));
                if(inner!=null && TelegramEditor(inner) && inner.Current.ProcessId==el.Current.ProcessId)el=inner;
            }
            return Editable(el)?el:null;
        }
        void CheckTelegram(AutomationElement next,bool sameField) {
            if(next==null || !TelegramEditor(next)){telegram.Reset();return;}
            object pattern;
            if(!next.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){telegram.Reset();return;}
            var editor=(TextPattern)pattern;
            var start=TextPatternRangeEndpoint.Start;
            var end=TextPatternRangeEndpoint.End;
            var doc=editor.DocumentRange;
            int length=doc.CompareEndpoints(end,doc,start);
            var ranges=editor.GetSelection();
            bool atEnd=ranges.Length==1 && ranges[0].CompareEndpoints(start,doc,end)==0 &&
                ranges[0].CompareEndpoints(end,doc,end)==0;
            if(telegram.Update(sameField,length,atEnd))QueueChange(next);
        }
        // Observe change notifications on one editable field, never the keyboard stream.
        async void WatchField() {
            if(updating)return;
            updating=true;
            try {
                await Task.Run(()=>{
                    var cfg=config;
                    var focus=Shortcut.Focus();
                    AutomationElement next=null;
                    try {
                        if(cfg!=null && cfg.AutoLayout && cfg.LayoutLive && focus!=IntPtr.Zero &&
                           AllowedProcess(focus,cfg) && !PuntoActive()) {
                            next=FocusedEditor();
                        }
                        bool sameField=next!=null && observed!=null && Automation.Compare(next,observed);
                        try {CheckTelegram(next,sameField);} catch(Exception){telegram.Reset();}
                        if(sameField && subscribed)return;
                    } catch(Exception) {next=null;}
                    if(observed!=null) {
                        if(subscribed)try {Automation.RemoveAutomationEventHandler(TextPattern.TextChangedEvent,observed,Changed);} catch(Exception){}
                        observed=null;subscribed=false;
                    }
                    if(next==null || cfg!=config)return;
                    observed=next;
                    Automation.AddAutomationEventHandler(TextPattern.TextChangedEvent,next,TreeScope.Element,Changed);
                    subscribed=true;
                });
            } catch(Exception){} finally {updating=false;}
        }
        void Changed(object sender,AutomationEventArgs args) {
            QueueChange(sender as AutomationElement);
        }
        void QueueChange(AutomationElement el) {
            dispatcher.BeginInvoke(new Action(()=>{
                if(el==null || config==null || !config.AutoLayout || !config.LayoutLive || !available())return;
                pending=el;debounce.Stop();debounce.Start();
            }));
        }
        IntPtr spaceWindow,spaceFocus,lastWindow;
        volatile Settings config;
        internal LayoutSwitch(Func<bool> ready,Action<string> show) {
            available=ready;hint=show;
            watch.Tick+=(s,e)=>WatchField();
            debounce.Tick+=(s,e)=>{
                if(working)return;
                debounce.Stop();
                var changed=pending;pending=null;
                if(changed!=null)Run(true,false,changed);
            };
            timer.Tick+=(s,e)=>{
                if(config!=null && config.LayoutLive && !updating) {
                    var window=Shortcut.GetForegroundWindow();
                    if(lastWindow!=window) {lastWindow=window;WatchField();}
                }
                if(Shortcut.SpaceDown) {
                    if(spaceWindow==IntPtr.Zero && !Shortcut.Pressed()) {
                        spaceWindow=Shortcut.GetForegroundWindow();spaceFocus=Shortcut.Focus();
                    }
                } else if(spaceWindow!=IntPtr.Zero) {
                    if(Shortcut.SameEditor(spaceWindow,spaceFocus)) {
                        if(working)return;
                        Run(true);
                    }
                    spaceWindow=IntPtr.Zero;
                }
            };
        }
        internal void Configure(Settings settings) {
            config=settings;spaceWindow=lastWindow=IntPtr.Zero;
            debounce.Stop();pending=null;
            watch.IsEnabled=settings!=null && settings.AutoLayout && settings.LayoutLive;
            if(watch.IsEnabled || observed!=null)WatchField();
            timer.IsEnabled=settings!=null && settings.AutoLayout;
        }
        internal static bool PuntoActive() {
            var apps=Process.GetProcessesByName("punto");
            foreach(var app in apps)app.Dispose();
            return apps.Length!=0;
        }
        static uint Stamp() {
            var input=new LastInput{size=8};
            if(!GetLastInputInfo(ref input))throw new InvalidOperationException();
            return input.tick;
        }
        internal async void Run(bool auto,bool changeCase=false,AutomationElement changed=null) {
            if(working || !available() || config==null)return;
            var settings=config;
            var window=Shortcut.GetForegroundWindow();
            var focus=Shortcut.Focus();
            working=true;
            try {
                if(!auto)for(int n=0;n<75 && Shortcut.Pressed();n++)await Task.Delay(16);
                if(Shortcut.Pressed() || !available() || !Shortcut.SameEditor(window,focus))return;
                string reason=await Task.Run(()=>Replace(window,focus,auto,settings,changeCase,changed));
                if(!auto && reason!=null && available())hint(reason);
            } catch(Exception) {if(!auto && available())hint(Unsupported);}
            finally {working=false;}
        }
        static bool Editable(AutomationElement el) {
            if(el==null || el.Current.IsPassword || !el.Current.IsEnabled || !el.Current.HasKeyboardFocus)return false;
            var type=el.Current.ControlType;
            if(type!=ControlType.Edit && type!=ControlType.Document)return false;
            object value;
            return !el.TryGetCurrentPattern(ValuePattern.Pattern,out value) || !((ValuePattern)value).Current.IsReadOnly;
        }
        string Replace(IntPtr window,IntPtr focus,bool auto,Settings settings,bool changeCase,AutomationElement changed) {
            var elapsed=Stopwatch.StartNew();
            if(!AllowedProcess(focus,settings,auto))return "Приложение в исключениях";
            if(auto && PuntoActive())return null;
            if(!Shortcut.SameEditor(window,focus))return Moved;
            var el=FocusedEditor();
            object pattern;
            if(el==null || !el.TryGetCurrentPattern(TextPattern.Pattern,out pattern))return Unsupported;
            if(changed!=null && !Automation.Compare(el,changed))return null;
            var editor=(TextPattern)pattern;
            uint stamp=Stamp();
            var ranges=editor.GetSelection();
            if(ranges.Length!=1)return Unsupported;
            var original=ranges[0];
            var start=TextPatternRangeEndpoint.Start;
            var end=TextPatternRangeEndpoint.End;
            bool selection=original.CompareEndpoints(start,original,end)!=0;
            if(auto && selection)return null;
            var range=original.Clone();
            if(!selection)range.MoveEndpointByUnit(start,TextUnit.Character,-64);
            var readOnly=range.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
            if(!(readOnly is bool) || (bool)readOnly)return Unsupported;
            string text=range.GetText(selection?4097:65);
            int length;bool russian,switchLanguage;
            bool live=changed!=null && !LayoutRules.EndsInSpace(text);
            if(changed!=null) {
                var following=original.Clone();
                following.MoveEndpointByUnit(end,TextUnit.Character,1);
                if(!string.IsNullOrWhiteSpace(following.GetText(2)))return null;
            }
            var snippets=auto?LayoutRules.Snippets(settings.LayoutSnippets):null;
            string replacement=LayoutRules.Plan(text,selection,auto,changed!=null,changeCase,settings.LayoutWords,
                snippets,settings.LayoutLearn?Learning:null,
                out length,out russian,out switchLanguage);
            if(replacement==null)return "Выделите текст или поставьте курсор после слова";
            if(auto && manualField!=null && (uint)(Environment.TickCount-manualTick)<30000 &&
               System.Linq.Enumerable.SequenceEqual(manualField,el.GetRuntimeId())) {
                // UI Automation also reports our own edit. A manual choice wins through the next space.
                bool sameWord=LayoutDictionary.Matches(manualId,LayoutDictionary.LastWord(replacement));
                if(!live)manualField=null;
                if(sameWord || (uint)(Environment.TickCount-manualTick)<240)return null;
            }
            if(!selection) {
                range.MoveEndpointByRange(start,original,end);
                range.MoveEndpointByUnit(start,TextUnit.Character,-length);
            }
            string expected=text.Substring(text.Length-length);
            Func<bool> stable=()=>settings==config && elapsed.ElapsedMilliseconds<(auto?350:1500) &&
                !Shortcut.Pressed() && (!auto || stamp==Stamp()) &&
                Shortcut.SameEditor(window,focus);
            Func<bool> same=()=>{
                var current=FocusedEditor();
                return current!=null && Automation.Compare(el,current) && stable();
            };
            var now=editor.GetSelection();
            if(now.Length!=1 || !now[0].Compare(original) || range.GetText(length+1)!=expected || !same())return Moved;
            bool sent=false;
            if(!selection)range.Select();
            try {
                now=editor.GetSelection();
                if(now.Length!=1 || !now[0].Compare(range) || now[0].GetText(length+1)!=expected || !same())return Moved;
                sent=Shortcut.TypeText(replacement);
                if(!sent)return Unsupported;
            } finally {
                // Mouse motion changes the input timestamp too. Don't strand our temporary
                // selection when abandoning an automatic replacement.
                if(!sent && !selection && Shortcut.SameEditor(window,focus)) {
                    var focused=FocusedEditor();
                    var current=editor.GetSelection();
                    if(focused!=null && Automation.Compare(el,focused) &&
                       current.Length==1 && current[0].Compare(range) && current[0].GetText(length+1)==expected)
                        original.Select();
                }
            }
            if(!auto) {
                manualId=LayoutDictionary.Id(LayoutDictionary.LastWord(expected));
                manualField=el.GetRuntimeId();manualTick=Environment.TickCount;
            }
            if(settings.LayoutSound)System.Media.SystemSounds.Asterisk.Play();
            if(!switchLanguage)return null;
            if(settings.LayoutLearn && !selection) {
                var fieldId=el.GetRuntimeId();
                string word=LayoutDictionary.LastWord(auto?replacement:expected);
                if(auto) {
                    lastId=LayoutDictionary.Id(word);lastField=fieldId;lastTick=Environment.TickCount;
                } else if(lastId>=0 && (uint)(Environment.TickCount-lastTick)<30000 &&
                    lastField!=null && fieldId!=null && System.Linq.Enumerable.SequenceEqual(lastField,fieldId)) {
                    if(LayoutDictionary.Matches(lastId,word))Learning.Remember(lastId);
                    lastId=-1;
                }
            }
            if(Shortcut.SameEditor(window,focus)) {
                var layouts=new IntPtr[GetKeyboardLayoutList(0,null)];
                int count=GetKeyboardLayoutList(layouts.Length,layouts);
                for(int i=0;i<count;i++)if((layouts[i].ToInt64()&1023)==(russian?25:9)) {
                    PostMessage(focus,0x50,IntPtr.Zero,layouts[i]);break;
                }
            }
            return null;
        }
    }
}
