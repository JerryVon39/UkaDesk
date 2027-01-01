using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace UkagakaBangumi
{
    // Local, single-sample comparison of images already approved for sending.
    // Keep only 5-bit aggregate measures in five large zones. No previous JPEG,
    // pixels, captions, filenames or app names are stored or returned.
    internal sealed class AiSceneChange
    {
        const int Zones=5, Measures=5, MaxAgeSeconds=180;
        IntPtr window;
        uint process;
        DateTime sampled;
        int width,height;
        byte[] previous;

        internal void Clear()
        {
            if(previous!=null)Array.Clear(previous,0,previous.Length);
            previous=null;window=IntPtr.Zero;process=0;sampled=default(DateTime);
            width=height=0;
        }

        // Called only with the app's in-memory, cropped, downscaled JPEG.
        // Caller also clears on any break in observation, source or crop edit.
        internal string Observe(byte[] jpeg,IntPtr handle,uint pid,DateTime now)
        {
            try{
                if(handle==IntPtr.Zero || pid==0 || jpeg==null || jpeg.Length<64 || jpeg.Length>512*1024 ||
                   jpeg[0]!=0xff || jpeg[1]!=0xd8 || jpeg[jpeg.Length-2]!=0xff || jpeg[jpeg.Length-1]!=0xd9){
                    Clear();return "";
                }
                using(var stream=new MemoryStream(jpeg,false))
                using(var image=new Bitmap(stream)){
                    if(image.Width<32 || image.Height<32 || image.Width>768 || image.Height>768){
                        Clear();return "";
                    }
                    bool comparable=previous!=null && window==handle && process==pid &&
                        width==image.Width && height==image.Height && now>sampled && (now-sampled).TotalSeconds<=MaxAgeSeconds;
                    var current=Measure(image);
                    var hint=comparable?Compare(current,previous):"";
                    Clear();
                    previous=current;window=handle;process=pid;sampled=now;
                    width=image.Width;height=image.Height;
                    return hint;
                }
            }catch(Exception){
                // Optional cue: an unreadable image never blocks the regular path.
                Clear();return "";
            }
        }

        static byte[] Measure(Bitmap image)
        {
            int w=image.Width,h=image.Height;
            var totals=new int[Zones,Measures];
            var count=new int[Zones];
            var row=new byte[w*3];
            var data=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
            try{
                for(int y=0;y<h;y+=2){
                    Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,row.Length);
                    int last=0;
                    for(int x=0;x<w;x+=2){
                        int zone=y<h/6?1:y>=h-h/6?2:x<w/5?3:x>=w-w/5?4:0;
                        int i=x*3,b=row[i],g=row[i+1],r=row[i+2];
                        int luma=(r*3+g*6+b)/10;
                        int spread=Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
                        count[zone]++;
                        totals[zone,0]+=luma;
                        totals[zone,1]+=spread;
                        totals[zone,2]+=(r-b+255)/2;
                        totals[zone,3]+=(2*g-r-b+510)/4;
                        // Coarse edge density distinguishes text-dense content
                        // from flat regions even when mean colors are similar.
                        if(x>0 && Math.Abs(last-luma)>40)totals[zone,4]+=255;
                        last=luma;
                    }
                }
            }finally{
                Array.Clear(row,0,row.Length);
                image.UnlockBits(data);
            }
            var result=new byte[Zones*Measures];
            for(int z=0;z<Zones;z++)for(int m=0;m<Measures;m++)
                result[z*Measures+m]=(byte)(totals[z,m]/count[z]/8);
            return result;
        }

        static string Compare(byte[] current,byte[] prior)
        {
            int changed=0,peak=0;
            bool center=false;
            for(int z=0;z<Zones;z++){
                int delta=0;
                for(int m=0;m<Measures;m++){
                    int i=z*Measures+m;
                    delta=Math.Max(delta,Math.Abs(current[i]-prior[i]));
                }
                peak=Math.Max(peak,delta);
                if(delta>=4){
                    if(z==0)center=true;
                    changed++;
                }
            }
            // Fixed vocabulary only. Changes in presentation are weak evidence,
            // never grounds for claiming that a person acted or made progress.
            if(peak<=1)return "与上次取样的粗略特征接近。若活动没变，换个任务相关的角度，别描写窗口几何。";
            if(changed==0)return "取样差异不明确。只谈能确认的任务线索，别猜操作。";
            if(center && changed==1)return "中部内容变化较明显，周围相对稳定。优先看中部的任务线索，别复述布局。";
            if(!center)return "中部变化不明显，外围有变化。优先看主要任务，忽略弹窗和通知，别猜操作。";
            return "多处内容与上次取样有差异。依据当前画面判断任务，别猜切换、动作或进度。";
        }
    }
}
