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
            [FieldOffset(10)] internal ushort scan;
            [FieldOffset(12)] internal int flags;
            internal Input(ushort key, bool up) {type=1; vk=key; scan=0; flags=up?2:0;}
        }
        internal static bool TypeText(string text) {
            var inputs=new Input[text.Length*2];
            for(int i=0;i<text.Length;i++) {
                inputs[2*i]=new Input(0,false){scan=text[i],flags=4};
                inputs[2*i+1]=new Input(0,true){scan=text[i],flags=6};
            }
            return SendInput((uint)inputs.Length,inputs,40)==inputs.Length;
        }
        internal static bool SpaceDown {get{return GetAsyncKeyState(32)<0;}}
        internal static bool SameEditor(IntPtr window,IntPtr focus) {
            var info=new GuiInfo{size=Marshal.SizeOf(typeof(GuiInfo))};
            return GetGUIThreadInfo(0,ref info) && CanPaste(window,focus,GetForegroundWindow(),info.focus,info.flags);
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
                (vk==19?"Pause":vk==32?"Пробел":vk>=112?"F"+(vk-111):((char)vk).ToString());
        }
        internal const int Pause=-7, Case=-6, Switch=-5, Snap=-4, Video=-3;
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
            if(route==Switch || route==Pause)return "Раскладка";
            if(route==Case)return "Регистр";
            if(route==Snap)return "Снимок экрана";
            if(route==Video)return "Запись экрана";
            if(route<0)return "Диктовка";
            return config.Names[route];
        }
        internal string Bind(Settings config) {
            var next=new Dictionary<int,int>();
            for(int style=Pause;style<(config.Smart?config.Count:0);style++){
                if(style==-2)continue;
                if((style==Snap && !config.SnapEnabled) || (style==Video && !config.VideoEnabled))continue;
                int code=style==Pause?(config.LayoutPause?19:0):style==Case?config.CaseKey:
                    style==Switch?config.LayoutKey:style==Snap?config.SnapKey:style==Video?config.VideoKey:
                    style==-1?config.Mods*256+config.Key:config.StyleKey(style);
                if(style!=-1 && code==0)continue;
                int mods=code/256,key=code%256;
                if(style!=Pause && (mods<1 || mods>7 || !Valid(key) || (key==86 && mods==2)))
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
        internal sealed class Field {
            internal int[] Id;
            internal bool Blocked, Container;
            internal static Field Snapshot() {
                try {
                    var field=AutomationElement.FocusedElement;
                    if(field==null) return null;
                    var type=field.Current.ControlType;
                    bool blocked=field.Current.IsPassword || type==ControlType.Button ||
                        type==ControlType.MenuItem || type==ControlType.CheckBox ||
                        type==ControlType.RadioButton || type==ControlType.Hyperlink ||
                        type==ControlType.TabItem;
                    return new Field{Id=field.GetRuntimeId(),Blocked=blocked,
                        Container=type==ControlType.Window || type==ControlType.Pane};
                } catch(Exception) {return null;}
            }
            internal static bool Changed(Field before,Field after) {
                if(after!=null && after.Blocked)return true;
                return before!=null && before.Id!=null &&
                    (after==null || after.Id==null || !before.Id.SequenceEqual(after.Id));
            }
            internal static Field Anchor(Field start,Field stop) {
                // Only use the earlier editor if Windows reported its container at stop.
                if(stop!=null && stop.Container && !stop.Blocked && start!=null &&
                   !start.Container && !start.Blocked && start.Id!=null)return start;
                return stop;
            }
            internal static bool CanRecover(IntPtr window,IntPtr focus,IntPtr stopWindow,IntPtr stopFocus,Task<Field> start) {
                if(window==IntPtr.Zero || window!=stopWindow || focus==IntPtr.Zero || stopFocus!=IntPtr.Zero ||
                    start==null || start.Status!=TaskStatus.RanToCompletion)return false;
                var editor=start.Result;
                return editor!=null && editor.Id!=null && !editor.Blocked && !editor.Container;
            }
        }
        internal static Task<Field> Capture() {
            return Task.Run((Func<Field>)Field.Snapshot);
        }
        internal static async Task<Field> CaptureStop(Task<Field> start) {
            var stop=await Capture();
            return Field.Anchor(start!=null && start.IsCompleted ? start.Result : null,stop);
        }
        internal const string OtherWindow="Окно сменилось. В нужном поле нажмите Ctrl + V";
        internal const string OtherField="Текст скопирован. Нажмите Ctrl + V в нужном поле";
        internal const string ClipboardChanged="Буфер обмена изменился. Вставка отменена.";
        internal const string ClipboardBusy="Буфер обмена занят.";
        internal static bool NeedsTrayCopy(string message,bool preserveImage) {
            return message!=null && (preserveImage || message==ClipboardChanged || message==ClipboardBusy);
        }
        internal const string Held="Отпустите клавиши и нажмите Ctrl + V";
        internal static string WindowObstacle(IntPtr target,IntPtr foreground) {
            // Windows can report no foreground window while the region picker closes.
            // Retry an empty foreground only. A different window ends the attempt.
            if(target==IntPtr.Zero)return OtherWindow;
            if(foreground==IntPtr.Zero)return OtherField;
            return target==foreground?null:OtherWindow;
        }
        static string Obstacle(IntPtr target, IntPtr focus,uint seq) {
            if(seq!=GetClipboardSequenceNumber())return ClipboardChanged;
            var window=WindowObstacle(target,GetForegroundWindow());
            if(window!=null)return window;
            if(Pressed())return Held;
            var info=new GuiInfo{size=Marshal.SizeOf(typeof(GuiInfo))};
            if(!GetGUIThreadInfo(0,ref info) || !CanPaste(target,focus,GetForegroundWindow(),info.focus,info.flags))
                return OtherField;
            return null;
        }
        // Alt release can temporarily focus a menu or a container instead of the editor.
        // Retry only the checks. Never retarget the paste or send Ctrl+V twice.
        internal static async Task<string> CheckTarget(Task<Field> original,Func<string> obstacle,Func<Task<Field>> snapshot,bool requireKnownField=false) {
            string reason=OtherField;
            for(int i=0;i<5;i++) {
                if(i>0)await Task.Delay(i*20);
                reason=obstacle();
                if(reason==OtherWindow || reason==ClipboardChanged)return reason;
                if(reason!=null)continue;
                if(original==null)return requireKnownField?OtherField:null;
                if(!original.IsCompleted && await Task.WhenAny(original,Task.Delay(200))!=original)
                    return OtherField;
                var check=snapshot();
                if(!check.IsCompleted && await Task.WhenAny(check,Task.Delay(200))!=check)return OtherField;
                var before=original.Result;
                var after=check.Result;
                if(requireKnownField && (before==null || before.Id==null || before.Blocked))return OtherField;
                if(Field.Changed(before,after)) {
                    if(before==null || before.Id==null)return OtherField;
                    reason=OtherField;
                    continue;
                }
                reason=obstacle();
                if(reason==null || reason==OtherWindow || reason==ClipboardChanged)return reason;
            }
            return reason;
        }
        // VK_PACKET leaves the image on the clipboard. Never simulate line breaks
        // or tabs in a chat, and never fall back to Ctrl+V with an image present.
        internal static bool CanType(string text) {
            return !string.IsNullOrEmpty(text) && text.Length<=4096 && !text.Any(char.IsControl);
        }
        internal static async Task<string> Insert(string text, bool paste, IntPtr target, IntPtr focus, Task<Field> field,bool preserveImage=false,uint pastedImage=0) {
            uint seq=0;
            if(preserveImage) {
                if(!paste || field==null || !CanType(text))return OtherField;
                seq=GetClipboardSequenceNumber();
            } else {
                // A nested WinForms picker can leave no synchronization context.
                // Keep the OLE write on the UI dispatcher even after the delay.
                var app=System.Windows.Application.Current;
                var ui=app!=null?app.Dispatcher:System.Windows.Threading.Dispatcher.CurrentDispatcher;
                if(pastedImage!=0) {
                    // Let the receiving app consume the picture before offering text.
                    await Task.Delay(180);
                    for(int i=0;i<60 && (Pressed() || GetAsyncKeyState(86)<0);i++)await Task.Delay(20);
                }
                string error=ui.Invoke<string>(()=>{
                    if(pastedImage!=0 && (Pressed() || GetAsyncKeyState(86)<0 || GetClipboardSequenceNumber()!=pastedImage))
                        return ClipboardChanged;
                    try {Forms.Clipboard.SetDataObject(text,true,6,25);}
                    catch(ExternalException){return ClipboardBusy;}
                    seq=GetClipboardSequenceNumber();
                    return null;
                });
                if(error!=null)return error;
                if(!paste)return "Текст скопирован";
            }
            for (int i=0;i<60;i++) {
                if (!Pressed()) break;
                await Task.Delay(20);
            }
            var reason=await CheckTarget(field,()=>Obstacle(target,focus,seq),Capture,preserveImage);
            if(reason!=null)return reason;
            reason=Obstacle(target,focus,seq);
            if(reason!=null)return reason;
            if(preserveImage)return TypeText(text)?null:OtherField;
            var keys = new[]{ new Input(17,false),new Input(86,false),new Input(86,true),new Input(17,true) };
            if (SendInput(4,keys,40)!=4) return "Windows заблокировала вставку. Нажмите Ctrl + V";
            return null;
        }
        internal static bool Pressed() {
            foreach(int key in new[]{16,17,18,91,92}) if(GetAsyncKeyState(key)<0) return true;
            return false;
        }
        internal static bool PasteDown {
            get {return GetAsyncKeyState(17)<0 && GetAsyncKeyState(86)<0 && GetAsyncKeyState(18)>=0 &&
                GetAsyncKeyState(16)>=0 && GetAsyncKeyState(91)>=0 && GetAsyncKeyState(92)>=0;}
        }
        [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
    }
}
