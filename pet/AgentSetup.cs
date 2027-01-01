using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Result=UkagakaBangumi.AgentSetupService.Result;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        Window _agentSetup;
        bool _setupWriting;

        void OpenAgentSetup()
        {
            if(_agentSetup!=null){BringUtilityForward(_agentSetup);return;}
            if(_closing || _selfTest)return;
            var view=new SetupView(this);
            _agentSetup=view.Window;
            _agentSetup.Show();
            view.Refresh();
        }

        sealed class SetupView
        {
            readonly PetWindow pet;
            internal readonly Window Window;
            readonly ScrollViewer scroll;
            readonly StackPanel body;
            readonly Result[] found=new Result[2];
            readonly string[] notices=new string[2];
            string hooks;
            bool busy;
            int generation;
            const string CodexReview="请打开 Codex 的 Hooks 设置或在 CLI 输入 /hooks，逐项审阅 6 项命令。完成后重新检测，并在新会话中验证。";

            internal SetupView(PetWindow host)
            {
                pet=host;
                StackPanel panel;
                Window=pet.UtilityWindow("UkaDesk · 接入管理",out panel);
                body=panel;
                scroll=(ScrollViewer)Window.Content;
                Window.Width=586;Window.MinWidth=430;
                scroll.SetResourceReference(Control.BackgroundProperty,"UkaCanvas");
                Window.SizeToContent=SizeToContent.Manual;
                Window.Height=Math.Min(646,Window.MaxHeight);Window.MinHeight=Math.Min(385,Window.MaxHeight);
                AutomationProperties.SetAutomationId(Window,"agent-setup");
                Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs args)
                {
                    if(pet._setupWriting && !pet._closing)args.Cancel=true;
                };
                Window.Closed+=delegate{generation++;if(pet._agentSetup==Window)pet._agentSetup=null;};
                Window.Activated+=delegate{pet.SetPreferencePalette(Window,new MenuPalette(pet,false,true));};
                pet.BindAgentPanel(Window,body);
            }
            static string Id(int index){return index==0?"codex":"dsh";}
            bool Current(int work){return generation==work && pet._agentSetup==Window && !pet._closing;}

            TextBlock Line(Panel parent,string content,int size=13,bool bold=false,bool accent=false,string id=null)
            {
                var t=ScheduleText(content,size,accent?ToolsAccent:bold?ScheduleInk:ToolsDim,bold);
                t.TextWrapping=TextWrapping.Wrap;
                t.Margin=new Thickness(0,2,0,4);
                if(id!=null)AutomationProperties.SetAutomationId(t,id);
                parent.Children.Add(t);
                return t;
            }
            Button ActionButton(Panel parent,string text,string id,Action act,bool enabled=true)
            {
                var button=pet.UtilityButton(parent,text,"setup-"+id,act);
                button.IsEnabled=enabled && !busy;
                return button;
            }
            void Draw()
            {
                BindPreferenceBrushes(body);
                foreach(var button in emphasis)
                {
                    button.SetResourceReference(Control.ForegroundProperty,"UkaFocus");
                    button.SetResourceReference(Control.BackgroundProperty,"UkaSelected");
                    button.FontWeight=FontWeights.SemiBold;
                }
                scroll.ScrollToTop();
            }
            readonly List<Button> emphasis=new List<Button>();
            void Reset()
            {
                body.Children.Clear();emphasis.Clear();
            }
            void Pending(string title)
            {
                busy=true;Reset();
                Line(body,"接入管理",20,true);
                Line(body,title,14,false,true,"setup-busy");
                Draw();
            }
            internal async void Refresh()
            {
                if(busy)return;
                Array.Clear(notices,0,notices.Length);
                int seq=++generation;
                Pending("正在检测本机客户端和现有登记…");
                try
                {
                    var a=Task.Run(()=>AgentSetupService.Inspect(pet._root,true));
                    var b=Task.Run(()=>AgentSetupService.Inspect(pet._root,false));
                    var pair=await Task.WhenAll(a,b);
                    if(!Current(seq))return;
                    found[0]=pair[0];found[1]=pair[1];
                    hooks=found[0].Registered && found[0].Problem==null ? await AgentHookCheck.DiagnoseAsync() : null;
                    if(Current(seq)){busy=false;Overview();}
                }
                catch {if(Current(seq))Error();}
            }
            void Error()
            {
                busy=false;Reset();
                Line(body,"暂时无法检测接入状态",17,true);
                Line(body,"请确认文件完整、客户端已安装，再重新检测。");
                ActionButton(body,"重新检测","refresh",Refresh);Draw();
            }
            void Overview()
            {
                Reset();
                var header=new DockPanel();
                var refresh=ActionButton(header,"重新检测","refresh",Refresh);
                DockPanel.SetDock(refresh,Dock.Right);
                Line(header,"接入管理",20,true);
                body.Children.Add(header);
                Line(body,"按需选择客户端。检测不改接入配置，每次变更前都会自动备份。");
                Card(0);Card(1);
                var status=Line(body,"只在本机转发状态。关闭提醒可回到「Agent 动态」选择停用。",12,false,false,"setup-feedback");
                status.Margin=new Thickness(1,10,0,4);
                var bar=new WrapPanel{Margin=new Thickness(0,7,0,0)};
                ActionButton(bar,"测试气泡","test",delegate{
                    status.Text=pet.ShowAgentLine(new AgentNotice[0])?
                        "已请角色试说一句。真实接入请从客户端另开任务验证。":"请先显示立绘并收起其他气泡，然后重试。";
                });
                ActionButton(bar,"接入帮助","help",Help);
                ActionButton(bar,"完成","close",()=>Window.Close());
                body.Children.Add(bar);
                Draw();
            }
            void Card(int index)
            {
                var r=found[index];string key=Id(index);
                var content=new StackPanel();
                var card=ToolCard(content,13);
                card.Margin=new Thickness(0,9,0,2);
                body.Children.Add(card);
                var heading=new DockPanel();
                content.Children.Add(heading);
                string state=!r.Found?"未检测到":r.Problem!=null?"需要检查":r.Disabled?"插件已停用":
                    r.Configured?(r.Codex?"已登记 6/6":"插件已登记"):r.Registered?"需要修复":"未配置";
                if(r.Codex && r.Configured && r.Problem==null && hooks!=null)
                {
                    if(hooks.Contains("项待信任"))state="6/6 登记 · 待审阅";
                    else if(hooks.Contains("项已停用"))state="6/6 登记 · 有停用项";
                    else if(hooks.Contains("已启用且受信任"))state="已接入 6/6";
                }
                if(!r.Codex && r.Problem!=null && r.Problem.Contains("启动一次"))state="待初始化";
                var badge=Line(heading,state,13,true,true,"setup-"+key+"-status");
                DockPanel.SetDock(badge,Dock.Right);
                var title=Line(heading,r.Codex?"Codex":"DeepSeek Harness",16,true);
                title.ToolTip=r.App;
                string status;
                if(r.Problem!=null)status=r.Problem;
                else if(r.Codex){
                    status=r.Registered ? hooks??"尚未核对信任，请点「重新检测」。":
                        "同步提问与回复提醒需要登记 6 项 Hooks，信任由你在 Codex 中确认。";
                    if(r.Configured && hooks!=null && hooks.Contains("项待信任"))
                        status=hooks.Split('。')[0]+"。请在 Codex 的 Hooks 设置或 CLI 的 /hooks 中审阅。";
                    if(r.Reused)status+=" 已沿用有效的旧路径，请保留对应运行目录。";
                }else{
                    long seen;
                    bool connected=pet._agentLastSeen.TryGetValue("dsh",out seen)&&AgentNow()-seen<100000;
                    status=r.Disabled?"插件在 dsh 中已停用，保留原设置。":r.Configured?
                        (connected && r.Running?"已收到桌面插件的连接信号。":"启动或重新打开桌面版后，在「Agent 动态」查看连接信号。"):
                        "通过桌面插件接收提问、权限等待和任务结束提醒。";
                    if(r.Running && !r.Configured)status+=" 请先完全退出 dsh（含托盘），再重新检测。";
                }
                Line(content,status,13,false,false,"setup-"+key+"-detail");
                if(pet._agentModes[key]==3)Line(content,"当前来源已停用。可在「Agent 动态」重新开启。",12,true,true);
                else if(r.Codex)Line(content,"异步提问监听"+(pet._asyncQuestionsEnabled?"已开启":"已关闭")+"，可独立使用。",12);
                if(!String.IsNullOrEmpty(notices[index]))Line(content,notices[index],12,true,true,"setup-"+key+"-result");
                if(r.Problem!=null)return;
                var actions=new WrapPanel{Margin=new Thickness(0,6,0,0)};
                content.Children.Add(actions);
                bool writable=!r.Running&&!r.Disabled;
                if(!r.Configured && !r.Disabled)
                    emphasis.Add(ActionButton(actions,r.Registered?"修复接入":"一键配置",key+"-install",()=>Review(index,"Install"),writable));
                if(r.Registered)
                    ActionButton(actions,"移除",key+"-remove",()=>Review(index,"Uninstall"),writable);
                if(r.Latest!=null)
                    ActionButton(actions,"恢复备份",key+"-restore",()=>Review(index,"Rollback"),writable&&r.CanRestore);
                ActionButton(actions,"查看详情",key+"-details",()=>Review(index,null));
                if(r.Running && r.Configured)Line(content,"完全退出 dsh 并重新检测后才能移除或恢复。",12);
                else if(r.Latest!=null && !r.CanRestore)Line(content,"最近备份与当前文件不匹配，已暂停恢复以保留后续修改。",12);
            }
            static string Verb(string action)
            {
                return action=="Install"?"配置":action=="Uninstall"?"移除":action=="Rollback"?"恢复":"接入详情";
            }
            void Review(int index,string action)
            {
                if(busy)return;
                var r=found[index];
                Reset();
                Line(body,Verb(action)+"  ·  "+(r.Codex?"Codex":"DeepSeek Harness"),19,true);
                Line(body,action=="Rollback"?"将恢复最近一次变更前的接入配置。若此后有其他修改，恢复会停止。":
                    action=="Uninstall"?"只移除 UkaDesk 在该客户端的接入，桌宠设置及其他插件保持原样。":
                    action=="Install"?(r.Codex?"将登记 6 项命令，保留其他 Hooks 和通知配置。请将便携目录留在当前位置。":
                        "将安装桌面通知插件，并在 desktop 配置中登记。请确认 dsh 已完全退出。"):
                        "以下为本机检测结果。只在原应用中处理问题和授权。");
                var content=new StackPanel();
                var card=ToolCard(content,13);
                card.Margin=new Thickness(0,10,0,10);body.Children.Add(card);
                Line(content,"检测到的程序",12,true,true);
                Line(content,r.App,12);
                Line(content,"接入文件",12,true,true);
                Line(content,r.File,12,false,false,"setup-target");
                if(r.Codex){
                    if(!String.IsNullOrEmpty(r.Command)){
                        Line(content,action=="Install"?"计划使用的命令":r.Registered?"登记命令":"可用命令",12,true,true);
                        Line(content,r.Command,12,false,false,"setup-command");
                    }
                    if(r.OtherStop)Line(content,"检测到其他 Stop 处理器。若它要求继续工作，完成提醒可能提前。",12);
                }else{
                    Line(content,"插件文件",12,true,true);
                    Line(content,Path.Combine(r.Profile,"ukadesk-agent-events","index.mjs"),12);
                }
                Line(content,action=="Rollback"?"将恢复的备份":"备份位置",12,true,true);
                Line(content,r.Latest!=null && action!="Install" && action!="Uninstall"?Path.Combine(r.BackupDir,r.Latest):r.BackupDir,12);
                if(r.Codex)Line(body,action=="Uninstall"?"移除不会改写 Codex 信任设置。异步监听可单独关闭。":CodexReview);
                else Line(body,"仅支持已验证版本的桌面端。配置后重新启动 dsh。");
                var bar=new WrapPanel{Margin=new Thickness(0,12,0,0)};
                if(action!=null)emphasis.Add(ActionButton(bar,"确认"+Verb(action),"confirm",()=>Apply(index,action,r)));
                ActionButton(bar,action==null?"返回":"取消","back",Overview);
                body.Children.Add(bar);Draw();
            }
            async void Apply(int index,string action,Result r)
            {
                if(busy||pet._setupWriting||!Current(generation))return;
                int seq=++generation;
                pet._setupWriting=true;
                Pending("正在核对文件、备份并"+Verb(action)+"。请稍候…");
                try
                {
                    Result updated=await Task.Run(()=>AgentSetupService.Apply(pet._root,r,action));
                    if(!Current(seq))return;
                    notices[index]=updated.Problem!=null?null:updated.Changed?
                        (Verb(action)+"完成，已自动备份。"+(r.Codex && updated.Registered?"审阅后请重新检测。":
                            !r.Codex?"请重新打开 dsh。":"")):"配置已符合要求，没有写入。";
                    found[index]=updated;
                    if(updated.Codex)hooks=updated.Problem==null && updated.Registered ? await AgentHookCheck.DiagnoseAsync() : null;
                    if(Current(seq)){busy=false;Overview();}
                }
                catch {if(Current(seq))Error();}
                finally{pet._setupWriting=false;}
            }
            void Help()
            {
                Reset();
                Line(body,"首次接入",20,true);
                Line(body,"01   确认目录",15,true,true);
                Line(body,"将 Windows 便携包完整解压到打算长期使用的本机目录。使用同一 Windows 账户启动 UkaDesk 与所需客户端。");
                Line(body,"02   选择来源",15,true,true);
                Line(body,"Codex 的异步问题可单独监听本地新增事件。同步提问和完成提醒请配置 Hooks。"+CodexReview);
                Line(body,"dsh 请先正常打开一次桌面版，再完全退出。配置成功后重新打开，查看最近连接信号。支持 0.3.0-rc.3 桌面版。");
                Line(body,"03   验证提醒",15,true,true);
                Line(body,"手动测试只验证角色气泡。实际提问需等待约 10 秒，后台模式请切到其他应用。正常结束不足 1 分钟默认仅记录。");
                Line(body,"迁移或移除",15,true,true);
                Line(body,"先在旧目录移除接入，再从新目录重新配置。移除前自动备份。若其他程序更改了配置，请保留当前文件并检查差异。");
                ActionButton(body,"返回","back",Overview);Draw();
            }
        }
    }
}
