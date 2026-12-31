using System;
using Microsoft.Web.WebView2.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace UkagakaBangumi
{
    // Two frames in flight at most. No files, screen captures, loopback traffic or
    // machine-wide hooks. Only the bundled, hash-checked document may use this channel.
    internal sealed partial class WebStage
    {
        CoreWebView2SharedBuffer _frames;
        WriteableBitmap _bitmap;
        Image _display;
        int _token, _stride, _bytes;
        int _presents;
        DateTime _lastPresent;
        bool _fastDisabled;
        void StartFrames(){
            if(_fastDisabled||closed||!Ready)return;
            try {core.PostWebMessageAsString("frames:start");}catch {UseStandard();}
        }
        void UseStandard(){
            try { if(!closed && core!=null)core.PostWebMessageAsString("frames:off");}catch{}
            _fastDisabled=true;
            FreeFrames();
        }
        void FreeFrames(){
            if(_display!=null){_display.Source=null;holder.Children.Remove(_display);_display=null;}
            _bitmap=null;
            var frames=_frames;_frames=null;
            if(frames!=null){
                try { frames.Dispose(); }
                catch(System.Runtime.InteropServices.COMException ex){PetWindow.Log("local frame release: "+ex.ErrorCode);}
                catch(InvalidOperationException){PetWindow.Log("local frame buffer already closed");}
            }
            if(!closed && Ready)layer.Opacity=1;
        }
        void FrameMessage(string msg){
            if(!Ready||closed||_fastDisabled)return;
            try{
                var p=msg.Split(':');
                int x,y;
                if(p.Length!=3||!int.TryParse(p[1],out x)||!int.TryParse(p[2],out y)){UseStandard();return;}
                if(p[0]=="size"){
                    if (x<32 || y<32 || x>2200 || y>2400 || x*y>4000000){UseStandard();return;}
                    FreeFrames();
                    _token++;
                    _stride=x*4;
                    _bytes=_stride*y;
                    _bitmap=new WriteableBitmap(x,y,96,96,PixelFormats.Pbgra32,null);
                    _display=new Image{Source=_bitmap,Stretch=Stretch.Fill,RenderTransformOrigin=new Point(0.5,0.5),
                        RenderTransform=new ScaleTransform(1,-1),IsHitTestVisible=false,Opacity=0};
                    RenderOptions.SetBitmapScalingMode(_display,BitmapScalingMode.Linear);
                    Panel.SetZIndex(_display,5);
                    holder.Children.Add(_display);
                    _frames=core.Environment.CreateSharedBuffer((ulong)(2*_bytes));
                    _lastPresent=DateTime.UtcNow;
                    core.PostSharedBufferToScript(_frames,CoreWebView2SharedBufferAccess.ReadWrite,
                        "{\"id\":"+_token+",\"w\":"+x+",\"h\":"+y+"}");
                } else if(p[0]=="frame" && x==_token && (y==0||y==1) && _frames!=null){
                    if(_frames.Size!=(ulong)(_bytes*2))throw new InvalidOperationException();
                    _bitmap.WritePixels(new Int32Rect(0,0,_bitmap.PixelWidth,_bitmap.PixelHeight),
                        IntPtr.Add(_frames.Buffer,y*_bytes),_bytes,_stride);
                    core.PostWebMessageAsString("ack:"+x+":"+y);
                    _presents++;_lastPresent=DateTime.UtcNow;
                    if(_display.Opacity==0){_display.Opacity=1;layer.Opacity=0;}
                }
            }catch {UseStandard();}
        }
    }
}
