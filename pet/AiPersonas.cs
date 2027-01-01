using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        Window _aiPersonaWindow;
        AiPersonaStore _aiPersonas;
        AiPersonaStore Personas {get{return _aiPersonas??(_aiPersonas=AiPersonaStore.Load(_root));}}

        static AiPersonaCard StockPersona(string id)
        {
            bool cool=id=="cool";
            var c=AiPersonaCard.NewCard(cool?"冷面损友":"轻快搭档");
            c.Text[2]=cool?"前辈":"搭档";
            c.Text[3]=cool?"话不多、观察细致的桌面伙伴。":"有好奇心、爱收集日常小趣事的桌面伙伴。";
            c.Text[4]="可以互相打趣的朋友";
            c.Text[5]=cool?"善意的冷幽默，句子短，偶尔停顿。":"轻快，偶尔用拟声词，不堆叠感叹号。";
            c.Text[6]="对方认真时认真回应，闲聊时偶尔开个小玩笑。";
            c.Text[7]="不拿外貌和隐私开玩笑。";
            c.Text[8]=cool?"对方：明天开始早起。\r\n我：……要给明天的你留张字据吗？":"对方：今天有彩虹。\r\n我：哇，快告诉我，它另一头落在哪儿了？";
            c.Text[10]=cool?"偶尔用停顿或一句反问收尾。对方累了就少说两句。":"先接住对方说的细节，再接一句短短的感想。";
            (cool?new[]{40,20,70,25,80,20}:new[]{80,85,30,70,70,85}).CopyTo(c.Scores,0);
            return c;
        }
        // A local build may supply authored speech patterns without embedding private voices here.
        partial void ApplyAiRoleStyle(string role,AiPersonaCard card);
        AiPersonaCard RolePersona(string role)
        {
            RoleBook book;
            _books.TryGetValue(role,out book);
            var c=AiPersonaCard.NewCard("角色原设");
            if(book==null)return c;
            // Only declared role-pack text. Address, affinity and notebook
            // properties elsewhere in the application can contain user data.
            string title=RoleName(role)+" · 原设";
            if(AiPersonaCard.Allowed(title,0))c.Text[0]=title;
            if(AiPersonaCard.Allowed(book.address,2)&&!String.IsNullOrWhiteSpace(book.address))c.Text[2]=book.address;
            if(AiPersonaCard.Allowed(book.description,3))c.Text[3]=book.description;
            c.Text[4]="陪在身边的桌面伙伴";
            bool lively=book.tone=="bright";
            c.Text[5]=lively?"轻快、有好奇心，偶尔用短促的感叹句。":"安静、细腻，话不多，带一点幽默。";
            c.Text[6]="自然地回应，偶尔用符合身份的小细节表达关心。";
            c.Text[7]="不讥讽个人经历，不拿隐私开玩笑。";
            c.Text[10]=lively?"从对方的一点小发现接话，偶尔追问一句。":"先用短句接话，偶尔借眼前的小事表达心意，允许留白。";
            var sample=new List<string>();
            foreach(string line in new[]{book.sampleText,book.fallback,book.emptySchedule}){
                if(String.IsNullOrWhiteSpace(line)||line.Contains("{")||line.Contains("}")||!AiPersonaCard.Allowed(line,8))continue;
                string quote=line.Trim();
                if(!sample.Contains(quote) && String.Join("\r\n",sample.Concat(new[]{quote})).Length<=AiPersonaCard.Limits[8])
                    sample.Add(quote);
            }
            c.Text[8]=String.Join("\r\n",sample);
            if(lively)new[]{70,80,20,65,60,75}.CopyTo(c.Scores,0);
            if(role==OriginalId && RoleName(role)=="栞" && c.Text[3].Contains("晚场场记")){
                c.Text[10]="留意细小的声音，偶尔借票根或场记簿说心事。说错片名会轻轻自嘲，不必句句都提影院。";
                c.Text[8]="对方：你又记错片名啦。\r\n我：嗯……可那扇门响了两声，我没记错。\r\n对方：今天好像没什么特别的。\r\n我：刚才你笑了一下。够我在票根上记一行了。";
            }
            ApplyAiRoleStyle(role,c);
            return c;
        }
        AiPersonaCard ResolveAiPersona(string id)
        {
            AiPersonaCard saved;
            if(Personas.Custom.TryGetValue(id,out saved))return saved.Copy();
            if(id=="studio"||id=="cool")return StockPersona(id);
            string role=id.Substring(5);
            return RolePersona(_books.ContainsKey(role)?role:_who);
        }
        string AiPersonaPrompt()
        {
            var card=ResolveAiPersona(Personas.Selected(_who));
            return card.Prompt(Personas.UseAffinity?RelationshipStage:-1);
        }
        string AiPersonaName(){return ResolveAiPersona(Personas.Selected(_who)).Name;}
        string AiPersonaKey()
        {
            string id=Personas.Selected(_who);
            return AiPersonaStore.Identity(_who,id,ResolveAiPersona(id))+(Personas.UseAffinity?"|adaptive":"");
        }
        bool CanCloseAiPersonas()
        {
            if(_aiPersonaWindow!=null)_aiPersonaWindow.Close();
            return _aiPersonaWindow==null;
        }
        void OpenAiPersonas()
        {
            if(_closing || _selfTest)return;
            if(_aiPersonaWindow!=null){BringUtilityForward(_aiPersonaWindow);return;}
            string before=AiPersonaKey();
            _aiPersonas=AiPersonaStore.Load(_root);
            if(before!=AiPersonaKey())AiPersonaChanged();
            var editor=new AiPersonaEditor(this);
            _aiPersonaWindow=editor.Window;
            _aiPersonaWindow.Show();
        }

        sealed class AiPersonaEditor
        {
            readonly PetWindow pet;
            internal readonly Window Window;
            readonly ScrollViewer scroll;
            readonly ComboBox list,length;
            readonly CheckBox pinned,affinity;
            readonly TextBox[] fields=new TextBox[AiPersonaCard.Keys.Length];
            readonly Slider[] traits=new Slider[AiPersonaCard.Traits.Length];
            readonly List<string> ids=new List<string>();
            readonly TextBlock status,heading,hint;
            readonly Button remove,save,chat;
            bool loading,dirty;
            string role,selected;
            AiPersonaStore Store {get{return pet.Personas;}}
            const string Prefix="ai-persona-";

            public AiPersonaEditor(PetWindow owner)
            {
                pet=owner;role=pet._who;
                StackPanel panel;
                Window=pet.UtilityWindow("UkaDesk · 人格管理",out panel);
                AutomationProperties.SetAutomationId(Window,"ai-personas");
                Window.Width=616;Window.MinWidth=430;
                Window.Height=Math.Min(750,Window.MaxHeight);
                Window.MinHeight=Math.Min(405,Window.MaxHeight);
                Window.SizeToContent=SizeToContent.Manual;
                scroll=(ScrollViewer)Window.Content;Window.Content=null;
                panel.Margin=new Thickness(17,3,17,6);
                var root=new DockPanel();Window.Content=root;
                var head=new StackPanel{Margin=new Thickness(18,13,18,7)};
                DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
                var foot=new StackPanel{Margin=new Thickness(18,3,18,9)};
                DockPanel.SetDock(foot,Dock.Bottom);root.Children.Add(foot);
                root.Children.Add(scroll);

                heading=Label(head,"人格管理",19,true);
                list=AppearanceOptions("选择人格",Prefix+"pick",new string[0],-1);
                list.Margin=new Thickness(0,6,0,3);head.Children.Add(list);
                list.SelectionChanged+=delegate{Choose();};
                pinned=pet.CompanionOption(head,"固定这张卡，切换立绘时继续使用",Prefix+"fixed",false,delegate{Change();});
                var bar=new WrapPanel{Margin=new Thickness(0,5,0,0)};
                head.Children.Add(bar);
                Button(bar,"新建","new",New);
                Button(bar,"复制","copy",Duplicate);
                Button(bar,"导入","import",Import);
                Button(bar,"导出","export",Export);
                remove=Button(bar,"删除","delete",Delete);
                hint=Label(head,"",12,false);

                var speech=Card(panel,"回复方式");
                Label(speech,"回复长度",12,false);
                length=AppearanceOptions("回复长度",Prefix+"length",AiPersonaCard.Lengths,1);
                speech.Children.Add(length);
                length.SelectionChanged+=delegate{Change();};
                Trait(speech,2);Trait(speech,5);
                affinity=pet.CompanionOption(speech,"按当前角色的好感阶段调整语气",Prefix+"affinity",Store.UseAffinity,delegate{Change();});
                Label(speech,"所有人格共用此开关。开启后只传达相处语气，好感数值和手账留在本机。",12,false);
                var basic=Card(panel,"身份与说话方式");
                Field(basic,0);
                var names=new Grid();
                names.ColumnDefinitions.Add(new ColumnDefinition());
                names.ColumnDefinitions.Add(new ColumnDefinition());
                var a=new StackPanel{Margin=new Thickness(0,0,4,0)};
                var b=new StackPanel{Margin=new Thickness(4,0,0,0)};
                Grid.SetColumn(b,1);names.Children.Add(a);names.Children.Add(b);basic.Children.Add(names);
                Field(a,1);Field(b,2);
                Field(basic,3);Field(basic,4);Field(basic,5);Field(basic,10);
                Label(basic,"用一两组短对话示范口吻，例如「对方：回来了。」「我：嗯，茶还热着。」",12,false);
                Field(basic,8);
                var sliders=Card(panel,"性格倾向");
                Label(sliders,"数值影响回复风格，主动程度不会自动开启聊天。",12,false);
                foreach(int i in new[]{0,1,3,4})Trait(sliders,i);
                var style=Card(panel,"偏好与边界");
                Field(style,6);Field(style,7);
                var more=new StackPanel();
                var extra=new Expander{Header="高级设置",Content=more,Margin=new Thickness(0,6,0,4)};
                extra.SetResourceReference(Control.ForegroundProperty,"UkaText");
                style.Children.Add(extra);
                Field(more,9);
                Label(more,"只补充语气和表达方式。不要输入密钥、链接、文件内容或脚本。",12,false);
                status=Label(foot,"",12,false);
                status.SetResourceReference(TextBlock.ForegroundProperty,"UkaFocus");
                AutomationProperties.SetAutomationId(status,Prefix+"status");
                var actions=new WrapPanel{Margin=new Thickness(0,6,0,0)};foot.Children.Add(actions);
                save=Button(actions,"保存并使用","save",()=>Save(false));
                chat=Button(actions,"保存并试聊","try",()=>Save(true));
                Button(actions,"恢复原设","reset",Reset);
                Button(actions,"关闭","close",()=>Window.Close());
                pet.BindAgentPanel(Window,root);
                pinned.SetResourceReference(Control.ForegroundProperty,"UkaText");
                affinity.SetResourceReference(Control.ForegroundProperty,"UkaText");
                status.SetResourceReference(TextBlock.ForegroundProperty,"UkaFocus");
                save.SetResourceReference(Control.BackgroundProperty,"UkaSelected");
                save.SetResourceReference(Control.ForegroundProperty,"UkaFocus");
                save.FontWeight=FontWeights.SemiBold;
                Window.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){if(!Discard())e.Cancel=true;};
                Window.Closed+=delegate{if(pet._aiPersonaWindow==Window)pet._aiPersonaWindow=null;};
                Window.Activated+=delegate{
                    pet.SetPreferencePalette(Window,new MenuPalette(pet,false,true));
                    if(role!=pet._who){
                        if(dirty)status.Text="立绘已切换，保存时将再次确认归属。";
                        else LoadSelection();
                    }
                };
                LoadSelection();
            }
            Button Button(Panel p,string text,string id,Action action)
            {
                return pet.UtilityButton(p,text,Prefix+id,delegate{
                    try{action();}
                    catch(InvalidDataException ex){status.Text=ex.Message;}
                    catch(Exception){status.Text="操作未完成。请检查本机目录、文件格式和写入权限。";}
                });
            }
            static TextBlock Label(Panel p,string text,int size,bool bold)
            {
                var row=ScheduleText(text,size,bold?ScheduleInk:ToolsDim,bold);
                row.TextWrapping=TextWrapping.Wrap;
                row.Margin=new Thickness(0,3,0,3);p.Children.Add(row);
                return row;
            }
            static StackPanel Card(Panel p,string title)
            {
                var content=new StackPanel();Label(content,title,15,true);
                var card=ToolCard(content,13);card.Margin=new Thickness(0,0,0,10);
                p.Children.Add(card);return content;
            }
            void Field(Panel p,int i)
            {
                Label(p,AiPersonaCard.Labels[i],12,false);
                var input=ToolInput(Prefix+AiPersonaCard.Keys[i],AiPersonaCard.Labels[i],AiPersonaCard.Limits[i]);
                input.Margin=new Thickness(0,0,0,5);
                if(i>=3 && i!=4){
                    input.AcceptsReturn=true;input.TextWrapping=TextWrapping.Wrap;
                    input.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;input.MinHeight=57;input.MaxHeight=115;
                    input.VerticalContentAlignment=VerticalAlignment.Top;
                }
                input.TextChanged+=delegate{Change();};
                fields[i]=input;p.Children.Add(input);
            }
            void Trait(Panel p,int i)
            {
                var row=new DockPanel{Margin=new Thickness(0,4,0,4)};
                var name=Label(row,AiPersonaCard.Descriptions[i],13,true);
                name.Width=67;
                var value=Label(row,"0",13,false);
                bool expressive=i==2||i==5;
                value.Width=expressive?172:40;value.TextAlignment=TextAlignment.Right;DockPanel.SetDock(value,Dock.Right);
                var slider=new Slider{Minimum=0,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
                Action refresh=delegate{
                    int n=(int)slider.Value;
                    value.Text=(i==2?AiPersonaCard.Teasing(n)+"  ":i==5?AiPersonaCard.Emotion(n)+"  ":"")+n.ToString();
                };
                refresh();
                slider.ValueChanged+=delegate{refresh();Change();};
                AutomationProperties.SetAutomationId(slider,Prefix+AiPersonaCard.Traits[i]);
                AutomationProperties.SetName(slider,AiPersonaCard.Descriptions[i]);
                traits[i]=slider;row.Children.Add(slider);p.Children.Add(row);
            }
            bool Ask(string text)
            {
                return MessageBox.Show(Window,text,"人格管理",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
            }
            bool Discard(){return !dirty || Ask("当前人格有未保存的改动。确定放弃这些改动吗？");}
            void Change()
            {
                if(loading)return;
                dirty=true;
                status.Text="有未保存的改动。使用 AI 聊天时，卡片内容将随消息发送给你选择的模型。";
            }
            string Display(string id)
            {
                var label=pet.ResolveAiPersona(id).Name;
                return Store.Custom.ContainsKey(id) ? label : label+"   ·   内置";
            }
            void LoadSelection()
            {
                role=pet._who;
                string id=Store.Selected(role);
                bool lost=id.StartsWith("role-",StringComparison.Ordinal)&&!pet._books.ContainsKey(id.Substring(5));
                if(lost)id="role-"+role;
                Load(id,pet.ResolveAiPersona(id),Store.Fixed!=""&&!lost,false);
                if(lost)status.Text="原角色包不可用，已临时使用当前角色的原设。";
                if(Store.ReadOnly)status.Text="本地人格库无法读取，已保护原文件。请检查 data/ai/personas.json。";
            }
            void Load(string id,AiPersonaCard card,bool pin,bool staged)
            {
                loading=true;
                try{
                    selected=id;
                    role=pet._who;
                    heading.Text="人格管理  ·  "+RoleName(role);
                    ids.Clear();list.Items.Clear();
                    ids.Add("role-"+role);
                    ids.Add("studio");ids.Add("cool");
                    if(id!=null && id.StartsWith("role-",StringComparison.Ordinal) && !ids.Contains(id))ids.Add(id);
                    ids.AddRange(Store.Custom.OrderBy(kv=>kv.Value.Name,StringComparer.CurrentCulture).Select(kv=>kv.Key));
                    foreach(string key in ids)list.Items.Add(Display(key));
                    if(id==null){ids.Add(null);list.Items.Add("新建草稿");}
                    list.SelectedIndex=ids.IndexOf(id);
                    pinned.IsChecked=pin;
                    affinity.IsChecked=Store.UseAffinity;
                    length.SelectedIndex=card.LengthMode;
                    for(int i=0;i<fields.Length;i++)fields[i].Text=card.Text[i];
                    for(int i=0;i<traits.Length;i++)traits[i].Value=card.Scores[i];
                    bool custom=id!=null&&Store.Custom.ContainsKey(id);
                    remove.IsEnabled=custom&&!Store.ReadOnly;
                    save.IsEnabled=chat.IsEnabled=!Store.ReadOnly;
                    hint.Text=custom?"编辑会影响使用此卡的立绘。取消固定后只为当前角色设置默认卡。":
                        id==null?"保存后新建本机人格。取消固定后只为当前角色设置默认卡。":"内置卡编辑后自动另存。取消固定后只为当前角色设置默认卡。";
                    dirty=staged && id==null;
                    status.Text=staged?"当前是草稿，保存后生效。":"聊天时卡片内容会发送给所选模型。请勿填写密钥和个人隐私。";
                    scroll.ScrollToTop();
                }finally{loading=false;}
            }
            void Choose()
            {
                if(loading||list.SelectedIndex<0)return;
                string id=ids[list.SelectedIndex];
                if(id==selected)return;
                if(!Discard()){
                    loading=true;list.SelectedIndex=ids.IndexOf(selected);loading=false;return;
                }
                Load(id,pet.ResolveAiPersona(id),pinned.IsChecked==true,id!=Store.Selected(pet._who));
            }
            AiPersonaCard Collect()
            {
                var c=new AiPersonaCard{LengthMode=length.SelectedIndex};
                for(int i=0;i<fields.Length;i++)c.Text[i]=fields[i].Text.Trim();
                for(int i=0;i<traits.Length;i++)c.Scores[i]=(int)traits[i].Value;
                c.Validate();return c;
            }
            void Commit(AiPersonaStore next)
            {
                string before=pet.AiPersonaKey();
                next.Save();pet._aiPersonas=next;
                LoadSelection();
                if(before!=pet.AiPersonaKey())pet.AiPersonaChanged();
            }
            string Unique(string name)
            {
                var names=new HashSet<string>(Store.Custom.Values.Select(c=>c.Name),StringComparer.OrdinalIgnoreCase);
                foreach(string id in ids)if(id!=null && !Store.Custom.ContainsKey(id))names.Add(pet.ResolveAiPersona(id).Name);
                if(!names.Contains(name))return name;
                string stem=String.IsNullOrWhiteSpace(name)?"人格":name;
                if(stem.Length>28)stem=stem.Substring(0,Char.IsHighSurrogate(stem[27])?27:28);
                for(int i=2;;i++){string label=stem+" "+i;if(!names.Contains(label))return label;}
            }
            void Save(bool tryChat)
            {
                if(role!=pet._who && !Ask("立绘已切换。确定将此卡应用到当前的"+RoleName(pet._who)+"吗？"))return;
                var next=Store.Clone();var draft=Collect();
                string id=selected;
                if(id==null || (!Store.Custom.ContainsKey(id) && draft.Serialize()!=pet.ResolveAiPersona(id).Serialize())){
                    id=AiPersonaStore.NewId();
                    draft.Text[0]=Unique(draft.Name);
                    next.Custom.Add(id,draft);
                }else if(Store.Custom.ContainsKey(id)){
                    if(Store.Custom.Any(t=>t.Key!=id && String.Equals(t.Value.Name,draft.Name,StringComparison.OrdinalIgnoreCase))){
                        status.Text="已有人格使用这个名称，请换一个名称。";return;
                    }
                    next.Custom[id]=draft;
                }
                next.UseAffinity=affinity.IsChecked==true;
                next.Select(pet._who,id,pinned.IsChecked==true);
                Commit(next);
                status.Text="已保存并使用「"+pet.AiPersonaName()+"」。";
                if(tryChat){Window.Close();pet.OpenAiChat();}
            }
            void New()
            {
                if(!Discard())return;
                Load(null,AiPersonaCard.NewCard(Unique("我的人格")),pinned.IsChecked==true,true);
                fields[0].Focus();fields[0].SelectAll();
            }
            void Duplicate()
            {
                var c=Collect();
                string stem=c.Name;
                if(stem.Length>28)stem=stem.Substring(0,Char.IsHighSurrogate(stem[27])?27:28);
                c.Text[0]=Unique(stem+" · 副本");
                bool useAffinity=affinity.IsChecked==true;
                Load(null,c,pinned.IsChecked==true,true);
                affinity.IsChecked=useAffinity;
                fields[0].Focus();fields[0].SelectAll();
            }
            void Delete()
            {
                if(selected==null || !Store.Custom.ContainsKey(selected))return;
                if(!Ask("确定删除「"+Store.Custom[selected].Name+"」和它的未保存改动吗？相关角色会解除该卡绑定。"))return;
                var next=Store.Clone();next.Delete(selected);
                Commit(next);status.Text="已删除本机人格。";
            }
            void Reset()
            {
                if(!Discard())return;
                Load("role-"+pet._who,pet.RolePersona(pet._who),false,true);dirty=true;
                status.Text="已恢复当前角色的原设草稿。保存后取消固定，保留所有自建卡。";
            }
            void Import()
            {
                var open=new OpenFileDialog{Title="导入人格卡",Filter="人格卡 (*.json)|*.json",Multiselect=false,CheckFileExists=true,DereferenceLinks=false};
                if(open.ShowDialog(Window)!=true)return;
                var imported=AiPersonaStore.Import(open.FileName);
                if(!Discard())return;
                imported.Text[0]=Unique(imported.Name);
                Load(null,imported,pinned.IsChecked==true,true);
                status.Text="已载入草稿。请先检查全部字段和高级设置，保存后才会使用。";
            }
            void Export()
            {
                var draft=Collect();
                var file=new SaveFileDialog{Title="导出单张人格卡",FileName="persona.json",Filter="人格卡 (*.json)|*.json",
                    DefaultExt=".json",AddExtension=true,DereferenceLinks=false,OverwritePrompt=false};
                if(file.ShowDialog(Window)!=true)return;
                AiPersonaStore.Export(file.FileName,draft);
                status.Text="已导出单张人格卡。请在分享前核对称呼及示例台词。";
            }
        }
    }
}
