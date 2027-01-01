using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UkagakaBangumi
{
    // Two separate opt-in sources. A failed window capture must never
    // switch to the display source, which can include other visible content.
    internal sealed class AiWindowCapture : IDisposable
    {
        internal readonly byte[] Jpeg;
        internal readonly int Width,Height;
        readonly Target target;
        readonly DeliveryGuard delivery;
        int disposed;
        static int busy;
        const int Limit=768,Deadline=2200;

        [StructLayout(LayoutKind.Sequential)] struct Rect { internal int X,Y,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct GuiInfo
        {
            internal int Size,Flags;
            internal IntPtr Active,Focus,Capture,Menu,Move,Caret;
            internal Rect Box;
        }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo
        {
            internal int Size;
            internal Rect Bounds,WorkArea;
            internal uint Flags;
        }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr wnd,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr wnd,out uint pid);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr wnd,out uint affinity);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr wnd,StringBuilder name,int count);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowLong(IntPtr wnd,int index);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr wnd,uint relation);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr wnd,out Rect rect);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr wnd,IntPtr dc,uint flags);

        AiWindowCapture(Target window,byte[] jpeg,int width,int height)
        {
            target=window;Jpeg=jpeg;Width=width;Height=height;
            delivery=new DeliveryGuard(window.Exe,window.Pid);
        }
        public void Dispose()
        {
            if(Interlocked.Exchange(ref disposed,1)==0)Array.Clear(Jpeg,0,Jpeg.Length);
        }
        internal bool Current(){return Volatile.Read(ref disposed)==0 && target.Current();}
        // After dispatch only. This gate cannot authorize capture or upload.
        // It survives pixel disposal. New windows and resizes in the original
        // process are allowed as long as the foreground window remains safe.
        internal sealed class DeliveryGuard
        {
            readonly string name;
            readonly uint owner;
            internal string Reason {get;private set;}
            internal DeliveryGuard(string exe,uint pid){name=exe;owner=pid;}
            internal bool Check(string exe,uint pid,string reason,bool safe)
            {
                if(Reason!=null)return false;
                Reason=AiActivity.IdentityBlock(name,owner,exe,pid,reason);
                if(Reason==null && owner==0)Reason=AiActivity.Unavailable;
                if(Reason==null && !safe)Reason="前台窗口受保护或处于对话框中";
                return Reason==null;
            }
        }
        internal bool DeliveryCurrent(out string reason)
        {
            reason=delivery.Reason;
            if(reason!=null)return false;
            uint pid=0;
            string exe=null,block=AiActivity.Unavailable;
            bool safe=false;
            try{
                IntPtr hwnd=GetForegroundWindow();
                exe=AiActivity.Foreground(out pid,out block);
                if(exe!=null && pid==target.Pid && exe==target.Exe){
                    uint before,after;
                    uint tid=GetWindowThreadProcessId(hwnd,out before);
                    safe=tid!=0 && before==pid && SafeWindow(hwnd,tid,true);
                    if(hwnd!=GetForegroundWindow() || GetWindowThreadProcessId(hwnd,out after)!=tid || after!=pid){
                        exe=null;block=AiActivity.Moving;
                    }
                }
            }catch{exe=null;block=AiActivity.Unavailable;}
            bool ok=delivery.Check(exe,pid,block,safe);
            reason=delivery.Reason;
            return ok;
        }

        internal IntPtr WindowHandle {get{return target.Handle;}}
        internal uint OwnerPid {get{return target.Pid;}}
        internal IntPtr DisplayHandle {get{return target.Monitor;}}
        internal Rectangle SourceRegion {get{return target.Bounds;}}

        static HashSet<string> Parse(string text)
        {
            if(text==null || text.Length>8192 || text.IndexOf('\0')>=0)return null;
            var result=new HashSet<string>(StringComparer.Ordinal);
            foreach(string item in text.Split('\n')){
                if(String.IsNullOrWhiteSpace(item))continue;
                string name=AiActivity.Normalize(item);
                if(name==null || AiActivity.Category(name)==null || result.Count>=64 || !result.Add(name))return null;
            }
            return result;
        }
        internal static bool ValidList(string allowList){return Parse(allowList)!=null;}
        internal static bool Allowed(string exe,string allowList,bool anyApp=false)
        {
            var name=AiActivity.Normalize(exe);
            var allowed=Parse(allowList);
            return name!=null && AiActivity.Category(name)!=null && allowed!=null && (anyApp || allowed.Contains(name));
        }

        // Reject owned windows, dialogs and standard password edits. This cannot
        // determine what a browser tab or custom drawn input control contains.
        internal static bool SafeGuiMode(int flags,bool delivery)
        {
            // GUI_INMOVESIZE (0x02) is harmless only for displaying a line.
            // Menu / popup / system menu states (0x1c) suspend both paths.
            return (flags & (delivery?0x1c:0x1e))==0;
        }
        static bool SafeWindow(IntPtr wnd,uint thread,bool delivery=false)
        {
            uint affinity;
            if(GetWindow(wnd,4)!=IntPtr.Zero || !GetWindowDisplayAffinity(wnd,out affinity) || affinity!=0)return false;
            var info=new GuiInfo{Size=Marshal.SizeOf(typeof(GuiInfo))};
            if(!GetGUIThreadInfo(thread,ref info) || info.Active!=wnd || !SafeGuiMode(info.Flags,delivery))return false;
            var kind=new StringBuilder(128);
            if(GetClassName(wnd,kind,kind.Capacity)==0 || kind.ToString()=="#32770")return false;
            if(info.Focus==IntPtr.Zero)return true;
            if(GetClassName(info.Focus,kind,kind.Capacity)==0)return false;
            string type=kind.ToString();
            if(type.Equals("Edit",StringComparison.OrdinalIgnoreCase) ||
               type.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase))
                return (GetWindowLong(info.Focus,-16)&0x20)==0;
            return true;
        }
        static Rectangle DisplayBounds(IntPtr monitor)
        {
            var info=new MonitorInfo{Size=Marshal.SizeOf(typeof(MonitorInfo))};
            if(monitor==IntPtr.Zero || !GetMonitorInfo(monitor,ref info))throw Unavailable();
            var box=info.Bounds;
            return Rectangle.FromLTRB(box.X,box.Y,box.Right,box.Bottom);
        }
        sealed class Target
        {
            internal readonly IntPtr Handle;
            internal readonly uint Pid;
            internal readonly string Exe;
            internal readonly IntPtr Monitor;
            internal readonly Rectangle Bounds;
            internal bool Display { get{return Monitor!=IntPtr.Zero;} }
            internal Target(string exe,bool visibleDisplay)
            {
                Handle=GetForegroundWindow();Exe=exe;
                Rect r;
                if(Handle==IntPtr.Zero || GetWindowThreadProcessId(Handle,out Pid)==0 || Pid==0 ||
                   !GetClientRect(Handle,out r))throw Unavailable();
                // MONITOR_DEFAULTTONULL: never substitute the primary screen.
                if(visibleDisplay){
                    Monitor=MonitorFromWindow(Handle,0);
                    Bounds=DisplayBounds(Monitor);
                }else Bounds=new Rectangle(0,0,r.Right,r.Bottom);
                int w=Bounds.Width,h=Bounds.Height;
                if(w<96 || h<64 || w>8192 || h>8192 || (long)w*h>16777216)throw Unavailable();
            }
            internal bool Current()
            {
                try{
                    if(GetForegroundWindow()!=Handle || AiActivity.Foreground()!=Exe)return false;
                    uint pid;
                    uint tid=GetWindowThreadProcessId(Handle,out pid);
                    if(tid==0 || pid!=Pid || !SafeWindow(Handle,tid))return false;
                    Rect r;
                    if(Display){
                        if(MonitorFromWindow(Handle,0)!=Monitor || DisplayBounds(Monitor)!=Bounds)return false;
                    }else if(!GetClientRect(Handle,out r) || r.Right!=Bounds.Width || r.Bottom!=Bounds.Height)return false;
                    return GetForegroundWindow()==Handle;
                }catch{return false;}
            }
        }
        static InvalidOperationException Unavailable()
        {
            return new InvalidOperationException("前台窗口已变化、受保护或无法截取，本次未发送。");
        }
        static void Validate(int top,int bottom,int left,int right)
        {
            if(top<0 || top>80 || bottom<0 || bottom>80 || left<0 || left>80 || right<0 || right>80 ||
               top+bottom>80 || left+right>80)
                throw new InvalidOperationException("上下或左右的裁剪比例合计不能超过 80%。");
        }

        // A number of GPU-rendered windows report success but supply a solid
        // surface. Test the retained portion only, including on dark themes.
        static bool HasContent(Bitmap b)
        {
            int count=0;
            long total=0,sumSquares=0;
            int dx=Math.Max(1,b.Width/64),dy=Math.Max(1,b.Height/64);
            for(int y=dy/2;y<b.Height;y+=dy)
                for(int x=dx/2;x<b.Width;x+=dx){
                    var c=b.GetPixel(x,y);
                    int lum=(c.R*3+c.G*6+c.B)/10;
                    count++;total+=lum;sumSquares+=lum*lum;
                }
            return count!=0 && sumSquares*count-total*total>16L*count*count;
        }
        internal static Rectangle Crop(Rectangle bounds,int top,int bottom,int left,int right)
        {
            Validate(top,bottom,left,right);
            int w=bounds.Width,h=bounds.Height;
            return Rectangle.FromLTRB(bounds.X+(w*left+99)/100,bounds.Y+(h*top+99)/100,
                bounds.Right-(w*right+99)/100,bounds.Bottom-(h*bottom+99)/100);
        }
        // Crop before filtering. Otherwise the resampler could use pixels
        // from immediately outside the intended boundary.
        internal static byte[] Encode(Bitmap bitmap,int top,int bottom,int left,int right,out int width,out int height)
        {
            var area=Crop(new Rectangle(0,0,bitmap.Width,bitmap.Height),top,bottom,left,right);
            if(area.Width<64 || area.Height<48)throw Unavailable();
            double scale=Math.Min(1.0,(double)Limit/Math.Max(area.Width,area.Height));
            width=(int)Math.Round(area.Width*scale);height=(int)Math.Round(area.Height*scale);
            if(width<32 || height<32)throw Unavailable();
            using(var result=new Bitmap(width,height,PixelFormat.Format24bppRgb)){
                using(var clipped=bitmap.Clone(area,PixelFormat.Format24bppRgb))
                using(var paint=Graphics.FromImage(result)){
                    paint.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    paint.DrawImage(clipped,new Rectangle(0,0,width,height),0,0,area.Width,area.Height,GraphicsUnit.Pixel);
                }
                if(!HasContent(result))throw new InvalidOperationException("窗口画面为空或无法识别，本次未发送。");
                using(var stream=new MemoryStream()){
                    try{
                        result.Save(stream,ImageFormat.Jpeg);
                        if(stream.Length>512*1024)throw new InvalidOperationException("窗口预览过大，本次未发送。");
                        return stream.ToArray();
                    }finally{Array.Clear(stream.GetBuffer(),0,(int)stream.Length);}
                }
            }
        }
        static AiWindowCapture Render(Target window,int top,int bottom,int left,int right,Stopwatch watch,CancellationToken token)
        {
            try{
                token.ThrowIfCancellationRequested();
                if(!window.Current() || watch.ElapsedMilliseconds>=Deadline)throw Unavailable();
                var region=window.Display ? Crop(window.Bounds,top,bottom,left,right) : window.Bounds;
                using(var raw=new Bitmap(region.Width,region.Height,PixelFormat.Format24bppRgb)){
                    using(var g=Graphics.FromImage(raw)){
                        g.Clear(Color.Black);
                        if(!window.Current() || watch.ElapsedMilliseconds>=Deadline)throw Unavailable();
                        token.ThrowIfCancellationRequested();
                        if(window.Display){
                            // Only this explicit mode copies visible pixels. The manifest
                            // uses per-monitor DPI. Origins may be negative on secondary screens.
                            g.CopyFromScreen(region.Location,Point.Empty,region.Size,CopyPixelOperation.SourceCopy);
                            top=bottom=left=right=0;
                        }else{
                            var dc=g.GetHdc();
                            try{
                                // PW_CLIENTONLY | PW_RENDERFULLCONTENT
                                if(!PrintWindow(window.Handle,dc,3))throw Unavailable();
                            }finally{g.ReleaseHdc(dc);}
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    if(watch.ElapsedMilliseconds>=Deadline || !window.Current())throw Unavailable();
                    int w,h;
                    var data=Encode(raw,top,bottom,left,right,out w,out h);
                    return new AiWindowCapture(window,data,w,h);
                }
            }catch(OperationCanceledException){throw;}
            catch(InvalidOperationException){throw;}
            catch{throw Unavailable();}
            finally{Interlocked.Exchange(ref busy,0);}
        }
        internal static async Task<AiWindowCapture> CaptureAsync(string exe,string allowList,
            int top,int bottom,int left,int right,CancellationToken token,bool visibleDisplay=false,bool anyApp=false,
            IntPtr requiredWindow=default(IntPtr),uint requiredPid=0)
        {
            token.ThrowIfCancellationRequested();
            Validate(top,bottom,left,right);
            if(!Allowed(exe,allowList,anyApp))throw new InvalidOperationException("当前应用未获截图授权，本次未发送。");
            Target target;
            try{target=new Target(AiActivity.Normalize(exe),visibleDisplay);}catch{throw Unavailable();}
            if(requiredWindow!=IntPtr.Zero && (target.Handle!=requiredWindow || target.Pid!=requiredPid))
                throw Unavailable();
            if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw new InvalidOperationException("上次取图尚未结束，已跳过。");
            var watch=Stopwatch.StartNew();
            Task<AiWindowCapture> worker;
            // PrintWindow can hang in the foreground program. The caller never
            // waits indefinitely or starts another worker while one is stuck.
            try{
                worker=Task.Factory.StartNew(()=>Render(target,top,bottom,left,right,watch,token),
                    CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
            }catch{Interlocked.Exchange(ref busy,0);throw Unavailable();}
            if(await Task.WhenAny(worker,Task.Delay(Deadline,token)).ConfigureAwait(false)!=worker){
                ClearLate(worker);
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("窗口取图超时，本次未发送。");
            }
            var frame=await worker.ConfigureAwait(false);
            if(token.IsCancellationRequested || watch.ElapsedMilliseconds>=Deadline || !frame.Current()){
                frame.Dispose();token.ThrowIfCancellationRequested();throw Unavailable();
            }
            return frame;
        }
        static async void ClearLate(Task<AiWindowCapture> pending)
        {
            try{using(await pending.ConfigureAwait(false)){}}
            catch{ /* The caller already handled cancellation or timeout. */ }
        }
    }
}
