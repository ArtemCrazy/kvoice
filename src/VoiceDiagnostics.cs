using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Korovai {
    // Opt in locally by creating an empty voice-status.local. No free-form
    // inputs, window titles, transcripts, device names or exception messages.
    internal enum VoiceStep {
        Start,Busy,ModelUnavailable,RecentImage,Image,ImagePaste,Stop,Esc,
        Audio,NoAudio,NoSpeech,Recognized,Editing,Typing,TextPaste,
        Sent,CopyOnly,WindowChanged,FieldChanged,ClipboardBusy,ClipboardChanged,
        ModifiersHeld,Blocked,TrayCopy,Preview,Failed,PasteTargetLost
    }
    internal sealed class VoiceDiagnostics {
        readonly string file;
        readonly List<List<string>> rows=new List<List<string>>();
        List<string> active;
        DateTime copied;
        internal Task Saved {get;private set;}
        internal VoiceDiagnostics(string folder) {
            Saved=Task.FromResult(false);
            var path=Path.Combine(folder,"voice-status.local");
            if(File.Exists(path))file=path;
        }
        internal void ImageCopied() {
            copied=DateTime.UtcNow;
            Mark(VoiceStep.Image);
        }
        internal void Begin(VoiceStep step=VoiceStep.Start) {
            if(file==null)return;
            var row=new List<string>{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),step.ToString()};
            if(DateTime.UtcNow-copied<TimeSpan.FromSeconds(30))row.Add(VoiceStep.RecentImage.ToString());
            rows.Insert(0,row);
            if(rows.Count>5)rows.RemoveAt(5);
            if(step==VoiceStep.Start)active=row;
            Save();
        }
        internal void Mark(VoiceStep step) {
            if(active==null || active.Contains(step.ToString()))return;
            active.Add(step.ToString());
            Save();
        }
        internal void End() {active=null;}
        void Save() {
            var lines=rows.Select(row=>string.Join(" ",row)).ToArray();
            Saved=Saved.ContinueWith(_=>{
                try {
                    // Removing the file disables further writes, even mid-session.
                    using(var stream=new FileStream(file,FileMode.Truncate,FileAccess.Write,FileShare.Read))
                    using(var writer=new StreamWriter(stream))
                        foreach(var line in lines)writer.WriteLine(line);
                } catch(IOException){} catch(UnauthorizedAccessException){}
            },TaskScheduler.Default);
        }
        internal static VoiceStep Delivery(string reason,bool paste) {
            if(reason==null)return VoiceStep.Sent;
            if(reason==Shortcut.ClipboardChanged)return VoiceStep.ClipboardChanged;
            if(reason==Shortcut.ClipboardBusy)return VoiceStep.ClipboardBusy;
            if(!paste)return VoiceStep.CopyOnly;
            if(reason==Shortcut.OtherWindow)return VoiceStep.WindowChanged;
            if(reason==Shortcut.OtherField)return VoiceStep.FieldChanged;
            if(reason==Shortcut.Held)return VoiceStep.ModifiersHeld;
            return VoiceStep.Blocked;
        }
    }
}
