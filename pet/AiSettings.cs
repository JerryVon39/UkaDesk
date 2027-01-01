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
        bool BindAiPair(IntPtr handle,string chat,string shot)
        {
            if(_aiHotkey!="")UnregisterHotKey(handle,AiHotkeyId);
            if(_snapshotHotkey!="")UnregisterHotKey(handle,SnapshotHotkeyId);
            _aiHotkey=_snapshotHotkey="";
            if(chat!="" && RegisterHotKey(handle,AiHotkeyId,0x4003,(uint)chat[0]))_aiHotkey=chat;
            if(shot!="" && RegisterHotKey(handle,SnapshotHotkeyId,0x4003,(uint)shot[0]))_snapshotHotkey=shot;
            return _aiHotkey==chat && _snapshotHotkey==shot;
        }
        bool TryAiPair(IntPtr handle,string chat,string shot)
        {
            if(handle==IntPtr.Zero || (chat!="" && chat==shot))return false;
            if(_aiHotkey==chat && _snapshotHotkey==shot)return true;
            string oldChat=_aiHotkey,oldShot=_snapshotHotkey;
            if(BindAiPair(handle,chat,shot))return true;
            BindAiPair(handle,oldChat,oldShot);return false;
        }
        void StartAiShortcut(IntPtr handle)
        {
            if(_selfTest || handle==IntPtr.Zero)return;
            try{
                var o=AiVault.Load();
                BindAiPair(handle,o.ChatHotkey,o.SnapshotHotkey);
            }catch{ /* Settings can still be opened for repair. */ }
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

        sealed partial class AiSettingsView
        {
            readonly PetWindow pet;
            readonly AiStorage vault;
            readonly Window win;
            readonly AiOptions options;
            readonly CheckBox enabled,quipEnabled;
            readonly TextBox interval,chance,stable,cooldown,daily,minChars,maxChars,quipTokens,readSeconds,quiet,rules;
            readonly TextBlock quipStatus,quipUsage;
            readonly Button preview;
            readonly StackPanel quips;
            readonly ScrollViewer scroll;
            readonly ComboBox model,strength,quipModel,quipStrength,shortcut,shotShortcut;
            readonly Button power;
            readonly TextBox count,budget,tokens;
            readonly TextBlock providerText,secretInfo,usage,status,modelId,forecast,reserved,legacy;
            readonly Button save,test,discover,forget;
            readonly string[] providers={"deepseek","openai"};
            readonly string[] services={"DeepSeek","OpenAI"};
            readonly string[] effort,quipEffort,letters;
            readonly PasswordBox[] drafts=new PasswordBox[2];
            readonly Button[] keyTabs=new Button[2];
            readonly TextBlock[] breakdown=new TextBlock[2];
            readonly bool[] saved=new bool[2];
            int selection,quipSelection,keySelection;
            bool deleting,rendering,closed;
            CancellationTokenSource query;

            public AiSettingsView(PetWindow owner)
            {
                pet=owner;vault=pet.AiVault;options=vault.Load();
                effort=new[]{options.DeepSeekEffort,options.OpenAiEffort};
                quipEffort=new[]{options.QuipDeepSeekEffort,options.QuipOpenAiEffort};
                selection=options.Provider=="openai"?1:0;
                quipSelection=options.QuipProvider=="openai"?1:0;
                StackPanel body;
                win=pet.UtilityWindow("UkaDesk · AI 设置",out body);
                win.Width=646;win.MinWidth=490;
                win.Height=Math.Min(win.MaxHeight,758);win.MinHeight=Math.Min(win.MaxHeight,410);
                win.SizeToContent=SizeToContent.Manual;
                AiId(win,"settings");
                scroll=(ScrollViewer)win.Content;win.Content=null;
                var root=new DockPanel();win.Content=root;
                var head=new DockPanel{Margin=new Thickness(18,13,12,4)};
                var foot=new StackPanel{Margin=new Thickness(18,2,18,8)};
                DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
                DockPanel.SetDock(foot,Dock.Bottom);root.Children.Add(foot);
                body.Margin=new Thickness(17,2,17,4);root.Children.Add(scroll);
                var cards=pet.UtilityButton(head,"人格管理","ai-edit-personas",pet.OpenAiPersonas);
                DockPanel.SetDock(cards,Dock.Right);
                var go=pet.UtilityButton(head,"用量与预算","ai-go-usage",()=>scroll.ScrollToBottom());
                DockPanel.SetDock(go,Dock.Right);
                var visionJump=pet.UtilityButton(head,"截图范围","ai-go-vision",ShowVision);
                DockPanel.SetDock(visionJump,Dock.Right);
                var jump=pet.UtilityButton(head,"吐槽频率","ai-go-quip",ShowQuips);
                DockPanel.SetDock(jump,Dock.Right);
                AiText(head,"AI 设置","settings-title",18,true);
                var switches=new WrapPanel();
                power=pet.UtilityButton(switches,"暂停 AI","ai-power",pet.ToggleAiPaused);
                power.Margin=new Thickness(0,0,14,2);
                enabled=pet.CompanionOption(switches,"启用 AI 聊天","ai-enable",options.Enabled,delegate{});
                enabled.Margin=new Thickness(1,5,25,5);
                quipEnabled=pet.CompanionOption(switches,"自动吐槽","ai-quip-enable",options.QuipEnabled,delegate(bool on){
                    if(status!=null)status.Text=on?"保存后开始按设定观察前台活动，并可能产生 API 费用。":"保存后停止定时吐槽，仍可主动截图。";
                    UpdatePreview();
                });
                body.Children.Add(switches);
                AiText(body,"关闭自动吐槽仍可右键立绘或托盘点「截图吐槽」。暂停 AI 会同时停用聊天、自动吐槽、手动截图和连接测试，保留原设置。","quip-note",12);

                var models=Card(body);
                ModelRow(models,"聊天模型","聊天思考强度","",selection,out model,out strength);
                ModelRow(models,"吐槽模型","吐槽思考强度","quip-",quipSelection,out quipModel,out quipStrength);
                model.SelectionChanged+=delegate{
                    if(model.SelectedIndex<0)return;
                    selection=model.SelectedIndex;
                    ShowEffort(strength,selection,effort);
                    ShowKey(selection);
                    status.Text=providers[selection]!=options.Provider?"保存后切换聊天模型，并清空本次聊天。":"保存后生效。";
                };
                quipModel.SelectionChanged+=delegate{
                    if(quipModel.SelectedIndex<0)return;
                    quipSelection=quipModel.SelectedIndex;
                    ShowEffort(quipStrength,quipSelection,quipEffort);
                };
                strength.SelectionChanged+=delegate{
                    if(!rendering && strength.SelectedIndex>=0)effort[selection]=AiProvider.Efforts(AiModel(providers[selection]))[strength.SelectedIndex];
                };
                quipStrength.SelectionChanged+=delegate{
                    if(!rendering && quipStrength.SelectedIndex>=0)quipEffort[quipSelection]=AiProvider.Efforts(AiModel(providers[quipSelection]))[quipStrength.SelectedIndex];
                };

                var access=Card(body);
                var tabs=new UniformGrid{Columns=2};
                access.Children.Add(tabs);
                var keyHeader=new DockPanel();
                providerText=AiText(keyHeader,"","key-label",13,true);DockPanel.SetDock(providerText,Dock.Left);
                modelId=AiText(keyHeader,"","model-id",12);modelId.TextAlignment=TextAlignment.Right;
                access.Children.Add(keyHeader);
                // Separate masked drafts survive tab and model changes. Saved keys
                // are never copied into the editor, including on window activation.
                for(int i=0;i<providers.Length;i++){
                    int index=i;
                    saved[i]=vault.HasKey(providers[i]);
                    keyTabs[i]=pet.UtilityButton(tabs,services[i],"ai-key-"+providers[i],()=>ShowKey(index));
                    if(i==1)keyTabs[i].Margin=new Thickness(0,0,0,6);
                    var box=drafts[i]=new PasswordBox{MaxLength=4096,Padding=new Thickness(9,7,9,7),MinHeight=33};
                    AutomationProperties.SetName(box,services[i]+" API Key");
                    box.SetResourceReference(Control.BackgroundProperty,"UkaCanvas");
                    box.SetResourceReference(Control.ForegroundProperty,"UkaText");
                    box.SetResourceReference(Control.BorderBrushProperty,"UkaLine");
                    box.SetResourceReference(PasswordBox.CaretBrushProperty,"UkaText");
                    box.PasswordChanged+=delegate{
                        if(closed || rendering)return;
                        CancelProbe();UpdateKeys();
                        status.Text=HasDraft(index)?"点「保存设置」后保存所有已填写的密钥。":"留空会沿用已保存的密钥。";
                    };
                    access.Children.Add(box);
                }
                secretInfo=AiText(access,"","key-status",12);
                var controls=new WrapPanel{Margin=new Thickness(0,4,0,0)};
                test=pet.UtilityButton(controls,"测试连接","ai-test",()=>Probe(false));
                discover=pet.UtilityButton(controls,"获取模型列表","ai-models",()=>Probe(true));
                forget=pet.UtilityButton(controls,"忘记密钥","ai-forget",DeleteKey);
                access.Children.Add(controls);
                AiText(access,"按当前 Windows 用户加密保存。测试只查询所选服务商的模型目录，不发送对话。",null,12);

                quips=Card(body);
                var quipHead=new DockPanel();quips.Children.Add(quipHead);
                preview=pet.UtilityButton(quipHead,"试吐槽","ai-quip-preview",delegate{
                    pet.PreviewQuip();Stats();
                });
                DockPanel.SetDock(preview,Dock.Right);
                var review=pet.UtilityButton(quipHead,"本次记录","ai-quip-review",pet.OpenQuipReview);
                DockPanel.SetDock(review,Dock.Right);
                var defaults=pet.UtilityButton(quipHead,"默认频率","ai-quip-defaults",DefaultFrequency);
                defaults.ToolTip="还原间隔、概率、每日上限、前台停留和重复冷却。点击保存后生效。";
                DockPanel.SetDock(defaults,Dock.Right);
                AiText(quipHead,"主动吐槽",null,15,true);
                quipStatus=AiText(quips,"","quip-status",13,true);
                AiText(quips,"这里试用自动吐槽，6 秒后按已保存的设置调用 API。要立即截图，请用右键菜单或在「截图范围」设置快捷键。",null,12);
                BuildQuipMode();
                var controlsGrid=new UniformGrid{Columns=3};
                interval=Input(controlsGrid,"间隔（秒）","quip-interval",options.QuipIntervalSeconds.ToString());
                chance=Input(controlsGrid,"触发概率（%）","quip-chance",options.QuipChance.ToString());
                daily=Input(controlsGrid,"每日上限（次）","quip-daily",options.QuipDailyLimit.ToString());
                stable=Input(controlsGrid,"前台停留（秒）","quip-stable",options.QuipStableSeconds.ToString());
                cooldown=Input(controlsGrid,"重复冷却（秒）","quip-cooldown",options.QuipCooldownSeconds.ToString());
                quiet=Input(controlsGrid,"安静时段","quip-quiet",options.QuipQuiet);
                quiet.ToolTip="例如 23:00-08:00，留空表示不限时段";
                minChars=Input(controlsGrid,"最短（字）","quip-min",options.QuipMinChars.ToString());
                maxChars=Input(controlsGrid,"最长（字）","quip-max",options.QuipMaxChars.ToString());
                quipTokens=Input(controlsGrid,"输出上限（Token）","quip-tokens",options.QuipMaxTokens.ToString());
                quips.Children.Add(controlsGrid);
                var readRow=new Grid{Margin=new Thickness(0,6,0,6)};
                readRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(170)});
                readRow.ColumnDefinitions.Add(new ColumnDefinition());
                readSeconds=Input(readRow,"吐槽停留（秒）","quip-reading",options.QuipReadSeconds.ToString());
                var readHint=AiText(readRow,"打字结束后再计时，5～120 秒。长句自动延长，鼠标悬停可继续读。固定气泡或全局常驻优先。","reading-hint",12);
                Grid.SetColumn(readHint,1);readHint.VerticalAlignment=VerticalAlignment.Center;
                quips.Children.Add(readRow);
                AiText(quips,"间隔最短 30 秒。随机模式按概率尝试，显示后同一应用进入冷却。定时模式忽略概率和冷却。安静时段可跨夜，例如 23:00-08:00，留空不限。字数可设 4～120，输出上限 128～4096 Token，含思考。",null,12);
                AiText(quips,"应用规则",null,13,true);
                AiText(quips,"每行填进程名和间隔秒数。例如 chrome=0 禁用浏览器，code=300 每 5 分钟尝试一次。可带 .exe 后缀，最多 64 条。",null,12);
                rules=ToolInput("ai-quip-rules","应用规则，每行一个进程名和间隔秒数",8192);
                rules.AcceptsReturn=true;rules.VerticalContentAlignment=VerticalAlignment.Top;
                rules.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                rules.TextWrapping=TextWrapping.Wrap;rules.MinHeight=62;rules.MaxHeight=118;
                rules.Text=options.QuipRules;quips.Children.Add(rules);

                BuildVision(body);
                var limits=Card(body);
                AiText(limits,"每日预算",null,15,true);
                var cols=new UniformGrid{Columns=3};
                count=Input(cols,"请求次数","limit-count",options.DailyRequests.ToString());
                budget=Input(cols,"预算（美元）","limit-usd",options.DailyUsd.ToString("0.######",CultureInfo.InvariantCulture));
                tokens=Input(cols,"聊天输出上限","output-limit",options.MaxOutputTokens.ToString());
                limits.Children.Add(cols);
                AiText(limits,"聊天与吐槽共用总次数和预算，本机零点重置，任一设为 0 即暂停。聊天输出上限为 256～8192 Token，含思考。",null,12);

                var stats=Card(body);
                AiText(stats,"今日用量",null,15,true);
                usage=AiText(stats,"","usage",13,true);
                forecast=AiText(stats,"","usage-forecast",13,true);
                AiText(stats,"30 天参考按当天已核算支出外推。每日额度不是包月额度，图片也计入输入。",null,12);
                reserved=AiText(stats,"","usage-reserved",12);
                quipUsage=AiText(stats,"","usage-quips",12);
                for(int i=0;i<providers.Length;i++){
                    breakdown[i]=AiText(stats,"","usage-"+providers[i],12);
                    breakdown[i].Margin=new Thickness(0,7,0,2);
                }
                legacy=AiText(stats,"","usage-legacy",12);
                AiText(stats,"吐槽已计入各模型和合计，缓存命中已含在输入中。参考费用按标准价或高峰价估算，实际以账单为准。",null,12);

                var keys=new DockPanel{Margin=new Thickness(0,4,0,0)};
                var label=AiText(keys,"聊天快捷键",null,13,true);label.Margin=new Thickness(0,6,13,4);DockPanel.SetDock(label,Dock.Left);
                letters=new[]{""}.Concat(Enumerable.Range(65,26).Select(i=>((char)i).ToString())).ToArray();
                shortcut=AppearanceOptions("聊天快捷键","ai-hotkey",letters.Select(s=>s==""?"关闭":"Ctrl + Alt + "+s),Math.Max(0,Array.IndexOf(letters,options.ChatHotkey)));
                keys.Children.Add(shortcut);body.Children.Add(keys);
                var shotKeys=new DockPanel{Margin=new Thickness(0,5,0,0)};
                var shotLabel=AiText(shotKeys,"截图吐槽快捷键",null,13,true);shotLabel.Margin=new Thickness(0,6,13,4);
                DockPanel.SetDock(shotLabel,Dock.Left);
                shotShortcut=AppearanceOptions("截图吐槽快捷键","ai-shot-hotkey",letters.Select(s=>s==""?"关闭":"Ctrl + Alt + "+s),Math.Max(0,Array.IndexOf(letters,options.SnapshotHotkey)));
                shotKeys.Children.Add(shotShortcut);vision.Children.Add(shotKeys);
                AiText(vision,"截图快捷键默认关闭。按下后直接把已授权的前台画面发给吐槽模型，不逐次确认。",null,12);

                var feedback=new StackPanel();
                status=AiText(feedback,"AI 聊天已关闭。仍可使用本地「说句话」。","feedback",13);
                foot.Children.Add(new ScrollViewer{Content=feedback,MaxHeight=63,Focusable=false,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
                var actions=new WrapPanel{Margin=new Thickness(0,5,0,0)};
                save=pet.UtilityButton(actions,"保存设置","ai-save",Save);
                pet.UtilityButton(actions,"取消","ai-cancel",win.Close);
                foot.Children.Add(actions);
                win.Closed+=delegate{
                    EndVisionSettings();
                    closed=true;CancelProbe();foreach(var box in drafts)box.Clear();
                    pet._refreshAiUsage=null;pet._aiSetupWindow=null;pet._syncAiPower=null;pet._visionHelp=null;
                };
                win.Activated+=delegate{pet.SetPreferencePalette(win,new MenuPalette(pet,false,true));Stats();};
                pet.BindAgentPanel(win,root);AiPrimary(save);
                enabled.SetResourceReference(Control.ForegroundProperty,"UkaText");
                quipEnabled.SetResourceReference(Control.ForegroundProperty,"UkaText");
                FinishVisionSettings();
                forecast.SetResourceReference(TextBlock.ForegroundProperty,"UkaFocus");
                quipStatus.SetResourceReference(TextBlock.ForegroundProperty,"UkaFocus");
                foreach(var box in new[]{interval,chance,stable,cooldown,daily,minChars,maxChars,quipTokens,readSeconds,quiet,rules})
                    box.TextChanged+=delegate{UpdatePreview();};
                quipModel.SelectionChanged+=delegate{UpdatePreview();};
                quipStrength.SelectionChanged+=delegate{UpdatePreview();};
                ShowEffort(strength,selection,effort);ShowEffort(quipStrength,quipSelection,quipEffort);
                ShowKey(selection);Stats();
                pet._syncAiPower=SyncPower;
                pet._visionHelp=delegate(string why){ShowVision();status.Text=why;};
                SyncPower();
                if(options.ChatHotkey!=pet._aiHotkey || options.SnapshotHotkey!=pet._snapshotHotkey)status.Text="快捷键未能注册，请换一个字母。";
            }
            void SyncPower()
            {
                bool paused=pet.AiPaused;
                power.Content=paused?"恢复 AI":"暂停 AI";
                AutomationProperties.SetName(power,power.Content.ToString());
                if(paused){
                    CancelProbe();
                    if(inspectCancel!=null)inspectCancel.Cancel();
                    if(viewer!=null)viewer.Close();
                }
                test.IsEnabled=discover.IsEnabled=!paused && query==null;
                inspect.IsEnabled=!paused && visionMode.SelectedIndex>0 && inspectCancel==null;
                status.Text=paused?"AI 已暂停。恢复时继续使用已保存的设置，不补发暂停期间的请求。":
                    options.QuipEnabled?"自动吐槽已启用。点「吐槽频率」查看状态。":
                    options.VisionMode==2?"自动吐槽已关闭，可按需截图吐槽。":"自动吐槽已关闭。请在「截图范围」配置手动传图。";
                UpdatePreview();UpdateQuipClock();
            }
            void DefaultFrequency()
            {
                var o=new AiOptions();strict.IsChecked=false;
                interval.Text=o.QuipIntervalSeconds.ToString();chance.Text=o.QuipChance.ToString();
                daily.Text=o.QuipDailyLimit.ToString();stable.Text=o.QuipStableSeconds.ToString();
                cooldown.Text=o.QuipCooldownSeconds.ToString();
                status.Text="间隔、概率、每日上限、停留和冷却已恢复默认值，保存后生效。";
            }
            void ShowQuips()
            {
                scroll.UpdateLayout();
                var card=(FrameworkElement)quips.Parent;
                scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+card.TranslatePoint(new Point(0,0),scroll).Y-4));
            }
            void UpdatePreview()
            {
                if(preview==null)return;
                bool ready=!pet.AiPaused && VisionUnchanged() && userFocus!=null && (userFocus.IsChecked==true)==options.QuipUserFocus && continuity!=null && (continuity.IsChecked==true)==options.QuipContinuity && options.QuipEnabled && quipEnabled.IsChecked==true && saved[quipSelection] &&
                    providers[quipSelection]==options.QuipProvider && !HasDraft(quipSelection) &&
                    quipEffort[quipSelection]==(quipSelection==0?options.QuipDeepSeekEffort:options.QuipOpenAiEffort) &&
                    interval.Text==options.QuipIntervalSeconds.ToString() && chance.Text==options.QuipChance.ToString() &&
                    stable.Text==options.QuipStableSeconds.ToString() && cooldown.Text==options.QuipCooldownSeconds.ToString() &&
                    daily.Text==options.QuipDailyLimit.ToString() && quipTokens.Text==options.QuipMaxTokens.ToString() && readSeconds.Text==options.QuipReadSeconds.ToString() &&
                    minChars.Text==options.QuipMinChars.ToString() && maxChars.Text==options.QuipMaxChars.ToString() &&
                    quiet.Text==options.QuipQuiet && rules.Text.Replace("\r\n","\n")==options.QuipRules.Replace("\r\n","\n");
                preview.IsEnabled=ready;
                preview.ToolTip=ready?"6 秒后按当前活动发起一次吐槽请求":"请先启用吐槽、保存设置并重新打开窗口。";
            }
            static StackPanel Card(Panel parent)
            {
                var content=new StackPanel();var card=ToolCard(content,13);
                card.Margin=new Thickness(0,4,0,6);parent.Children.Add(card);return content;
            }
            void ModelRow(Panel parent,string label,string reasoning,string prefix,int index,out ComboBox chooser,out ComboBox level)
            {
                var row=new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
                var left=new StackPanel{Margin=new Thickness(0,0,10,0)};var right=new StackPanel();Grid.SetColumn(right,1);
                row.Children.Add(left);row.Children.Add(right);parent.Children.Add(row);
                AiText(left,label,null,13,true);AiText(right,reasoning,null,13,true);
                chooser=AppearanceOptions(label,"ai-"+prefix+"model",providers.Select(AiTitle),index);
                level=AppearanceOptions(reasoning,"ai-"+prefix+"effort",new string[0],-1);
                left.Children.Add(chooser);right.Children.Add(level);
            }
            void ShowEffort(ComboBox chooser,int index,string[] choices)
            {
                rendering=true;
                var values=AiProvider.Efforts(AiModel(providers[index]));
                chooser.ItemsSource=values.Select(AiEffortName).ToArray();
                chooser.SelectedIndex=Math.Max(0,Array.IndexOf(values,choices[index]));
                rendering=false;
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
            bool HasDraft(int index)
            {
                using(var value=drafts[index].SecurePassword)return value.Length>0;
            }
            void ShowKey(int index)
            {
                CancelProbe();keySelection=index;UpdateKeys();
                status.Text="正在编辑 "+services[index]+" 密钥。切换密钥页不会改变所选模型。";
            }
            void UpdateKeys()
            {
                for(int i=0;i<providers.Length;i++){
                    bool active=i==keySelection;
                    drafts[i].Visibility=active?Visibility.Visible:Visibility.Collapsed;
                    AiId(drafts[i],active?"key":"key-inactive");
                    var tab=keyTabs[i];
                    tab.Content=services[i]+" · "+(HasDraft(i)?"待保存":saved[i]?"已保存":"未填写");
                    AutomationProperties.SetName(tab,tab.Content.ToString()+(active?"，当前编辑":""));
                    tab.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
                    tab.SetResourceReference(Control.BackgroundProperty,active?"UkaSelected":"UkaField");
                    tab.SetResourceReference(Control.ForegroundProperty,active?"UkaFocus":"UkaText");
                    tab.SetResourceReference(Control.BorderBrushProperty,active?"UkaFocus":"UkaLine");
                }
                UpdatePreview();
                providerText.Text=services[keySelection]+" API Key";
                modelId.Text=keySelection==0?"api.deepseek.com":"api.openai.com";
                secretInfo.Text=HasDraft(keySelection)?"尚未保存。测试连接将使用本次输入。":
                    saved[keySelection]?"已保存。留空沿用，输入新密钥可替换。":
                    keySelection==selection?"聊天需填写当前服务商的密钥。":
                    keySelection==quipSelection?"使用此模型吐槽前请先填写密钥。":"此服务未被选中，可稍后填写密钥。";
                forget.IsEnabled=saved[keySelection];deleting=false;forget.Content="忘记密钥";
                AutomationProperties.SetName(forget,"忘记密钥");
            }
            static string Summary(string title,AiUsageRow row,bool total=false)
            {
                return title+"   ·   "+row.Requests+" 次   ·   "+
                    (row.UnknownUsd>0 && !total?"未拆分 "+AiPrice(row.UnknownUsd):"约 "+AiPrice(row.SettledUsd))+
                    (row.EstimatedRequests>0 && row.UnknownUsd==0?"   ·   预留 "+row.EstimatedRequests+" 次 "+AiPrice(row.ReservedUsd):"")+
                    "\n输入 "+row.InputTokens+"   /   缓存命中 "+row.CachedTokens+"   /   输出 "+row.OutputTokens+" Token";
            }
            void Stats()
            {
                try{
                    var u=vault.Today();
                    usage.Text=Summary("今日合计",u,true);
                    quipUsage.Text=Summary("其中主动吐槽",u.Quips);
                    if(u.Quips.SettledRequests>0){
                        var mean=u.Quips.SettledUsd/u.Quips.SettledRequests;
                        quipUsage.Text+="\n平均每次 "+AiPrice(mean)+"。若每天用满 "+Math.Min(options.QuipDailyLimit,options.DailyRequests)+
                            " 次，按此均价 30 天约 "+AiPrice(mean*30*Math.Min(options.QuipDailyLimit,options.DailyRequests))+"，未扣除每日金额上限。";
                    }
                    forecast.Text=u.SettledRequests==(u.UnknownUsd>0?u.Legacy.SettledRequests:0)?
                        "收到可核算的用量后显示 30 天预测。":
                        "按今日已核算费用 × 30，预计 30 天 "+AiPrice(u.Projected30Usd);
                    reserved.Text="预算已占用 "+AiPrice(u.CostUsd)+"。"+
                        (u.EstimatedRequests>0?"预留 "+u.EstimatedRequests+" 次不代表实际扣费，未计入预测。":"当前没有预留。")+
                        (u.UnknownUsd>0?"旧版存在未拆分费用 "+AiPrice(u.UnknownUsd)+"，未计入预测。":"");
                    for(int i=0;i<providers.Length;i++)breakdown[i].Text=Summary(AiTitle(providers[i]),u.ForProvider(providers[i]));
                    legacy.Visibility=u.Legacy.Requests>0?Visibility.Visible:Visibility.Collapsed;
                    legacy.Text=Summary("旧版 · 未分模型",u.Legacy);
                }catch{
                    usage.Text="今日用量暂不可用。";
                    forecast.Text=reserved.Text=legacy.Text=quipUsage.Text="";
                    foreach(var line in breakdown)line.Text="";
                }
                UpdateQuipClock();
            }
            void CancelProbe()
            {
                if(query!=null){query.Cancel();query=null;}
                test.IsEnabled=discover.IsEnabled=!pet.AiPaused;
            }
            async void Probe(bool list)
            {
                if(query!=null || pet.AiPaused)return;
                var cts=query=new CancellationTokenSource();
                try{
                    string id=providers[keySelection],name=AiModel(id);
                    string key=drafts[keySelection].Password.Trim();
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
                finally{if(query==cts){query=null;test.IsEnabled=discover.IsEnabled=!pet.AiPaused;}cts.Dispose();}
            }
            void DeleteKey()
            {
                if(!deleting){
                    forget.Content="确认移除密钥";AutomationProperties.SetName(forget,"确认移除密钥");
                    deleting=true;status.Text="再次点击将立即移除 "+services[keySelection]+" 已保存的密钥，取消设置无法撤销。";
                    return;
                }
                try{
                    CancelProbe();
                    string id=providers[keySelection];vault.ClearKey(id);saved[keySelection]=false;
                    if(id==options.Provider)pet.AiPersonaChanged();
                    pet.ResetQuips();Stats();
                    UpdateKeys();status.Text=services[keySelection]+" 已保存的密钥已移除。";
                }catch{status.Text="无法移除本机密钥。";}
            }
            static int Number(TextBox field)
            {
                int parsed;
                return Int32.TryParse(field.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out parsed)?parsed:-1;
            }
            void Save()
            {
                int times,output;decimal cost;
                if(!Int32.TryParse(count.Text,out times) || times<0 || times>10000 ||
                   !Decimal.TryParse(budget.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out cost) || cost<0 || cost>10000 ||
                   !Int32.TryParse(tokens.Text,out output)||output<256||output>8192)
                {status.Text="请检查额度。次数和美元预算为 0～10000，输出上限为 256～8192。";count.BringIntoView();return;}
                string id=providers[selection],next=letters[Math.Max(0,shortcut.SelectedIndex)];
                string nextShot=letters[Math.Max(0,shotShortcut.SelectedIndex)];
                if(nextShot!="" && nextShot==next){status.Text="聊天和截图吐槽不能使用同一个快捷键。";shotShortcut.BringIntoView();return;}
                var nextOptions=new AiOptions{SnapshotHotkey=nextShot,Enabled=enabled.IsChecked==true,Provider=id,DeepSeekEffort=effort[0],OpenAiEffort=effort[1],
                    QuipUserFocus=userFocus.IsChecked==true,QuipContinuity=continuity.IsChecked==true,QuipEnabled=quipEnabled.IsChecked==true,QuipProvider=providers[quipSelection],
                    QuipDeepSeekEffort=quipEffort[0],QuipOpenAiEffort=quipEffort[1],
                    QuipIntervalSeconds=Number(interval),QuipChance=Number(chance),QuipDailyLimit=Number(daily),
                    QuipStableSeconds=Number(stable),QuipCooldownSeconds=Number(cooldown),
                    QuipMinChars=Number(minChars),QuipMaxChars=Number(maxChars),QuipMaxTokens=Number(quipTokens),QuipReadSeconds=Number(readSeconds),
                    QuipQuiet=quiet.Text.Trim(),QuipRules=rules.Text.Trim(),
                    DailyRequests=times,DailyUsd=cost,MaxOutputTokens=output,ChatHotkey=next};
                CopyVisionOptions(nextOptions);
                if(nextOptions.VisionMode==2 && allowUpload.IsChecked!=true){ShowVision();status.Text="请确认图像接收方和授权范围，或改为仅预览。";return;}
                try{AiStorage.ValidateQuip(nextOptions);}
                catch(InvalidOperationException e){if(e.Message.Contains("截图")||e.Message.Contains("裁剪")||e.Message.Contains("传图"))ShowVision();else ShowQuips();status.Text=e.Message;return;}
                for(int i=0;i<providers.Length;i++){
                    if(!HasDraft(i))continue;
                    try{AiStorage.ValidateKey(drafts[i].Password.Trim());}
                    catch(InvalidOperationException e){ShowKey(i);drafts[i].BringIntoView();status.Text=services[i]+" "+e.Message;return;}
                }
                try{
                    if(enabled.IsChecked==true && !HasDraft(selection) && !vault.HasKey(id))
                    {ShowKey(selection);status.Text="启用聊天前请填写 "+services[selection]+" 的 API Key。";drafts[selection].BringIntoView();return;}
                    if((nextOptions.QuipEnabled || nextOptions.VisionMode==2) && !HasDraft(quipSelection) && !vault.HasKey(nextOptions.QuipProvider))
                    {ShowKey(quipSelection);status.Text="启用吐槽前请填写 "+services[quipSelection]+" 的 API Key。";drafts[quipSelection].BringIntoView();return;}
                }catch{status.Text="本机密钥无法读取。请先核对设置。";return;}
                var handle=new WindowInteropHelper(pet).Handle;
                string old=pet._aiHotkey,oldShot=pet._snapshotHotkey;
                if(!pet.TryAiPair(handle,next,nextShot)){status.Text="快捷键已被占用，请换一个字母。";shortcut.BringIntoView();return;}
                try{
                    CancelProbe();
                    for(int i=0;i<providers.Length;i++){
                        if(!HasDraft(i))continue;
                        vault.SetKey(providers[i],drafts[i].Password.Trim());
                        saved[i]=true;drafts[i].Clear();
                        if(providers[i]==options.Provider)pet.AiPersonaChanged();
                    }
                    vault.Save(nextOptions);
                    pet.ResetQuips();
                    if(id!=options.Provider || !nextOptions.Enabled)pet.AiPersonaChanged();
                    pet.RefreshAiChat();
                    win.Close();
                }
                catch(InvalidOperationException ex){pet.TryAiPair(handle,old,oldShot);status.Text=ex.Message+" 请核对两家密钥的保存状态。";}
                catch{pet.TryAiPair(handle,old,oldShot);status.Text="保存失败，请检查本机存储权限并重新核对密钥状态。";}
            }
        }
    }
}
