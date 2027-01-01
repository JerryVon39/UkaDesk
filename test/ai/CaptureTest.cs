using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using UkagakaBangumi;

// In-memory drawings only. No calls that reach a foreground window.
static class CaptureTest
{
    static int count;
    static void Check(bool condition,string label)
    {
        if(!condition)throw new Exception(label);
        Console.WriteLine("PASS "+label);
        count++;
    }
    static void Refuse(Action action,string label)
    {
        try{action();}
        catch(InvalidOperationException){Check(true,label);return;}
        throw new Exception(label);
    }

    // Pixel-identical central area in two images with different excluded edges.
    static Bitmap Pattern(int width,int height,Rectangle center,Color edge)
    {
        var image=new Bitmap(width,height,PixelFormat.Format24bppRgb);
        using(var g=Graphics.FromImage(image)){
            g.Clear(edge);
            g.FillRectangle(Brushes.White,center);
            g.FillRectangle(Brushes.Black,center.Left,center.Top,center.Width/2,center.Height);
            g.FillRectangle(Brushes.Blue,center.Left+center.Width/2,center.Top,center.Width/2,center.Height/2);
        }
        return image;
    }

    static bool PlainJpeg(byte[] jpeg)
    {
        if(jpeg.Length<4 || jpeg[0]!=255 || jpeg[1]!=216 ||
           jpeg[jpeg.Length-2]!=255 || jpeg[jpeg.Length-1]!=217)return false;
        for(int i=2;i+3<jpeg.Length;){
            if(jpeg[i]!=255)return false;
            int marker=jpeg[i+1];
            if(marker==218)return true;
            if(marker==254 || (marker>=225 && marker<=239))return false;
            int size=jpeg[i+2]*256+jpeg[i+3];
            if(size<2)return false;
            i+=2+size;
        }
        return false;
    }

    static void Delivery()
    {
        var g=new AiWindowCapture.DeliveryGuard("code",43);
        Check(g.Check("code",43,null,true) && g.Reason==null,"delivered activity belongs to a safe process");
        Check(g.Check("code",43,null,true),"same PID can use a new ordinary window with unrelated geometry");
        Check(!g.Check("code",46,null,true) && g.Reason.Contains("同名"),"same name cannot impersonate captured process");
        Check(!g.Check("code",43,null,true) && g.Reason.Contains("同名"),"returning to original window does not revive stale delivery");
        g=new AiWindowCapture.DeliveryGuard("code",43);
        Check(!g.Check("chrome",50,null,true) && g.Reason.Contains("其他应用"),"foreground moved to a different program");
        g=new AiWindowCapture.DeliveryGuard("code",43);
        Check(!g.Check("code",43,null,false) && g.Reason.Contains("受保护"),"same process in a sensitive dialog blocks display");
        Check(!g.Check("code",43,null,true),"secure interruption invalidates the reply permanently");
        g=new AiWindowCapture.DeliveryGuard("code",43);
        Check(!g.Check(null,0,AiActivity.Idle,false) && g.Reason==AiActivity.Idle,"idle shares no process details");
        g=new AiWindowCapture.DeliveryGuard("code",43);
        Check(!g.Check(null,0,"private info",false) && g.Reason==AiActivity.Unavailable,"untrusted diagnostic text is never forwarded");
        g=new AiWindowCapture.DeliveryGuard("code",0);
        Check(!g.Check("code",0,null,true),"delivery must have an actual process id");
        Check(AiWindowCapture.SafeGuiMode(0,false) && AiWindowCapture.SafeGuiMode(1,true),"normal and caret-only states");
        Check(!AiWindowCapture.SafeGuiMode(2,false) && AiWindowCapture.SafeGuiMode(2,true),"moving and resizing relaxed only after dispatch");
        foreach(int flags in new[]{4,8,16,6,10,18}){
            Check(!AiWindowCapture.SafeGuiMode(flags,false) && !AiWindowCapture.SafeGuiMode(flags,true),"modal or popup state remains unsafe "+flags);
        }
    }

    static int Main()
    {
        try{
            Delivery();
            Check(AiWindowCapture.ValidList("") && !AiWindowCapture.Allowed("code",""),"empty list grants no access");
            Check(!AiWindowCapture.ValidList(null) && !AiWindowCapture.Allowed(null,"code"),"missing consent");
            string normal="Code.EXE\r\n  notepad  \n\ncustom application";
            Check(AiWindowCapture.Allowed("code",normal) && AiWindowCapture.Allowed("NOTEPAD.exe",normal),"exact normalized names");
            Check(AiWindowCapture.Allowed("custom application.exe",normal),"explicit custom app");
            Check(!AiWindowCapture.Allowed("code-helper",normal),"never match a prefix");
            Check(!AiWindowCapture.ValidList("code.exe\nCode"),"duplicates");
            Check(!AiWindowCapture.ValidList("code\n*.exe") && !AiWindowCapture.Allowed("code","code\n*"),"wildcard invalidates whole list");
            Check(!AiWindowCapture.ValidList("code.exe.exe") && !AiWindowCapture.ValidList("code\0"),"ambiguous identifiers refused");
            Check(!AiWindowCapture.ValidList(@"C:\apps\code.exe") && !AiWindowCapture.ValidList("code.exe /arg"),"no paths or arguments");
            Check(!AiWindowCapture.ValidList("code\npowershell") && !AiWindowCapture.ValidList("Pet"),"blocked processes remain blocked");
            Check(!AiWindowCapture.ValidList("BrowserPasswordVault") && !AiWindowCapture.ValidList("WeChat.exe"),"sensitive programs");
            Check(!AiWindowCapture.ValidList("explorer") && !AiWindowCapture.ValidList("lockapp"),"shell and locked desktop");
            string list="";for(int i=0;i<64;i++)list+="myApp"+i+"\n";
            Check(AiWindowCapture.ValidList(list) && !AiWindowCapture.ValidList(list+"other"),"bounded app list");
            Check(!AiWindowCapture.ValidList(new string('a',9000)),"oversized allow list");
            Refuse(()=>AiWindowCapture.CaptureAsync("code","notepad",15,0,0,0,CancellationToken.None).GetAwaiter().GetResult(),"unapproved frame refused before window lookup");
            Check(AiWindowCapture.CaptureAsync("code","code",15,0,0,0,new CancellationToken(true)).IsCanceled,"cancellation before window lookup");
            Check(AiWindowCapture.Allowed("code","",true) && !AiWindowCapture.Allowed("code","",false),"unrestricted scope requires explicit consent");
            Check(!AiWindowCapture.Allowed("keepass","",true) && !AiWindowCapture.Allowed("LogonUI","",true),"sensitive apps denied even with broad scope");
            Check(!AiWindowCapture.Allowed("C:/bad","",true) && !AiWindowCapture.Allowed(null,"",true),"missing and invalid foreground always denied");
            Refuse(()=>AiWindowCapture.CaptureAsync("code","notepad",0,0,0,0,CancellationToken.None,true).GetAwaiter().GetResult(),"display source still requires allowed app");
            Check(AiWindowCapture.CaptureAsync("code","",0,0,0,0,new CancellationToken(true),true,true).IsCanceled,"no capture if broad request was cancelled");
            var monitor=new Rectangle(-1920,-60,1920,1080);
            Check(AiWindowCapture.Crop(monitor,0,0,0,0)==monitor,"uncropped display retains exact single monitor bounds");
            var cropped=AiWindowCapture.Crop(monitor,10,20,30,10);
            Check(cropped==new Rectangle(-1344,48,1152,756) && monitor.Contains(cropped),"negative display origin and crop stay on target");
            var tall=new Rectangle(3840,210,1080,1920);
            Check(AiWindowCapture.Crop(tall,0,0,10,10)==new Rectangle(3948,210,864,1920),"offset portrait monitor region");
            int w=0,h=0;
            using(var b=new Bitmap(200,160,PixelFormat.Format24bppRgb)){
                Refuse(()=>AiWindowCapture.Encode(b,41,40,0,0,out w,out h),"vertical mask too large");
                Refuse(()=>AiWindowCapture.Encode(b,0,0,50,31,out w,out h),"horizontal mask too large");
                Refuse(()=>AiWindowCapture.Encode(b,0,-1,0,0,out w,out h),"negative crop denied");
                Refuse(()=>AiWindowCapture.Encode(b,0,0,Int32.MaxValue,1,out w,out h),"overflowing crop denied");
                Refuse(()=>AiWindowCapture.Encode(b,0,0,0,0,out w,out h),"blank black capture");
                using(var g=Graphics.FromImage(b))g.Clear(Color.White);
                Refuse(()=>AiWindowCapture.Encode(b,0,0,0,0,out w,out h),"blank white capture");
                Refuse(()=>AiWindowCapture.Encode(b,80,0,0,0,out w,out h),"too little usable content");
                using(var g=Graphics.FromImage(b))g.FillRectangle(Brushes.Orange,0,0,200,22);
                Refuse(()=>AiWindowCapture.Encode(b,15,0,0,0,out w,out h),"excluded content cannot pass blank check");
            }
            var center=new Rectangle(120,160,840,560);
            using(var a=Pattern(1200,800,center,Color.Purple))
            using(var b=Pattern(1200,800,center,Color.Lime)){
                byte[] jpeg=AiWindowCapture.Encode(a,20,10,10,20,out w,out h);
                Check(w==768 && h==512,"landscape aspect and cap");
                Check(PlainJpeg(jpeg) && jpeg.Length<=512*1024,"bounded standard JPEG without EXIF or comments");
                var alt=AiWindowCapture.Encode(b,20,10,10,20,out w,out h);
                Check(Convert.ToBase64String(jpeg)==Convert.ToBase64String(alt),"excluded pixels have no effect on output");
                using(var stream=new MemoryStream(jpeg))
                using(var frame=new Bitmap(stream)){
                    Check(frame.Width==768 && frame.Height==512,"decodable output");
                    Check(frame.GetPixel(25,25).R<15 && frame.GetPixel(680,400).G>240 && frame.GetPixel(680,25).B>240,"retains client content");
                }
            }
            using(var b=Pattern(101,103,new Rectangle(0,0,101,103),Color.Purple)){
                AiWindowCapture.Encode(b,10,10,10,10,out w,out h);
                Check(w==79 && h==81,"round excluded margins outward, never upscale");
            }
            using(var b=Pattern(600,1200,new Rectangle(0,0,600,1200),Color.Black)){
                AiWindowCapture.Encode(b,0,0,0,0,out w,out h);
                Check(w==384 && h==768,"portrait aspect and cap");
            }
            Console.WriteLine("PASS "+count+" window capture checks");
            return 0;
        }catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);return 1;}
    }
}
