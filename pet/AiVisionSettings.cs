using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        bool _localVisionBusy;
        sealed partial class AiSettingsView
        {
            CheckBox strict, muteLocal, continuity, userFocus, allowUpload, allApps;
            TextBlock recentInfo,planInfo,visionInfo;
            StackPanel vision;
            ComboBox visionMode, surface;
            TextBox allowed,categories,top,bottom,left,right;
            Button inspect;
            Window viewer;
            DispatcherTimer clock;
            CancellationTokenSource inspectCancel;

            void BuildQuipMode()
            {
                recentInfo=AiText(quips,"","last-activity",12);
                strict=pet.CompanionOption(quips,"按固定间隔尝试，忽略概率和同应用冷却","ai-quip-strict",options.QuipStrict,delegate{DescribePlan();});
                planInfo=AiText(quips,"","quip-plan",12);
                userFocus=pet.CompanionOption(quips,"优先吐槽我的选择和做法","ai-quip-user-focus",options.QuipUserFocus,delegate{UpdatePreview();});
                AiText(quips,"从当前活动找笑点，调侃你的选择、投入或取舍。取消后可更多地点评画面里的内容。","quip-focus-hint",12);
                continuity=pet.CompanionOption(quips,"延续近期话题（仅看图吐槽）","ai-quip-continuity",options.QuipContinuity,delegate{UpdatePreview();});
                AiText(quips,"同一应用下最多参考近 20 分钟的任务阶段与笑点类型。只发送固定类别提示，不附上次的截图或原话。切换角色、关闭或退出后清空。",null,12);
                muteLocal=pet.CompanionOption(quips,"启用吐槽时暂停随机本地闲聊（保留报时和提醒）","ai-mute-idle",options.MuteLocalIdle,delegate{});
            }
            TextBox Lines(Panel parent,string id,string title)
            {
                var b=ToolInput("ai-"+id,title,4096);
                b.AcceptsReturn=true;b.TextWrapping=TextWrapping.Wrap;b.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                b.MinHeight=55;b.MaxHeight=110;b.VerticalContentAlignment=VerticalAlignment.Top;
                parent.Children.Add(b);return b;
            }
            void BuildVision(Panel body)
            {
                AiText(quips,"自定义应用类别",null,13,true);
                AiText(quips,"每行如 myeditor=文字编辑。可选编程开发、网页浏览、游戏、视频播放、音乐播放、文字编辑、其他应用。只发送类别。",null,12);
                categories=Lines(quips,"categories","自定义应用类别");categories.Text=options.QuipCategories;
                vision=Card(body);
                AiText(vision,"截图范围","vision-title",15,true);
                visionMode=AppearanceOptions("图像模式","ai-vision-mode",new[]{"关闭截图 · 仅文字","仅手动预览 · 不上传","允许截图吐槽 · 手动或自动"},options.VisionMode);
                vision.Children.Add(visionMode);
                AiText(vision,"取图位置",null,13,true);
                surface=AppearanceOptions("取图位置","ai-vision-surface",new[]{"仅前台窗口内部","前台所在显示器 · 当前可见整屏"},options.VisionDisplay?1:0);
                vision.Children.Add(surface);
                allApps=pet.CompanionOption(vision,"不限应用（仍排除已知敏感程序与禁用规则）","ai-vision-any",options.VisionAnyApp,delegate{});
                AiText(vision,"取消不限应用后，每行填写一个允许的程序名，例如 notepad.exe。名单外自动吐槽仅用文字，手动截图不发送。应用规则设为 0 时两种模式都不请求。",null,12);
                allowed=Lines(vision,"vision-apps","允许截图的应用");allowed.Text=options.VisionApps;
                AiText(vision,"从所选画面的四边裁剪（%）",null,13,true);
                var cols=new UniformGrid{Columns=4};
                top=Input(cols,"顶部","crop-top",options.CropTop.ToString());
                bottom=Input(cols,"底部","crop-bottom",options.CropBottom.ToString());
                left=Input(cols,"左侧","crop-left",options.CropLeft.ToString());
                right=Input(cols,"右侧","crop-right",options.CropRight.ToString());
                vision.Children.Add(cols);
                AiText(vision,"选择「允许截图吐槽」后可直接手动传图。只有同时勾选「自动吐槽」才会定时发送。均按 API 用量计费，不逐张确认。整屏包含其他窗口、通知、私信、账号、密钥和代码，无法识别浏览器隐私页。请检查接收方和画面范围。图像最长边 768 像素。仅在本机对比相邻画面的粗略变化，向模型附加简短的变化提示，不保存历史图片。",null,12);
                allowUpload=pet.CompanionOption(vision,"","ai-confirm-images",options.VisionMode==2,delegate{});
                var row=new WrapPanel();
                inspect=pet.UtilityButton(row,"6 秒后本机预览","ai-local-preview",LocalPreview);
                vision.Children.Add(row);
                visionInfo=AiText(vision,"","vision-info",12);
            }
            void DescribePlan()
            {
                if(planInfo==null || chance==null || cooldown==null)return;
                bool fixedTime=strict.IsChecked==true;
                chance.IsEnabled=cooldown.IsEnabled=!fixedTime;
                int period=Number(interval),hold=Number(stable),rest=Number(cooldown);
                if(period<30||hold<5||rest<0){planInfo.Text="请填写有效间隔和停留时间。";return;}
                string text=fixedTime?"固定间隔":"随机检查";
                text+=" · 前台稳定 "+hold+" 秒，首次最快约 "+Math.Max(hold,period)+" 秒。";
                text+=fixedTime?"此后每 "+period+" 秒尝试。":Number(chance)==0?"概率为 0，当前暂停。":
                    "同一应用两次显示至少约 "+Math.Max(period,rest)+" 秒。";
                planInfo.Text=text+"安静、切换应用、模型沉默、内容过滤和预算限制仍可能跳过。";
            }
            void UpdateQuipClock()
            {
                if(closed)return;
                quipStatus.Text=pet.QuipStatus();
                string hint=pet._activity==null?null:pet._activity.LocalHint;
                recentInfo.Text=String.IsNullOrEmpty(hint)?"回到其他应用后开始计时。进程名只在本机显示。":"仅本机 · "+hint;
            }
            void VisionChange(bool invalidate)
            {
                if(invalidate)allowUpload.IsChecked=false;
                bool upload=visionMode.SelectedIndex==2;
                allowUpload.Visibility=upload?Visibility.Visible:Visibility.Collapsed;
                allowed.IsEnabled=allApps.IsChecked!=true;
                string scope=surface.SelectedIndex==1?"所在屏幕":"窗口画面";
                allowUpload.Content="我同意将"+(allApps.IsChecked==true?"不限应用的":"指定应用的")+scope+"发给 "+services[quipSelection]+" 并计费";
                inspect.IsEnabled=!pet.AiPaused && visionMode.SelectedIndex>0 && inspectCancel==null;
                visionInfo.Text=visionMode.SelectedIndex==0?"已关闭截图。":
                    "本机预览不会上传。点击后请切到允许的窗口，预览图将在 30 秒后关闭。";
                UpdatePreview();
            }
            static string ListText(TextBox box){return box.Text.Replace("\r\n","\n").Trim();}
            void CopyVisionOptions(AiOptions o)
            {
                o.QuipStrict=strict.IsChecked==true;o.QuipCategories=ListText(categories);o.MuteLocalIdle=muteLocal.IsChecked==true;
                o.VisionMode=visionMode.SelectedIndex;o.VisionApps=ListText(allowed);
                o.VisionAnyApp=allApps.IsChecked==true;o.VisionDisplay=surface.SelectedIndex==1;
                o.VisionRecipient=o.VisionMode==2?providers[quipSelection]:"";
                o.CropTop=Number(top);o.CropBottom=Number(bottom);o.CropLeft=Number(left);o.CropRight=Number(right);
            }
            bool VisionUnchanged()
            {
                return visionMode!=null && surface!=null && options.VisionMode==visionMode.SelectedIndex &&
                    options.VisionAnyApp==(allApps.IsChecked==true) && options.VisionDisplay==(surface.SelectedIndex==1) &&
                    ListText(allowed)==options.VisionApps && ListText(categories)==options.QuipCategories &&
                    options.CropTop==Number(top) && options.CropBottom==Number(bottom) &&
                    options.CropLeft==Number(left) && options.CropRight==Number(right) &&
                    (options.VisionMode!=2 || allowUpload.IsChecked==true);
            }
            void ShowVision()
            {
                scroll.UpdateLayout();
                var card=(FrameworkElement)vision.Parent;
                scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+card.TranslatePoint(new Point(0,0),scroll).Y-4));
            }
            void FinishVisionSettings()
            {
                foreach(var box in new[]{strict,muteLocal,continuity,userFocus,allowUpload,allApps})box.SetResourceReference(Control.ForegroundProperty,"UkaText");
                foreach(var b in new[]{interval,chance,stable,cooldown})b.TextChanged+=delegate{DescribePlan();};
                foreach(var b in new[]{top,bottom,left,right,allowed})b.TextChanged+=delegate{VisionChange(true);};
                categories.TextChanged+=delegate{UpdatePreview();};
                visionMode.SelectionChanged+=delegate{VisionChange(true);};
                surface.SelectionChanged+=delegate{
                    if(surface.SelectedIndex==1){top.Text=bottom.Text=left.Text=right.Text="0";}
                    VisionChange(true);
                };
                allApps.Checked+=delegate{VisionChange(true);};allApps.Unchecked+=delegate{VisionChange(true);};
                quipModel.SelectionChanged+=delegate{VisionChange(true);};
                allowUpload.Checked+=delegate{UpdatePreview();};allowUpload.Unchecked+=delegate{UpdatePreview();};
                visionInfo.SetResourceReference(TextBlock.ForegroundProperty,"UkaFocus");
                pet._discardVisionDraft=delegate{
                    visionMode.SelectedIndex=0;allowUpload.IsChecked=false;
                    status.Text="已从托盘关闭截图。";
                };
                DescribePlan();VisionChange(false);
                clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
                clock.Tick+=delegate{UpdateQuipClock();};clock.Start();
            }
            void EndVisionSettings()
            {
                pet._discardVisionDraft=null;
                if(clock!=null)clock.Stop();
                if(inspectCancel!=null)inspectCancel.Cancel();
                if(viewer!=null)viewer.Close();
            }
            async void LocalPreview()
            {
                if(pet.AiPaused || inspectCancel!=null || visionMode.SelectedIndex<1 || closed)return;
                if(viewer!=null)viewer.Close();
                var o=new AiOptions{QuipEnabled=true,QuipProvider=providers[quipSelection],QuipRules=ListText(rules),QuipQuiet=quiet.Text.Trim()};
                CopyVisionOptions(o);
                try{AiStorage.ValidateQuip(o);}
                catch(InvalidOperationException e){visionInfo.Text=e.Message;return;}
                if(!o.VisionAnyApp && String.IsNullOrEmpty(o.VisionApps)){visionInfo.Text="请先填写允许预览的程序名。";return;}
                var source=inspectCancel=new CancellationTokenSource();
                pet._localVisionBusy=true;inspect.IsEnabled=false;pet.InvalidateQuip();
                try{
                    var until=DateTime.UtcNow.AddSeconds(6);
                    for(int i=6;i>0;i--){
                        visionInfo.Text=i+" 秒后仅在本机预览。请切到允许的应用。";
                        await Task.Delay(1000,source.Token);
                    }
                    if(pet.AiPaused || closed || DateTime.UtcNow>until.AddSeconds(3) || !VisionUnchangedDraft(o))return;
                    var exe=AiActivity.Foreground();string cat;int seconds;
                    if(!AiWindowCapture.Allowed(exe,o.VisionApps,o.VisionAnyApp) || !new AiActivity().Tick(o,exe,DateTime.Now,true,true,out cat,out seconds)){
                        visionInfo.Text="未截图。请检查允许列表、应用规则、静默时段和当前前台。";return;
                    }
                    using(var image=await AiWindowCapture.CaptureAsync(exe,o.VisionApps,o.CropTop,o.CropBottom,o.CropLeft,o.CropRight,source.Token,o.VisionDisplay,o.VisionAnyApp)){
                        if(pet.AiPaused||closed||!image.Current()||!VisionUnchangedDraft(o))return;
                        var bitmap=new BitmapImage();
                        using(var stream=new MemoryStream(image.Jpeg,false)){
                            bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();
                        }
                        StackPanel list;var panel=viewer=pet.UtilityWindow("UkaDesk · 本机预览（未上传）",out list);
                        panel.Width=636;
                        AiText(list,"仅本机预览  ·  "+image.Width+" × "+image.Height+"  ·  30 秒后关闭",null,15,true);
                        var picture=new Image{Source=bitmap,MaxHeight=Math.Max(120,panel.MaxHeight-145)};
                        list.Children.Add(picture);
                        pet.UtilityButton(list,"关闭预览","ai-end-preview",panel.Close);
                        pet.BindAgentPanel(panel,list);
                        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(30)};
                        timer.Tick+=delegate{timer.Stop();panel.Close();};
                        panel.Closed+=delegate{timer.Stop();picture.Source=null;viewer=null;pet._localVisionBusy=false;};
                        panel.Show();timer.Start();visionInfo.Text="预览完成。图片未上传，未计费。";
                    }
                }catch(OperationCanceledException){visionInfo.Text="预览已取消。";}
                catch(InvalidOperationException e){visionInfo.Text="未生成预览。"+e.Message;}
                catch{visionInfo.Text="窗口无法安全捕获，请换一个应用。";}
                finally{source.Dispose();inspectCancel=null;inspect.IsEnabled=!pet.AiPaused && visionMode.SelectedIndex>0;pet._localVisionBusy=viewer!=null;}
            }
            bool VisionUnchangedDraft(AiOptions o)
            {
                return (allApps.IsChecked==true)==o.VisionAnyApp && (surface.SelectedIndex==1)==o.VisionDisplay && visionMode.SelectedIndex==o.VisionMode && ListText(allowed)==o.VisionApps && ListText(rules)==o.QuipRules &&
                    quiet.Text.Trim()==o.QuipQuiet && o.CropTop==Number(top)&&o.CropBottom==Number(bottom)&&o.CropLeft==Number(left)&&o.CropRight==Number(right);
            }
        }
    }
}
