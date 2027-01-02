using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Korovai {
    internal static class LayoutRules {
        static readonly string en,ru;
        static LayoutRules() {
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("layout.txt"))) {
                en=reader.ReadLine();
                ru=reader.ReadLine();
                if(en.Length!=ru.Length)throw new InvalidDataException();
            }
        }
        internal static bool Listed(string list,string name,bool app=false) {
            foreach(var token in (list??"").Split(app?new[]{',',';','\r','\n'}:new[]{',',';',' ','\r','\n','\t'})) {
                string item=token.Trim();
                if(app && item.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))item=item.Substring(0,item.Length-4);
                if(string.Equals(item,name,StringComparison.OrdinalIgnoreCase))return true;
            }
            return false;
        }
        // A selection has a single source layout. Keep foreign letters and punctuation intact.
        internal static string Convert(string text,out bool russian) {
            int latin=0,cyrillic=0;
            foreach(char c in text.ToLowerInvariant()) {
                if(c>='a' && c<='z')latin++;
                if(c>='а' && c<='я' || c=='ё')cyrillic++;
            }
            russian=latin>cyrillic;
            if(latin==cyrillic)return null;
            string from=russian?en:ru,to=russian?ru:en;
            var result=text.ToCharArray();
            for(int i=0;i<result.Length;i++) {
                char c=text[i];
                int k=from.IndexOf(char.ToLowerInvariant(c));
                if(k<0)continue;
                if(!char.IsLetter(c) && (i+1==text.Length || char.IsWhiteSpace(text[i+1])) &&
                   (c=='.' || c==',' || c==';' || c=='/'))continue;
                result[i]=char.IsUpper(c)?char.ToUpperInvariant(to[k]):to[k];
            }
            return new string(result);
        }
        internal static Dictionary<string,string> Snippets(string source) {
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string line in (source??"").Split('\n')) {
                if(string.IsNullOrWhiteSpace(line))continue;
                int eq=line.IndexOf('=');
                if(eq<1)throw new ArgumentException("Укажите сокращение и замену через знак =");
                string key=line.Substring(0,eq).Trim(),value=line.Substring(eq+1).Trim();
                if(key.Length<2 || key.Length>32 || value.Length==0 || value.Length>240 ||
                    result.ContainsKey(key) || value.IndexOfAny(new[]{'\t','\r','\n'})>=0)
                    throw new ArgumentException("Проверьте длину и повторы сокращений.");
                foreach(char c in key)if(!char.IsLetterOrDigit(c) && c!='_' && c!=';')
                    throw new ArgumentException("В сокращении допустимы буквы, цифры, _ и ;");
                result.Add(key,value);
            }
            return result;
        }
        internal static string Case(string word) {
            string lower=word.ToLowerInvariant();
            if(word==word.ToUpperInvariant())return lower;
            if(word!=lower)return word.ToUpperInvariant();
            var letters=word.ToCharArray();
            for(int i=0;i<letters.Length;i++)if(char.IsLetter(letters[i])) {
                letters[i]=char.ToUpperInvariant(letters[i]);break;
            }
            return new string(letters);
        }
        internal static bool EndsInSpace(string text) {
            return !string.IsNullOrEmpty(text) && (text[text.Length-1]==' ' || text[text.Length-1]=='\u00a0');
        }
        static bool AfterRussianWord(string text,int start) {
            while(start>0 && (text[start-1]==' ' || text[start-1]=='\u00a0' || text[start-1]==','))start--;
            if(start==0)return false;
            char c=char.ToLowerInvariant(text[start-1]);
            return (c>='а' && c<='я') || c=='ё';
        }
        internal static string Plan(string text,bool selection,bool auto,string exceptions,out int length,out bool russian) {
            bool switchLanguage;
            return Plan(text,selection,auto,false,false,exceptions,null,null,out length,out russian,out switchLanguage);
        }
        internal static string Plan(string text,bool selection,bool auto,bool live,bool changeCase,string exceptions,
            Dictionary<string,string> snippets,LayoutLearning learned,out int length,out bool russian,out bool switchLanguage) {
            length=0;russian=false;switchLanguage=false;
            // A short space press can fall between timer ticks. A text change carries
            // the same word boundary, even when no separate space event reached us.
            bool boundaryFromChange=auto && live && EndsInSpace(text);
            if(boundaryFromChange)live=false;
            if(string.IsNullOrWhiteSpace(text) || text.Length>4096 || (auto && (selection || (!live && !EndsInSpace(text)))))return null;
            if(selection) {
                length=text.Length;switchLanguage=!changeCase;
                return changeCase?Case(text):Convert(text,out russian);
            }
            int end=text.Length;
            while(end>0 && (text[end-1]==' ' || text[end-1]=='\u00a0' || text[end-1]=='\t'))end--;
            int start=end;
            while(start>0 && !char.IsWhiteSpace(text[start-1]))start--;
            if(start==end || end-start>48 || start==0 && text.Length>=64)return null;
            string word=text.Substring(start,end-start);
            length=text.Length-start;
            if(changeCase)return Case(word)+text.Substring(end);
            string expansion;
            // Only an actual space key expands a shortcut, never the notification
            // that the expansion itself produced.
            if(auto && !live && snippets!=null && snippets.TryGetValue(word,out expansion))
                return boundaryFromChange || Listed(exceptions,word)?null:expansion+text.Substring(end);
            if(!live && ".,!?:;".IndexOf(text[end-1])>=0) {
                end--; word=text.Substring(start,end-start);
            }
            string next=Convert(word,out russian);
            if(next==null)return null;
            if(auto) {
                // Prefer actual punctuation. Only restore a final ю, б or ж
                // when the shorter spelling is not an eligible correction.
                int id;
                if(russian && !live && end<text.Length && ".,;".IndexOf(text[end])>=0 &&
                    (LayoutDictionary.Lookup(word,out id)&1)==0 && (LayoutDictionary.Lookup(next,out id)&(2|8))==0) {
                    string full=next+ru[en.IndexOf(text[end])];
                    if((LayoutDictionary.Lookup(full,out id)&2)!=0) {
                        next=full;word+=text[end++];
                    }
                }
                if(word.Length<2 || (live && word.Length>8))return null;
                for(int i=0;i<word.Length;i++)
                    if(!char.IsLetter(next[i]) || (i>0 && char.IsUpper(word[i])))return null;
                int flags=LayoutDictionary.Lookup(next,out id);
                bool allowed=LayoutDictionary.ShortLive(next) || (live ? (flags&4)!=0
                    : (flags&2)!=0 || ((flags&8)!=0 && AfterRussianWord(text,start)));
                if(!allowed ||
                    (LayoutDictionary.Lookup(word,out id)&1)!=0 || Listed(exceptions,word) || Listed(exceptions,next) ||
                    (learned!=null && learned.Suppress(next)))return null;
                if(live) {
                    foreach(string token in (exceptions??"").Split(',', ';',' ','\r','\n','\t'))
                        if(token.StartsWith(word,StringComparison.OrdinalIgnoreCase) || token.StartsWith(next,StringComparison.OrdinalIgnoreCase))return null;
                    if(snippets!=null)foreach(string key in snippets.Keys)
                        if(key.StartsWith(word,StringComparison.OrdinalIgnoreCase))return null;
                }
            }
            switchLanguage=true;
            return next+text.Substring(end);
        }
    }
}
