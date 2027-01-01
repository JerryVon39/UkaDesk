using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UkagakaBangumi
{
    // A fresh, short-lived stdio client. No thread, rollout, auth, approval or
    // configuration-write RPCs. Never forward process output or exception text.
    internal static class AgentHookCheck
    {
        const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
        const string Missing = "未找到本机 Codex，请安装桌面端或将 codex.exe 加入 PATH。";
        const string Unavailable = "无法核对 Codex 钩子。请确认客户端支持 /hooks，再重试。";
        const string TimedOut = "Codex 诊断超时，请稍后重试。";
        const string ConfigError = "Codex 报告钩子配置异常，请在 /hooks 核对。";
        const int Limit = 2 * 1024 * 1024;
        static readonly object Gate = new object();
        static Task<string> pending;

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int GetPackagesByPackageFamily(string family, ref uint count,
            [Out] IntPtr[] names, ref uint chars, IntPtr buffer);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int GetPackagePathByFullName(string name, ref uint chars, StringBuilder path);

        static bool Local(string path)
        {
            return !String.IsNullOrWhiteSpace(path) && Regex.IsMatch(path,@"\A[a-zA-Z]:[\\/]");
        }

        static string DesktopExecutable()
        {
            uint count=0, size=0;
            if (GetPackagesByPackageFamily(Family,ref count,null,ref size,IntPtr.Zero)!=122 ||
                count<1 || count>64 || size<1 || size>65536) return null;
            var names=new IntPtr[count];
            IntPtr buffer=Marshal.AllocHGlobal((int)size*2);
            try {
                if (GetPackagesByPackageFamily(Family,ref count,names,ref size,buffer)!=0) return null;
                string best=null;
                Version bestVersion=new Version();
                foreach (var ptr in names) {
                    if (ptr==IntPtr.Zero) continue;
                    string name=Marshal.PtrToStringUni(ptr);
                    string[] parts=name.Split('_');
                    Version version;
                    if (parts.Length<3 || !Version.TryParse(parts[1],out version) || version<bestVersion) continue;
                    uint length=0;
                    if (GetPackagePathByFullName(name,ref length,null)!=122 || length<2 || length>32768) continue;
                    var root=new StringBuilder((int)length);
                    if (GetPackagePathByFullName(name,ref length,root)!=0 || !Local(root.ToString())) continue;
                    var file=Path.Combine(root.ToString(),@"app\resources\codex.exe");
                    if (File.Exists(file)) { best=file;bestVersion=version; }
                }
                return best;
            } finally { Marshal.FreeHGlobal(buffer); }
        }

        public static string FindExecutable()
        {
            try {
                var desktop=DesktopExecutable();
                if (desktop!=null) return desktop;
            } catch { /* Some Windows sandbox profiles cannot enumerate packages. */ }
            string first=null;
            foreach(string item in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')) {
                try {
                    string dir=Environment.ExpandEnvironmentVariables(item.Trim().Trim('"'));
                    if (!Local(dir)) continue;
                    var file=Path.GetFullPath(Path.Combine(dir,"codex.exe"));
                    if (!File.Exists(file)) continue;
                    if (file.IndexOf(@"\WindowsApps\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)>=0 &&
                        file.EndsWith(@"__2p2nqsd0c76g0\app\resources\codex.exe",StringComparison.OrdinalIgnoreCase))return file;
                    if (first==null) first=file;
                } catch { }
            }
            return first;
        }

        public static Task<string> DiagnoseAsync()
        {
            lock(Gate) {
                if (pending==null || pending.IsCompleted)
                    pending=Task.Run(async delegate {
                        try { return await ProbeAsync(FindExecutable(),10000).ConfigureAwait(false); }
                        catch { return Unavailable; }
                    });
                return pending;
            }
        }

        static async Task<string> ProbeAsync(string executable,int timeout)
        {
            if (!Local(executable) || !File.Exists(executable)) return Missing;
            var start=new ProcessStartInfo(executable,"app-server --listen stdio://") {
                WorkingDirectory=Environment.SystemDirectory, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            var env=start.EnvironmentVariables;
            env["CODEX_OFFLINE"]="1";
            env["HTTP_PROXY"]=env["HTTPS_PROXY"]=env["ALL_PROXY"]="http://127.0.0.1:1";
            env["NO_PROXY"]="127.0.0.1,localhost";
            using(var process=new Process { StartInfo=start }) {
                try {
                    if (!process.Start()) return Unavailable;
                    var output=new BufferedStream(process.StandardOutput.BaseStream,8192);
                    var input=process.StandardInput.BaseStream;
                    var errors=process.StandardError.BaseStream;
                    var drain=Task.Run(delegate { try { errors.CopyTo(Stream.Null,4096); } catch { } });
                    var query=Task.Run(delegate {
                        try {return Query(input,output,start.WorkingDirectory);}
                        catch {return Unavailable;}
                    });
                    if (await Task.WhenAny(query,Task.Delay(timeout)).ConfigureAwait(false)!=query) return TimedOut;
                    return await query.ConfigureAwait(false);
                } catch { return Unavailable; }
                finally {
                    try { process.StandardInput.Close(); } catch { }
                    try {
                        // Only this private child is ever stopped.
                        if (!process.WaitForExit(650)) { process.Kill();process.WaitForExit(400); }
                    } catch { }
                }
            }
        }

        static Map Reply(Stream stream,JavaScriptSerializer json,int id,ref int budget)
        {
            using(var bytes=new MemoryStream()) {
                while (--budget>=0) {
                    int b=stream.ReadByte();
                    if (b<0) break;
                    if (b!=10) { bytes.WriteByte((byte)b);continue; }
                    if (bytes.Length==0) continue;
                    var message=json.DeserializeObject(Encoding.UTF8.GetString(bytes.GetBuffer(),0,(int)bytes.Length)) as Map;
                    bytes.SetLength(0);
                    object n,value;
                    if (message==null || !message.TryGetValue("id",out n) || !(n is int) || (int)n!=id ||
                        message.ContainsKey("method")) continue;
                    return message.TryGetValue("result",out value) ? value as Map : null;
                }
            }
            return null;
        }

        static string Query(Stream input, Stream output,string cwd)
        {
            var json=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=48};
            int budget=Limit;
            Action<object> write=message=>{
                var bytes=Encoding.UTF8.GetBytes(json.Serialize(message)+"\n");
                input.Write(bytes,0,bytes.Length);
                input.Flush();
            };
            write(new {id=1,method="initialize",@params=new {
                clientInfo=new { name="ukadesk_status", title="UkaDesk", version="0.93.2" },
                capabilities=new {experimentalApi=true} }});
            var init=Reply(output,json,1,ref budget);
            string home=Field(init,"codexHome");
            if (!Local(home))return Unavailable;
            write(new {method="initialized"});
            write(new {id=2,method="hooks/list",@params=new {cwds=new[]{cwd}}});
            var list=Reply(output,json,2,ref budget);
            var data=Items(list,"data");
            if (data==null || data.Count!=1)return Unavailable;
            var entry=data[0] as Map;
            var hooks=Items(entry,"hooks");
            var errors=Items(entry,"errors");
            if (hooks==null || errors==null)return Unavailable;
            if (errors.Count>0)return ConfigError;
            return Summarize(home,hooks);
        }

        static string Field(Map value,string name)
        {
            object result;
            return value!=null && value.TryGetValue(name,out result) ? result as string : null;
        }
        static IList Items(Map value,string name)
        {
            object result;
            return value!=null && value.TryGetValue(name,out result) ? result as IList : null;
        }

        static readonly string[] Names={"userPromptSubmit","preToolUse","postToolUse","stop","permissionRequest","interrupt"};
        static bool TargetsExist(string command,string folder)
        {
            // Only parse the two UkaDesk command formats. Never evaluate shell text.
            var ps=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            string prefix=ps+" -NoLogo -NoProfile -NonInteractive -Command \"& ";
            bool wrapped=command.StartsWith(prefix,StringComparison.OrdinalIgnoreCase);
            if (wrapped && !File.Exists(ps))return false;
            var match=wrapped ?
                Regex.Match(command.Substring(prefix.Length),@"\A'([a-z]:\\[\p{L}\p{M}\p{N} _.()\\-]+\\node\.exe)' '([^']+)'""\z",RegexOptions.IgnoreCase) :
                Regex.Match(command,@"\A([a-z]:\\[\p{L}\p{M}\p{N}_.\\-]+\\node\.exe) ""([^""]+)""\z",RegexOptions.IgnoreCase);
            if (!match.Success)return false;
            var node=match.Groups[1].Value;
            var relay=match.Groups[2].Value;
            return relay.StartsWith(folder,StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(relay.Substring(folder.Length),@"\Acodex-[a-f0-9]{64}\.mjs\z",RegexOptions.IgnoreCase) &&
                File.Exists(node) && File.Exists(relay);
        }

        static string Summarize(string home,IList hooks)
        {
            string path=Path.Combine(home,"hooks.json"),folder=Path.Combine(home,"ukadesk")+@"\";
            var found=new HashSet<string>(StringComparer.Ordinal);
            int disabled=0,untrusted=0,invalid=0;
            foreach (var item in hooks) {
                var hook=item as Map;
                string name=Field(hook,"eventName"),command=Field(hook,"command");
                if (!String.Equals(path,Field(hook,"sourcePath"),StringComparison.OrdinalIgnoreCase) ||
                    Array.IndexOf(Names,name)<0 || String.IsNullOrEmpty(command) ||
                    command.IndexOf(folder+"codex-",StringComparison.OrdinalIgnoreCase)<0)continue;
                if (!found.Add(name))return "UkaDesk 钩子重复登记，请在 /hooks 核对后再试。";
                object enabled;
                if (!hook.TryGetValue("enabled",out enabled) || !true.Equals(enabled))disabled++;
                if (Field(hook,"trustStatus")!="trusted")untrusted++;
                string matcher=Field(hook,"matcher");
                bool tool=name=="preToolUse" || name=="postToolUse";
                if ((tool ? matcher!="^request_user_input$" : !String.IsNullOrEmpty(matcher)) ||
                    !TargetsExist(command,folder))invalid++;
            }
            if (found.Count==0)return "未登记 UkaDesk 钩子，请先安装 Codex 适配器。";
            if (invalid>0)
                return "已登记 "+found.Count+"/6 项，"+invalid+" 项命令或匹配器异常。请重新安装 Codex 适配器。";
            if (found.Count!=Names.Length)
                return "已登记 "+found.Count+"/6 项，请重新安装 Codex 适配器补齐缺项。";
            var faults=new List<string>();
            if (untrusted>0)faults.Add(untrusted+" 项待信任");
            if (disabled>0)faults.Add(disabled+" 项已停用");
            if (faults.Count>0)return "已登记 6/6 项，"+String.Join("，",faults)+"。请在 Codex 的 /hooks 中核对。";
            return "6/6 项钩子已启用且受信任。请在新会话中验证提醒。";
        }
    }
}
