using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Automation;
using System.Linq;
using System.Collections.Generic;
using Forms = System.Windows.Forms;

namespace Korovai {
    internal sealed class Shortcut : IDisposable {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,int modifiers,int key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] keys, int size);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint id,ref GuiInfo info);
        [StructLayout(LayoutKind.Sequential)]
        struct GuiInfo {
            internal int size, flags;
            internal IntPtr active,focus,capture,menu,move,caret;
            internal int x,y,right,bottom;
        }
        [StructLayout(LayoutKind.Explicit,Size=40)]
        struct Input {
            [FieldOffset(0)] internal int type;
            [FieldOffset(8)] internal ushort vk;
            [FieldOffset(12)] internal int flags;
            internal Input(ushort key, bool up) {type=1; vk=key; flags=up?2:0;}
        }
        readonly HwndSource source;
        readonly Action<int> toggle;
        Dictionary<int,int> routes=new Dictionary<int,int>();
        internal Shortcut(HwndSource window, Action<int> handler) {
            source=window; toggle=handler;
            source.AddHook(Hook);
        }
        internal static bool Valid(int key) {
            return key==32 || (key>=48 && key<=57) || (key>=65 && key<=90) || (key>=112 && key<=122);
        }
        internal static string Label(int mods, int vk) {
            return ((mods&2)>0?"Ctrl + ":"") + ((mods&1)>0?"Alt + ":"") + ((mods&4)>0?"Shift + ":"") +
                (vk==32?"Пробел":vk>=112?"F"+(vk-111):((char)vk).ToString());
        }
        internal const int Selection=10000;
        const int EscapeId=3000;
        internal Action Cancel;
        bool escape;
        internal bool EnableEscape() {
            return escape=escape || RegisterHotKey(source.Handle,EscapeId,0x4000,27);
        }
        internal void DisableEscape() {
            if(escape)UnregisterHotKey(source.Handle,EscapeId);
            escape=false;
        }
        internal static string RouteName(Settings config,int route) {
            if(route<0)return "Диктовка";
            return route>=Selection ? config.Names[route-Selection]+" (выделение)" : config.Names[route];
        }
        internal string Bind(Settings config) {
            var next=new Dictionary<int,int>();
            for(int slot=-1;slot<(config.Smart?config.Count*2:0);slot++){
                int style=slot<config.Count ? slot : Selection+slot-config.Count;
                int code=style<0?config.Mods*256+config.Key:style<Selection?config.StyleKey(style):config.SelectionKeys[style-Selection];
                if(style>=0 && code==0)continue;
                int mods=code/256,key=code%256;
                if(mods<1 || mods>7 || !Valid(key) || (key==86 && mods==2))
                    return "Выберите другое сочетание. Ctrl + V нужно для вставки.";
                int owner;
                if(next.TryGetValue(code,out owner)) {
                    return Label(mods,key)+" выбрано для «"+RouteName(config,owner)+"» и «"+RouteName(config,style)+"». Измените одно из сочетаний.";
                }
                next.Add(code,style);
            }
            var added=new List<int>();
            foreach(int code in next.Keys) {
                if(routes.ContainsKey(code))continue;
                if(!RegisterHotKey(source.Handle,code,(code/256)|0x4000,code%256)) {
                    foreach(int previous in added)UnregisterHotKey(source.Handle,previous);
                    return Label(code/256,code%256)+" («"+RouteName(config,next[code])+"») занято другой программой.";
                }
                added.Add(code);
            }
            foreach(int code in routes.Keys)if(!next.ContainsKey(code))UnregisterHotKey(source.Handle,code);
            routes=next;
            return null;
        }
        IntPtr Hook(IntPtr hwnd, int msg, IntPtr id, IntPtr lp, ref bool handled) {
            int style;
            if(msg==0x312 && id.ToInt32()==EscapeId && escape) {
                handled=true;
                if(Cancel!=null)Cancel();
                return IntPtr.Zero;
            }
            if (msg==0x312 && routes.TryGetValue(id.ToInt32(),out style)) {
                int mods=id.ToInt32()/256;
                handled=true;
                // The foreground program otherwise sees a bare Alt release and can open its menu.
                if((mods&1)!=0 && (lp.ToInt64() & 1)!=0 && GetAsyncKeyState(18)<0)
                    SendInput(2,new[]{new Input(135,false),new Input(135,true)},40);
                toggle(style);
            }
            return IntPtr.Zero;
        }
        public void Dispose() {
            DisableEscape();
            foreach(int code in routes.Keys)UnregisterHotKey(source.Handle,code);
            routes.Clear();
            source.RemoveHook(Hook);
        }
        internal static IntPtr Focus() {
            var info = new GuiInfo{size=Marshal.SizeOf(typeof(GuiInfo))};
            return GetGUIThreadInfo(0,ref info) ? info.focus : IntPtr.Zero;
        }
        internal static bool CanPaste(IntPtr target,IntPtr focus,IntPtr foreground,IntPtr current,int flags) {
            return target!=IntPtr.Zero && focus!=IntPtr.Zero && target==foreground &&
                focus==current && (flags & 0x1e)==0;
        }
        static bool Ready(IntPtr target, IntPtr focus) {
            var info=new GuiInfo{size=Marshal.SizeOf(typeof(GuiInfo))};
            return GetGUIThreadInfo(0,ref info) && CanPaste(target,focus,GetForegroundWindow(),info.focus,info.flags);
        }
        internal sealed class Field {
            internal int[] Id;
            internal bool Blocked;
            internal string Selected;
            // Request the current selection only on an explicit editing shortcut.
            internal static Field SelectionSnapshot() {
                try {
                    var element=AutomationElement.FocusedElement;
                    object pattern;
                    if(element==null || element.Current.IsPassword || !element.TryGetCurrentPattern(TextPattern.Pattern,out pattern))return null;
                    var ranges=((TextPattern)pattern).GetSelection();
                    if(ranges.Length!=1)return null;
                    string text=ranges[0].GetText(20001);
                    if(string.IsNullOrWhiteSpace(text) || text.Length>20000)return null;
                    return new Field{Id=element.GetRuntimeId(),Selected=text};
                } catch(Exception){return null;}
            }
            internal static bool SameSelection(Field before,Field after) {
                return before!=null && after!=null && before.Id!=null && after.Id!=null &&
                    before.Id.SequenceEqual(after.Id) && !after.Blocked && !string.IsNullOrEmpty(before.Selected) && before.Selected==after.Selected;
            }
            internal static Field Snapshot() {
                try {
                    var field=AutomationElement.FocusedElement;
                    if(field==null) return null;
                    var type=field.Current.ControlType;
                    bool blocked=field.Current.IsPassword || type==ControlType.Button ||
                        type==ControlType.MenuItem || type==ControlType.CheckBox ||
                        type==ControlType.RadioButton || type==ControlType.Hyperlink ||
                        type==ControlType.TabItem;
                    return new Field{Id=field.GetRuntimeId(),Blocked=blocked};
                } catch(Exception) {return null;}
            }
            internal static bool Changed(Field before,Field after) {
                return after!=null && (after.Blocked || (before!=null && before.Id!=null &&
                    after.Id!=null && !before.Id.SequenceEqual(after.Id)));
            }
        }
        internal static async Task<string> Insert(string text, bool paste, IntPtr target, IntPtr focus, Task<Field> field,Field selection=null) {
            Forms.Clipboard.SetDataObject(text,true,6,25);
            if (!paste) return "Текст скопирован";
            uint seq=GetClipboardSequenceNumber();
            for (int i=0;i<60;i++) {
                if (!Pressed()) break;
                await Task.Delay(20);
            }
            if (seq!=GetClipboardSequenceNumber()) return "Буфер обмена изменился. Вставка отменена.";
            // Allow focus to settle after releasing Alt, without forcing a different window forward.
            for(int i=0;i<6 && target==GetForegroundWindow() && !Ready(target,focus);i++)
                await Task.Delay(20);
            if (seq!=GetClipboardSequenceNumber()) return "Буфер обмена изменился. Вставка отменена.";
            if(selection!=null && Ready(target,focus)) {
                var updated=Task.Run((Func<Field>)Field.SelectionSnapshot);
                if(await Task.WhenAny(updated,Task.Delay(450))!=updated || !Field.SameSelection(selection,updated.Result))
                    return "Выделение изменилось. Результат в буфере.";
            } else if(field!=null && field.IsCompleted && Ready(target,focus)) {
                var check=Task.Run((Func<Field>)Field.Snapshot);
                if(await Task.WhenAny(check,Task.Delay(65))==check && Field.Changed(field.Result,check.Result))
                    return "Фокус изменился. Текст в буфере · Ctrl + V";
            }
            if(seq!=GetClipboardSequenceNumber()) return "Буфер обмена изменился. Вставка отменена.";
            if (!Ready(target,focus) || Pressed())
                return "Текст в буфере. Вставьте его с помощью Ctrl + V.";
            var keys = new[]{ new Input(17,false),new Input(86,false),new Input(86,true),new Input(17,true) };
            if (SendInput(4,keys,40)!=4) return "Windows заблокировала вставку. Текст в буфере.";
            return null;
        }
        static bool Pressed() {
            foreach(int key in new[]{16,17,18,91,92}) if(GetAsyncKeyState(key)<0) return true;
            return false;
        }
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    }
}
