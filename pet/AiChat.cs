using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        ChatView _aiChat;
        bool _showingAiLine, _aiLine, _localAiFallback;
        internal void OpenAiChat()
        {
            if(_closing || _selfTest)return;
            if(_aiChat!=null){BringUtilityForward(_aiChat.Window);_aiChat.Focus();return;}
            try{
                _aiChat=new ChatView(this);
                _aiChat.Open();
            }catch{
                _aiChat=null;
                MessageBox.Show("未能打开聊天，请检查本机 AI 设置和人格卡。","UkaDesk · AI 聊天",MessageBoxButton.OK,MessageBoxImage.Information);
            }
        }

        void RefreshAiChat(){if(_aiChat!=null)_aiChat.Refresh();}
        void AiPersonaChanged()
        {
            ResetQuipTopic("已切换人格");
            if(_aiLine)DismissBubble();
            if(_aiChat!=null)_aiChat.Clear();
        }
        void EndAiChat()
        {
            ResetQuipTopic("已切换角色或关闭桌宠");
            if(_aiChat!=null)_aiChat.Window.Close();
            if(_aiLine)DismissBubble();
        }

        // Use the native conversation, face, motion and text-mouth paths. The
        // reply is never expanded as a template or automatically put in a diary.
        bool SayAi(string text,string mood,bool fallback=false)
        {
            if(!IsVisible || _closing || _autoHidden || _userHidden || WindowState==WindowState.Minimized ||
                IsHeld || _dragging || _speechPrompt!=null || DeskMenuOpen || PanelOpen ||
                _pendingAgentAlerts.Count!=0 || _pendingReminders.Count!=0 ||
                (BubbleReading && (_bubbleIsReminder || _choices.Visibility==Visibility.Visible || _seq!=null)))return false;
            var line=new Line(AiConversation.Preview(text),0).Styled(mood,false);
            line.Recorded=true;
            _showingAiLine=true;_localAiFallback=fallback;
            try{PresentLine(line,!_showingQuip,null,false);return _aiLine;}
            finally{_showingAiLine=false;_localAiFallback=false;}
        }

        sealed class ChatView
        {
            readonly PetWindow pet;
            internal readonly Window Window;
            readonly AiConversation session=new AiConversation();
            readonly TextBox input;
            readonly StackPanel stream;
            readonly ScrollViewer scroll;
            readonly TextBlock name,model,info;
            readonly Button send,stop,again,clear;
            CancellationTokenSource active;
            int revision;
            string currentKey, lastUsage, pendingQuestion;
            bool closed;
            internal bool Occupied {get{return Window.IsActive || active!=null || input.Text.Length!=0;}}

            internal ChatView(PetWindow owner)
            {
                pet=owner;
                StackPanel original;
                Window=owner.UtilityWindow("UkaDesk · 和"+owner.SpeakerName+"聊天",out original);
                AiId(Window,"chat");
                Window.Width=406;Window.MinWidth=318;
                Window.Height=Math.Min(494,Window.MaxHeight);
                Window.MinHeight=Math.Min(306,Window.MaxHeight);
                Window.SizeToContent=SizeToContent.Manual;
                var root=new DockPanel{Margin=new Thickness(15,13,15,11)};
                Window.Content=root;
                var top=new StackPanel();
                var heading=new DockPanel();
                var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
                owner.UtilityButton(buttons,"人格","ai-personas-open",owner.OpenAiPersonas);
                owner.UtilityButton(buttons,"设置","ai-settings-open",owner.OpenAiSettings);
                DockPanel.SetDock(buttons,Dock.Right);heading.Children.Add(buttons);
                name=AiText(heading,owner.SpeakerName,"chat-name",18,true);
                top.Children.Add(heading);
                model=AiText(top,"","chat-model",12);
                DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
                var bottom=new StackPanel{Margin=new Thickness(0,6,0,0)};
                info=AiText(bottom,"","chat-status",12);
                input=ToolInput("ai-input","消息 · Enter 发送，Shift+Enter 换行",AiConversation.InputLimit);
                input.AcceptsReturn=true;input.TextWrapping=TextWrapping.Wrap;
                input.VerticalContentAlignment=VerticalAlignment.Top;
                input.MinHeight=61;input.MaxHeight=110;input.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                input.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                    if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.None){
                        e.Handled=true;if(!e.IsRepeat && send.IsEnabled)Submit(false);
                    }
                };
                bottom.Children.Add(input);
                var actions=new WrapPanel{Margin=new Thickness(0,8,0,0)};
                send=owner.UtilityButton(actions,"发送","ai-send",()=>Submit(false));
                stop=owner.UtilityButton(actions,"停止生成","ai-stop",Cancel);
                again=owner.UtilityButton(actions,"重新生成","ai-retry",()=>Submit(true));
                clear=owner.UtilityButton(actions,"清空上下文","ai-clear",Clear);
                bottom.Children.Add(actions);
                DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
                stream=new StackPanel{Margin=new Thickness(0,5,6,0)};
                scroll=new ScrollViewer{Content=stream,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false};
                AiId(scroll,"transcript");root.Children.Add(scroll);
                owner.BindAgentPanel(Window,root);AiPrimary(send);
                stop.SetResourceReference(Control.ForegroundProperty,"UkaFocus");
                Window.Closed+=delegate{
                    closed=true;Interrupt();input.Clear();stream.Children.Clear();session.History.Clear();
                    if(pet._aiChat==this){pet._aiChat=null;if(pet._aiLine)pet.DismissBubble();}
                };
                Window.Activated+=delegate{
                    pet.SetPreferencePalette(Window,new MenuPalette(pet,false,true));
                    if(!closed && active==null)Refresh();
                };
                input.TextChanged+=delegate{UpdateActions();};
                if(pet.IsVisible && !double.IsNaN(pet.Left)){
                    var area=pet.CurrentWorkAreaDip();
                    double x=pet.Left-Window.Width-12;
                    if(x<area.Left)x=pet.Left+pet.Width+12;
                    Window.WindowStartupLocation=WindowStartupLocation.Manual;
                    Window.Left=Math.Max(area.Left,Math.Min(x,area.Right-Window.Width));
                    Window.Top=Math.Max(area.Top,Math.Min(pet.Top+pet.Height-Window.Height,area.Bottom-Window.Height));
                }
                Refresh();
            }
            internal void Open(){Window.Show();Focus();}
            internal void Focus(){if(!closed)input.Focus();}
            void UpdateActions()
            {
                send.Visibility=active==null?Visibility.Visible:Visibility.Collapsed;
                stop.Visibility=active==null?Visibility.Collapsed:Visibility.Visible;
                send.IsEnabled=!pet.AiPaused && active==null && !String.IsNullOrWhiteSpace(input.Text);
                again.IsEnabled=!pet.AiPaused && active==null && session.Last!=null && String.IsNullOrWhiteSpace(input.Text);
                clear.IsEnabled=active!=null || session.Last!=null || input.Text.Length>0;
            }
            string Identity(AiOptions options){return pet.AiPersonaKey()+"|"+options.Provider;}
            internal void Refresh()
            {
                try{
                    var o=pet.AiVault.Load();
                    string key=Identity(o);
                    if(currentKey!=null && key!=currentKey){
                        Interrupt();session.History.Clear();input.Clear();lastUsage=null;
                    }
                    currentKey=key;
                    string persona=pet.AiPersonaName();
                    name.Text=persona.StartsWith(pet.SpeakerName+" · ",StringComparison.Ordinal)?persona:pet.SpeakerName+"  ·  "+persona;
                    name.ToolTip=name.Text;
                    name.TextTrimming=TextTrimming.CharacterEllipsis;
                    name.TextWrapping=TextWrapping.NoWrap;
                    model.Text=AiTitle(o.Provider)+"   /   "+AiEffortName(AiEffort(o))+(o.Enabled?"":"   ·   未启用");
                    if(active==null){
                        Render();
                        info.Text=(pet.AiPaused || o.AiPaused)?"AI 已暂停。右键立绘或托盘可恢复。":!o.Enabled?"打开「设置」启用 AI。仍可用右键菜单的「说句话」。":
                            !pet.AiVault.HasKey(o.Provider)?"请先在设置中填写所选服务的密钥。":lastUsage??"Enter 发送   ·   Shift + Enter 换行   ·   关闭即清空";
                    }
                }catch{info.Text="本机 AI 配置不可用。请核对设置。";}
                UpdateActions();
            }
            internal void Clear()
            {
                Interrupt();session.History.Clear();input.Clear();lastUsage=null;
                if(pet._aiLine)pet.DismissBubble();
                Refresh();Focus();
            }
            internal void Pause()
            {
                if(closed)return;
                if(active!=null && input.Text.Length==0 && pendingQuestion!=null)input.Text=pendingQuestion;
                Interrupt();UpdateActions();
            }
            void Interrupt()
            {
                revision++;pendingQuestion=null;
                var c=active;active=null;
                if(c!=null)c.Cancel();
            }
            void Cancel()
            {
                if(active!=null)active.Cancel();
                info.Text="正在停止生成…";
            }
            TextBlock Tile(bool me,string text)
            {
                var p=new StackPanel();
                var speaker=AiText(p,me?"你":pet.SpeakerName+" · AI",null,12,true);
                speaker.SetResourceReference(TextBlock.ForegroundProperty,me?"UkaFocus":"UkaMuted");
                var value=AiText(p,text,null,14);value.SetResourceReference(TextBlock.ForegroundProperty,"UkaText");
                var box=new Border{CornerRadius=new CornerRadius(12),Padding=new Thickness(12,5,12,6),Child=p,
                    Margin=me?new Thickness(30,1,0,8):new Thickness(0,1,30,8)};
                box.SetResourceReference(Border.BackgroundProperty,me?"UkaSelected":"UkaField");
                stream.Children.Add(box);
                return value;
            }
            void Render(bool retry=false)
            {
                stream.Children.Clear();
                for(int i=0;i<session.History.Count-(retry?2:0);i++)
                    Tile(session.History[i].Role=="user",session.History[i].Text);
                if(stream.Children.Count==0 && !retry){
                    var p=new StackPanel();
                    var title=AiText(p,"想和"+pet.SpeakerName+"说点什么？",null,16,true);
                    title.SetResourceReference(TextBlock.ForegroundProperty,"UkaFocus");
                    var hint=AiText(p,"发送时，所选模型会收到当前人格、你输入的内容与最近最多 6 轮对话。请勿输入密钥或敏感资料。",null);
                    hint.SetResourceReference(TextBlock.ForegroundProperty,"UkaMuted");
                    var note=AiText(p,"聊天不写入手账。换人格、换模型或关闭窗口会清空上下文。",null,12);
                    note.SetResourceReference(TextBlock.ForegroundProperty,"UkaMuted");
                    var card=ToolCard(p);card.SetResourceReference(Border.BackgroundProperty,"UkaField");
                    card.SetResourceReference(Border.BorderBrushProperty,"UkaLine");stream.Children.Add(card);
                }
                scroll.ScrollToEnd();
            }

            async void Submit(bool retry)
            {
                if(closed || pet._closing || pet.AiPaused || active!=null)return;
                string question=retry?session.Last:input.Text.Trim();
                if(String.IsNullOrWhiteSpace(question))return;
                if(AiConversation.ContainsSecret(question)){info.Text="内容可能含密钥，请移除后再发送。";return;}
                AiOptions o;string prompt,key;List<AiMessage> messages;AiReservation ticket;
                try{
                    o=pet.AiVault.Load();
                    if(o.AiPaused){info.Text="AI 已暂停。";return;}
                    if(!o.Enabled){info.Text="尚未开启 AI，请在「设置」中启用。";return;}
                    if(Identity(o)!=currentKey){Clear();info.Text="人格或模型已变更，请重新输入。";return;}
                    key=pet.AiVault.GetKey(o.Provider);
                    if(String.IsNullOrWhiteSpace(key)){info.Text="请先在设置中填写当前服务商的 API Key。";return;}
                    prompt=AiConversation.Prompt(pet.AiPersonaPrompt());
                    messages=session.Request(question,retry);
                    if(AiConversation.ContainsSecret(prompt)||prompt.Contains(key) || messages.Exists(m=>m.Text.Contains(key)))
                    {info.Text="内容可能含密钥，请核对人格和消息。";return;}
                    ticket=pet.AiVault.Reserve(o.Provider,AiConversation.Bound(prompt,messages),o.MaxOutputTokens);
                }catch(InvalidOperationException err){info.Text=err.Message;return;}
                catch{info.Text="无法读取设置、人格卡或用量。未发送。";return;}

                pet.PauseForChat();lastUsage=null;
                pendingQuestion=retry?null:question;
                var cts=active=new CancellationTokenSource();
                int operation=++revision,role=pet._roleRevision;
                string owner=currentKey;
                bool invoked=false;AiReply reply=null;
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                var buffer=new StringBuilder();
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(65)};
                Action<string> delta=piece=>{if(!cts.IsCancellationRequested)lock(buffer)buffer.Append(piece);};
                Func<bool> valid=()=>!closed && !pet.AiPaused && !pet._closing && role==pet._roleRevision && revision==operation &&
                    currentKey==owner && pet._aiChat==this;
                try{
                    Render(retry);
                    if(!retry && session.History.Count==0)stream.Children.Clear();
                    Tile(true,question);input.Clear();
                    var answer=Tile(false,"…");AiId(answer,"stream");
                    int size=0;timer.Tick+=delegate{
                        if(!valid() || cts.IsCancellationRequested)return;
                        string raw;
                        lock(buffer){if(size==buffer.Length)return;size=buffer.Length;raw=buffer.ToString();}
                        string cue;
                        string visible=AiConversation.Decode(raw.Replace(key,"[密钥已隐藏]"),false,out cue);
                        if(visible.Length>0){
                            bool end=scroll.ScrollableHeight-scroll.VerticalOffset<25;
                            answer.Text=visible;if(end)scroll.ScrollToEnd();
                            info.Text="正在回复…";
                        }
                    };
                    timer.Start();UpdateActions();scroll.ScrollToEnd();
                    info.Text="正在等待 "+AiTitle(o.Provider)+"…";
                    var running=AiProvider.ChatAsync(AiModel(o.Provider),key,AiEffort(o),prompt,messages,delta,cts.Token,o.MaxOutputTokens);
                    invoked=true;
                    reply=await running;
                    if(!valid())return;
                    cts.Token.ThrowIfCancellationRequested();
                    timer.Stop();
                    string mood;
                    string text=AiConversation.Decode(reply.Text.Replace(key,"[密钥已隐藏]"),true,out mood);
                    if(String.IsNullOrWhiteSpace(text))throw new AiProviderException("没有收到有效正文。");
                    session.Commit(question,text,retry);
                    Render();
                    bool shown=false;
                    try{shown=pet.SayAi(text,mood);}catch{ /* The transcript is the fallback for an unavailable surface. */ }
                    string breakdown="输入 "+reply.InputTokens+
                        (reply.CachedTokens>0?"（含缓存 "+reply.CachedTokens+"）":"")+" / 输出 "+reply.OutputTokens;
                    lastUsage=(shown?"":"仅聊天窗口显示。")+(reply.HasUsage?
                        breakdown+" Token  ·  约 "+AiPrice(AiStorage.Estimate(o.Provider,reply.InputTokens,reply.OutputTokens,reply.CachedTokens)):
                        "未返回用量，保留预估额度。")+"  ·  "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
                    info.Text=lastUsage;
                }
                catch(OperationCanceledException){
                    if(valid())Failure(question,retry,"已停止，未保存未完成的回复。",false);
                }
                catch(AiProviderException ex){if(valid())Failure(question,retry,ex.Message,true);}
                catch{if(valid())Failure(question,retry,"请求失败。请检查网络或密钥。",true);}
                finally{
                    timer.Stop();
                    try{
                        if(!invoked)pet.AiVault.Release(ticket);
                        else if(reply!=null && reply.HasUsage)pet.AiVault.Finish(ticket,reply.InputTokens,reply.OutputTokens,reply.CachedTokens);
                        else pet.AiVault.Finish(ticket,-1,-1,0);
                    }catch{if(valid())info.Text=lastUsage="用量核对失败，保留预估额度。";}
                    if(!closed && revision==operation){active=null;pendingQuestion=null;UpdateActions();if(Window.IsActive)Focus();}
                    cts.Dispose();
                    if(pet._refreshAiUsage!=null)pet._refreshAiUsage();
                }
            }
            void Failure(string question,bool retry,string reason,bool offline)
            {
                Render();
                if(!retry && input.Text.Length==0)input.Text=question;
                info.Text=reason+(offline?" 未自动重试。":"");
                if(offline){
                    string line="信号暂时断了。……我还在这里。";
                    if(pet._who==OriginalId)line="邻座，放映机打了个盹。……我还在这儿。";
                    var tip=AiText(stream,"本地台词 · "+line,null,12);
                    try{pet.SayAi(line,"concern",true);}catch{ /* Never retry a failed generation. */ }
                    tip.SetResourceReference(TextBlock.ForegroundProperty,"UkaMuted");
                    scroll.ScrollToEnd();
                }
            }
        }
    }
}
