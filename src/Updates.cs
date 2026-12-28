using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Korovai {
    internal sealed class Updates {
        const string Root="https://github.com/ArtemCrazy/kvoice/releases/";
        const int SignatureSize=384;
        internal static readonly string Current=Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        public string version {get;set;}
        public string windows {get;set;}
        public string notes {get;set;}

        static bool Allowed(Uri url) {
            return url.IsAbsoluteUri && url.Scheme=="https" && url.IsDefaultPort && url.UserInfo=="" &&
                (url.Host=="github.com" || url.Host=="release-assets.githubusercontent.com" || url.Host=="objects.githubusercontent.com");
        }
        static async Task<byte[]> Fetch(string path,int limit,int seconds) {
            var url=new Uri(Root+path);
            using(var client=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false})) {
                client.Timeout=TimeSpan.FromSeconds(seconds);
                // GitHub can return an HTML error page larger than the signed metadata.
                client.MaxResponseContentBufferSize=Math.Max(limit,1024*1024);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("KVoice");
                for(int hop=0;hop<5 && Allowed(url);hop++) {
                    using(var response=await client.GetAsync(url).ConfigureAwait(false)) {
                        if(response.StatusCode==HttpStatusCode.NotFound && path.StartsWith("latest/")) return null;
                        if((int)response.StatusCode>=300 && (int)response.StatusCode<400 && response.Headers.Location!=null) {
                            url=new Uri(url,response.Headers.Location);continue;
                        }
                        if(response.StatusCode!=HttpStatusCode.OK)throw new IOException();
                        return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    }
                }
                throw new IOException();
            }
        }
        internal static Updates Parse(byte[] raw,RSA key) {
            if(raw==null || raw.Length<=SignatureSize || raw.Length>8192)throw new InvalidDataException();
            var sig=new byte[SignatureSize];
            Buffer.BlockCopy(raw,0,sig,0,sig.Length);
            if(!key.VerifyData(raw,SignatureSize,raw.Length-SignatureSize,sig,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                throw new InvalidDataException();
            var data=new JavaScriptSerializer().Deserialize<Updates>(Encoding.UTF8.GetString(raw,SignatureSize,raw.Length-SignatureSize));
            Version next;
            if(data==null || !Version.TryParse(data.version,out next) || next.Build<0 || next.ToString(3)!=data.version ||
                !Regex.IsMatch(data.windows??"",@"\A[A-F0-9]{64}\z") || string.IsNullOrEmpty(data.notes) || data.notes.Length>500)
                throw new InvalidDataException();
            return next>new Version(Current) ? data : null;
        }
        internal static Updates Verify(byte[] raw) {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("update.cer"))
            using(var reader=new BinaryReader(stream))
            using(var cert=new X509Certificate2(reader.ReadBytes((int)stream.Length)))
            using(var key=cert.GetRSAPublicKey())return Parse(raw,key);
        }
        internal static async Task<Updates> Check() {
            var raw=await Fetch("latest/download/kvoice.update",8192,18).ConfigureAwait(false);
            return raw==null ? null : Verify(raw);
        }
        internal async Task<byte[]> Download() {
            var bytes=await Fetch("download/v"+version+"/KorovaiDictation.exe",100*1024*1024,180).ConfigureAwait(false);
            VerifyPackage(bytes);
            return bytes;
        }
        internal void VerifyPackage(byte[] bytes) {
            using(var hash=SHA256.Create())
                if(BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","")!=windows)throw new InvalidDataException();
        }
        internal static void Swap(string exe,string staged,string backup,Action launch) {
            File.Move(exe,backup);
            try {
                File.Move(staged,exe);
                try {launch();}
                catch {File.Move(exe,staged);throw;}
            } catch {File.Move(backup,exe);throw;}
        }
        static string Executable {get{return Assembly.GetExecutingAssembly().Location;}}
        internal void Install(byte[] bytes) {
            VerifyPackage(bytes);
            string exe=Executable,id=Guid.NewGuid().ToString("N");
            string staged=exe+"."+id+".new";
            try {
                using(var file=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    file.Write(bytes,0,bytes.Length);
                    file.Flush(true);
                }
                using(var locked=File.Open(staged,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)) {
                    VerifyPackage(File.ReadAllBytes(staged));
                    if(AssemblyName.GetAssemblyName(staged).Version.ToString(3)!=version)throw new InvalidDataException();
                    Swap(exe,staged,exe+"."+id+".previous",()=>{
                        var start=new ProcessStartInfo(exe,"--updated "+Process.GetCurrentProcess().Id+" "+id) {
                            UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)
                        };
                        using(var child=Process.Start(start))if(child==null)throw new IOException();
                    });
                }
            } finally {if(File.Exists(staged))File.Delete(staged);}
        }
        internal static void AfterRestart(string[] args) {
            int pid; Guid id;
            if(args.Length!=3 || args[0]!="--updated" || !int.TryParse(args[1],out pid) ||
                !Guid.TryParseExact(args[2],"N",out id))return;
            try {
                using(var previous=Process.GetProcessById(pid))if(!previous.WaitForExit(15000))return;
            } catch(ArgumentException){} catch{return;}
            try {File.Delete(Executable+"."+id.ToString("N")+".previous");}catch{}
        }
    }
}
