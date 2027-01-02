using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;

namespace Korovai {
    internal static class Tests {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
        static void Check(bool ok, string what) {
            if(!ok) throw new Exception(what);
            Console.WriteLine("OK  "+what);
        }
        static async Task PasteTests() {
            var shots=new DictationSelection();
            shots.StartVoice();
            Check(DictationSelection.CanOpen(true,true,false) && DictationSelection.CanOpen(false,false,false)
                && !DictationSelection.CanOpen(true,false,false) && !DictationSelection.CanOpen(true,true,true),
                "screenshots and video can start during dictation, excluding preview and processing");
            shots.Begin();
            var waiting=shots.WaitForClose();
            Check(shots.Selecting && !waiting.IsCompleted,"stop during screenshot defers text delivery");
            shots.Finish(true);
            await waiting;
            Check(!shots.Selecting && shots.PreserveClipboard && shots.KeepVoiceTarget,"copied screenshot preserves both clipboard and original voice target");
            shots.Begin();shots.Finish(false);
            Check(shots.PreserveClipboard && shots.WaitForClose().IsCompleted,"second cancelled capture keeps the first image");
            shots.Begin();shots.StartVoice();
            Check(!shots.PreserveClipboard && shots.Selecting && shots.KeepVoiceTarget,"starting voice in an open selection resets the previous session");
            shots.Finish(false);
            Check(!shots.PreserveClipboard && shots.WaitForClose().IsCompleted,"save or cancel allows normal text paste");
            shots.StartVoice();
            Check(!shots.KeepVoiceTarget && !shots.PreserveClipboard,"independent voice session follows normal focus rules");
            shots.Begin();
            var selection=shots.WaitForClose();
            shots.Finish(false);
            Check(selection.IsCompleted && shots.KeepVoiceTarget && !shots.PreserveClipboard,
                "voice started before movie resumes delivery when the region picker closes");
            shots.StartVoice();
            Check(shots.WaitForClose().IsCompleted && !shots.KeepVoiceTarget,
                "voice started during video uses current focus without waiting for the movie");
            Check(Shortcut.CanType("Встреча в 15:30 🙂") && !Shortcut.CanType("раз\nдва") &&
                !Shortcut.CanType("раз\tдва") && !Shortcut.CanType(new string('я',4097)),
                "clipboard-free typing never synthesizes chat submission or tab navigation");
            Check(await Shortcut.Insert("текст",false,IntPtr.Zero,IntPtr.Zero,null,true)==Shortcut.OtherField,
                "copy-only dictation leaves screenshot intact");
            Check(Shortcut.NeedsTrayCopy(Shortcut.OtherField,true) &&
                Shortcut.NeedsTrayCopy(Shortcut.ClipboardBusy,false) &&
                Shortcut.NeedsTrayCopy(Shortcut.ClipboardChanged,false) &&
                !Shortcut.NeedsTrayCopy(null,true) && !Shortcut.NeedsTrayCopy(Shortcut.OtherWindow,false),
                "tray recovery for protected screenshot, locked or replaced clipboard only");
            var editor=new Shortcut.Field{Id=new[]{1,2}};
            var other=new Shortcut.Field{Id=new[]{1,3}};
            var pane=new Shortcut.Field{Id=new[]{1},Container=true};
            var password=new Shortcut.Field{Id=new[]{1,2},Blocked=true};
            var start=Task.FromResult(editor);
            var window=(IntPtr)1;
            var focus=(IntPtr)2;
            shots.StartVoice();shots.Begin();shots.Finish(true,42);
            Check(shots.WatchingPaste && !shots.UsePastedImage(42,window,focus) && !shots.CopyOnlyAfterPaste() && shots.PreserveClipboard,
                "unconsumed screenshot still uses clipboard-free delivery");
            shots.PastePressed(42,window,focus);
            Check(!shots.UsePastedImage(43,window,focus) && !shots.UsePastedImage(42,focus,focus) &&
                !shots.UsePastedImage(42,window,window) && shots.PreserveClipboard,
                "image paste cannot authorize another clipboard item, window or native focus");
            Check(shots.UsePastedImage(42,window,focus) && !shots.PreserveClipboard && !shots.KeepVoiceTarget &&
                shots.PastedImage==42 && !shots.WatchingPaste,
                "Ctrl+V in the destination during voice enables regular multiline paste at stop");
            shots.StartVoice();
            Check(shots.PastedImage==0 && !shots.WatchingPaste,"new dictation forgets the preceding image paste");
            shots.Begin();shots.Finish(true,44);shots.PastePressed(44,window,focus);
            shots.Begin();shots.Finish(true,45);
            Check(!shots.UsePastedImage(45,window,focus) && shots.PreserveClipboard,
                "second screenshot needs its own paste command");
            shots.PastePressed(45,window,focus);
            Check(shots.UsePastedImage(45,window,focus) && VoiceDiagnostics.Delivery(Shortcut.ClipboardChanged,true)==VoiceStep.ClipboardChanged,
                "late paste during recognition is distinct from clipboard replacement");
            Check(!shots.CopyOnlyAfterPaste(),"stable destination still gets normal paste");
            shots.StartVoice();shots.Begin();shots.Finish(true,46);
            shots.PastePressed(46,window,focus);
            shots.PastePressed(46,focus,window); // same held key after attachment dialog took focus
            Check(!shots.UsePastedImage(46,focus,window) && shots.CopyOnlyAfterPaste() &&
                shots.PastedImage==46 && !shots.PreserveClipboard && shots.KeepVoiceTarget,
                "image paste followed by window change copies text without typing into another window");
            shots.StartVoice();shots.Begin();shots.Finish(true,47);
            shots.PastePressed(47,IntPtr.Zero,IntPtr.Zero);
            Check(!shots.UsePastedImage(47,window,focus) && shots.CopyOnlyAfterPaste() && shots.PastedImage==47,
                "missing focus during Ctrl+V still allows clipboard-only delivery");
            shots.StartVoice();shots.Begin();shots.Finish(true,48);
            shots.PastePressed(49,window,focus);
            Check(!shots.UsePastedImage(49,window,focus) && shots.CopyOnlyAfterPaste() && shots.PastedImage==48,
                "copy fallback is bound to the original image sequence, never a newer clipboard");
            shots.StartVoice();shots.Begin();shots.Finish(true,50);shots.PastePressed(50,window,focus);
            shots.Begin();shots.Finish(true,51);
            Check(!shots.CopyOnlyAfterPaste() && shots.PreserveClipboard,"new screenshot clears the old Ctrl+V intent");
            Check(Shortcut.Field.CanRecover(window,focus,window,IntPtr.Zero,start) &&
                !Shortcut.Field.CanRecover(window,focus,focus,IntPtr.Zero,start) &&
                !Shortcut.Field.CanRecover(window,focus,window,focus,start) &&
                !Shortcut.Field.CanRecover(window,focus,window,IntPtr.Zero,Task.FromResult(password)) &&
                !Shortcut.Field.CanRecover(window,focus,window,IntPtr.Zero,Task.FromResult(pane)),
                "missing native focus needs a known editor and the same window");
            Check(Shortcut.Field.Anchor(editor,pane)==editor &&
                Shortcut.Field.Anchor(editor,other)==other && Shortcut.Field.Anchor(editor,password)==password,
                "transient container at stop keeps the original editor, actual field wins");
            int reads=0;
            Func<Task<Shortcut.Field>> same=()=>{reads++;return start;};
            Check(await Shortcut.CheckTarget(Task.FromResult<Shortcut.Field>(null),()=>null,()=>start,true)==Shortcut.OtherField &&
                  await Shortcut.CheckTarget(Task.FromResult(password),()=>null,()=>start,true)==Shortcut.OtherField &&
                  await Shortcut.CheckTarget(start,()=>null,()=>start,true)==null,
                  "clipboard-free typing requires a known and unblocked original field");
            Check(await Shortcut.CheckTarget(start,()=>null,same)==null && reads==1,
                "stable focus takes one check");
            reads=0;
            Check(await Shortcut.CheckTarget(start,()=>null,()=>Task.FromResult(++reads==1?pane:editor))==null && reads==2,
                "editor returns after transient UI Automation mismatch");
            int checks=0;
            Check(await Shortcut.CheckTarget(start,()=>Shortcut.WindowObstacle(window,++checks<3?IntPtr.Zero:window),same,true)==null &&
                checks==4,"screenshot close waits through missing foreground for original editor");
            checks=0;
            Check(await Shortcut.CheckTarget(start,()=>Shortcut.WindowObstacle(window,++checks==1?IntPtr.Zero:focus),same,true)==Shortcut.OtherWindow &&
                checks==2 && Shortcut.WindowObstacle(IntPtr.Zero,IntPtr.Zero)==Shortcut.OtherWindow,
                "screenshot recovery never follows another window or a missing target");
            checks=0;
            Check(await Shortcut.CheckTarget(start,()=>++checks<3?Shortcut.OtherField:null,same)==null,
                "native focus recovers after Alt menu");
            Check(await Shortcut.CheckTarget(start,()=>null,()=>Task.FromResult(other))==Shortcut.OtherField &&
                  await Shortcut.CheckTarget(start,()=>null,()=>Task.FromResult(password))==Shortcut.OtherField,
                "another field or password never receives text");
            reads=0;
            Check(await Shortcut.CheckTarget(start,()=>null,()=>Task.FromResult(++reads==1?other:null))==Shortcut.OtherField,
                "missing accessibility data does not override a mismatch");
            checks=0;
            Check(await Shortcut.CheckTarget(start,()=>++checks==1?null:Shortcut.OtherWindow,same)==Shortcut.OtherWindow &&
                await Shortcut.CheckTarget(start,()=>Shortcut.ClipboardChanged,same)==Shortcut.ClipboardChanged,
                "switching window or replacing clipboard cancels paste");
            var stalled=new TaskCompletionSource<Shortcut.Field>();
            Check(await Shortcut.CheckTarget(start,()=>null,()=>stalled.Task)==Shortcut.OtherField,
                "slow UI Automation cannot bypass field protection");
        }
        static void LocalTests() {
            var words=new Lexicon(new[]{
                new Replacement{From="мак",To="Mac"},new Replacement{From="мак бук",To="MacBook"},
                new Replacement{From="крейзи студио",To="Crazy Studio"},new Replacement{From="mac",To="$1"}
            });
            Check(words.Replace("МАК, макет, мак   бук! Крейзи Студио и mac.")=="Mac, макет, MacBook! Crazy Studio и $1.","dictionary uses whole phrases, longest first and literal output");
            Check(new Lexicon(null).Replace("мак")=="мак","no dictionary before opting in");
            try {new Lexicon(new[]{new Replacement{From="тест",To="1"},new Replacement{From="Тест ",To="2"}});throw new Exception("duplicate rule accepted");}
            catch(ArgumentException){Check(true,"reject ambiguous replacements");}
            var folder=Path.Combine(".build","test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var historyPath=Path.Combine(folder,"history.bin");
            var oldItems=Enumerable.Range(0,20).Reverse().Select(i=>"test-local "+i).ToArray();
            var serializer=new JavaScriptSerializer();
            File.WriteAllBytes(historyPath,ProtectedData.Protect(Encoding.UTF8.GetBytes(serializer.Serialize(oldItems)),null,DataProtectionScope.CurrentUser));
            var history=new DictationHistory(folder);
            var stored=ProtectedData.Unprotect(File.ReadAllBytes(historyPath),null,DataProtectionScope.CurrentUser);
            Check(serializer.Deserialize<string[]>(Encoding.UTF8.GetString(stored)).SequenceEqual(oldItems.Take(5)),"trim existing history on disk at launch");
            for(int i=20;i<22;i++)history.Add("test-local "+i);
            history=new DictationHistory(folder);
            Check(history.Items.Count()==5 && history.Items.First()=="test-local 21" && history.Items.Last()=="test-local 17","last five dictations survive restart");
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder,"history.bin"))).Contains("test-local"),"encrypted history on disk");
            history.Clear();
            Check(!history.Items.Any() && !Directory.EnumerateFiles(folder).Any(),"history removed from disk");
            var statusFile=Path.Combine(folder,"voice-status.local");
            var status=new VoiceDiagnostics(folder);
            status.Begin();status.Mark(VoiceStep.Audio);status.End();status.Saved.Wait();
            Check(!File.Exists(statusFile),"voice status is opt-in only");
            File.WriteAllText(statusFile,"");
            status=new VoiceDiagnostics(folder);
            for(int i=0;i<5;i++){status.Begin();status.Mark(VoiceStep.NoAudio);status.End();}
            status.Begin();status.ImageCopied();status.Mark(VoiceStep.ImagePaste);status.Mark(VoiceStep.ImagePaste);
            status.Begin(VoiceStep.Busy);status.Mark(VoiceStep.Recognized);
            status.Mark(VoiceDiagnostics.Delivery(null,true));status.End();status.Saved.Wait();
            var log=File.ReadAllLines(statusFile);
            Check(log.Length==5 && log[0].Contains("Busy") && log[1].EndsWith("Start Image ImagePaste Recognized Sent") &&
                log.Skip(2).All(line=>line.EndsWith("NoAudio")),"voice status holds five attempts, separating busy from live voice");
            File.Delete(statusFile);
            status.Begin();status.End();status.Saved.Wait();
            Check(!File.Exists(statusFile),"deleting the local status file stops diagnostics");
            Directory.Delete(folder);
            var old=Settings.Parse("{\"Language\":\"uk\",\"Key\":66,\"SelectionKeys\":[342]}");
            Check(old.Language=="ru" && old.Key==66 && Settings.Parse("{\"Language\":\"en\"}").Language=="en","language migration preserves user preferences");
            Check(ApiError.Explain(401).Contains("ключ") && ApiError.Explain(402).Contains("средств") &&
                ApiError.Explain(404).Contains("Модель") && ApiError.Explain(429).Contains("лимит"),"actionable API errors");
        }
        static void ToolsTests(Panel panel) {
            var module=panel.Get<System.Windows.Documents.Run>("Module");
            var voiceTabs=panel.Get<StackPanel>("VoiceTabs");
            var logo=string.Concat(panel.Get<TextBlock>("ProductName").Inlines.OfType<System.Windows.Documents.Run>().Select(r=>r.Text));
            Check(panel.Window.Title=="k.tools" && logo=="K.tools" &&
                voiceTabs.IsVisible && module.Text=="voice","k.tools and dictation navigation");
            var header=panel.Get<Grid>("Header");
            Check(header.Children.Count==2 && header.Children.OfType<TextBlock>().Count()==1 &&
                panel.Get<System.Windows.Shapes.Path>("VoiceSymbol").IsVisible,"single K.tools header and dictation symbol in footer");
            panel.Get<Button>("ScreenTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Window.UpdateLayout();
            Check(panel.Get<StackPanel>("Screen").IsVisible && panel.Get<ComboBox>("SnapKey").Text=="S" &&
                !voiceTabs.IsVisible && module.Text=="snap" && !panel.Get<StackPanel>("Video").IsVisible,"screenshots have a dedicated page");
            Check(panel.Get<System.Windows.Shapes.Path>("ScreenSymbol").IsVisible &&
                !panel.Get<System.Windows.Shapes.Path>("VoiceSymbol").IsVisible,"snapshot symbol replaces microphone");
            panel.Get<ComboBox>("SnapMod").SelectedIndex=0;
            Check(!panel.Get<ComboBox>("SnapKey").IsEnabled && panel.Modified(),"screen shortcut can be disabled");
            panel.Get<Button>("VideoTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Window.UpdateLayout();
            Check(panel.Get<StackPanel>("Video").IsVisible && !panel.Get<StackPanel>("Screen").IsVisible &&
                module.Text=="record" && panel.Get<Button>("OpenVideos").IsVisible &&
                panel.Get<ComboBox>("VideoKey").Text=="R" && panel.Get<CheckBox>("CaptureMic").IsChecked==false &&
                panel.Get<CheckBox>("CaptureSound").IsChecked==false,"screen shortcuts and privacy defaults");
            Check(panel.Get<System.Windows.Shapes.Path>("VideoSymbol").IsVisible &&
                !panel.Get<System.Windows.Shapes.Path>("ScreenSymbol").IsVisible,"video symbol replaces snapshot");
            panel.Get<CheckBox>("VideoEnabled").IsChecked=false;
            panel.Window.UpdateLayout();
            Check(!panel.Get<ComboBox>("VideoMod").IsEnabled && panel.Modified(),"optional recording module");
            panel.Get<Button>("SwitchTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Window.UpdateLayout();
            Check(module.Text=="switch" && panel.Get<ComboBox>("SwitchKey").Text=="G" &&
                panel.Get<CheckBox>("AutoLayout").IsChecked==false && panel.Get<System.Windows.Shapes.Path>("SwitchSymbol").IsVisible,"layout tab and manual default");
            bool russian;int length;
            Check(LayoutRules.Plan("Ghbdtn vbh!",true,false,"",out length,out russian)=="Привет мир!" && russian,"selected phrase");
            Check(LayoutRules.Plan("one Руддщ ",false,true,"",out length,out russian)=="Hello " && !russian && length==6,"EN after space");
            Check(LayoutRules.Plan("one ghbdtn ",false,true,"",out length,out russian)=="привет " && length==7 && russian,"RU after space");
            Check(LayoutRules.Plan("one привет ",false,false,"",out length,out russian)=="ghbdtn ","manual reversal");
            bool language;
            Check(LayoutRules.Plan("ns ",false,true,false,false,"",null,null,out length,out russian,out language)=="ты " &&
                length==3 && russian && language,"short ns switches to Russian on space");
            Check(LayoutRules.Plan("А Ns?\u00a0",false,true,true,false,"",null,null,out length,out russian,out language)=="Ты?\u00a0" &&
                length==4 && russian && language,"Telegram fast space preserves punctuation and title case for ns");
            Check(LayoutRules.Plan("ns",false,true,true,false,"",null,null,out length,out russian,out language)==null &&
                LayoutRules.Plan("NS ",false,true,"",out length,out russian)==null &&
                LayoutRules.Plan("vs ",false,true,"",out length,out russian)==null &&
                LayoutRules.Plan("ты ",false,true,"",out length,out russian)==null,"protect short prefixes, acronyms and other two-letter words");
            Check(LayoutRules.Plan("ns ",false,true,"ты",out length,out russian)==null &&
                LayoutRules.Plan("ns ",false,true,"ns",out length,out russian)==null &&
                LayoutRules.Plan("ns ",false,true,false,false,"",LayoutRules.Snippets("ns = Name Server"),null,out length,out russian,out language)=="Name Server " &&
                !language,"short layout respects exclusions and snippets");
            Check(LayoutDictionary.Matches(LayoutDictionary.Id("ты"),LayoutDictionary.LastWord("а\u00a0Ты?\u00a0")) &&
                LayoutRules.Plan("ты ",false,false,"",out length,out russian)=="ns ","short word reversal and learned ID survive Qt spaces");
            Check(LayoutRules.Plan("gjxtve",false,true,true,false,"",null,null,out length,out russian,out language)=="почему" && russian,
                "longer Russian word already converts during typing");
            foreach(string example in new[]{"lf=да","Lf=Да","ytn=нет","rfr=как","xnj=что","eue=угу"}) {
                string[] pair=example.Split('=');
                Check(LayoutRules.Plan(pair[0],false,true,true,false,"",null,null,out length,out russian,out language)==pair[1] &&
                    russian && language && length==pair[0].Length,"live chat reply "+pair[0]);
            }
            foreach(string example in new[]{"Lf!=Да!","lf=да","yt=не","ds=вы",";t=же",",s=бы","j,=об","e;=уж","b[=их",
                "[jhjij=хорошо","'nj=это","e;t=уже","cgfcb,j=спасибо","dc`=всё","nt,z=тебя",
                "pyf.=знаю","levf.=думаю","lf.=да.","ghbdtn,=привет,"}) {
                string[] pair=example.Split('=');
                Check(LayoutRules.Plan(pair[0]+" ",false,true,"",out length,out russian)==pair[1]+" " && russian,
                    "chat word after space "+pair[0]);
            }
            Check(LayoutRules.Plan("А vs ",false,true,"",out length,out russian)=="мы " && length==3 &&
                LayoutRules.Plan("Надо kb ",false,true,"",out length,out russian)=="ли " &&
                LayoutRules.Plan("Windows vs ",false,true,"",out length,out russian)==null,"Russian context for ambiguous short words");
            Check(LayoutRules.Plan("lf",false,true,true,false,"да",null,null,out length,out russian,out language)==null &&
                LayoutRules.Plan("lf",false,true,true,false,"",LayoutRules.Snippets("lfx = test"),null,out length,out russian,out language)==null &&
                LayoutRules.Plan("lf",true,true,true,false,"",null,null,out length,out russian,out language)==null,
                "short live correction respects exclusions, snippet prefixes and selection");
            foreach(string example in new[]{"LF ","lF ","OK ","ok ","da ","vs ","nslookup ","go ","lf.com ","hello@example.com ","https://lf ","lf123 "})
                Check(LayoutRules.Plan(example,false,true,"",out length,out russian)==null,"preserve English or structured text "+example);
            Check(LayoutDictionary.Id("ты")==int.MaxValue && LayoutDictionary.Id("да")!=LayoutDictionary.Id("ты") &&
                LayoutDictionary.Matches(LayoutDictionary.Id("да"),"Да"),"stable learned IDs for short replies");
            var shortcuts=LayoutRules.Snippets("дд = Добрый день!\nmeet = Встреча в 10:00");
            Check(LayoutRules.Plan("ДД ",false,true,false,false,"",shortcuts,null,out length,out russian,out language)=="Добрый день! " && !language,"expand snippet without changing language");
            Check(LayoutRules.Plan("ДД ",false,true,true,false,"",shortcuts,null,out length,out russian,out language)==null,
                "layout fallback never expands a shortcut twice");
            bool duplicate=false;
            try {LayoutRules.Snippets("аа = один\nАА = два");}catch(ArgumentException){duplicate=true;}
            Check(duplicate,"reject duplicate shortcuts");
            Check(LayoutRules.Plan("ghbd",false,true,true,false,"",null,null,out length,out russian,out language)=="прив" && language && russian,"live switch on unambiguous prefix");
            Check(LayoutRules.Plan("ghbdtn",false,true,true,false,"",null,null,out length,out russian,out language)=="привет" && russian,
                "live correction of complete greeting without a space");
            Check(LayoutRules.Plan("ghbdtn ",false,true,true,false,"",null,null,out length,out russian,out language)=="привет " && russian,
                "text change catches a fast space after ghbdtn");
            Check(LayoutRules.Plan("Тест Ghbdtn\u00a0",false,true,true,false,"",null,null,out length,out russian,out language)=="Привет\u00a0" && length==7,
                "Qt nonbreaking word boundary keeps preceding message and title case");
            Check(LayoutRules.Plan("ghbdtn ",false,true,true,false,"Привет",null,null,out length,out russian,out language)==null &&
                LayoutRules.Plan("ghbdtn ",true,true,true,false,"",null,null,out length,out russian,out language)==null,
                "fast-space fallback still protects exclusions and selected text");
            var changes=new TelegramChanges();
            Check(!changes.Update(false,6,true) && !changes.Update(true,6,true) &&
                !changes.Update(true,2,true) && !changes.Update(true,4,false) &&
                changes.Update(true,6,true) && !changes.Update(true,6,true),
                "Telegram fallback reacts once to growth at the caret, not focus, deletion or moving the caret");
            changes.Reset();
            Check(!changes.Update(true,6,true) && !changes.Update(false,8,true),
                "Telegram draft is untouched on initial focus and chat change");
            Check(LayoutRules.Plan("ghbd",false,true,true,false,"привет",null,null,out length,out russian,out language)==null &&
                LayoutRules.Plan("ghbd",false,true,true,false,"",LayoutRules.Snippets("ghbdtn = test"),null,out length,out russian,out language)==null,"respect exceptions and snippet prefixes");
            Check(LayoutRules.Plan("рудд",false,true,true,false,"",null,null,out length,out russian,out language)=="hell" && !russian,"live English");
            Check(LayoutRules.Plan("ljrevtynfw bz ",false,true,"",out length,out russian)==null,"skip broken word");
            Check(LayoutRules.Plan("ljrevtynfwbz! ",false,true,"",out length,out russian)=="документация! ","extended dictionary with punctuation");
            Check(LayoutRules.Case("пример")=="Пример" && LayoutRules.Case("Пример")=="ПРИМЕР" &&
                LayoutRules.Case("HELLO")=="hello","three case modes");
            int reverted=LayoutDictionary.Id(LayoutDictionary.LastWord("раз Прив! "));
            Check(reverted>=0 && LayoutDictionary.Matches(reverted,"прив") && LayoutDictionary.Matches(reverted,"привет")
                && !LayoutDictionary.Matches(reverted,"hello") && !LayoutDictionary.Matches(-1,"xyz"),"manual reversal takes priority over live and space");
            foreach(var sample in new[]{"ghbdtn","HELLO ","hello ","ghbdtn.com ","a@ghbdtn ","ghbdtn1 ","gHbdtn ","xyz "})
                Check(LayoutRules.Plan(sample,false,true,"",out length,out russian)==null,"conservative auto layout "+sample);
            Check(LayoutRules.Plan("ghbdtn ",false,true,"Test, Привет",out length,out russian)==null &&
                  LayoutRules.Listed("Code.exe, Telegram.exe","telegram",true),"layout exceptions");
            Check(LayoutRules.Plan("ghbdtn ",true,true,"",out length,out russian)==null &&
                  LayoutRules.Plan(new string('x',4097),true,false,"",out length,out russian)==null,"never auto-replace selections or read large selections");
            var legacy=Settings.Parse("{}");
            Check(!legacy.AutoLayout && legacy.LayoutKey==256+'G',"safe layout defaults for existing users");
            panel.Get<CheckBox>("AutoLayout").IsChecked=true;
            panel.Get<TextBox>("LayoutApps").Text="Code.exe";
            panel.Get<TextBox>("LayoutWords").Text="ghbdtn";
            panel.Get<Button>("GeneralTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Window.UpdateLayout();
            Check(module.Text=="tools" && !panel.Get<Grid>("ModuleIcon").IsVisible && !voiceTabs.IsVisible && panel.Get<CheckBox>("AutoStart").IsVisible &&
                panel.Get<Button>("CheckUpdate").IsVisible,"general startup and updates page");
            panel.Get<Button>("SwitchTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(panel.Get<CheckBox>("AutoLayout").IsChecked==true && panel.Get<TextBox>("LayoutApps").Text=="Code.exe" &&
                panel.Get<TextBox>("LayoutWords").Text=="ghbdtn","layout drafts survive navigation");
            panel.Get<Button>("VoiceTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Get<Button>("HistoryTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Window.UpdateLayout();
            Check(voiceTabs.IsVisible && panel.Get<StackPanel>("History").IsVisible &&
                !panel.Get<CheckBox>("AutoStart").IsVisible && panel.Get<ComboBox>("SnapMod").SelectedIndex==0 &&
                panel.Get<CheckBox>("VideoEnabled").IsChecked==false,"secondary tabs preserve unsaved edits");
            panel.Reset();
            panel.Library(false);panel.Window.UpdateLayout();
            var last=panel.Get<Button>("GeneralTab");
            var main=panel.Get<Grid>("MainTabs");
            Check(main.Children.Count==5 && main.ColumnDefinitions[1].ActualWidth>=6 &&
                last.TranslatePoint(new System.Windows.Point(last.ActualWidth,0),panel.Window).X<478,"five main tabs fit with spacing");
            var row=(StackPanel)panel.Get<StackPanel>("Rules").Children[0];
            ((TextBox)row.Children[0]).Text="крейзи студио";((TextBox)row.Children[2]).Text="Crazy Studio";
            panel.Get<TextBox>("Example").Text="Это крейзи студио.";
            Check(panel.Get<TextBlock>("ExampleResult").Text=="Это Crazy Studio.","live dictionary preview");
            panel.Tab(true);
            var smart=panel.Get<CheckBox>("Smart");
            Check(!panel.Get<StackPanel>("Connection").IsVisible && !panel.Get<StackPanel>("StyleEditor").IsVisible,"AI off hides setup");
            smart.IsChecked=true;smart.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(panel.Get<StackPanel>("Connection").IsVisible && !panel.Get<Expander>("Advanced").IsExpanded &&
                !panel.Get<StackPanel>("StylesHome").IsVisible && panel.Window.FindName("SelectionMod")==null,"simple first connection without selection controls");
            panel.Get<PasswordBox>("Secret").Password="test-local";
            panel.Get<Button>("ToStyles").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var list=panel.Get<StackPanel>("BindingsList");
            Check(list.IsVisible && list.Children.Count==5 && !panel.Get<TextBox>("StylePrompt").IsVisible,"style overview");
            ((Button)((Border)list.Children[3]).Child).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Get<ComboBox>("StyleKey").SelectedItem="V";
            var swap=panel.Get<Button>("Swap");
            Check(swap.IsVisible && ((TextBlock)swap.Content).Text.Contains("Разговорный"),"show shortcut owner before save");
            swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.EditStyle(2);
            Check((string)panel.Get<ComboBox>("StyleKey").SelectedItem=="K","swap keyboard assignments");
            panel.Get<Button>("StyleBack").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Get<Button>("NewStyle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Get<TextBox>("StyleName").Text="Клиенту";
            panel.Get<TextBox>("StylePrompt").Text="Сделай вежливо";
            panel.Get<ComboBox>("StyleMod").SelectedItem="Ctrl + Alt";
            panel.Get<ComboBox>("StyleKey").SelectedItem="Y";
            Settings applied=null;
            panel.Apply=s=>{applied=s;return "test";};
            panel.Get<Button>("Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var js=new JavaScriptSerializer();
            var copy=js.Deserialize<Settings>(js.Serialize(applied));
            Check(copy.Count==6 && copy.Names[5]=="Клиенту" && copy.StyleKey(5)==768+'Y' &&
                copy.Prompt(5)=="Сделай вежливо" && copy.Dictionary.Length==1,"custom style and voice key survive serialization");
            panel.Get<Button>("DeleteStyle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(list.Children.Count==5,"remove added style");
            panel.Reset();
            Check(panel.CurrentDevice=="" && !panel.Modified(),"system microphone default and discard drafts");
        }
        static void UpdateTests() {
            Check(new JavaScriptSerializer().Deserialize<Settings>("{}").AutoUpdate,"automatic checks on legacy settings");
            using(var key=new RSACryptoServiceProvider(3072)) {
                key.PersistKeyInCsp=false;
                var bytes=Encoding.UTF8.GetBytes("package");
                string hash;
                using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
                Func<string,byte[]> signed=version=>{
                    byte[] body=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {version,windows=hash,notes="Проверка"}));
                    return key.SignData(body,"SHA256").Concat(body).ToArray();
                };
                Check(Updates.Parse(signed(Updates.Current),key)==null && Updates.Parse(signed("0.9.9"),key)==null,"no downgrade or reinstall");
                var raw=signed("10.2.3");
                var release=Updates.Parse(raw,key);
                release.VerifyPackage(bytes);
                Check(release.notes=="Проверка","signed release and payload");
                raw[0]^=1;
                try {Updates.Parse(raw,key);throw new Exception("bad signature accepted");}catch(InvalidDataException){}
                try {release.VerifyPackage(raw);throw new Exception("bad package accepted");}catch(InvalidDataException){}
                try {Updates.Verify(signed("10.2.3"));throw new Exception("untrusted signer");}catch(InvalidDataException){}
                Check(true,"reject tampered signature, package and unrelated keys");
            }
            var dir=Directory.CreateDirectory(Path.Combine(".build",Guid.NewGuid().ToString("N"))).FullName;
            string exe=Path.Combine(dir,"dictation.exe"),next=exe+".new",old=exe+".previous";
            File.WriteAllText(exe,"old");File.WriteAllText(next,"new");
            try {Updates.Swap(exe,next,old,()=>{throw new IOException();});}catch(IOException){}
            Check(File.ReadAllText(exe)=="old" && File.Exists(next),"restore original if launch fails");
            Updates.Swap(exe,next,old,()=>{});
            Check(File.ReadAllText(exe)=="new" && File.ReadAllText(old)=="old","replacement in place");
            File.Delete(exe);File.Delete(old);Directory.Delete(dir);
        }
        sealed class Speaker : IPlayback {
            internal int writes;
            internal bool muted;
            public bool Muted {get{return muted;}set{muted=value;writes++;}}
            public void Dispose(){}
        }
        static void RepeatSnap(ScreenTools controller,IntPtr hotkeyWindow,int code,int voiceCode,DictationSelection shots,Microphone mic) {
            using(var source=new Bitmap(900,560))
            using(var pick=new Selection(source,new Rectangle(0,0,900,560),false,new Settings()))
            using(var guard=new System.Windows.Forms.Timer{Interval=2000}) {
                pick.Opacity=0;
                int copies=0;
                bool marked=false;
                pick.CopyImage=b=>{
                    copies++;
                    marked=b.Width==380 && b.Height==240 && b.GetPixel(120,120).R>180;
                };
                guard.Tick+=(s,e)=>pick.Close();
                Exception failure=null;
                pick.Shown+=(s,e)=>{
                    try {
                    guard.Start();
                    var h=pick.Handle;
                    SendMessage(h,0x201,(IntPtr)1,(IntPtr)(100+100*65536));
                    SendMessage(h,0x202,IntPtr.Zero,(IntPtr)(480+340*65536));
                    SendMessage(h,0x20A,(IntPtr)(120*65536),IntPtr.Zero);
                    var box=pick.Controls.OfType<PaperStrip>().SelectMany(strip=>strip.Controls.OfType<SnapButton>()).First(b=>b.Glyph=="Pen");
                    box.PerformClick();
                    SendMessage(h,0x201,(IntPtr)1,(IntPtr)(180+180*65536));
                    SendMessage(h,0x202,IntPtr.Zero,(IntPtr)(260+260*65536));
                    Check(!mic.Stop.WaitOne(0),"voice remains active throughout screenshot annotation");
                    SendMessage(hotkeyWindow,0x312,(IntPtr)voiceCode,IntPtr.Zero);
                    Check(mic.Stop.WaitOne(0) && !shots.WaitForClose().IsCompleted && !pick.IsDisposed,
                        "voice hotkey reaches nested selection dialog without accepting the image");
                    SendMessage(hotkeyWindow,0x312,(IntPtr)code,IntPtr.Zero);
                    } catch(Exception error){failure=error;pick.Close();}
                };
                shots.StartVoice();shots.Begin();
                var ready=shots.WaitForClose();
                var result=controller.Choose(pick);
                shots.Finish(pick.Copied);
                if(failure!=null)throw failure;
                Check(ready.IsCompleted && shots.PreserveClipboard,"delivery resumes only after the successful copy");
                Check(pick.BrushSettings.Thickness==4,"mouse wheel adjusts stroke");
                Check(result==System.Windows.Forms.DialogResult.OK && pick.Copied && copies==1 && marked,
                    "repeat registered shortcut copies one annotated selection");
            }
        }
        // On the disposable Windows runner only. Never touch a developer's clipboard.
        static void ImageClipboardTest() {
            using(var image=new Bitmap(12,12))System.Windows.Forms.Clipboard.SetImage(image);
            var seq=Shortcut.GetClipboardSequenceNumber();
            var shots=new DictationSelection();
            shots.StartVoice();shots.Begin();shots.Finish(true,seq);
            shots.PastePressed(seq,(IntPtr)1,(IntPtr)2);
            Check(!shots.UsePastedImage(seq,(IntPtr)3,(IntPtr)4) && shots.CopyOnlyAfterPaste(),
                "attachment window forces clipboard-only delivery");
            const string text="Текст после снимка";
            for(int i=0;i<2;i++) {
                if(i==1) {
                    using(var image=new Bitmap(16,16))System.Windows.Forms.Clipboard.SetImage(image);
                    seq=Shortcut.GetClipboardSequenceNumber();
                    shots.StartVoice();shots.Begin();shots.Finish(true,seq);
                    shots.PastePressed(seq,(IntPtr)1,(IntPtr)2);
                    Check(shots.CopyOnlyAfterPaste(),"second image starts with its own clipboard sequence");
                }
                var copy=Shortcut.Insert(text,false,IntPtr.Zero,IntPtr.Zero,null,shots.PreserveClipboard,shots.PastedImage);
                if(i==1)System.Windows.Forms.Clipboard.SetText("new copy");
                var deadline=DateTime.UtcNow.AddSeconds(5);
                while(!copy.IsCompleted && DateTime.UtcNow<deadline) {
                    System.Windows.Forms.Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                }
                Check(copy.IsCompleted,"clipboard delivery completed on the Windows dispatcher");
                string message=copy.GetAwaiter().GetResult();
                if(i==0)Check(message=="Текст скопирован" && System.Windows.Forms.Clipboard.GetText()==text &&
                    !System.Windows.Forms.Clipboard.ContainsImage(),"Windows clipboard now contains the transcript instead of the screenshot");
                else Check(message==Shortcut.ClipboardChanged && System.Windows.Forms.Clipboard.GetText()=="new copy",
                    "new Windows clipboard contents survive a pending transcript");
            }
        }
        static void ScreenTests() {
            var folder=Path.Combine(".build","brush-"+Guid.NewGuid().ToString("N"));
            try {
                var brush=BrushPrefs.Load(folder);
                Check(brush.Thickness==3 && brush.ColorIndex==0,"brush defaults");
                brush.Thickness=9;brush.ColorIndex=3;brush.Save(folder);
                var restored=BrushPrefs.Load(folder);
                Check(restored.Thickness==9 && restored.ColorIndex==3,"brush persists across sessions");
                File.WriteAllText(Path.Combine(folder,"brush.txt"),"2147483647,-1");
                Check(BrushPrefs.Load(folder).Thickness==3,"ignore invalid brush settings");
            } finally {
                File.Delete(Path.Combine(folder,"brush.txt"));
                if(Directory.Exists(folder))Directory.Delete(folder);
            }
            using(var damage=Selection.Damage(new Rectangle(10,10,100,80),new Rectangle(10,10,120,90))) {
                Check(damage.IsVisible(110,45) && damage.IsVisible(128,45) && damage.IsVisible(78,98)
                    && !damage.IsVisible(40,40),"drag invalidates edges but leaves the interior alone");
            }
            var rect=Mark.Bounds(new System.Drawing.Point(205,135),new System.Drawing.Point(40,22));
            Check(rect==new Rectangle(40,22,165,113) && ScreenMovie.Even(rect)==new Rectangle(40,22,164,112),"reverse drag and H.264 dimensions");
            using(var bmp=new Bitmap(300,200)){
                using(var g=Graphics.FromImage(bmp))g.Clear(System.Drawing.Color.White);
                var marks=new System.Collections.Generic.List<Mark>();
                foreach(InkTool tool in Enum.GetValues(typeof(InkTool))) {
                    if(tool==InkTool.Move)continue;
                    var mark=new Mark{Tool=tool,Ink=System.Drawing.Color.Red,Width=3,Text="1"};
                    mark.Points.Add(new System.Drawing.Point(50,32));
                    mark.Points.Add(new System.Drawing.Point(100,60));
                    marks.Add(mark);
                    using(var result=Selection.Render(bmp,rect,marks)){
                        Check(result.Size==rect.Size && result.GetPixel(150,100).R==255 &&
                            (tool!=InkTool.Cover || result.GetPixel(15,14).R==0),"render cropped "+tool);
                    }
                }
                using(var undo=Selection.Render(bmp,rect,new Mark[0]))Check(undo.GetPixel(15,14).R==255,"non-destructive undo");
                using(var ui=new Selection(bmp,new Rectangle(-300,0,300,200),true,new Settings()))
                    Check(!ui.Mic && !ui.Sound && ui.Pointer,"recording setup does not open devices");
            }
            var clock=new MovieClock();clock.Start();clock.Pause();
            long t=clock.Ticks;System.Threading.Thread.Sleep(20);
            Check(clock.Ticks==t,"pause freezes movie and audio clock");clock.Pause();
            if(Environment.GetEnvironmentVariable("KVOICE_TEST_VIDEO")!="1")return;
            var movie=new ScreenMovie{Encoder=ScreenMovie.FindEncoder(),Area=new Rectangle(0,0,321,181),
                Destination=Path.GetFullPath(".build/test-screen.mp4")};
            Check(movie.Encoder!=null,"local FFmpeg");
            File.Delete(movie.Destination);
            int frame=0;
            movie.Run(g=>{
                g.Clear(frame<10?System.Drawing.Color.Red:System.Drawing.Color.Blue);
                if(++frame==10){movie.Clock.Pause();System.Threading.Thread.Sleep(150);movie.Clock.Pause();}
                if(frame==20)movie.Stopping=true;
            });
            Check(frame==20 && new FileInfo(movie.Destination).Length>100,"20 synthetic frames in MP4");
            string raw=Path.GetFullPath(".build/test-audio.pcm"),mixed=Path.GetFullPath(".build/test-mixed.mp4");
            File.Delete(mixed);
            try {
                File.WriteAllBytes(raw,new byte[48000*2]);
                string track=" -f s16le -ar 48000 -ac 1 -i \""+raw+"\"";
                movie.Mux(movie.Destination,new[]{track,track},mixed);
                Check(new FileInfo(mixed).Length>100,"two synthetic audio inputs mux into MP4");
            }finally{File.Delete(raw);}
        }
        static void RecordingTests() {
            ScreenTests();
            var cue=new RecordingCue();
            var previousMic=new Microphone();
            var currentMic=new Microphone();
            using(previousMic.Stop)
            using(currentMic.Stop) {
                Check(!cue.Stop(),"no stop sound on failure before audio arrives");
                Check(!cue.Start(previousMic,null) && !cue.Start(previousMic,currentMic),
                    "ignore late microphone callbacks after cancel or restart");
                previousMic.Stop.Set();
                Check(!cue.Start(previousMic,previousMic) && !cue.Stop(),"silent when stopped before first buffer");
                Check(cue.Start(currentMic,currentMic) && !cue.Start(currentMic,currentMic),
                    "one start cue per live recording");
                var tip=cue.Tooltip(Shortcut.Label(7,32),"23:59:59");
                Check(tip.Length<=63 && tip.Contains("Ctrl+Alt+Shift+Пробел") && tip.EndsWith("23:59:59") &&
                    cue.Tooltip("Проверка микрофона","23:59:59").Length<=63 &&
                    !cue.Tooltip("Alt + Q").Contains("Стоп"),"last cue times and trigger fit the tray tooltip");
                Check(cue.Stop() && !cue.Stop(),"single stop cue after a real start");
            }
            var sound=new PlaybackMute();
            var silentMovie=new ScreenMovie();
            var microphoneMovie=new ScreenMovie{Mic=true};
            var systemMovie=new ScreenMovie{Sound=true};
            Check(RecordingCue.AllowTone(null) && RecordingCue.AllowMute(null) &&
                  RecordingCue.AllowTone(silentMovie) && RecordingCue.AllowMute(silentMovie),
                  "silent video keeps normal dictation sounds and mute policy");
            Check(!RecordingCue.AllowTone(microphoneMovie) && RecordingCue.AllowMute(microphoneMovie) &&
                  !RecordingCue.AllowTone(systemMovie) && !RecordingCue.AllowMute(systemMovie),
                  "protect microphone and loopback audio from cues and keep system track audible");
            systemMovie.Clock.Start();systemMovie.Clock.Pause();
            Check(!RecordingCue.AllowMute(systemMovie) && !RecordingCue.AllowTone(systemMovie),
                  "pause does not change shared audio policy");
            var output=new Speaker();
            sound.Begin(output);
            Check(output.muted && output.writes==1,"mute during recording");
            sound.Dispose();sound.Dispose();
            Check(!output.muted && output.writes==2,"restore once after stop");
            var silent=new Speaker{muted=true};
            using(sound)sound.Begin(silent);
            Check(silent.muted && silent.writes==0,"preserve existing mute");
            try {using(sound){sound.Begin(output);throw new InvalidOperationException();}}catch(InvalidOperationException){}
            Check(!output.muted,"restore after microphone failure");

            var indicator=new Indicator();
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            var bars=(System.Windows.Shapes.Rectangle[])typeof(Indicator).GetField("bars",flags).GetValue(indicator);
            var meter=(StackPanel)typeof(Indicator).GetField("meter",flags).GetValue(indicator);
            var caption=(TextBlock)typeof(Indicator).GetField("caption",flags).GetValue(indicator);
            var mic=new Microphone();
            typeof(Indicator).GetField("source",flags).SetValue(indicator,mic);
            indicator.Refresh();
            Check(bars.Length==7 && bars.All(b=>b.Height==4),"quiet microphone keeps seven short bars");
            var samples=Enumerable.Range(0,1024).Select(i=>(float)(.025*Math.Sin(2*Math.PI*360*i/16000))).ToArray();
            mic.Measure(samples,samples.Length);indicator.Refresh();
            var highest=bars.Max(b=>b.Height);
            Check(highest>10 && bars.Min(b=>b.Height)<highest && meter.Width==35 &&
                caption.Typography.NumeralAlignment==FontNumeralAlignment.Tabular,"responsive frequency bands with fixed layout");
            mic.Measure(new float[1024],1024);mic.Measure(new float[1024],1024);
            for(int i=0;i<6;i++)indicator.Refresh();
            Check(bars.All(b=>b.Height<5),"meter returns to rest in 180 ms");
            var badge=(Window)typeof(Indicator).GetField("window",flags).GetValue(indicator);
            var dismiss=(System.Windows.Threading.DispatcherTimer)typeof(Indicator).GetField("dismiss",flags).GetValue(indicator);
            var ticks=(System.Windows.Threading.DispatcherTimer)typeof(Indicator).GetField("timer",flags).GetValue(indicator);
            indicator.Selecting(true);
            indicator.Message("Запись не началась.",true);
            Check(!badge.IsVisible && !dismiss.IsEnabled,"microphone error cannot expire behind the screenshot editor");
            indicator.Opening();
            Check(!badge.IsVisible && !ticks.IsEnabled && !dismiss.IsEnabled &&
                meter.Visibility==Visibility.Collapsed && caption.Text=="Включаю микрофон…",
                "microphone opening has no live timer or meter before audio arrives");
            indicator.Start(mic);
            Check(ticks.IsEnabled && caption.Text=="00:00" && meter.Visibility==Visibility.Visible,
                "first microphone buffer starts the voice timer and meter");
            Check(!badge.IsVisible && !mic.Stop.WaitOne(0),"screenshot hides recording HUD without stopping the microphone");
            indicator.Hide();indicator.Selecting(false);
            Check(!badge.IsVisible,"finished capture never revives cancelled voice HUD");
            var body=(Border)badge.Content;
            foreach(string label in new[]{"Включаю микрофон…","Распознаю…","Редактирую…"}) {
                indicator.Wait(label);
                body.Measure(new System.Windows.Size(216,44));
                body.Arrange(new Rect(0,0,216,44));
                body.UpdateLayout();
                var bitmap=new RenderTargetBitmap(216,44,96,96,PixelFormats.Pbgra32);
                bitmap.Render(body);
                var pixels=new byte[216*44*4];
                bitmap.CopyPixels(pixels,216*4,0);
                var ink=Enumerable.Range(0,216*44).Where(i=>pixels[i*4+2]>100).ToArray();
                int dx=ink.Min(i=>i%216)+ink.Max(i=>i%216)-215;
                int dy=ink.Min(i=>i/216)+ink.Max(i=>i/216)-43;
                Check(Math.Abs(dx)<=2 && Math.Abs(dy)<=2,"centred "+label+" offsets "+dx/2.0+", "+dy/2.0);
            }
            foreach(string tone in new[]{"start.wav","stop.wav"}){
                using(var stream=typeof(App).Assembly.GetManifestResourceStream(tone))
                using(var player=new System.Media.SoundPlayer(stream)){
                    player.Load();Check(player.IsLoadCompleted && stream.Length>44,"embedded cue "+tone);
                }
            }
            indicator.Hide();
            mic.Stop.Dispose();
        }
        [STAThread] static int Main() {
            try {
                Console.OutputEncoding=Encoding.UTF8;
                UpdateTests();
                var settings=new Settings();
                Check(settings.Paste && !settings.Smart && settings.GetKey()=="" && settings.Language=="ru","offline defaults");
                Console.WriteLine("WinMM 16 kHz mono supported: "+Microphone.SupportsRecordingFormat());
                Check(settings.Mods==1 && settings.Key==81 && !settings.AutoStart, "Alt+Q and opt-in Windows startup");
                var registry=Microsoft.Win32.Registry.CurrentUser;
                string path=@"Software\KorovaiDictationTest-"+Guid.NewGuid().ToString("N");
                try {
                    using (var key=registry.CreateSubKey(path)) {
                        StartupEntry.Write(key,true);
                        Check(StartupEntry.Matches(key) && StartupEntry.Command.StartsWith("\"") && StartupEntry.Command.EndsWith(".exe\""), "quoted startup command");
                        StartupEntry.Write(key,false);
                        Check(key.GetValue("KorovaiDictation")==null,"startup removal");
                    }
                } finally {registry.DeleteSubKey(path,false);}
                Check(settings.Clean("без сети").Result=="без сети","AI off");
                var styles=new Settings();
                var instructions=new System.Collections.Generic.HashSet<string>();
                for(int i=0;i<Settings.Styles.Length;i++) {
                    styles.Style=i; instructions.Add(styles.Instruction());
                }
                Check(instructions.Count==5 && instructions.Any(s=>s.Contains("деловом")),"five distinct editing styles");
                var old=new JavaScriptSerializer().Deserialize<Settings>("{\"Style\":1}");
                Check(old.Instruction().Contains("«Вы»") && old.Prompt(0)==Settings.Templates[0],"legacy settings use defaults");
                IntPtr a=(IntPtr)13,b=(IntPtr)14;
                Task.Run((Func<Task>)PasteTests).GetAwaiter().GetResult();
                Check(Shortcut.CanPaste(a,b,a,b,1) && !Shortcut.CanPaste(a,b,b,b,0) &&
                    !Shortcut.CanPaste(a,b,a,a,0) && !Shortcut.CanPaste(a,b,a,b,4) &&
                    !Shortcut.CanPaste(a,IntPtr.Zero,a,IntPtr.Zero,0),"paste target, missing focus and menu guard");
                var oldField=new Shortcut.Field{Id=new[]{4,1}};
                Check(!Shortcut.Field.Changed(oldField,new Shortcut.Field{Id=new[]{4,1}}) &&
                    Shortcut.Field.Changed(oldField,new Shortcut.Field{Id=new[]{4,2}}) &&
                    Shortcut.Field.Changed(oldField,new Shortcut.Field{Blocked=true}),"different fields in one browser window");
                settings.SetKey("test-only-no-credential");
                var js=new JavaScriptSerializer();
                string data=js.Serialize(settings);
                Check(!data.Contains("test-only-no-credential") && js.Deserialize<Settings>(data).GetKey()=="test-only-no-credential","protected settings");
                settings.Endpoint="http://example.org";
                bool blocked=false;
                try {settings.Address();}catch(ArgumentException){blocked=true;}
                Check(blocked,"plain remote HTTP blocked");
                Check(Ai().GetAwaiter().GetResult(),"local chat completions");
                var app = new Application();
                RecordingTests();
                LocalTests();
                var panel=new Panel(new Settings(),Path.Combine(".build","test-panel-history"));
                panel.Window.WindowStartupLocation=WindowStartupLocation.Manual;
                panel.Window.Left=-12000;
                panel.Window.ShowActivated=false;
                panel.Window.ShowInTaskbar=false;
                panel.Window.Show();
                ToolsTests(panel);
                var helper=new WindowInteropHelper(panel.Window);
                var handle=helper.EnsureHandle();
                int toggles=0;
                int routed=99;
                var combo=new Settings{Mods=7,Key=121,Smart=true,StyleKeys=new[]{0,7*256+119,7*256+120,0,0},SnapKey=7*256+115,VideoKey=7*256+116,LayoutKey=7*256+117};
                var screenController=new ScreenTools();
                var duringSnap=new DictationSelection();
                var fakeMic=new Microphone();
                using(fakeMic.Stop)
                using(var shortcut=new Shortcut(HwndSource.FromHwnd(handle),index=>{
                    toggles++;routed=index;
                    if(index==-1 && duringSnap.Selecting)fakeMic.Stop.Set();
                    if(index==Shortcut.Snap)screenController.CopySelection();
                })) {
                    Check(shortcut.Bind(combo)==null && shortcut.Bind(new Settings{Mods=2,Key=86})!=null,"hotkey registration and Ctrl+V protection");
                    panel.Window.Hide();
                    for(int i=0;i<12;i++) SendMessage(handle,0x312,(IntPtr)(7*256+121),IntPtr.Zero);
                    Check(toggles==12 && routed==-1 && !combo.ForStyle(routed).Smart,"main combination always stays offline");
                    SendMessage(handle,0x312,(IntPtr)combo.LayoutKey,IntPtr.Zero);
                    Check(routed==Shortcut.Switch,"layout shortcut independent of dictation");
                    combo.CaseKey=7*256+118;
                    Check(shortcut.Bind(combo)==null,"register case command");
                    SendMessage(handle,0x312,(IntPtr)combo.CaseKey,IntPtr.Zero);
                    Check(routed==Shortcut.Case && Shortcut.Label(0,19)=="Pause","route case command and Pause label");
                    combo.LayoutKey=combo.SnapKey;
                    Check(shortcut.Bind(combo).Contains("Раскладка"),"reject duplicate layout and screenshot shortcuts");
                    combo.LayoutKey=7*256+117;
                    SendMessage(handle,0x312,(IntPtr)combo.SnapKey,IntPtr.Zero);
                    Check(routed==Shortcut.Snap,"screen capture shortcut");
                    if(Environment.GetEnvironmentVariable("KVOICE_TEST_SNAP")=="1" ||
                       Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
                        RepeatSnap(screenController,handle,combo.SnapKey,combo.Mods*256+combo.Key,duringSnap,fakeMic);
                    if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true" &&
                        Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")=="github-hosted")ImageClipboardTest();
                    SendMessage(handle,0x312,(IntPtr)combo.VideoKey,IntPtr.Zero);
                    Check(routed==Shortcut.Video,"screen recording shortcut");
                    combo.VideoKey=combo.SnapKey;
                    Check(shortcut.Bind(combo).Contains("Запись экрана"),"prevent recording and screenshot shortcut clash");
                    combo.VideoKey=7*256+116;
                    combo.VideoEnabled=false;
                    Check(shortcut.Bind(combo)==null,"release the disabled recording key");
                    routed=99; SendMessage(handle,0x312,(IntPtr)combo.VideoKey,IntPtr.Zero);
                    Check(routed==99,"disabled capture cannot start");
                    combo.VideoEnabled=true;
                    SendMessage(handle,0x312,(IntPtr)(7*256+119),IntPtr.Zero);
                    Check(routed==1 && combo.ForStyle(routed).Instruction().Contains("деловом"),"business shortcut");
                    combo.StyleKeys[1]=7*256+120;
                    var conflict=shortcut.Bind(combo);
                    Check(conflict!=null && conflict.Contains("Деловой") && conflict.Contains("Разговорный")
                        && conflict.Contains("F9"),"identify both conflicting styles and their shortcut");
                    combo.StyleKeys[1]=7*256+121;
                    conflict=shortcut.Bind(combo);
                    Check(conflict!=null && conflict.Contains("Диктовка") && conflict.Contains("Деловой")
                        && conflict.Contains("F10"),"identify conflicts with plain dictation");
                    SendMessage(handle,0x312,(IntPtr)(7*256+120),IntPtr.Zero);
                    Check(routed==2 && combo.ForStyle(routed).Smart && combo.Style==0,"independent chat style after rejected change");
                    combo.Smart=false;
                    Check(shortcut.Bind(combo)==null,"turn off AI bindings");
                    routed=99;SendMessage(handle,0x312,(IntPtr)(7*256+120),IntPtr.Zero);
                    Check(routed==99,"disabled styles cannot trigger");
                    int cancels=0;
                    shortcut.Cancel=()=>cancels++;
                    Check(shortcut.EnableEscape(),"register temporary Esc");
                    SendMessage(handle,0x312,(IntPtr)3000,IntPtr.Zero);
                    shortcut.DisableEscape();
                    SendMessage(handle,0x312,(IntPtr)3000,IntPtr.Zero);
                    Check(cancels==1,"Esc only active during recording");
                    panel.Window.Show();
                }
                panel.Tab(false,true);
                Check(panel.Get<StackPanel>("About").IsVisible && !panel.Get<StackPanel>("Basic").IsVisible,"about page");
                panel.Window.UpdateLayout();
                var telegram=panel.Get<Button>("TelegramLink");
                var max=panel.Get<Button>("MaxLink");
                var left=telegram.TranslatePoint(new System.Windows.Point(),panel.Window);
                var right=max.TranslatePoint(new System.Windows.Point(),panel.Window);
                Check(telegram.IsVisible && max.IsVisible && left.Y==right.Y && left.X+telegram.ActualWidth<right.X
                    && Math.Abs(telegram.ActualWidth-max.ActualWidth)<=1,"subscription links in one row");
                panel.Get<CheckBox>("Smart").IsChecked=false;
                panel.Status();
                var dot=panel.Get<System.Windows.Shapes.Ellipse>("Dot");
                var version=panel.Get<TextBlock>("Version");
                Check(version.IsVisible && version.Text==Updates.Current && !dot.IsVisible && panel.Get<TextBlock>("Status").Text=="","version in footer");
                panel.Get<CheckBox>("Smart").IsChecked=true;
                Check(version.IsVisible && panel.Get<TextBlock>("Status").Text=="","same footer with AI enabled");
                panel.Status("Ошибка");
                Check(!version.IsVisible && dot.IsVisible && panel.Get<TextBlock>("Status").Text=="Ошибка","footer shows errors");
                panel.Get<CheckBox>("Smart").IsChecked=false;
                panel.Status();
                panel.Tab(false);
                int clicks=0;panel.TryMic=()=>clicks++;
                panel.Get<Button>("TryMic").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var testMic=new Microphone();
                panel.Preview(testMic,"Проверка");
                Check(clicks==1 && panel.Get<System.Windows.Shapes.Rectangle>("StopIcon").IsVisible,"microphone preview starts");
                panel.Preview(null,"Слова");
                Check(panel.Get<TextBlock>("PreviewText").Text=="Слова" && !panel.Get<System.Windows.Shapes.Rectangle>("StopIcon").IsVisible,"local result in settings");
                testMic.Stop.Dispose();
                panel.Preview(null,null);
                var language=panel.Get<ComboBox>("Language");
                Check(language.Items.Count==2 && (string)language.Items[0]=="Русский" && (string)language.Items[1]=="English","only Russian and English");
                language.SelectedIndex=1;language.SelectedIndex=0;
                panel.Window.UpdateLayout();
                var keyList=panel.Get<ComboBox>("Key");
                keyList.IsDropDownOpen=true;keyList.UpdateLayout();
                var popup=(System.Windows.Controls.Primitives.Popup)keyList.Template.FindName("PART_Popup",keyList);
                popup.Child.UpdateLayout();
                var selected=(ComboBoxItem)keyList.ItemContainerGenerator.ContainerFromIndex(keyList.SelectedIndex);
                Check(popup.IsOpen && selected!=null && ((FrameworkElement)selected.Template.FindName("Tick",selected)).Visibility==Visibility.Visible,"styled dropdown marks current shortcut");
                keyList.IsDropDownOpen=false;
                var mark=panel.Get<TextBlock>("ModuleName");
                Check(version.FontSize<mark.FontSize && version.TranslatePoint(new System.Windows.Point(),panel.Window).Y<mark.TranslatePoint(new System.Windows.Point(),panel.Window).Y,"superscript version");
                Render(panel);
                Check((string)panel.Get<ComboBox>("Modifier").SelectedItem=="Alt" && (string)panel.Get<ComboBox>("Key").SelectedItem=="Q","Alt and Q selected");
                panel.Tab(false);
                var picker=panel.Get<ComboBox>("Modifier");
                Check(panel.Window.FindName("Change")==null && picker.IsEnabled && panel.Get<ComboBox>("Key").IsEnabled,"shortcut selection uses only two lists");
                Check(panel.Get<Button>("AiTab").Template.Triggers.Count==0 && panel.Get<Button>("BasicTab").Template==panel.Get<Button>("AiTab").Template,"tabs avoid the generic button focus outline");
                picker.SelectedIndex=2;
                panel.Get<ComboBox>("Key").SelectedItem="Пробел";
                picker.SelectedItem="Alt";
                panel.Get<ComboBox>("Key").SelectedItem="Q";
                panel.Get<CheckBox>("AutoStart").IsChecked=true;
                panel.Get<CheckBox>("AutoUpdate").IsChecked=false;
                panel.EditStyle(1);
                Settings applied=null;
                var prompt=panel.Get<TextBox>("StylePrompt");
                prompt.Text="Обращайся на Вы.";
                Check((string)panel.Get<ComboBox>("StyleKey").SelectedItem=="X","business style has its own key");
                panel.EditStyle(4);
                prompt.Text="Сделай два абзаца.";
                panel.Get<ComboBox>("StyleKey").SelectedItem="Z";
                panel.EditStyle(1);
                Check((string)panel.Get<ComboBox>("StyleKey").SelectedItem=="X","switch styles without losing shortcuts");
                Check(prompt.Text=="Обращайся на Вы." && panel.Modified(),"independent unsaved style instructions");
                panel.Get<Button>("RestorePrompt").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(prompt.Text==Settings.Templates[1],"restore only current style");
                panel.Apply=next=>{ applied=next; return "test"; };
                panel.Get<Button>("Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(applied!=null && applied.Mods==1 && applied.Key==81 && applied.AutoStart,"Alt+Q and startup apply together");
                Check(!applied.AutoUpdate && panel.Get<TextBlock>("Version").Text.Contains(Updates.Current),"version and disabled automatic checks");
                Check(applied.Style==1 && applied.Instruction().Contains("деловом"),"business style selected and applied");
                var persisted=js.Deserialize<Settings>(js.Serialize(applied));
                persisted.Style=4;
                Check(persisted.StyleKey(4)==256+'Z' && persisted.StyleKey(1)==256+'X',"style hotkeys survive save and reload");
                Check(persisted.Instruction().StartsWith("Сделай два абзаца.") && persisted.Prompt(1)==Settings.Templates[1],"edited style round trip");
                panel.Window.Hide();
                Check(panel.Get<PasswordBox>("Secret").Password.Length==0,"provider switch clears password");
                panel.Get<PasswordBox>("Secret").Password="test-local";
                panel.Get<TextBox>("Endpoint").Text="http://127.0.0.1:11434/v1";
                Check(panel.Get<PasswordBox>("Secret").Password.Length==0,"address change clears password");
                using(var icon=new Icon(typeof(App).Assembly.GetManifestResourceStream("record.ico"))) {
                    Check(icon.Width>0,"tray resource");
                }
                Task.Run((Action)Recognize).GetAwaiter().GetResult();
                app.Shutdown();
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }

        static async Task<bool> Ai() {
            var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            try {
                var cfg=new Settings{Smart=true,Endpoint="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/v1", Model="trial"};
                cfg.SetKey("test-local");
                cfg.Prompts[0]="STYLE_TEST_42";
                var task=cfg.Clean("привет");
                var connect=listener.AcceptTcpClientAsync();
                if(await Task.WhenAny(connect,Task.Delay(4000))!=connect) return false;
                using(var socket=await connect)
                using(var stream=socket.GetStream()) {
                    var bytes=new byte[8192];
                    int n=await stream.ReadAsync(bytes,0,bytes.Length);
                    var headers=Encoding.UTF8.GetString(bytes,0,n);
                    if(!headers.Contains("POST /v1/chat/completions ") || !headers.Contains("Bearer test-local"))return false;
                      while(!headers.Contains("STYLE_TEST_42") && headers.Length<8192){
                          if(headers.Contains("100-continue")) {
                              byte[] ack=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                              await stream.WriteAsync(ack,0,ack.Length);
                          }
                          n=await stream.ReadAsync(bytes,0,bytes.Length);
                          if(n==0)return false;
                          headers+=Encoding.UTF8.GetString(bytes,0,n);
                      }
                      if(!headers.Contains("STYLE_TEST_42"))return false;
                    var response=Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"content\":\"Привет!\"}}]}");
                    var head=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nConnection: close\r\nContent-Length: "+response.Length+"\r\n\r\n");
                    await stream.WriteAsync(head,0,head.Length);
                    await stream.WriteAsync(response,0,response.Length);
                    return await task=="Привет!";
                }
            } finally {listener.Stop();}
        }

        static void Render(Panel panel) {
            var image=new RenderTargetBitmap(1000,640,96,96,PixelFormats.Pbgra32);
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()) {
                for(int i=0;i<2;i++) {
                    if(i==1) {
                        panel.Tab(true);
                        var check=panel.Get<CheckBox>("Smart");
                        check.IsChecked=true;
                        check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                        panel.Get<PasswordBox>("Secret").Password="test-local";
                        panel.Get<ComboBox>("Provider").SelectedIndex=3;
                        panel.Get<Button>("ToStyles").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    var root=(FrameworkElement)panel.Window.Content;
                    panel.Window.UpdateLayout();
                    root.Measure(new System.Windows.Size(496,1000));
                    root.Arrange(new Rect(0,0,496,root.DesiredSize.Height));
                    root.UpdateLayout();
                    var size=root.RenderSize;
                    var bitmap=new RenderTargetBitmap(496,(int)Math.Ceiling(size.Height),96,96,PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    dc.DrawImage(bitmap,new Rect(i*504,0,496,size.Height));
                    Check(size.Height<635 && size.Height>400,"settings layout "+size);
                }
            }
            image.Render(visual);
            var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
            using(var f=File.Create(".build/panels.png"))png.Save(f);
        }

        static void Recognize() {
            var speech=new Speech(Path.GetFullPath(".build/runtime"));
            speech.Begin("ru");
            for(int n=0;n<10;n++)speech.Feed(new float[1024],1024);
            Check(speech.End()=="","silence");
            using(var voice=new SpeechSynthesizer())
            using(var sound=new MemoryStream()) {
                var ru=voice.GetInstalledVoices().FirstOrDefault(x=>x.Enabled && x.VoiceInfo.Culture.TwoLetterISOLanguageName=="ru");
                if(ru==null) {Console.WriteLine("SKIP: Russian SAPI voice not installed");return;}
                voice.SelectVoice(ru.VoiceInfo.Name);
                voice.SetOutputToAudioStream(sound,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                voice.Speak("Привет, ты сегодня будешь в офисе? Давай обсудим новый проект.");
                voice.SetOutputToNull();
                byte[] audio=sound.ToArray();
                if(Environment.GetEnvironmentVariable("KVOICE_TEST_VIDEO")=="1") {
                    var movie=new ScreenMovie{Encoder=ScreenMovie.FindEncoder(),Area=new Rectangle(0,0,320,180),
                        Destination=Path.GetFullPath(".build/test-voice-video-"+Guid.NewGuid().ToString("N")+".mp4")};
                    int frames=0;
                    // Only generated pixels and synthesized speech. No desktop or input device.
                    var recording=Task.Run(()=>movie.Run(g=>{
                        g.Clear(System.Drawing.Color.FromArgb(0,80,frames%256));
                        System.Threading.Interlocked.Increment(ref frames);
                    }));
                    try {
                        Check(System.Threading.SpinWait.SpinUntil(()=>movie.Ready || recording.IsCompleted,5000) &&
                            movie.Ready,"video encoding starts before dictation");
                        int first=frames;
                        var textDuringVideo=FeedSpeech(speech,audio);
                        Check(textDuringVideo.ToLowerInvariant().Contains("проект") && movie.Ready && !recording.IsCompleted,
                            "TinyASR returns Russian text while FFmpeg keeps recording");
                        Check(System.Threading.SpinWait.SpinUntil(()=>frames>first+3,2000),
                            "movie continues after dictation stops");
                    } finally {
                        movie.Stopping=true;
                        recording.GetAwaiter().GetResult();
                    }
                    Check(new FileInfo(movie.Destination).Length>100,"parallel session produces a saved MP4");
                    Console.WriteLine("Parallel video: "+movie.Destination);
                }
                string text=FeedSpeech(speech,audio);
                Console.WriteLine(text);
                Check(text.ToLowerInvariant().Contains("проект") && text.ToLowerInvariant().Contains("привет"),"Russian streaming recognition");
            }
        }
        static string FeedSpeech(Speech speech,byte[] audio) {
                speech.Begin("ru");
                for(int i=0;i<audio.Length;i+=2048) {
                    var frame=new float[Math.Min(audio.Length-i,2048)/2];
                    for(int j=0;j<frame.Length;j++)frame[j]=BitConverter.ToInt16(audio,i+2*j)/32768f;
                    speech.Feed(frame,frame.Length);
                }
                return speech.End();
        }
    }
}
