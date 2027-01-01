using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace UkagakaBangumi
{
    internal sealed class AiOptions
    {
        // Independent pause latch; resuming never changes individual opt-ins.
        public bool AiPaused { get; set; }
        public bool Enabled { get; set; }
        public string Provider { get; set; }
        public string DeepSeekEffort { get; set; }
        public string OpenAiEffort { get; set; }
        // A saved model preference alone must never opt an existing profile in.
        public bool QuipEnabled { get; set; }
        public bool QuipStrict { get; set; }
        public string QuipCategories { get; set; }
        public bool MuteLocalIdle { get; set; }
        // 0 = no capture; 1 = local preview button only; 2 = explicitly authorized image requests.
        public int VisionMode { get; set; }
        public string VisionApps { get; set; }
        public bool VisionDisplay { get; set; }
        public bool VisionAnyApp { get; set; }
        public string VisionRecipient { get; set; }
        public int CropTop { get; set; }
        public int CropBottom { get; set; }
        public int CropLeft { get; set; }
        public int CropRight { get; set; }
        public int QuipIntervalSeconds { get; set; }
        public int QuipChance { get; set; }
        public int QuipStableSeconds { get; set; }
        public int QuipCooldownSeconds { get; set; }
        public int QuipDailyLimit { get; set; }
        public int QuipMinChars { get; set; }
        public int QuipMaxChars { get; set; }
        public int QuipMaxTokens { get; set; }
        public int QuipReadSeconds { get; set; }
        public bool QuipContinuity { get; set; }
        public bool QuipUserFocus { get; set; }
        public string QuipQuiet { get; set; }
        public string QuipRules { get; set; }
        public string QuipProvider { get; set; }
        public string QuipDeepSeekEffort { get; set; }
        public string QuipOpenAiEffort { get; set; }
        public string ChatHotkey { get; set; }
        public string SnapshotHotkey { get; set; }
        public int MaxOutputTokens { get; set; }
        public int DailyRequests { get; set; }
        public decimal DailyUsd { get; set; }

        public AiOptions()
        {
            Provider="deepseek";
            DeepSeekEffort="low";
            OpenAiEffort="medium";
            QuipProvider="openai";
            QuipIntervalSeconds=600;
            QuipChance=70;
            QuipStableSeconds=90;
            QuipCooldownSeconds=1200;
            QuipDailyLimit=20;
            QuipMinChars=15;
            QuipMaxChars=45;
            QuipMaxTokens=512;
            QuipReadSeconds=18;QuipContinuity=true;QuipUserFocus=true;
            QuipQuiet="";
            QuipRules="";
            QuipCategories=""; VisionApps=""; VisionRecipient=""; CropTop=15;
            QuipDeepSeekEffort="none";
            QuipOpenAiEffort="medium";
            ChatHotkey="";
            SnapshotHotkey="";
            MaxOutputTokens=2048;
            DailyRequests=50;
            DailyUsd=1m;
        }
    }

    // CostUsd includes all outstanding reservations used by the budget guard.
    // Forecasts only include costs calculated from returned token counts.
    internal class AiUsageRow
    {
        public int Requests { get; set; }
        public int EstimatedRequests { get; set; }
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }
        public long CachedTokens { get; set; }
        public decimal CostUsd { get; set; }
        public decimal ReservedUsd { get; set; }
        public decimal UnknownUsd { get; set; }
        internal int SettledRequests {get{return Requests-EstimatedRequests;}}
        internal decimal SettledUsd {get{return CostUsd-ReservedUsd-UnknownUsd;}}
        internal decimal Projected30Usd {get{return SettledUsd*30m;}}

        internal bool Valid()
        {
            return Requests>=0 && EstimatedRequests>=0 && EstimatedRequests<=Requests &&
                InputTokens>=0 && OutputTokens>=0 && CachedTokens>=0 && CachedTokens<=InputTokens &&
                ReservedUsd>=0 && UnknownUsd>=0 && SettledUsd>=0 &&
                (EstimatedRequests>0 || (ReservedUsd==0 && UnknownUsd==0)) &&
                (SettledRequests>0 || (InputTokens==0 && OutputTokens==0 && SettledUsd==0));
        }
        internal void Add(AiUsageRow row)
        {
            checked {
                Requests+=row.Requests;EstimatedRequests+=row.EstimatedRequests;
                InputTokens+=row.InputTokens;OutputTokens+=row.OutputTokens;CachedTokens+=row.CachedTokens;
                CostUsd+=row.CostUsd;ReservedUsd+=row.ReservedUsd;UnknownUsd+=row.UnknownUsd;
            }
        }
    }

    internal sealed class AiUsage : AiUsageRow
    {
        public string Day { get; set; }
        public AiUsageRow DeepSeek { get; set; }
        public AiUsageRow OpenAi { get; set; }
        public AiUsageRow Legacy { get; set; }
        // A subset of the provider rows. Never add it to the totals a second time.
        public AiUsageRow Quips { get; set; }
        public AiUsage(){Quips=new AiUsageRow();}

        internal AiUsageRow ForProvider(string provider){return provider=="deepseek"?DeepSeek:OpenAi;}

        // Keep the v0.95.0 totals at the top level and check them against all
        // buckets before accepting a budget. Rebuild them from the same rows
        // on save so a provider change cannot move or double-count a request.
        internal AiUsage Summed()
        {
            var sum=new AiUsage {Day=Day,DeepSeek=DeepSeek,OpenAi=OpenAi,Legacy=Legacy,Quips=Quips};
            sum.Add(DeepSeek);sum.Add(OpenAi);sum.Add(Legacy);
            return sum;
        }

        internal bool Restore()
        {
            if(DeepSeek==null && OpenAi==null && Legacy==null && ReservedUsd==0 && UnknownUsd==0)
            {
                // The old daily meter contains no provider or per-call amount.
                // Never assign its spend to whichever model is selected today.
                if(EstimatedRequests>0)
                {
                    if(EstimatedRequests==Requests)ReservedUsd=CostUsd;
                    else UnknownUsd=CostUsd;
                }
                DeepSeek=new AiUsageRow();OpenAi=new AiUsageRow();Legacy=new AiUsageRow();
                Legacy.Add(this);
            }
            if(DeepSeek==null || OpenAi==null || Legacy==null ||
               !DeepSeek.Valid() || !OpenAi.Valid() || !Legacy.Valid() ||
               DeepSeek.UnknownUsd!=0 || OpenAi.UnknownUsd!=0)return false;
            if(Quips==null || !Quips.Valid() || Quips.UnknownUsd!=0)return false;
            var available=new AiUsageRow();available.Add(DeepSeek);available.Add(OpenAi);
            if(Quips.SettledRequests>available.SettledRequests || Quips.EstimatedRequests>available.EstimatedRequests ||
               Quips.InputTokens>available.InputTokens || Quips.CachedTokens>available.CachedTokens ||
               Quips.InputTokens-Quips.CachedTokens>available.InputTokens-available.CachedTokens ||
               Quips.OutputTokens>available.OutputTokens || Quips.ReservedUsd>available.ReservedUsd ||
               Quips.SettledUsd>available.SettledUsd)return false;
            var sum=Summed();
            return Requests==sum.Requests && EstimatedRequests==sum.EstimatedRequests &&
                InputTokens==sum.InputTokens && OutputTokens==sum.OutputTokens && CachedTokens==sum.CachedTokens &&
                CostUsd==sum.CostUsd && ReservedUsd==sum.ReservedUsd && UnknownUsd==sum.UnknownUsd;
        }
    }

    internal sealed class AiReservation
    {
        internal readonly AiStorage Owner;
        internal readonly string Day, Provider;
        internal readonly decimal Amount;
        internal readonly bool IsQuip;
        internal bool Closed;
        internal AiReservation(AiStorage owner,string day,string provider,decimal amount,bool quip)
        {
            Owner=owner; Day=day; Provider=provider; Amount=amount; IsQuip=quip;
        }
    }

    // Per Windows user and installation. Nothing is saved inside the portable
    // folder, exported with a library, or made available through the web panel.
    internal sealed class AiStorage
    {
        const string Settings="options", Meter="usage";
        const string StorageError="无法安全访问本机 AI 设置，请检查当前账户的存储权限。";
        const string OpenError="无法解密本机 AI 数据。请使用原 Windows 账户，或清除后重新填写对应密钥。";
        const int Limit=65536;
        readonly string root, instance;
        readonly Func<DateTime> localNow;
        static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);
        static readonly object Gate=new object();
        sealed class Fault : InvalidOperationException { public Fault(string message):base(message){} }

        internal AiStorage(string appRoot):this(appRoot,()=>DateTime.Now){}
        internal AiStorage(string appRoot,Func<DateTime> clock)
        {
            try
            {
                string app=LocalPath(appRoot);
                string qa=Environment.GetEnvironmentVariable("QA_OUT");
                string folder;
                if(qa!=null)
                {
                    // Tests never fall back to a real user's vault.
                    folder=Path.Combine(LocalPath(qa),"isolated-ai");
                }
                else
                {
                    string local=LocalPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                    folder=Path.Combine(local,"UkaDesk","AI");
                    // A user may have unpacked the portable edition directly
                    // under LocalAppData\\UkaDesk. Keep credentials outside it.
                    if(folder.Equals(app,StringComparison.OrdinalIgnoreCase) ||
                       folder.StartsWith(app+"\\",StringComparison.OrdinalIgnoreCase))
                        folder=Path.Combine(local,"UkaDesk.AI");
                }
                using(var sha=SHA256.Create())
                    instance=BitConverter.ToString(sha.ComputeHash(Utf.GetBytes(app.ToLowerInvariant()))).Replace("-","").ToLowerInvariant();
                root=Path.Combine(folder,instance);
                if(root.StartsWith(app+"\\",StringComparison.OrdinalIgnoreCase) ||
                   root.Equals(app,StringComparison.OrdinalIgnoreCase))throw new Fault(StorageError);
                localNow=clock;
            }
            catch(Exception){throw new Fault(StorageError);}
        }

        static string LocalPath(string value)
        {
            if(String.IsNullOrWhiteSpace(value) || value.Length<3 || value[1]!=':' ||
                (value[2]!='\\' && value[2]!='/'))throw new Fault(StorageError);
            string full=Path.GetFullPath(value);
            if(new DriveInfo(Path.GetPathRoot(full)).DriveType==DriveType.Network)throw new Fault(StorageError);
            return full.TrimEnd('\\');
        }

        static bool Exists(string path,bool directory)
        {
            try
            {
                var attr=File.GetAttributes(path);
                if((attr&FileAttributes.ReparsePoint)!=0 || ((attr&FileAttributes.Directory)!=0)!=directory)
                    throw new Fault(StorageError);
                return true;
            }
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
        }

        T Locked<T>(Func<T> action,bool create=true)
        {
            lock(Gate)
            {
                try
                {
                    for(string p=root;!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))Exists(p,true);
                    if(!create && !Exists(root,true))return action();
                    Directory.CreateDirectory(root);
                    string handle=Path.Combine(root,"write.lock");
                    Exists(handle,false);
                    for(int i=0;;i++)
                    {
                        FileStream file;
                        try { file=new FileStream(handle,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
                        catch(IOException)
                        {
                            if(i>=20)throw new Fault("AI 设置正在使用，请稍后重试。");
                            Thread.Sleep(15);
                            continue;
                        }
                        using(file)return action();
                    }
                }
                catch(Fault){throw;}
                catch(CryptographicException){throw new Fault(OpenError);}
                catch(Exception){throw new Fault(StorageError);}
            }
        }

        static void ValidateProvider(string provider)
        {
            if(provider!="openai" && provider!="deepseek")throw new Fault("请选择支持的模型服务。");
        }
        static string Key(string provider){ValidateProvider(provider);return "key-"+provider;}
        string FileName(string purpose){return Path.Combine(root,purpose+".bin");}
        byte[] Entropy(string purpose){return Utf.GetBytes("UkaDesk/AI/v1/"+instance+"/"+purpose);}

        string Read(string purpose)
        {
            string path=FileName(purpose);
            if(!Exists(path,false))return null;
            byte[] encrypted;
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var input=new BinaryReader(f))
            {
                if(f.Length<=0 || f.Length>Limit)throw new Fault(StorageError);
                encrypted=input.ReadBytes((int)f.Length);
            }
            var clear=ProtectedData.Unprotect(encrypted,Entropy(purpose),DataProtectionScope.CurrentUser);
            try {return Utf.GetString(clear);}
            finally {Array.Clear(clear,0,clear.Length);}
        }

        void Write(string purpose,string content)
        {
            string final=FileName(purpose);
            string temporary=Path.Combine(root,Guid.NewGuid().ToString("N")+".tmp");
            byte[] clear=Utf.GetBytes(content), encrypted;
            try { encrypted=ProtectedData.Protect(clear,Entropy(purpose),DataProtectionScope.CurrentUser); }
            finally {Array.Clear(clear,0,clear.Length);}
            if(encrypted.Length>Limit)throw new Fault(StorageError);
            bool created=false;
            try
            {
                using(var f=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    f.Write(encrypted,0,encrypted.Length);
                    f.Flush(true);
                }
                if(Exists(final,false))File.Replace(temporary,final,null);
                else File.Move(temporary,final);
                created=false;
            }
            finally {if(created)File.Delete(temporary);}
        }

        internal static void ValidateKey(string key)
        {
            if(String.IsNullOrEmpty(key)||key.Length>4096)throw new Fault("密钥长度无效。");
            foreach(char c in key)
                if(c<33 || c>126)throw new Fault("密钥不能含空格、换行或非 ASCII 字符。");
        }
        internal bool HasKey(string provider)
        {
            return Locked(()=>Exists(FileName(Key(provider)),false),false);
        }
        internal string GetKey(string provider)
        {
            return Locked(()=>{
                var key=Read(Key(provider));
                if(key!=null)ValidateKey(key);
                return key;
            },false);
        }
        internal void SetKey(string provider,string key)
        {
            string purpose=Key(provider);
            if(String.IsNullOrWhiteSpace(key))return;
            ValidateKey(key);
            Locked(()=>{Write(purpose,key);return true;});
        }
        internal void ClearKey(string provider)
        {
            Locked(()=>{
                string file=FileName(Key(provider));
                if(Exists(file,false))File.Delete(file);
                return true;
            },false);
        }

        static void ValidateModels(string provider,string deepSeek,string openAi)
        {
            ValidateProvider(provider);
            if(Array.IndexOf(new[]{"none","low","high","max"},deepSeek)<0 ||
               Array.IndexOf(new[]{"low","medium","high","xhigh","max"},openAi)<0)
                throw new Fault("当前模型不支持该思考强度。");
        }
        internal static void ValidateQuip(AiOptions o)
        {
            if(o.QuipIntervalSeconds<30 || o.QuipIntervalSeconds>86400)
                throw new Fault("吐槽间隔应在 30～86400 秒之间。");
            if(o.QuipChance<0 || o.QuipChance>100)
                throw new Fault("触发概率应在 0～100 之间。");
            if(o.QuipStableSeconds<5 || o.QuipStableSeconds>3600)
                throw new Fault("前台停留应在 5～3600 秒之间。");
            if(o.QuipCooldownSeconds<0 || o.QuipCooldownSeconds>86400)
                throw new Fault("重复冷却应在 0～86400 秒之间。");
            if(o.QuipDailyLimit<0 || o.QuipDailyLimit>1000)
                throw new Fault("每日吐槽上限应在 0～1000 次之间。");
            if(o.QuipMinChars<4 || o.QuipMaxChars>120 || o.QuipMinChars>o.QuipMaxChars)
                throw new Fault("吐槽字数应在 4～120 之间，最短不能超过最长。");
            if(o.QuipReadSeconds<5 || o.QuipReadSeconds>120)
                throw new Fault("吐槽阅读时长应在 5～120 秒之间。");
            if(o.QuipMaxTokens<128 || o.QuipMaxTokens>4096)
                throw new Fault("吐槽输出上限应在 128～4096 Token 之间。");
            if(o.QuipQuiet==null || !AiActivity.ValidQuiet(o.QuipQuiet))
                throw new Fault("请按 23:00-08:00 填写安静时段，无需限制时留空。");
            if(o.QuipCategories==null || !AiActivity.ValidCategories(o.QuipCategories))
                throw new Fault("类别映射格式不对，请每行填写程序名=类别，例如 code=编程开发。");
            if(o.VisionMode<0 || o.VisionMode>2 || o.VisionApps==null || !AiWindowCapture.ValidList(o.VisionApps))
                throw new Fault("请检查截图范围和允许的应用。每行一个程序名，不含路径，不支持通配符。");
            if(o.VisionMode==2 && o.VisionRecipient!=o.QuipProvider)
                throw new Fault("传图服务商已改变，请重新确认。");
            if(o.VisionMode==2 && !o.VisionAnyApp && String.IsNullOrWhiteSpace(o.VisionApps))
                throw new Fault("传图前，请先指定允许的应用。");
            if(o.CropTop<0 || o.CropBottom<0 || o.CropLeft<0 || o.CropRight<0 ||
               (long)o.CropTop+o.CropBottom>80 || (long)o.CropLeft+o.CropRight>80)
                throw new Fault("裁剪值须为非负整数，左右或上下合计各不得超过 80%。");
            if(o.QuipRules==null || !AiActivity.ValidRules(o.QuipRules))
                throw new Fault("请检查应用规则。每行一个进程名和秒数，例如 code=300，0 表示禁用。");
        }
        static bool ValidShortcut(string key)
        {
            return key!=null && (key.Length==0 || (key.Length==1 && key[0]>='A' && key[0]<='Z'));
        }
        static void Validate(AiOptions options)
        {
            if(options==null)throw new Fault("无法读取 AI 设置。");
            ValidateModels(options.Provider,options.DeepSeekEffort,options.OpenAiEffort);
            ValidateModels(options.QuipProvider,options.QuipDeepSeekEffort,options.QuipOpenAiEffort);
            ValidateQuip(options);
            if(!ValidShortcut(options.ChatHotkey) || !ValidShortcut(options.SnapshotHotkey))
                throw new Fault("快捷键请使用一个大写英文字母，留空关闭。");
            if(options.SnapshotHotkey!="" && options.SnapshotHotkey==options.ChatHotkey)
                throw new Fault("截图吐槽与聊天的快捷键不能相同。");
            if(options.DailyRequests<0 || options.DailyRequests>10000 || options.DailyUsd<0 || options.DailyUsd>10000)
                throw new Fault("每日上限应在 0～10000 之间。");
            if(options.MaxOutputTokens<256 || options.MaxOutputTokens>8192)
                throw new Fault("每次最大输出应在 256～8192 个 token 之间。");
        }
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=4};}
        AiOptions Options()
        {
            var data=Read(Settings);
            var options=data==null?new AiOptions():Json().Deserialize<AiOptions>(data);
            Validate(options);
            return options;
        }
        internal AiOptions Load(){return Locked(Options,false);}
        internal void Save(AiOptions options)
        {
            Locked(()=>{
                Validate(options);
                // A settings window may have been opened before the tray
                // command. A stale draft must never undo a pause or resume.
                options.AiPaused=Options().AiPaused;
                Write(Settings,Json().Serialize(options));
                return true;
            });
        }

        internal void SetPaused(bool paused)
        {
            Locked(()=>{
                var options=Options();
                if(options.AiPaused==paused)return true;
                options.AiPaused=paused;
                Write(Settings,Json().Serialize(options));
                return true;
            });
        }

        // USD per 1M tokens. Peak DeepSeek rates, OpenAI Standard tier with
        // its long-context threshold. Prompt tokens already include cache hits.
        internal static decimal Estimate(string provider,int inputTokens,int outputTokens,int cachedTokens)
        {
            ValidateProvider(provider);
            if(inputTokens<0 || outputTokens<0 || cachedTokens<0 || cachedTokens>inputTokens)
                throw new Fault("模型返回的用量无效。");
            bool flash=provider=="deepseek",longContext=inputTokens>272000;
            decimal input=flash?0.30m:longContext?16m:8m;
            decimal cached=flash?0.006m:longContext?0.80m:0.40m;
            decimal output=flash?1.20m:longContext?60m:40m;
            return ((inputTokens-cachedTokens)*input+cachedTokens*cached+outputTokens*output)/1000000m;
        }

        AiUsage MeterForToday()
        {
            var today=localNow().ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            string raw=Read(Meter);
            if(raw!=null)
            {
                var m=Json().Deserialize<AiUsage>(raw);
                if(m==null || String.IsNullOrEmpty(m.Day) || !m.Restore())throw new Fault(StorageError);
                if(m.Day==today)return m;
            }
            return new AiUsage{Day=today,DeepSeek=new AiUsageRow(),OpenAi=new AiUsageRow(),Legacy=new AiUsageRow()};
        }

        internal AiUsage Today(){return Locked(MeterForToday,false);}
        enum RequestKind { Chat, Quip, Snapshot }
        internal AiReservation Reserve(string provider,int inputUpperBound,int outputUpperBound)
        {
            return Reserve(provider,inputUpperBound,outputUpperBound,RequestKind.Chat);
        }
        internal AiReservation ReserveQuip(string provider,int inputUpperBound,int outputUpperBound)
        {
            return Reserve(provider,inputUpperBound,outputUpperBound,RequestKind.Quip);
        }
        internal AiReservation ReserveSnapshot(string provider,int inputUpperBound,int outputUpperBound)
        {
            return Reserve(provider,inputUpperBound,outputUpperBound,RequestKind.Snapshot);
        }
        AiReservation Reserve(string provider,int inputUpperBound,int outputUpperBound,RequestKind kind)
        {
            return Locked(()=>{
                ValidateProvider(provider);
                var options=Options();
                if(options.AiPaused)throw new Fault("AI 已暂停，请先恢复 AI。");
                bool quip=kind!=RequestKind.Chat;
                if(kind==RequestKind.Snapshot)
                {
                    // The caller separately checks the actual target against
                    // the app list and protection rules before taking a frame.
                    if(options.VisionMode!=2 || options.VisionRecipient!=provider)
                        throw new Fault("请先在 AI 设置中授权向当前吐槽模型发送截图。");
                }
                else if(quip ? !options.QuipEnabled : !options.Enabled)
                    throw new Fault(quip?"请先开启主动吐槽并保存。":"请先开启 AI 聊天并保存。");
                if((quip?options.QuipProvider:options.Provider)!=provider)throw new Fault("模型已切换，请重新发送。");
                if(inputUpperBound<0 || outputUpperBound<1 || outputUpperBound>(quip?options.QuipMaxTokens:options.MaxOutputTokens))
                    throw new Fault("请求与当前输出上限不符，请重新发送。");
                var m=MeterForToday();
                if(quip && m.Quips.Requests>=options.QuipDailyLimit)throw new Fault("已达本机今日吐槽次数上限。");
                if(m.Requests>=options.DailyRequests)throw new Fault("已达本机今日 AI 请求次数上限。");
                var cost=Estimate(provider,inputUpperBound,outputUpperBound,0);
                if(m.CostUsd+cost>options.DailyUsd)throw new Fault("预计会超过本机今日 AI 预算。可降低输出上限或调整预算。");
                // Commit before dispatch. If the process exits without receiving
                // usage, retain the reservation instead of assuming a free call.
                var pending=new AiUsageRow{Requests=1,EstimatedRequests=1,CostUsd=cost,ReservedUsd=cost};
                m.ForProvider(provider).Add(pending);
                if(quip)m.Quips.Add(pending);
                Write(Meter,Json().Serialize(m.Summed()));
                return new AiReservation(this,m.Day,provider,cost,quip);
            });
        }

        internal void Finish(AiReservation reservation,int inputTokens,int outputTokens,int cachedTokens)
        {
            Settle(reservation,false,inputTokens,outputTokens,cachedTokens);
        }
        // Only release calls the transport has definitely not sent.
        internal void Release(AiReservation reservation){Settle(reservation,true,0,0,0);}
        void Settle(AiReservation r,bool release,int input,int output,int cached)
        {
            Locked(()=>{
                if(r==null || r.Owner!=this)throw new Fault("请求记录与当前实例不符。");
                if(r.Closed)return false;
                var m=MeterForToday();
                if(r.Day!=m.Day || input<0 || output<0 || cached<0 || cached>input)
                {
                    r.Closed=true;return false;
                }
                var delta=new AiUsageRow{EstimatedRequests=-1,ReservedUsd=-r.Amount,CostUsd=-r.Amount};
                if(release)delta.Requests=-1;
                else
                {
                    delta.InputTokens=input;delta.OutputTokens=output;delta.CachedTokens=cached;
                    delta.CostUsd+=Estimate(r.Provider,input,output,cached);
                }
                var row=m.ForProvider(r.Provider);
                row.Add(delta);
                if(r.IsQuip)m.Quips.Add(delta);
                if(!row.Valid() || !m.Quips.Valid())throw new Fault("请求记录需要重新核对。");
                Write(Meter,Json().Serialize(m.Summed()));
                r.Closed=true;return true;
            });
        }
    }
}
