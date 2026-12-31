using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Threading;

namespace Korovai {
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
        bool working;
        IntPtr spaceWindow,spaceFocus;
        volatile Settings config;
        internal LayoutSwitch(Func<bool> ready,Action<string> show) {
            available=ready;hint=show;
            timer.Tick+=(s,e)=>{
                if(Shortcut.SpaceDown) {
                    if(spaceWindow==IntPtr.Zero && !Shortcut.Pressed()) {
                        spaceWindow=Shortcut.GetForegroundWindow();spaceFocus=Shortcut.Focus();
                    }
                } else if(spaceWindow!=IntPtr.Zero) {
                    if(Shortcut.SameEditor(spaceWindow,spaceFocus))Run(true);
                    spaceWindow=IntPtr.Zero;
                }
            };
        }
        internal void Configure(Settings settings) {
            config=settings;spaceWindow=IntPtr.Zero;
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
        internal async void Run(bool auto) {
            if(working || !available() || config==null)return;
            var settings=config;
            var window=Shortcut.GetForegroundWindow();
            var focus=Shortcut.Focus();
            working=true;
            try {
                if(!auto)for(int n=0;n<75 && Shortcut.Pressed();n++)await Task.Delay(16);
                if(Shortcut.Pressed() || !available() || !Shortcut.SameEditor(window,focus))return;
                string reason=await Task.Run(()=>Replace(window,focus,auto,settings));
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
        string Replace(IntPtr window,IntPtr focus,bool auto,Settings settings) {
            var elapsed=Stopwatch.StartNew();
            uint stamp=Stamp();
            int pid;
            GetWindowThreadProcessId(focus,out pid);
            using(var process=Process.GetProcessById(pid)) {
                if(pid==ownPid)return Unsupported;
                if(LayoutRules.Listed("cmd,powershell,pwsh,WindowsTerminal,conhost,mintty,putty,1Password,KeePass,KeePassXC,Bitwarden",process.ProcessName,true)
                    || LayoutRules.Listed(settings.LayoutApps,process.ProcessName,true))return "Приложение в исключениях";
            }
            if(auto && PuntoActive())return null;
            if(!Shortcut.SameEditor(window,focus))return Moved;
            var el=AutomationElement.FocusedElement;
            object pattern;
            if(!Editable(el) || !el.TryGetCurrentPattern(TextPattern.Pattern,out pattern))return Unsupported;
            var editor=(TextPattern)pattern;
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
            int length;bool russian;
            string replacement=LayoutRules.Plan(text,selection,auto,settings.LayoutWords,out length,out russian);
            if(replacement==null)return "Выделите текст или поставьте курсор после слова";
            if(!selection) {
                range.MoveEndpointByRange(start,original,end);
                range.MoveEndpointByUnit(start,TextUnit.Character,-length);
            }
            string expected=text.Substring(text.Length-length);
            Func<bool> stable=()=>settings==config && elapsed.ElapsedMilliseconds<(auto?350:1500) &&
                !Shortcut.Pressed() && stamp==Stamp() &&
                Shortcut.SameEditor(window,focus);
            Func<bool> same=()=>{
                var current=AutomationElement.FocusedElement;
                return Editable(current) && Automation.Compare(el,current) && stable();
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
                if(!sent && !selection && same() && editor.GetSelection()[0].Compare(range))original.Select();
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
