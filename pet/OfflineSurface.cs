using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace UkagakaBangumi
{
    // Only the locally pinned resource set can run. No HTML or JS is read from shell folders.
    internal static class OfflineFiles
    {
        internal const string Origin = "https://ukadesk.invalid/";
        public static string Hash(byte[] b)
        {
            using (var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();
        }
        internal static bool IsShiori(PetWindow.PackView view) {
            return view!=null && view.Owner!=null && view.Owner.id=="tiara" &&
                view.Rig!=null && view.model=="shiori" && view.portraitParameter=="ParamPortrait";
        }

        public static IDictionary<string,byte[]> Read(PetWindow.PackView view)
        {
            if(!IsShiori(view))throw new InvalidDataException("Unknown built-in renderer");
            var root=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","player"));
            if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("player directory");
            var output=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            foreach(var pair in ShioriManifest.Files){
                string name=pair.Key;
                if(Path.GetFileName(name)!=name)throw new InvalidDataException("player file");
                var file=new FileInfo(Path.Combine(root,name));
                if(!file.Exists||file.Length>4096000||(file.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("missing player resource");
                var bytes=File.ReadAllBytes(file.FullName);
                if(Hash(bytes)!=pair.Value)throw new InvalidDataException("mismatched player resource");
                output.Add(Origin+name,bytes);
            }
            return output;
        }
    }

    internal abstract class LocalSurface : IDisposable
    {
        const int W=144,H=192;
        byte[] mask;
        double[] boxes;
        long _maskRevision;
        public bool MaskReady { get { return mask!=null && boxes!=null; } }
        public void Reframe(bool half,double top,double bottom){
            // Ignore queued coordinates belonging to the previous framing.
            mask=null; boxes=null; ++_maskRevision;
            Command(String.Format(CultureInfo.InvariantCulture,
                "frame:{0}:{1:R}:{2:R}:{3}",half?"half":"full",top,bottom,_maskRevision));
        }
        public bool Ready {get;protected set;}
        public bool Failed {get;protected set;}
        public int Messages {get;private set;}
        public int Blocked {get;protected set;}
        public int LocalGets {get;protected set;}
        public string CurrentClip {get;protected set;}
        protected Action<string> status;
        PetWindow.PointerRelay relay;
        public void Follow(Panel parent, bool half, Func<bool> active)
        {
            if(relay!=null)relay.Dispose();
            relay=new PetWindow.PointerRelay(parent,this,half,active);
        }
        public void Configure(int rate,int follow)
        {
            if(!Ready)return;
            Command("options:"+rate+":"+follow);
            if(relay!=null)relay.Enable(follow!=0);
        }
        protected void StopFollow(){if(relay!=null){relay.Dispose();relay=null;}}
        public abstract void Command(string value);
        public abstract void Dispose();
        protected void ReadMask(string encoded)
        {
            var split=encoded.Split(':');
            if(split.Length!=(_maskRevision==0?3:4) || split[1].Length!=W*H/6)return;
            if(_maskRevision!=0 && split[3]!=_maskRevision.ToString(CultureInfo.InvariantCulture))return;
            var bits=Convert.FromBase64String(split[1]);
            var coords=split[2].Split(',').Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray();
            if(bits.Length!=W*H/8 || coords.Length!=16 || coords.Any(v=>double.IsNaN(v)||Math.Abs(v)>6))return;
            bool first=mask==null && _maskRevision!=0;
            mask=bits; boxes=coords; Messages++;
            if(first && Ready)status("framed");
        }
        // Ignore isolated particles. Read the compact mask only at a new sentence.
        public double Crown {
            get {
                if(mask==null)return 0;
                for(int y=0;y<H/3;y++){
                    int width=0;
                    for(int x=0;x<W;x++){
                        int i=y*W+x;
                        if((mask[i>>3]&(1<<(i&7)))!=0 && ++width>=3)return y/(double)H;
                    }
                }
                return 0;
            }
        }
        public double FaceTop {get{return boxes==null?.34:Math.Max(.18,Math.Min(.78,boxes[1]));}}
        public double FaceX {get{return boxes==null?.5:Math.Max(.15,Math.Min(.85,(boxes[0]+boxes[2])/2));}}
        public string Hit(double x,double y)
        {
            if(!Ready || mask==null || x<0 || x>=1 || y<0 || y>=1) return "none";
            int i=(int)(y*H)*W+(int)(x*W);
            if((mask[i>>3] & (1<<(i&7)))==0) return "none";
            for(int n=0;n<16;n+=4) if(x>=boxes[n] && y>=boxes[n+1] && x<=boxes[n+2] && y<=boxes[n+3])
                return n==0?"face":n==4?"head":n==8?"foot":"body";
            if(y<boxes[1])return "head";
            return y>=boxes[9]?"foot":"body";
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static LocalSurface Mount(Panel host,PetWindow.PackView skin,bool preview,Action<string> report)
        {
            return new WebStage(host,skin,preview,report);
        }
    }

    internal sealed partial class WebStage : LocalSurface
    {
        readonly Panel holder;
        readonly WebView2CompositionControl view;
        readonly Border layer;
        readonly PetWindow.PackView model;
        readonly string address;
        readonly DispatcherTimer guard;
        IDictionary<string,byte[]> files;
        CoreWebView2 core;
        bool closed;
        DateTime lastFrame=DateTime.UtcNow;
        bool suspended;
        static Task<CoreWebView2Environment> environment;
        const string Args="--disable-background-networking --disable-sync --no-pings --disable-component-update --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\"";
        public WebStage(Panel host,PetWindow.PackView skin,bool preview,Action<string> report)
        {
            holder=host;status=report;model=skin;
            var settings=new JavaScriptSerializer().Serialize(new {top=skin.top,bottom=skin.bottom,
                lip=skin.Owner.motions.lip,hitAreas=skin.Owner.motions.hitAreas,
                shiori=OfflineFiles.IsShiori(skin),
                smoothEntry=PetWindow.UsesSmoothEntry(skin.Owner.id),
                resetParameters=skin.Owner.motions.resetParameters,portraitParameter=skin.portraitParameter});
            string rawAddress=OfflineFiles.Origin+"index.html?key="+skin.Owner.id+"&view="+(skin.half?"half":"full")+
                "&mode="+(preview?"preview":"desktop")+"&rig="+Uri.EscapeDataString(settings);
            address=new Uri(rawAddress).AbsoluteUri;
            view=new WebView2CompositionControl {
                DefaultBackgroundColor=System.Drawing.Color.Transparent,
                IsHitTestVisible=false,Focusable=false,IsTabStop=false,AllowDrop=false,
                HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch
            };
            layer=new Border{Child=view,Opacity=0,IsHitTestVisible=false};
            Panel.SetZIndex(layer,3);
            guard=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            guard.Tick+=Check;
            view.Loaded+=Load;
            holder.Children.Add(layer);
        }
        void Check(object sender,EventArgs e)
        {
            if(closed || Failed || suspended || !view.IsVisible)return;
            if(_frames!=null && (DateTime.UtcNow-_lastPresent).TotalSeconds>2.5)UseStandard();
            if((DateTime.UtcNow-lastFrame).TotalSeconds> (Ready?8:18))Fail("timeout");
        }
        async void Load(object sender,RoutedEventArgs args)
        {
            view.Loaded-=Load;
            if(closed)return;
            lastFrame=DateTime.UtcNow; guard.Start();
            try
            {
                files=await Task.Run(()=>OfflineFiles.Read(model));
                if(closed || Failed)return;
                if(environment==null || environment.IsFaulted)
                {
                    var cache=Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
                    if(String.IsNullOrWhiteSpace(cache) || !Path.IsPathRooted(cache))
                        cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"UkaDesk","Renderer","WebView2");
                    Directory.CreateDirectory(cache);
                    var options=new CoreWebView2EnvironmentOptions(Args);
                    options.AllowSingleSignOnUsingOSPrimaryAccount=false;
                    options.AreBrowserExtensionsEnabled=false;
                    environment=CoreWebView2Environment.CreateAsync(null,cache,options);
                }
                var env=await environment;
                if(closed || Failed)return;
                var opts=env.CreateCoreWebView2ControllerOptions();
                opts.IsInPrivateModeEnabled=true;
                await view.EnsureCoreWebView2Async(env,opts);
                if(closed || Failed)return;
                view.AllowExternalDrop=false;
                core=view.CoreWebView2;
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.Settings.AreBrowserAcceleratorKeysEnabled=false;
                core.Settings.AreHostObjectsAllowed=false;
                core.Settings.IsWebMessageEnabled=true;
                core.Settings.IsGeneralAutofillEnabled=false;
                core.Settings.IsPasswordAutosaveEnabled=false;
                core.Settings.IsStatusBarEnabled=false;
                core.Settings.IsZoomControlEnabled=false;
                core.Settings.IsPinchZoomEnabled=false;
                core.Settings.AreDefaultScriptDialogsEnabled=false;
                core.IsMuted=true;
                core.NavigationStarting+=(s,e)=>{if(e.Uri!=address)e.Cancel=true;};
                core.FrameNavigationStarting+=(s,e)=>{e.Cancel=true;};
                core.NewWindowRequested+=(s,e)=>{e.Handled=true;};
                core.PermissionRequested+=(s,e)=>{e.State=CoreWebView2PermissionState.Deny;};
                // This viewer has no remote content or accounts. Decline challenges
                // instead of displaying native credential or certificate dialogs.
                core.BasicAuthenticationRequested+=(s,e)=>{e.Cancel=true;LogAuthDenied("http");};
                core.ClientCertificateRequested+=(s,e)=>{e.Handled=true;e.Cancel=true;LogAuthDenied("client-certificate");};
                core.DownloadStarting+=(s,e)=>{e.Cancel=true;};
                core.ProcessFailed+=(s,e)=>Fail("process");
                core.WebMessageReceived+=Message;
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=Request;
                core.NavigationCompleted+=(s,e)=>{if(!e.IsSuccess)Fail("navigation");};
                core.Navigate(address);
            }
            catch(Exception ex){Fail(ex.GetType().Name+" "+ex.Message);}
        }
        public int AuthenticationChallenges {get;private set;}
        void LogAuthDenied(string kind){
            AuthenticationChallenges++;
            PetWindow.Log("local viewer declined authentication: "+kind);
        }
        void Request(object sender,CoreWebView2WebResourceRequestedEventArgs e)
        {
            var key=e.Request.Uri;
            if(key==address)key=OfflineFiles.Origin+"index.html";
            byte[] data;
            if(closed || files==null || e.Request.Method!="GET" || !files.TryGetValue(key,out data))
            {
                if(!key.EndsWith("/favicon.ico",StringComparison.Ordinal))Blocked++;
                e.Response=((CoreWebView2)sender).Environment.CreateWebResourceResponse(null,403,"Forbidden","Cache-Control: no-store");
                return;
            }
            var ext=Path.GetExtension(key);
            var mime=ext==".html"?"text/html; charset=utf-8":(ext==".js"||ext==".mjs")?"text/javascript; charset=utf-8":ext==".css"?"text/css; charset=utf-8":ext==".png"?"image/png":
                ext==".json"?"application/json":"application/octet-stream";
            LocalGets++;
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(data,false),200,"OK",
                "Content-Type: "+mime+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer"+
                "\r\nPermissions-Policy: publickey-credentials-get=(), publickey-credentials-create=(), identity-credentials-get=(), camera=(), microphone=(), payment=()");
        }
        void Message(object sender,CoreWebView2WebMessageReceivedEventArgs args)
        {
            if(closed || Failed || args.Source!=address)return;
            try
            {
                string msg=args.TryGetWebMessageAsString();
                if(msg==null || msg.Length>6600)return;
                lastFrame=DateTime.UtcNow;
                if(msg.StartsWith("frame:")||msg.StartsWith("size:")){FrameMessage(msg);return;}
                if(msg=="disable"){UseStandard();return;}
                if(msg.StartsWith("mask:"))ReadMask(msg);
                else if(msg.StartsWith("ready:") && Messages>0)
                {
                    Reveal();
                }
                else if(msg=="shiori:active" || msg=="shiori:fallback")PetWindow.Log("local renderer "+msg);
                else if(msg.StartsWith("error:"))Fail(msg.Substring(6));
                else if(msg.StartsWith("played:")){CurrentClip=msg.Substring(7);status(msg);}
                else if(msg=="clip-error" || msg=="busy" || msg.StartsWith("fps:"))status(msg);
            }
            catch(Exception ex){Fail(ex.GetType().Name);}
        }
        // A WebGL frame may precede its WPF composition surface. Keep the poster until
        // a non-blank transparent frame has actually reached the WPF visual tree.
        async void Reveal()
        {
            try
            {
                for(int n=0;n<45 && !closed && !Failed;n++)
                {
                    await Task.Delay(70);
                    if(closed || Failed)return;
                    if(!view.IsVisible || view.ActualWidth<2 || view.ActualHeight<2)continue;
                    var image=new System.Windows.Media.Imaging.RenderTargetBitmap(48,64,
                         96.0*48/view.ActualWidth,96.0*64/view.ActualHeight,System.Windows.Media.PixelFormats.Pbgra32);
                    image.Render(view);
                    var b=new byte[48*64*4];image.CopyPixels(b,48*4,0);
                    int opaque=0;
                    for(int j=3;j<b.Length;j+=4)if(b[j]>64)opaque++;
                    if(opaque<60 || opaque>2950)continue;
                    Ready=true;
                    layer.Opacity=1;
                    status("ready"); StartFrames(); return;
                }
                Fail("compositor");
            }
            catch(Exception ex){Fail(ex.GetType().Name);}
        }
        public override void Command(string value)
        {
            if(!Ready || closed || core==null)return;
            if(value.StartsWith("play:",StringComparison.Ordinal) && !model.HasClip(value.Substring(5)))value="play:Idle:0";
            if(value.StartsWith("play:",StringComparison.Ordinal))CurrentClip=null;
            if(value=="pause"){suspended=true;CurrentClip=null;}
            if(value=="resume"){suspended=false;lastFrame=_lastPresent=DateTime.UtcNow;}
            try{core.PostWebMessageAsString(value);}catch{Fail("message");}
        }
        void Fail(string problem)
        {
            if(closed || Failed)return;
            Ready=false; Failed=true;
            guard.Stop();
            layer.Opacity=0;
            status("error:"+problem);
            view.Dispatcher.BeginInvoke(new Action(Dispose));
        }
        public override void Dispose()
        {
            if(closed)return;
            closed=true; Ready=false;StopFollow();FreeFrames();
            guard.Stop();guard.Tick-=Check;
            view.Loaded-=Load;
            try{
                if(core!=null){core.WebResourceRequested-=Request;core.WebMessageReceived-=Message;}
            }catch{}
            try{holder.Children.Remove(layer);layer.Child=null;view.Dispose();}catch{}
            files=null;core=null;status=null;
        }
    }
}
