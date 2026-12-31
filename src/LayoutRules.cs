using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Korovai {
    internal static class LayoutRules {
        static readonly string en,ru;
        static readonly HashSet<string> known;
        static LayoutRules() {
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("layout.txt"))) {
                en=reader.ReadLine();
                ru=reader.ReadLine();
                if(en.Length!=ru.Length)throw new InvalidDataException();
                known=new HashSet<string>(reader.ReadToEnd().Split((char[])null,StringSplitOptions.RemoveEmptyEntries));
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
        // Only look at the token immediately before the caret. Never guess a partial prefix.
        internal static string Plan(string text,bool selection,bool auto,string exceptions,out int length,out bool russian) {
            length=0;russian=false;
            if(string.IsNullOrWhiteSpace(text) || text.Length>4096 || (auto && (selection || !text.EndsWith(" "))))return null;
            if(selection) {length=text.Length;return Convert(text,out russian);}
            int end=text.Length;
            while(end>0 && (text[end-1]==' ' || text[end-1]=='\t'))end--;
            int start=end;
            while(start>0 && !char.IsWhiteSpace(text[start-1]))start--;
            if(start==end || end-start>48 || start==0 && text.Length>=64)return null;
            string word=text.Substring(start,end-start);
            string next=Convert(word,out russian);
            if(next==null)return null;
            if(auto) {
                if(word.Length<3 || known.Contains(word.ToLowerInvariant()) || !known.Contains(next.ToLowerInvariant()) ||
                    Listed(exceptions,word) || Listed(exceptions,next))return null;
                for(int i=0;i<word.Length;i++)
                    if(!char.IsLetter(word[i]) || (i>0 && char.IsUpper(word[i])))return null;
            }
            length=text.Length-start;
            return next+text.Substring(end);
        }
    }
}
