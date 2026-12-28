using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Korovai {
    internal sealed class Replacement {
        public string From="", To="";
    }

    internal sealed class Lexicon {
        readonly Dictionary<string,string> words=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly Regex matcher;
        static readonly Regex spaces=new Regex(@"\s+");
        internal Lexicon(IEnumerable<Replacement> rules) {
            foreach(var row in rules ?? new Replacement[0]) {
                string from=spaces.Replace((row.From??"").Trim()," "), to=(row.To??"").Trim();
                if(from=="" && to=="")continue;
                if(from=="" || to=="")throw new ArgumentException("Заполните оба поля в словаре.");
                if(words.ContainsKey(from))throw new ArgumentException("Повтор в словаре: «"+from+"».");
                words.Add(from,to);
            }
            if(words.Count==0)return;
            var terms=words.Keys.OrderByDescending(x=>x.Length).Select(x=>Regex.Escape(x).Replace(@"\ ",@"\s+"));
            matcher=new Regex(@"(?<!\w)(?:"+string.Join("|",terms)+@")(?!\w)",
                RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(250));
        }
        internal string Replace(string text) {
            if(matcher==null)return text;
            return matcher.Replace(text,m=>{
                string value;
                return words.TryGetValue(spaces.Replace(m.Value," "),out value)?value:m.Value;
            });
        }
    }

    // Keep results separate from settings. Never store the recording or API input.
    internal sealed class DictationHistory {
        const int Limit=5;
        readonly string path;
        readonly List<string> items=new List<string>();
        internal IEnumerable<string> Items {get{return items;}}
        internal DictationHistory(string folder) {
            path=Path.Combine(folder,"history.bin");
            if(!File.Exists(path))return;
            try {
                var data=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
                var saved=new JavaScriptSerializer().Deserialize<string[]>(Encoding.UTF8.GetString(data));
                items.AddRange(saved.Take(Limit));
                if(saved.Length>Limit)Write(items);
            } catch(Exception) { /* A damaged history must not prevent startup. */ }
        }
        internal void Add(string text) {
            if(string.IsNullOrWhiteSpace(text))return;
            var next=items.Take(Limit-1).ToList();
            next.Insert(0,text);
            Write(next);
            items.Clear();items.AddRange(next);
        }
        void Write(List<string> next) {
            var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(next));
            var encrypted=ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path+".new",encrypted);
            if(File.Exists(path))File.Replace(path+".new",path,null);
            else File.Move(path+".new",path);
        }
        internal void Clear() {
            File.Delete(path+".new");File.Delete(path);items.Clear();
        }
    }
}
