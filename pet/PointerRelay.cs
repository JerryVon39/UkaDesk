using System;
using System.Windows;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        int _playerFps = 60, _followMode = 1;
        static readonly int[] PlaybackRates = {30,60,90,120};
        static readonly string[] FollowLabels = {"关闭","轻微","明显"};
        static int ValidRate(int value) { return Array.IndexOf(PlaybackRates,value)<0?60:value; }
        static int ValidFollow(int value){return value<0 || value>2?1:value;}
        void ReadLivePreferences(System.Web.Script.Serialization.JavaScriptSerializer ser,
                                 System.Collections.Generic.Dictionary<string,object> state){
            _playerFps=ValidRate(StateValue<int>(ser,state,"playback_fps"));
            if(state.ContainsKey("pointer_follow"))_followMode=ValidFollow(StateValue<int>(ser,state,"pointer_follow"));
        }
        void SetLivePreferences(AppearanceDraft draft){
            _playerFps=ValidRate(draft.Rate);
            _followMode=ValidFollow(draft.Follow);
            if(_desktopMovie!=null)_desktopMovie.Configure(EffectivePlayerFps,_followMode);
        }

        // Never store positions on disk or send screen coordinates into the web runtime.
        // Only the local, bounded direction reaches the existing 动态立绘 player.
        internal static Point Direction(Point p, double width,double height,bool half){
            if(width<2||height<2)return new Point();
            double dx=p.X-width*.5,dy=height*(half?.66:.41)-p.Y;
            double radius=Math.Sqrt(dx*dx+dy*dy)/height;
            if(radius>2.55 || radius<.012)return new Point();
            double k=Math.Min(1,(2.55-radius)/.90)/Math.Sqrt(.095*height*height+dx*dx+dy*dy);
            return new Point(dx*k,dy*k);
        }
        internal sealed class PointerRelay : IDisposable {
            readonly DispatcherTimer sample;
            readonly Func<bool> allowed;
            readonly FrameworkElement target;
            readonly LocalSurface channel;
            readonly bool half;
            POINT previous;
            bool previousValid, busy;
            int lastX,lastY;
            long activeUntil;
            readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
            public PointerRelay(FrameworkElement host, LocalSurface surface, bool crop,Func<bool> canMove) {
                target=host;channel=surface;half=crop;allowed=canMove;
                sample=new DispatcherTimer(DispatcherPriority.Background);
                sample.Interval=TimeSpan.FromMilliseconds(46);
                sample.Tick+=Poll;
            }
            public void Enable(bool on){
                if(!on){
                    sample.Stop(); Clear();
                }else if(!sample.IsEnabled){
                    previousValid=false;sample.Start();
                }
            }
            void Clear(){
                if(lastX!=0||lastY!=0)channel.Command("aim:0:0");
                lastX=lastY=0;previousValid=false;
            }
            void Poll(object s,EventArgs e){
                if(!channel.Ready || !allowed() || !target.IsVisible ||
                    PresentationSource.FromVisual(target)==null){Clear();return;}
                POINT pt;
                if(!GetCursorPos(out pt)){Clear();return;}
                long now=clock.ElapsedMilliseconds;
                bool changed=previousValid && (previous.X!=pt.X || previous.Y!=pt.Y);
                previous=pt;previousValid=true;
                if(changed)activeUntil=now+480;
                if(busy!=(now<activeUntil)){
                    busy=!busy;
                    sample.Interval=TimeSpan.FromMilliseconds(busy?16:46);
                }
                if(!changed)return;
                try {
                    var p=Direction(target.PointFromScreen(new Point(pt.X,pt.Y)),target.ActualWidth,target.ActualHeight,half);
                    int x=(int)Math.Round(p.X*1000), y=(int)Math.Round(p.Y*1000);
                    if(x==lastX && y==lastY)return;
                    lastX=x;lastY=y;channel.Command("aim:"+x+":"+y);
                } catch(InvalidOperationException) { Clear(); }
            }
            public void Dispose() {sample.Stop();sample.Tick-=Poll;}
        }
    }
}
