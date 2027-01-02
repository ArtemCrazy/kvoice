using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace Korovai {
    // Sorted UTF-8 rows, each ending in one flag digit and LF. Keep just the byte array.
    internal static class LayoutDictionary {
        // Supplemental rows: on space, only after a Russian word, and safe early matches.
        // Keep learned IDs independent of row order and of compressed lexicon offsets.
        static readonly string[][] shortWords=LoadShortWords();
        static string[][] LoadShortWords() {
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("layout-short.txt")))
                return new[]{reader.ReadLine().Split(' '),reader.ReadLine().Split(' '),reader.ReadLine().Split(' ')};
        }
        internal static bool ShortLive(string word) {
            return word.Length<=3 && Array.IndexOf(shortWords[2],word.ToLowerInvariant())>=0;
        }
        static readonly byte[] data=Load();
        static byte[] Load() {
            using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("layout.lex.gz"))
            using(var input=new GZipStream(resource,CompressionMode.Decompress))
            using(var buffer=new MemoryStream()) {
                input.CopyTo(buffer);return buffer.ToArray();
            }
        }
        internal static int Lookup(string word,out int id) {
            string lower=word.ToLowerInvariant();
            if(lower.Length==2) {
                for(int row=0;row<2;row++)if(Array.IndexOf(shortWords[row],lower)>=0) {
                    id=lower=="ты"?int.MaxValue:0x40000000 | (lower[0]<<16) | lower[1];
                    return row==0?3:9;
                }
            }
            var key=Encoding.UTF8.GetBytes(lower);
            int lo=0,hi=data.Length;
            while(lo<hi) {
                int row=lo+(hi-lo)/2;
                while(row>lo && data[row-1]!=10)row--;
                int end=Array.IndexOf(data,(byte)10,row);
                int count=end-row-1;
                int cmp=0;
                for(int i=0;i<Math.Min(key.Length,count) && cmp==0;i++)cmp=key[i]-data[row+i];
                if(cmp==0)cmp=key.Length-count;
                if(cmp==0){id=row;return data[end-1]-48;}
                if(cmp>0)lo=end+1;else hi=row;
            }
            id=-1;return 0;
        }
        internal static int Id(string word) {int id;Lookup(word,out id);return id;}
        internal static string LastWord(string text) {
            string value=text.TrimEnd(' ','\u00a0','.',',','!','?',':',';','\r','\n','\t');
            return value.Substring(1+value.LastIndexOfAny(new[]{' ','\u00a0','\t','\r','\n'}));
        }
        internal static bool Matches(int id,string word) {
            if(id<0)return false;
            if(Id(word)==id)return true;
            for(int n=4;n<word.Length && n<=8;n++)if(Id(word.Substring(0,n))==id)return true;
            return false;
        }
    }

    // Only dictionary offsets reach disk. No user text, editor IDs or event history.
    internal sealed class LayoutLearning {
        static readonly string file=Path.Combine(Settings.Home,"layout-skip-v1.txt");
        readonly HashSet<int> skipped=new HashSet<int>();
        internal LayoutLearning() {
            try {
                if(File.Exists(file))foreach(string line in File.ReadLines(file)) {
                    int id;
                    if(int.TryParse(line,out id) && id>=0)skipped.Add(id);
                    if(skipped.Count>=4096)break;
                }
            } catch(IOException){} catch(UnauthorizedAccessException){}
        }
        internal bool Suppress(string word) {
            lock(skipped) {
                if(skipped.Count==0)return false;
                if(skipped.Contains(LayoutDictionary.Id(word)))return true;
                for(int i=4;i<word.Length && i<=8;i++)
                    if(skipped.Contains(LayoutDictionary.Id(word.Substring(0,i))))return true;
                return false;
            }
        }
        internal void Remember(int id) {
            lock(skipped) {
                if(id<0 || skipped.Count>=4096 || !skipped.Add(id))return;
                try {
                    Directory.CreateDirectory(Settings.Home);
                    File.AppendAllText(file,id+Environment.NewLine);
                } catch(IOException){} catch(UnauthorizedAccessException){}
            }
        }
        internal void Reset() {
            lock(skipped) {if(File.Exists(file))File.Delete(file);skipped.Clear();}
        }
    }
}
