using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        const int AiHotkeyId=0x51B;
        Window _aiSetupWindow;
        AiStorage _aiStorage;
        string _aiHotkey="";
        Action _refreshAiUsage;
        static string AiModel(string provider)
        {
            return provider=="openai" ? AiProvider.Astra : AiProvider.DeepSeek;
        }
        static string AiTitle(string provider)
        {
            return provider=="openai" ? "GPT-6.3 Astra" : "DeepSeek V4.1 Flash";
        }
        static string AiEffort(AiOptions o)
        {
            return o.Provider=="openai" ? o.OpenAiEffort : o.DeepSeekEffort;
        }
        static string AiEffortName(string value)
        {
            switch(value)
            {
                case "none": return "关闭思考";
                case "low": return "低 · Low";
                case "medium": return "中 · Medium";
                case "high": return "高 · High";
                case "xhigh": return "更高 · XHigh";
                case "max": return "最高 · Max";
                default:return "默认";
            }
        }
        AiStorage AiVault
        {
            get { return _aiStorage ?? (_aiStorage=new AiStorage(_root)); }
        }

        static void AiId(FrameworkElement value,string name)
        {
            AutomationProperties.SetAutomationId(value,"ai-"+name);
        }
        static TextBlock AiText(Panel panel,string text,string id,int size=13,bool title=false)
        {
            var t=ScheduleText(text,size,title?ScheduleInk:ToolsDim,title);
            t.TextWrapping=TextWrapping.Wrap;t.Margin=new Thickness(0,3,0,5);
            if(id!=null)AiId(t,id);
            panel.Children.Add(t);return t;
        }
        static void AiPrimary(Button b)
        {
            b.SetResourceReference(Control.BackgroundProperty,"UkaSelected");
            b.SetResourceReference(Control.ForegroundProperty,"UkaFocus");
            b.FontWeight=FontWeights.SemiBold;
        }
        static string AiPrice(decimal value)
        {
            return "$"+value.ToString("0.00####",CultureInfo.InvariantCulture);
        }
        bool TryAiShortcut(IntPtr handle,string next)
        {
            if(handle==IntPtr.Zero)return false;
            next=next??"";
            if(next==_aiHotkey)return true;
            if(next.Length>0 && (next.Length!=1 || next[0]<'A' || next[0]>'Z'))return false;
            var old=_aiHotkey;
            if(old!="")UnregisterHotKey(handle,AiHotkeyId);
            _aiHotkey="";
            if(next=="")return true;
            if(RegisterHotKey(handle,AiHotkeyId,0x4003,(uint)next[0])){_aiHotkey=next;return true;}
            if(old!="" && RegisterHotKey(handle,AiHotkeyId,0x4003,(uint)old[0]))_aiHotkey=old;
            return false;
        }
        void StartAiShortcut(IntPtr handle)
        {
            if(_selfTest)return;
            try { TryAiShortcut(handle,AiVault.Load().ChatHotkey); }
            catch { /* Settings can still be opened for repair. */ }
        }
        void OpenAiSettings()
        {
            if(_closing || _selfTest)return;
            if(_aiSetupWindow!=null){BringUtilityForward(_aiSetupWindow);return;}
            try { new AiSettingsView(this).Open(); }
            catch
            {
                _aiSetupWindow=null;
                MessageBox.Show("本机 AI 设置暂时无法读取。为保护原设置，未写入任何内容。","UkaDesk · AI 设置",MessageBoxButton.OK,MessageBoxImage.Information);
            }
        }

        sealed class AiSettingsView
        {
            readonly PetWindow pet;
            readonly AiStorage vault;
            readonly Window win;
            readonly StackPanel body;
            readonly AiOptions options;
            readonly CheckBox enabled;
            readonly ComboBox model,strength,shortcut;
            readonly PasswordBox password;
            readonly TextBox count,budget,tokens;
            readonly TextBlock providerText,secretInfo,usage,status,modelId;
            readonly Button save,test,discover,forget;
            readonly string[] providers={"deepseek","openai"};
            readonly string[] effort;
            readonly string[] letters;
            int selection;
            bool deleting,rendering;
            CancellationTokenSource query;

            public AiSettingsView(PetWindow owner)
            {
                pet=owner;vault=pet.AiVault;options=vault.Load();
                effort=new[]{options.DeepSeekEffort,options.OpenAiEffort};
                selection=options.Provider=="openai"?1:0;
                win=pet.UtilityWindow("UkaDesk · AI 设置",out body);
                win.Width=598;win.MinWidth=426;win.Height=Math.Min(win.MaxHeight,760);win.SizeToContent=SizeToContent.Manual;
                AiId(win,"settings");
                var head=new DockPanel();
                var cards=pet.UtilityButton(head,"人格管理","ai-edit-personas",pet.OpenAiPersonas);
                DockPanel.SetDock(cards,Dock.Right);
                AiText(head,"AI 聊天","settings-title",20,true);
                body.Children.Add(head);
                enabled=new CheckBox{Content="启用 AI 聊天",IsChecked=options.Enabled,Margin=new Thickness(1,5,0,4)};
                enabled.SetResourceReference(Control.ForegroundProperty,"UkaText");
                AiId(enabled,"enable");body.Children.Add(enabled);
                AiText(body,"只有点击发送或重新生成才会提交人格设定和本次对话。不会截图、读取电脑活动或执行操作。",null,12);
                var services=new StackPanel();var card=ToolCard(services,14);card.Margin=new Thickness(0,9,0,10);body.Children.Add(card);
                var modelRow=new Grid();
                modelRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
                modelRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
                var service=new StackPanel{Margin=new Thickness(0,0,10,0)};var reasoning=new StackPanel();Grid.SetColumn(reasoning,1);
                modelRow.Children.Add(service);modelRow.Children.Add(reasoning);services.Children.Add(modelRow);
                AiText(service,"聊天模型",null,13,true);AiText(reasoning,"思考强度",null,13,true);
                model=AppearanceOptions("聊天模型","ai-model",providers.Select(AiTitle),selection);
                strength=AppearanceOptions("思考强度","ai-effort",new string[0],-1);
                service.Children.Add(model);reasoning.Children.Add(strength);
                modelId=AiText(services,"","model-id",12);
                providerText=AiText(services,"","key-label",13,true);
                password=new PasswordBox{MaxLength=4096,Padding=new Thickness(9,7,9,7),Margin=new Thickness(0,3,0,0),MinHeight=33};
                AiId(password,"key");AutomationProperties.SetName(password,"API Key");
                password.SetResourceReference(Control.BackgroundProperty,"UkaCanvas");
                password.SetResourceReference(Control.ForegroundProperty,"UkaText");
                password.SetResourceReference(Control.BorderBrushProperty,"UkaLine");
                password.SetResourceReference(PasswordBox.CaretBrushProperty,"UkaText");
                services.Children.Add(password);
                secretInfo=AiText(services,"","key-status",12);
                var controls=new WrapPanel{Margin=new Thickness(0,5,0,0)};
                test=pet.UtilityButton(controls,"测试连接","ai-test",()=>Probe(false));
                discover=pet.UtilityButton(controls,"获取模型列表","ai-models",()=>Probe(true));
                forget=pet.UtilityButton(controls,"忘记密钥","ai-forget",DeleteKey);
                services.Children.Add(controls);
                AiText(services,"测试只请求官方模型目录，不发送聊天。密钥按当前 Windows 用户加密保存，留空沿用。切换模型前请保存新密钥。",null,12);
                var limits=new StackPanel();
                body.Children.Add(ToolCard(limits,14));
                AiText(limits,"每日用量与限制",null,15,true);
                usage=AiText(limits,"","usage",12);
                var cols=new UniformGrid{Columns=3};
                count=Input(cols,"请求次数","limit-count",options.DailyRequests.ToString());
                budget=Input(cols,"预算（美元）","limit-usd",options.DailyUsd.ToString("0.######",CultureInfo.InvariantCulture));
                tokens=Input(cols,"输出上限","output-limit",options.MaxOutputTokens.ToString());
                limits.Children.Add(cols);
                AiText(limits,"次数与预算由两个模型共用，按本机日期重置，设为 0 即暂停。单次上限 256～8192 Token，包含思考。费用为估算，实际以服务商账单为准。",null,12);
                var keys=new DockPanel{Margin=new Thickness(0,11,0,0)};
                var label=AiText(keys,"聊天快捷键",null,13,true);label.Margin=new Thickness(0,6,13,4);DockPanel.SetDock(label,Dock.Left);
                letters=new[]{""}.Concat(Enumerable.Range(65,26).Select(i=>((char)i).ToString())).ToArray();
                shortcut=AppearanceOptions("聊天快捷键","ai-hotkey",letters.Select(s=>s==""?"关闭":"Ctrl + Alt + "+s),Math.Max(0,Array.IndexOf(letters,options.ChatHotkey)));
                keys.Children.Add(shortcut);body.Children.Add(keys);
                status=AiText(body,"AI 功能默认关闭。未启用时，原来的「说句话」仍可使用。","feedback",13);
                var actions=new WrapPanel{Margin=new Thickness(0,6,0,0)};
                save=pet.UtilityButton(actions,"保存设置","ai-save",Save);
                pet.UtilityButton(actions,"取消","ai-cancel",win.Close);
                body.Children.Add(actions);
                model.SelectionChanged+=delegate{
                    if(model.SelectedIndex<0)return;
                    CancelProbe();selection=model.SelectedIndex;password.Clear();ShowModel();
                    status.Text="已切换模型，保存后生效。切换服务商会清空本次聊天。";
                };
                strength.SelectionChanged+=delegate{
                    if(!rendering && strength.SelectedIndex>=0)effort[selection]=AiProvider.Efforts(AiModel(providers[selection]))[strength.SelectedIndex];
                };
                password.PasswordChanged+=delegate{
                    CancelProbe();deleting=false;forget.Content="忘记密钥";
                    secretInfo.Text=password.Password.Length>0?"新密钥尚未保存，测试连接将使用本次输入。":
                        forget.IsEnabled?"已保存，仅供当前服务商使用。":"还没有密钥。请使用自己的 API Key。";
                };
                win.Closed+=delegate{
                    CancelProbe();password.Clear();
                    pet._refreshAiUsage=null;pet._aiSetupWindow=null;
                };
                win.Activated+=delegate{pet.SetPreferencePalette(win,new MenuPalette(pet,false,true));Stats();};
                pet.BindAgentPanel(win,body);AiPrimary(save);
                ShowModel();Stats();
                if(enabled.IsChecked==true)status.Text="已启用。只在你发送时调用模型。";
                if((options.ChatHotkey??"")!=pet._aiHotkey)status.Text="快捷键未能注册，请换一个字母。";
            }
            TextBox Input(Panel grid,string label,string id,string initial)
            {
                var p=new StackPanel{Margin=new Thickness(0,0,7,0)};AiText(p,label,null,12);
                var b=ToolInput("ai-"+id,label,12);b.Text=initial;b.MinWidth=60;
                p.Children.Add(b);grid.Children.Add(p);return b;
            }
            internal void Open()
            {
                pet._aiSetupWindow=win;pet._refreshAiUsage=Stats;win.Show();
            }
            void ShowModel()
            {
                rendering=true;
                string id=providers[selection],name=AiModel(id);
                var values=AiProvider.Efforts(name);
                strength.ItemsSource=null;strength.ItemsSource=values.Select(AiEffortName).ToArray();
                strength.SelectedIndex=Math.Max(0,Array.IndexOf(values,effort[selection]));rendering=false;
                modelId.Text=name+"    ·    "+(selection==0?"api.deepseek.com":"api.openai.com");
                providerText.Text=(selection==0?"DeepSeek":"OpenAI")+" API Key";
                bool saved=vault.HasKey(id);
                secretInfo.Text=saved?"已保存，仅供当前服务商使用。":"还没有密钥。请使用自己的 API Key。";
                forget.IsEnabled=saved;deleting=false;forget.Content="忘记密钥";
            }
            void Stats()
            {
                try{
                    var u=vault.Today();
                    usage.Text="今日 "+u.Requests+" 次   ·   输入 "+u.InputTokens+" / 输出 "+u.OutputTokens+" Token   ·   约 "+AiPrice(u.CostUsd)
                        +(u.EstimatedRequests>0?"（含 "+u.EstimatedRequests+" 次预留估算）":"");
                }catch{usage.Text="今日用量暂不可用。";}
            }
            void CancelProbe()
            {
                if(query!=null){query.Cancel();query=null;}
                test.IsEnabled=discover.IsEnabled=true;
            }
            async void Probe(bool list)
            {
                if(query!=null)return;
                var cts=query=new CancellationTokenSource();
                try{
                    string id=providers[selection],name=AiModel(id);
                    string key=password.Password.Trim();
                    if(key.Length==0)key=vault.GetKey(id);
                    if(String.IsNullOrWhiteSpace(key)){status.Text="请先填写当前服务商的密钥。";return;}
                    test.IsEnabled=discover.IsEnabled=false;
                    status.Text="正在核对官方模型目录…";
                    if(list){
                        var names=await AiProvider.ListModelsAsync(name,key,cts.Token);
                        if(query==cts)status.Text=names.Length==0?"模型目录为空。":"账号模型（最多显示 12 项）  "+String.Join("、",names.OrderByDescending(n=>n==name).Take(12));
                    }else{
                        bool ok=await AiProvider.TestAsync(name,key,cts.Token);
                        if(query==cts)status.Text=ok?"模型目录中已找到 "+name+"。首次发送可验证生成权限。":"已连接，当前账号的目录中未发现所选模型。";
                    }
                }
                catch(OperationCanceledException){if(query==cts)status.Text="连接检查已停止或超时。";}
                catch(AiProviderException e){if(query==cts)status.Text=e.Message;}
                catch{if(query==cts)status.Text="无法核对模型，请检查密钥或网络。";}
                finally{if(query==cts){query=null;test.IsEnabled=discover.IsEnabled=true;}cts.Dispose();}
            }
            void DeleteKey()
            {
                if(!deleting){forget.Content="确认移除密钥";deleting=true;status.Text="再次点击将立即移除当前服务商的密钥，取消设置不会撤销此操作。";return;}
                try{
                    CancelProbe();
                    string id=providers[selection];vault.ClearKey(id);password.Clear();
                    if(id==options.Provider)pet.AiPersonaChanged();
                    ShowModel();status.Text="本机密钥已移除。";
                }catch{status.Text="无法移除本机密钥。";}
            }
            void Save()
            {
                int times,output;decimal cost;
                if(!Int32.TryParse(count.Text,out times) || times<0 || times>10000 ||
                   !Decimal.TryParse(budget.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out cost) || cost<0 || cost>10000 ||
                   !Int32.TryParse(tokens.Text,out output)||output<256||output>8192)
                {status.Text="请检查额度。次数和美元预算为 0～10000，输出上限为 256～8192。";return;}
                string id=providers[selection],key=password.Password.Trim(),next=letters[Math.Max(0,shortcut.SelectedIndex)];
                try{
                    if(enabled.IsChecked==true && String.IsNullOrWhiteSpace(key) && !vault.HasKey(id))
                    {status.Text="启用前请填写所选服务商的 API Key。";return;}
                }catch{status.Text="本机密钥无法读取。请先核对设置。";return;}
                var handle=new WindowInteropHelper(pet).Handle;
                string old=pet._aiHotkey;
                if(!pet.TryAiShortcut(handle,next)){status.Text="快捷键已被占用，请换一个字母。";return;}
                try{
                    CancelProbe();
                    var nextOptions=new AiOptions{Enabled=enabled.IsChecked==true,Provider=id,DeepSeekEffort=effort[0],OpenAiEffort=effort[1],
                        DailyRequests=times,DailyUsd=cost,MaxOutputTokens=output,ChatHotkey=next};
                    if(key.Length>0)vault.SetKey(id,key);
                    vault.Save(nextOptions);
                    if(id!=options.Provider || !nextOptions.Enabled || key.Length>0)pet.AiPersonaChanged();
                    pet.RefreshAiChat();
                    win.Close();
                }
                catch(InvalidOperationException ex){pet.TryAiShortcut(handle,old);status.Text=ex.Message+(key.Length>0?" 请核对当前密钥状态。":"");}
                catch{pet.TryAiShortcut(handle,old);status.Text="保存失败，请检查本机存储权限并重新核对密钥状态。";}
            }
        }
    }
}
