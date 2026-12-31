using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        // The launcher, panel and CLI use the same local parser. The bridge takes
        // no commands from the pack and receives only a data snapshot over stdout.
        internal sealed class ArtFile {
            public string path {get;set;} public string alias {get;set;} public string sha256 {get;set;}
        }
        internal sealed class PackModel {
            public string manifest {get;set;}
            public ArtFile[] files {get;set;}
            public string[] clips {get;set;}
        }
        internal sealed class AutoFraming {
            public string full {get;set;} public string half {get;set;} public double threshold {get;set;}
        }
        internal sealed class PackView {
            public string portraitParameter {get;set;}
            public AutoFraming automatic {get;set;}
            public string key {get;set;} public string shell {get;set;} public string label {get;set;}
            public string art {get;set;} public string model {get;set;}
            public bool half {get;set;}
            public double top {get;set;} public double bottom {get;set;}
            internal PackInfo Owner;
            internal PackModel Rig;
            internal string ArtDirectory;
            internal bool HasClip(string clip){return clip=="Idle:0" || (Rig!=null && Array.IndexOf(Rig.clips,clip)>=0);}
            internal string Label {get{
                return Owner.name+" · "+label;
            }}
        }
        public sealed class ActionRule {
            public string label {get;set;} public string clip {get;set;}
            public string face {get;set;} public int? form {get;set;}
        }
        internal sealed class LipMap {
            public string open {get;set;} public string form {get;set;} public string[] hide {get;set;}
        }
        internal sealed class PoseBinding {
            public string standard {get;set;} public string mini {get;set;} public int expression {get;set;}
        }
        internal sealed class ActionMap {
            public string[] resetParameters {get;set;}
            public bool spokenHits {get;set;}
            public Dictionary<string,PoseBinding> portraitCues {get;set;}
            public Dictionary<string,ActionRule> emotions {get;set;}
            public Dictionary<string,string> clips {get;set;}
            public Dictionary<string,string[]> gestures {get;set;}
            public LipMap lip {get;set;}
            public string[] hitAreas {get;set;}
        }
        internal sealed class PackTheme {
            internal PackTheme Duplicate(){return (PackTheme)MemberwiseClone();}
            public string preset {get;set;} public string badge {get;set;} public string trim {get;set;}
            public bool night {get;set;} public bool styled {get;set;}
            public string top {get;set;} public string bottom {get;set;}
            public string ink {get;set;} public string accent {get;set;}
            public string outline {get;set;} public string primary {get;set;}
            public string buttonText {get;set;} public string secondary {get;set;}
            public string edge {get;set;} public string hover {get;set;} public string active {get;set;}
            public string rim {get;set;} public string shadow {get;set;}
            public string primaryHover {get;set;} public string close {get;set;}
        }
        internal sealed class PackInfo {
            public string id {get;set;} public string name {get;set;} public string primary {get;set;}
            public Dictionary<string,int> poolCounts {get;set;}
            public string version {get;set;} public string revision {get;set;}
            public RoleBook book {get;set;} public PackTheme bubble {get;set;}
            public ActionMap motions {get;set;}
            public PackView[] skins {get;set;} public Dictionary<string,PackModel> models {get;set;}
            internal string DirectoryPath;
        }
        internal sealed class PackList {
            public int schema {get;set;}
            public Dictionary<string,PackTheme> themes {get;set;}
            public PackInfo[] items {get;set;} public string[] issues {get;set;} public string[] reserved {get;set;}
            internal readonly Dictionary<string,PackInfo> People=new Dictionary<string,PackInfo>(StringComparer.Ordinal);
            internal readonly Dictionary<string,PackView> Views=new Dictionary<string,PackView>(StringComparer.Ordinal);
            internal PackView[] Players=new PackView[0];
            internal string[] LiveNames=new string[0];
            internal string[] Names=new string[0];
            public PackList(){
                items=new PackInfo[0];issues=reserved=new string[0];
            }
            internal void Index(string root){
                if(schema!=1 || items==null || items.Length>80)throw new InvalidDataException("角色包目录版本不兼容。");
                var live=new List<PackView>();var names=new List<string>();
                foreach(var p in items){
                    if(!ValidRoleId(p.id) || p.book==null || p.book.id!=p.id || p.skins==null || p.skins.Length==0)
                        throw new InvalidDataException("角色包标识不一致。");
                    p.DirectoryPath=Path.Combine(root,"characters",p.id);
                    p.book.actions=p.motions.emotions;
                    People.Add(p.id,p);
                    foreach(var v in p.skins){
                        v.Owner=p;
                        v.ArtDirectory=String.IsNullOrEmpty(v.art)?Path.Combine(root,"shell",v.shell):LocalFile(p.DirectoryPath,v.art);
                        if(p.id==OriginalId && !String.IsNullOrEmpty(v.model)){
                            v.Rig=p.models[v.model];live.Add(v);
                        }
                        Views.Add(v.shell,v);names.Add(v.shell);
                    }
                }
                Players=live.ToArray();LiveNames=Players.Select(v=>v.shell).ToArray();Names=names.ToArray();
            }
        }
        internal static bool ValidRoleId(string id){
            return id!=null && Regex.IsMatch(id,@"\A[a-z][a-z0-9_]{0,31}\z") &&
                !Regex.IsMatch(id,@"\A(?:con|prn|aux|nul|com[1-9]|lpt[1-9]|pet|constructor|prototype)\z");
        }
        // Resolve from a fixed directory. Check each segment again when the
        // renderer actually consumes a file, including junctions added later.
        internal static string LocalFile(string root,string relative){
            if(String.IsNullOrEmpty(relative) || Path.IsPathRooted(relative) || relative.IndexOfAny(new[]{':','\\','\0'})>=0)
                throw new InvalidDataException("非本机相对路径。");
            string target=Path.GetFullPath(root);
            if((File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("不载入目录链接。");
            foreach(string c in relative.Split('/')){
                if(c.Length==0 || c[0]=='.' || c.EndsWith(".") || c.EndsWith(" "))throw new InvalidDataException("路径格式无效。");
                target=Path.Combine(target,c);
                if((File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("不载入文件链接。");
            }
            return target;
        }
        static PackList Packs=new PackList();
        static PackInfo Registered(string id){
            PackInfo info;return !String.IsNullOrEmpty(id)&&Packs.People.TryGetValue(id,out info)?info:null;
        }
        static PackView RegisteredView(string name){
            PackView view;return !String.IsNullOrEmpty(name)&&Packs.Views.TryGetValue(name,out view)?view:null;
        }
        static string RoleId(string name){
            var skin=RegisteredView(name);return skin==null?OriginalId:skin.Owner.id;
        }
        static string RoleName(string id){
            var owner=Registered(id);return owner!=null?owner.name:String.IsNullOrWhiteSpace(id)||id==OriginalId?"栞":id+"（未安装）";
        }
        static PackTheme ThemeFor(string id){
            var p=Registered(id);return p==null?null:p.bubble;
        }
        PackTheme CharacterColors {get{return ThemeFor(_who);}}
        static string[] PlayerSkins {get{return Packs.LiveNames;}}
        static int PlayerIndex(string key){return Array.IndexOf(Packs.LiveNames,key);}
        static PackList ScanPacks(string root,object creation=null){
            var serializer=new JavaScriptSerializer{MaxJsonLength=32*1024*1024,RecursionLimit=64};
            string program=Path.Combine(root,"runtime","node.exe"),script=Path.Combine(root,"tools","character-packs.mjs");
            if(!File.Exists(program)||!File.Exists(script))throw new FileNotFoundException("本机角色包读取工具缺失。");
            var utf=new UTF8Encoding(false);
            using(var process=new Process()){
                process.StartInfo=new ProcessStartInfo(program,"\""+script+"\" "+(creation==null?"catalog":"create")){
                    WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
                    RedirectStandardError=true,RedirectStandardInput=true,StandardOutputEncoding=utf,StandardErrorEncoding=utf
                };
                process.Start();
                var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
                if(creation!=null){
                    byte[] payload=utf.GetBytes(serializer.Serialize(creation));
                    process.StandardInput.BaseStream.Write(payload,0,payload.Length);
                }
                process.StandardInput.Close();
                if(!process.WaitForExit(15000)){
                    try{process.Kill();}catch{}
                    throw new TimeoutException("扫描超时。请检查最近加入的角色包。");
                }
                Task.WaitAll(stdout,stderr);
                if(process.ExitCode!=0){
                    string why=stderr.Result.Trim();
                    throw new InvalidDataException(why.Length>0&&why.Length<300?why:"未能读取角色包。");
                }
                var result=serializer.Deserialize<PackList>(stdout.Result);
                if(result==null)throw new InvalidDataException("角色目录为空。");
                result.Index(root);return result;
            }
        }
        void DiscoverPacks(){
            try{Packs=ScanPacks(_root);}
            catch(Exception ex){
                Packs=new PackList{issues=new[]{"读取角色包失败，请检查本机安装后重新扫描。"}};
                Log("local pack loader fallback "+ex.GetType().Name+(_selfTest?" "+ex.Message:""));
            }
            Log("character catalog count="+Packs.items.Length+" views="+Packs.Names.Length+" issues="+Packs.issues.Length);
        }
    }
}
