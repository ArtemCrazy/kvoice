using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Automation;
using System.Linq;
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
        readonly Action toggle;
        int current, mods, vk;
        internal Shortcut(HwndSource window, Action handler) {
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
        internal bool Bind(int modifiers, int key) {
            if (mods==modifiers && key==vk && current!=0) return true;
            if (!Valid(key) || modifiers<1 || modifiers>7 || (key==86 && modifiers==2)) return false;
            int next = current==1 ? 2 : 1;
            if (!RegisterHotKey(source.Handle,next,modifiers|0x4000,key)) return false;
            if (current!=0) UnregisterHotKey(source.Handle,current);
            current=next; mods=modifiers; vk=key;
            return true;
        }
        IntPtr Hook(IntPtr hwnd, int msg, IntPtr id, IntPtr lp, ref bool handled) {
            if (msg==0x312 && id.ToInt32()==current) {
                handled=true;
                // The foreground program otherwise sees a bare Alt release and can open its menu.
                if((mods&1)!=0 && (lp.ToInt64() & 1)!=0 && GetAsyncKeyState(18)<0)
                    SendInput(2,new[]{new Input(135,false),new Input(135,true)},40);
                toggle();
            }
            return IntPtr.Zero;
        }
        public void Dispose() {
            if (current!=0) UnregisterHotKey(source.Handle,current);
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
        internal static async Task<string> Insert(string text, bool paste, IntPtr target, IntPtr focus, Task<Field> field) {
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
            if(field!=null && field.IsCompleted && Ready(target,focus)) {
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
