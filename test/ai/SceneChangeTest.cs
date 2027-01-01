using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using UkagakaBangumi;

static class SceneChangeTest
{
    static int checks;
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);checks++;
    }

    // All fixtures are drawings in memory. No window or capture API is called.
    static byte[] Draw(int w,int h,Color ground,int variant=0)
    {
        using(var bitmap=new Bitmap(w,h,PixelFormat.Format24bppRgb))
        using(var stream=new MemoryStream()){
            using(var g=Graphics.FromImage(bitmap)){
                g.Clear(ground);
                if(variant==1)g.FillRectangle(Brushes.White,w/4,h/4,w/2,h/2);
                if(variant==2)g.FillRectangle(Brushes.White,0,0,w,h/7);
                if(variant==3)g.FillRectangle(Brushes.White,w/3,h/2,3,5);
                if(variant==4)for(int x=0;x<w;x+=8){
                    g.FillRectangle(Brushes.White,x,0,4,h);
                    g.FillRectangle(Brushes.Black,x+4,0,4,h);
                }
                if(variant==5)g.FillRectangle(Brushes.White,0,0,w/6,h);
            }
            bitmap.Save(stream,ImageFormat.Jpeg);
            return stream.ToArray();
        }
    }

    static string Compare(byte[] a,byte[] b)
    {
        var scene=new AiSceneChange();var h=new IntPtr(101);
        var t=new DateTime(2026,1,1);
        scene.Observe(a,h,20,t);
        return scene.Observe(b,h,20,t.AddSeconds(30));
    }
    static int Main()
    {
        try{
            byte[] dark=Draw(640,360,Color.FromArgb(28,28,28)), light=Draw(640,360,Color.White);
            byte[] mid=Draw(640,360,Color.FromArgb(28,28,28),1);
            var scene=new AiSceneChange();
            var hwnd=new IntPtr(23456);
            DateTime t=new DateTime(2026,1,1,3,15,0);
            Check(scene.Observe(dark,hwnd,12345,t)=="","no claim on first sample");
            string cue=scene.Observe(mid,hwnd,12345,t.AddSeconds(30));
            Check(cue.Contains("中部内容") && cue.Contains("任务") && !cue.Contains("12345") && !cue.Contains("23456"),"central shift yields a fixed task cue");
            Check(scene.Observe(mid,hwnd,12345,t.AddSeconds(60)).Contains("若活动没变"),"only previous comparison retained");
            Check(Compare(dark,Draw(640,360,Color.FromArgb(28,28,28),2)).Contains("外围"),"top-only change is not the main task");
            Check(Compare(dark,Draw(640,360,Color.FromArgb(28,28,28),5)).Contains("外围"),"side-only change is not the main task");
            Check(Compare(dark,Draw(640,360,Color.FromArgb(28,28,28),3)).Contains("若活动没变"),"small cursor change ignored");
            Check(Compare(dark,light).Contains("多处"),"broad change");
            Check(Compare(Draw(320,240,Color.Gray),Draw(320,240,Color.Gray,4)).Contains("多处"),"edge density signal");
            Check(Compare(Draw(239,531,Color.Red),Draw(239,531,Color.Blue)).Contains("多处"),"portrait and chromatic change");
            Check(Compare(Draw(32,32,Color.Gray),Draw(32,32,Color.Gray)).Contains("接近"),"smallest valid frame");
            Check(Compare(Draw(768,768,Color.Black),Draw(768,768,Color.White)).Contains("多处"),"largest valid frame");
            Check(scene.Observe(mid,new IntPtr(111),12345,t.AddSeconds(90))=="","same process new window resets");
            Check(scene.Observe(mid,new IntPtr(111),23456,t.AddSeconds(120))=="","new process same window address resets");
            Check(scene.Observe(mid,new IntPtr(111),23456,t.AddSeconds(301))=="","old frame not compared");
            Check(scene.Observe(mid,new IntPtr(111),23456,t.AddSeconds(300))=="","clock rollback resets");
            Check(scene.Observe(mid,new IntPtr(111),23456,t.AddSeconds(300))=="","same instant resets");
            scene.Clear();scene.Clear();
            Check(scene.Observe(mid,new IntPtr(111),23456,t.AddSeconds(301))=="","explicit interruption or crop edit resets");
            Check(Compare(dark,Draw(640,359,Color.White))=="","height change resets");
            Check(Compare(dark,Draw(641,360,Color.White))=="","width change resets");
            Check(Compare(dark,Draw(769,360,Color.White))=="","oversized frame ignored");
            Check(Compare(dark,Draw(16,360,Color.White))=="","undersized frame ignored");
            Check(scene.Observe(dark,IntPtr.Zero,10,t)=="" && scene.Observe(dark,hwnd,0,t)=="","missing identity not tracked");
            Check(scene.Observe(mid,hwnd,12345,t)=="","restart after missing identity");
            foreach(var sample in new byte[][]{null,new byte[0],new byte[]{255,216,255,217},new byte[512*1024+1]}){
                Check(scene.Observe(sample,hwnd,12345,t.AddSeconds(30))=="","bad frame is optional");
                Check(scene.Observe(dark,hwnd,12345,t.AddSeconds(60))=="","bad frame breaks continuity");
                t=t.AddMinutes(2);
            }
            var field=typeof(AiSceneChange).GetField("previous",BindingFlags.Instance|BindingFlags.NonPublic);
            var aggregate=(byte[])field.GetValue(scene);
            Check(aggregate.Length==25 && Array.TrueForAll(aggregate,x=>x<32),"only 25 five-bit counts retained");
            scene.Clear();
            Check(field.GetValue(scene)==null && Array.TrueForAll(aggregate,x=>x==0),"discarded counters cleared");
            Console.WriteLine("PASS "+checks+" scene change checks");
            return 0;
        }catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}
    }
}
