using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UkagakaBangumi
{
    // Only explicit button confirmations can reach Apply. Neither this service
    // nor the adapters write Codex trust, install software or launch a session.
    internal static class AgentSetupService
    {
        internal sealed class Result
        {
            internal bool Codex,Found,Configured,Registered,Running,Disabled,Reused,OtherStop,CanRestore,Changed;
            internal string App,Profile,File,BackupDir,Manager,Host,Command,Latest,Backup,Problem,Token;
            internal int Count,Matching;
        }

        static readonly Regex BackupKey=new Regex(@"\A\d{13}-[a-f0-9-]{36}\z",RegexOptions.CultureInvariant);
        sealed class SetupError:Exception {internal SetupError(string msg):base(msg){}}
        static string Text(Map doc,string k){object v;return doc.TryGetValue(k,out v)?v as string:null;}
        static bool Flag(Map doc,string k){object v;return doc.TryGetValue(k,out v)&&true.Equals(v);}
        static int Number(Map doc,string k){object v;return doc.TryGetValue(k,out v)&&v is int?(int)v:0;}

        // Reject network paths, links and junctions in a profile or executable
        // path. Never follow a link into another account's configuration.
        static string Local(string path)
        {
            if(String.IsNullOrEmpty(path)||!Regex.IsMatch(path,@"\A[a-zA-Z]:[\\/]")||
                path.IndexOfAny(new[]{'\r','\n','"','\0'})>=0)
                throw new SetupError("请使用 Windows 本机的绝对路径。");
            path=Path.GetFullPath(path).TrimEnd('\\');
            if(path.Length<4 || new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Network)
                throw new SetupError("请选择本机目录。");
            for(string p=path;!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
            {
                try {
                    if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                        throw new SetupError("接入路径含链接或目录联接，请使用普通目录。");
                }
                catch(FileNotFoundException){}
                catch(DirectoryNotFoundException){}
            }
            return path;
        }

        static string DshExecutable()
        {
            var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roots=new List<string>{Path.Combine(local,"Programs","DeepSeek Harness"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"DeepSeek Harness")};
            // Keep a custom installation discoverable even after its window is closed.
            foreach(var hive in new[]{Microsoft.Win32.Registry.CurrentUser,Microsoft.Win32.Registry.LocalMachine})
            {
                try {
                    using(var key=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\DeepSeek Harness.exe"))
                    {
                        string value=key==null?null:key.GetValue("") as string;
                        if(!String.IsNullOrEmpty(value))roots.Add(Path.GetDirectoryName(value.Trim('"')));
                    }
                } catch {}
            }
            foreach(var dir in roots)
            {
                if(String.IsNullOrEmpty(dir))continue;
                var file=Path.Combine(dir,"DeepSeek Harness.exe");
                if(File.Exists(file))return Local(file);
            }
            return null;
        }
        static bool InUse(string path)
        {
            bool found=false;
            foreach(var p in Process.GetProcessesByName("DeepSeek Harness"))
            using(p)
            {
                try{if(!p.HasExited && String.Equals(p.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))found=true;}
                catch{found=true;}
            }
            return found;
        }

        static string Hash(string file)
        {
            Local(file);
            if(!File.Exists(file))return "-";
            using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var h=SHA256.Create()){
                if(f.Length>8*1024*1024)throw new SetupError("配置文件过大，请先核实文件。");
                return Convert.ToBase64String(h.ComputeHash(f));
            }
        }
        static string Token(Result r)
        {
            string script=r.Codex ? Path.Combine(Path.GetDirectoryName(r.Manager),"relay.mjs") :
                Path.Combine(Path.GetDirectoryName(r.Manager),"ukadesk-events.mjs");
            return String.Join("|",r.File,r.App,r.Host,Hash(r.File),Hash(script),Hash(r.Manager),r.Latest,r.Command,
                r.Codex ? r.Matching.ToString() : Hash(Path.Combine(r.Profile,"ukadesk-agent-events","index.mjs")));
        }

        static string Quote(string arg)
        {
            if(String.IsNullOrEmpty(arg) || arg.EndsWith("\\") || arg.IndexOf('"')>=0)throw new SetupError("路径格式不受支持。");
            return "\""+arg+"\"";
        }
        static string ReadLimited(StreamReader reader)
        {
            char[] buf=new char[2048];var output=new StringBuilder();int n;
            while((n=reader.Read(buf,0,buf.Length))>0){
                if(output.Length+n>65536)throw new SetupError("接入工具返回的内容过长。");
                output.Append(buf,0,n);
            }
            return output.ToString().Trim();
        }
        static Map Invoke(Result r,string op,string restoreId=null)
        {
            if(op!="Status" && op!="Preview" && op!="Install" && op!="Uninstall" && op!="Rollback")
                throw new SetupError("操作类型无效。");
            if(op=="Rollback" && !BackupKey.IsMatch(restoreId??""))throw new SetupError("请检查备份编号。");
            var command=(r.Codex?"":"--expose-internals ")+Quote(r.Manager)+" "+op+" "+Quote(r.Profile);
            if(op=="Rollback")command+=" "+restoreId;
            var psi=new ProcessStartInfo(r.Host,command){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(r.Manager),
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,
                StandardErrorEncoding=Encoding.UTF8
            };
            var env=psi.EnvironmentVariables;
            env.Remove("NODE_OPTIONS");env.Remove("NODE_PATH");env.Remove("ELECTRON_RUN_AS_NODE");
            env["NODE_DISABLE_COMPILE_CACHE"]="1";
            if(!r.Codex){
                env["DSH_HOME"]=Path.GetDirectoryName(Path.GetDirectoryName(r.Profile));
                env["ELECTRON_RUN_AS_NODE"]="1";
                env["DSH_TELEMETRY_DISABLED"]="1";
            }
            using(var proc=Process.Start(psi)){
                var stdout=Task.Run(()=>ReadLimited(proc.StandardOutput));
                var stderr=Task.Run(()=>ReadLimited(proc.StandardError));
                if(!proc.WaitForExit(18000)){
                    try{proc.Kill();}catch{}
                    throw new SetupError("接入操作超时。请重新检测配置，再决定是否需要恢复备份。");
                }
                if(!Task.WaitAll(new Task[]{stdout,stderr},2000))throw new SetupError("读取结果超时，请重新检测。");
                if(proc.ExitCode!=0){
                    string line=stderr.Result;
                    if(line.StartsWith("UkaDesk: ") && line.Length<350 && line.IndexOfAny(new[]{'\r','\n'})<0)
                        throw new SetupError(line.Substring(9));
                    throw new SetupError("操作未完成。请检查便携包、配置格式及写入权限。");
                }
                var doc=new JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=8}.DeserializeObject(stdout.Result) as Map;
                if(doc==null)throw new SetupError("接入工具未返回有效状态。");
                return doc;
            }
        }

        static string Failure(Exception ex)
        {
            if(ex is SetupError)return ex.Message;
            if(ex is UnauthorizedAccessException)return "当前账户无权访问配置。请在个人可写目录解压并运行。";
            return "无法读取或保存配置，请确认文件未被占用、便携包完整，再重新检测。";
        }
        static void Fill(Result r,Map doc)
        {
            r.Count=Number(doc,"registered");r.Matching=Number(doc,"matching");
            r.Registered=r.Codex?r.Count>0:Flag(doc,"selected");
            r.Disabled=Flag(doc,"disabled");
            r.Configured=r.Codex?r.Count==6 && r.Matching==6:r.Registered && Flag(doc,"matchesSource") && !r.Disabled;
            r.Command=Text(doc,"command");
            r.OtherStop=Flag(doc,"otherStop");r.Reused=Flag(doc,"reused");
            r.Latest=Text(doc,"latest");
            if(!BackupKey.IsMatch(r.Latest??""))r.Latest=null;
            r.CanRestore=r.Latest!=null && Flag(doc,"canRollback");
            r.Changed=Flag(doc,"changed");r.Backup=Text(doc,"backupId");
        }

        internal static Result Inspect(string root,bool codex)
        {
            var r=new Result{Codex=codex};
            try{
                string dir=Environment.GetEnvironmentVariable(codex?"CODEX_HOME":"DSH_HOME");
                if(String.IsNullOrWhiteSpace(dir))
                    dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),codex?".codex":".dsh");
                dir=Local(dir);
                r.Profile=codex?dir:Local(Path.Combine(dir,"profiles","desktop"));
                r.File=Local(Path.Combine(r.Profile,codex?"hooks.json":"cordis.patch.yml"));
                r.BackupDir=Local(Path.Combine(r.Profile,codex?"ukadesk":"ukadesk-agent-events",codex?"adapter-backups":"backups"));
                r.App=codex?AgentHookCheck.FindExecutable():DshExecutable();
                r.Found=!String.IsNullOrEmpty(r.App);
                if(!r.Found)throw new SetupError(codex?"未检测到 Codex。请先启动桌面版或将 codex.exe 加入 PATH。":"未检测到 DeepSeek Harness 桌面版。请检查安装目录。");
                r.Manager=Local(Path.Combine(root,"adapters",codex?"codex":"dsh","profile.cjs"));
                r.Host=codex?Local(Path.Combine(root,"runtime","node.exe")):r.App;
                if(!File.Exists(r.Host) || !File.Exists(r.Manager))throw new SetupError("便携包缺少接入文件，请完整解压后重试。");
                if(!codex){
                    var ver=FileVersionInfo.GetVersionInfo(r.Host);
                    if(ver.ProductName!="DeepSeek Harness" || ver.FileVersion!="0.3.0-rc.3" ||
                        !File.Exists(Local(Path.Combine(Path.GetDirectoryName(r.Host),"resources","app.asar"))))
                        throw new SetupError("该版本尚未验证。当前仅支持 DeepSeek Harness Desktop 0.3.0-rc.3。");
                    if(!File.Exists(Local(Path.Combine(r.Profile,"package.json"))))
                        throw new SetupError("请先正常启动一次 DeepSeek Harness，完全退出后点「重新检测」。");
                }
                // No QA run can fall back to a real user's profile.
                string qa=Environment.GetEnvironmentVariable("QA_OUT");
                if(!String.IsNullOrEmpty(qa)){
                    string safe=Local(qa)+Path.DirectorySeparatorChar;
                    var storage=Environment.GetEnvironmentVariable("CODEX_PROJECT_TEMP");
                    if(String.IsNullOrWhiteSpace(storage) || !safe.StartsWith(
                       Path.Combine(Local(storage),"tmp","ukadesk-"),StringComparison.OrdinalIgnoreCase) ||
                       !r.Profile.StartsWith(safe,StringComparison.OrdinalIgnoreCase) ||
                       !Path.GetFullPath(root).StartsWith(safe,StringComparison.OrdinalIgnoreCase))
                        throw new SetupError("测试档案未隔离，已停止。");
                }
                if(!codex)r.Running=InUse(r.App) && String.IsNullOrEmpty(qa);
                Fill(r,Invoke(r,"Status"));
                r.Token=Token(r);
            }
            catch(Exception ex){r.Problem=Failure(ex);}
            return r;
        }

        internal static Result Apply(string root,Result approved,string action)
        {
            Result r=Inspect(root,approved.Codex);
            if(r.Problem!=null)return r;
            try{
                if(r.Running)throw new SetupError("请先完全退出 DeepSeek Harness（含托盘），再重新检测。");
                if(r.Token!=approved.Token || String.IsNullOrEmpty(r.Token))
                    throw new SetupError("确认期间配置已变化。请重新检测并核对。");
                if(action=="Install"){
                    if(r.Configured || r.Disabled)throw new SetupError("已有接入或插件被手动停用，未覆盖。");
                    var plan=Invoke(r,"Preview");
                    if((r.Codex && Text(plan,"command")!=r.Command) || r.Token!=Token(r))
                        throw new SetupError("安装计划已变化，请重新检测。");
                }
                else if(action=="Uninstall" && !r.Registered)throw new SetupError("未找到要移除的接入。");
                else if(action=="Rollback" && !r.CanRestore)throw new SetupError("备份后的配置有变化，已停止恢复。");
                else if(action!="Uninstall" && action!="Rollback")throw new SetupError("操作类型无效。");
                Fill(r,Invoke(r,action,r.Latest));
                r.Token=Token(r);
            }
            catch(Exception ex){r.Problem=Failure(ex);}
            return r;
        }
    }
}
