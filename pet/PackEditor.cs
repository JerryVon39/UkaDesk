using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Input;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace UkagakaBangumi {
    public partial class PetWindow {
        Window _packEditor;
        static void ExplainField(Panel panel,string text,FrameworkElement control){
            var label=ScheduleText(text,12,ScheduleMuted);label.Margin=new Thickness(0,6,0,4);
            label.TextWrapping=TextWrapping.Wrap;panel.Children.Add(label);panel.Children.Add(control);
        }
        static TextBox EditText(Panel panel,string label,string id,string value,int max=80,bool multi=false){
            var input=PackField(label,id,max);input.Text=value??"";
            if(multi){
                input.TextWrapping=TextWrapping.Wrap;input.AcceptsReturn=true;input.MinHeight=64;
                input.MaxHeight=108;input.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            }
            ExplainField(panel,label,input);return input;
        }
        static void PutIfChanged(Dictionary<string,object> row,string key,string prior,TextBox input){
            if(prior!=input.Text.Trim())row[key]=input.Text.Trim();
        }
        Button PickResource(Panel panel,string label,string key,string type,TextBox file){
            var button=UtilityButton(panel,label,key,delegate{
                var dialog=new Microsoft.Win32.OpenFileDialog{Title=label,Filter=type,CheckFileExists=true,Multiselect=false};
                if(dialog.ShowDialog(_packEditor)==true)file.Text=dialog.FileName;
            });
            return button;
        }
        void EditPack(Window parent,PackInfo pack,Action<PackList> adopt){
            if(_packEditor!=null){_packEditor.Activate();return;}
            if(pack==null||_closing)return;
            var win=new Window{Owner=parent,Width=508,MinWidth=398,Height=Math.Min(670,CurrentWorkAreaDip().Height-10),
                MinHeight=380,WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowInTaskbar=false,
                Title="编辑角色包 · "+pack.name,FontFamily=new FontFamily("Microsoft YaHei UI"),Background=ScheduleWash};
            _packEditor=win;
            var main=new DockPanel{Margin=new Thickness(17),Background=ScheduleWash};
            win.Content=main;
            var head=new StackPanel{Margin=new Thickness(0,0,0,10)};
            var heading=ScheduleText(pack.name+"   ·   "+pack.id,18,ScheduleInk,true);
            heading.TextTrimming=TextTrimming.CharacterEllipsis;
            head.Children.Add(heading);
            UtilityText(head,"ID 关联好感和手账。改名、换图不会重建档案。");
            DockPanel.SetDock(head,Dock.Top);main.Children.Add(head);
            var foot=new StackPanel{Margin=new Thickness(0,9,0,0)};
            var status=ScheduleText("保存时自动备份旧包。修改当前伙伴会立即更新外观和台词。",12,ScheduleMuted);
            status.TextWrapping=TextWrapping.Wrap;status.Margin=new Thickness(0,0,0,8);
            AutomationProperties.SetAutomationId(status,"edit-status");foot.Children.Add(status);
            var actions=new WrapPanel();foot.Children.Add(actions);DockPanel.SetDock(foot,Dock.Bottom);main.Children.Add(foot);
            var pages=new TabControl{BorderBrush=Tint("#CADBE2"),Padding=new Thickness(2)};main.Children.Add(pages);
            Func<string,string,StackPanel> tab=(label,id)=>{
                var body=new StackPanel{Margin=new Thickness(12,10,12,16)};
                var container=new TabItem{Header=label,Padding=new Thickness(13,6,13,6),FontWeight=FontWeights.Medium,Content=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
                AutomationProperties.SetAutomationId(container,"edit-tab-"+id);pages.Items.Add(container);
                return body;
            };
            var persona=tab("人格","persona");var book=pack.book;
            var name=EditText(persona,"显示名称","edit-name",pack.name,24);
            var description=EditText(persona,"简介","edit-description",book.description,260,true);
            var address=EditText(persona,"默认称呼（已设的个人称呼优先）","edit-address",book.address,12);
            var activity=EditText(persona,"陪伴活动名称","edit-activity",book.activity,24);
            var focus=EditText(persona,"专注活动名称","edit-focus",book.focus,24);
            var tone=AppearanceOptions("情绪倾向","edit-tone",new[]{"活泼 · 好奇","沉静 · 克制"},book.tone=="bright"?0:1);
            ExplainField(persona,"自填台词的情绪倾向",tone);
            var choices=EditText(persona,"两项活动回应（用 | 分隔）","edit-options",String.Join(" | ",book.options),90);
            var levels=EditText(persona,"四个关系阶段（用 | 分隔）","edit-levels",String.Join(" | ",book.levels),160);
            var thresholds=EditText(persona,"四个好感门槛（以 0 开头，递增至最多 100）","edit-thresholds",String.Join(", ",book.thresholds),36);
            var art=tab("立绘","art");
            UtilityText(art,"选择 PNG 可新建静态立绘。栞的动态全身和半身使用内置动画，替换备用图不会改变动画。");
            var views=AppearanceOptions("选择立绘","edit-view",pack.skins.Select(v=>v.label).Concat(new[]{"＋ 新增一套立绘"}),Math.Max(0,Array.FindIndex(pack.skins,v=>v.shell==pack.primary)));
            art.Children.Add(views);
            var display=EditText(art,"立绘名称","edit-view-title","",46);
            var frame=AppearanceOptions("构图","edit-view-frame",new[]{"全身","半身"},0);
            art.Children.Add(frame);
            var primary=CompanionOption(art,"作为这个角色的首选立绘","edit-primary",false,x=>{});
            var fileLabel=ScheduleText("",12,ScheduleMuted);fileLabel.TextWrapping=TextWrapping.Wrap;art.Children.Add(fileLabel);
            var png=EditText(art,"静态立绘 / 备用 PNG（留空沿用）","edit-png","",500);
            var choosePng=PickResource(art,"选择 PNG","edit-choose-png","PNG 图片|*.png",png);
            var newId="view_"+Guid.NewGuid().ToString("N").Substring(0,9);
            PackView selected=null;
            Action viewChanged=delegate{
                int index=views.SelectedIndex;
                selected=index>=0&&index<pack.skins.Length?pack.skins[index]:null;
                bool shared=selected!=null&&(selected.automatic!=null||String.IsNullOrEmpty(selected.art));
                primary.IsChecked=selected!=null&&selected.shell==pack.primary;
                primary.IsEnabled=primary.IsChecked!=true;
                display.Text=selected==null?"新立绘":selected.label;
                frame.SelectedIndex=selected!=null&&selected.half?1:0;
                png.Clear();
                choosePng.IsEnabled=png.IsEnabled=!shared;
                frame.IsEnabled=!shared && (selected==null || selected.Rig==null);
                fileLabel.Text=selected!=null&&selected.automatic!=null?"自动构图随尺寸选用全身或半身，请编辑对应的实际套装。":shared?"原分层套装保留独立姿势控制。请选择新增立绘来换图。":
                    selected==null?"新增立绘需先选择 PNG。":selected.Rig!=null?"使用内置动画。省电或减弱动画时显示备用图。":"当前是静态立绘，可替换 PNG。";
            };
            views.SelectionChanged+=delegate{viewChanged();};viewChanged();
            var dialogue=tab("台词","lines");
            var pools=new List<string>();
            foreach(string s in new[]{"chat","random","firstBoot","greet0","greet1","greet2","greet3","click","nade","poke","hug","invite","close","idleLong"})
                if(book.pools.ContainsKey(s))pools.Add(s);
            pools.AddRange(book.pools.Keys.Where(s=>!pools.Contains(s)&&AsList(book.pools[s])!=null && s!="menu" && s!="note" && s!="version").OrderBy(s=>s));
            var labels=new Dictionary<string,string>{{"chat","主动聊天"},{"random","日常闲聊"},{"firstBoot","初次见面"},{"greet0","问候 · 初识"},{"greet1","问候 · 第二阶段"},{"greet2","问候 · 第三阶段"},{"greet3","问候 · 第四阶段"},{"click","单击"},{"nade","摸头"},{"poke","戳脸"},{"hug","拥抱"},{"invite","专属活动"},{"close","告别"},{"idleLong","久未互动"}};
            var pool=AppearanceOptions("台词场景","edit-pool",pools.Select(k=>labels.ContainsKey(k)?labels[k]+"  ·  "+k:k),0);
            ExplainField(dialogue,"场景",pool);
            var line=AppearanceOptions("台词","edit-line",new string[0],-1);
            ExplainField(dialogue,"选择原句，或在列表末尾新增",line);
            var addition=UtilityButton(dialogue,"＋ 再写一句","edit-add-line",delegate{});
            var words=EditText(dialogue,"正文（{nickname} 是称呼，{character} 是伙伴名）","edit-words","",320,true);
            var moods=new[]{"auto"}.Concat(Deliveries.Select(m=>m.Key)).ToArray();
            var mood=AppearanceOptions("表情和动作","edit-delivery",new[]{"自动判断"}.Concat(Deliveries.Select(m=>m.Name+"  ·  "+m.Key)),0);
            ExplainField(dialogue,"说话情绪",mood);
            var stillFace=AppearanceOptions("立绘表情","edit-still-face",ShellFaceLabels,0);
            ExplainField(dialogue,"静态表情",stillFace);
            UtilityText(dialogue,"已修改的句子会暂存在这个窗口。只有保存后才会更新台词。规则条件和其余字段继续保留。");
            bool filling=false;
            var pending=new Dictionary<string,Dictionary<string,object>>();
            Action showLine=delegate{
                if(pool.SelectedIndex<0 || line.SelectedIndex<0)return;
                filling=true;
                string group=pools[pool.SelectedIndex];int index=line.SelectedIndex;
                Dictionary<string,object> item;
                if(!pending.TryGetValue(group+":"+index,out item)){
                    var raw=AsList(book.pools[group]);int n;
                    if(!pack.poolCounts.TryGetValue(group,out n))n=0;
                    item=index<n && raw!=null?raw[index] as Dictionary<string,object>:null;
                }
                words.Text=item==null?"":Tpl(item,"text");
                mood.SelectedIndex=item==null?0:Math.Max(0,Array.IndexOf(moods,Tpl(item,"delivery")));
                stillFace.SelectedIndex=item==null?0:FaceIndex(Tpl(item,"face"));
                filling=false;
            };
            var added=new Dictionary<string,int>();
            Action showGroup=delegate{
                if(pool.SelectedIndex<0)return;
                filling=true;line.Items.Clear();string key=pools[pool.SelectedIndex];
                var entries=AsList(book.pools[key]);int n;
                if(!pack.poolCounts.TryGetValue(key,out n))n=0;
                int extra;added.TryGetValue(key,out extra);
                for(int i=0;i<n+extra;i++){
                    Dictionary<string,object> row;
                    if(!pending.TryGetValue(key+":"+i,out row))row=(Dictionary<string,object>)entries[i];
                    var text=Tpl(row,"text");
                    int cut=Math.Min(text.Length,26);if(cut>0&&Char.IsHighSurrogate(text[cut-1]))cut--;
                    line.Items.Add((i+1)+" · "+(text.Length<=27?text:text.Substring(0,cut)+"…"));
                }
                line.Items.Add("＋ 新增一句");line.SelectedIndex=0;filling=false;showLine();
            };
            Action remember=delegate{
                if(filling||pool.SelectedIndex<0||line.SelectedIndex<0)return;
                int i=line.SelectedIndex;string key=pools[pool.SelectedIndex];
                if(i==line.Items.Count-1 && String.IsNullOrWhiteSpace(words.Text)){pending.Remove(key+":"+i);return;}
                pending[key+":"+i]=new Dictionary<string,object>{{"pool",key},{"index",i},{"text",words.Text},{"face",ShellFaces[Math.Max(0,stillFace.SelectedIndex)]},{"delivery",moods[Math.Max(0,mood.SelectedIndex)]}};
            };
            addition.Click+=delegate{
                if(pool.SelectedIndex<0)return;
                string key=pools[pool.SelectedIndex];
                int last=line.Items.Count-1;
                if(pending.ContainsKey(key+":"+last)){
                    int count;added.TryGetValue(key,out count);added[key]=count+1;
                    showGroup();last=line.Items.Count-1;
                }
                line.SelectedIndex=last;words.Focus();
            };
            pool.SelectionChanged+=delegate{showGroup();};line.SelectionChanged+=delegate{if(!filling)showLine();};
            words.TextChanged+=delegate{remember();};mood.SelectionChanged+=delegate{remember();};stillFace.SelectionChanged+=delegate{remember();};showGroup();
            var movement=tab("动作","motions");
            bool animated=pack.skins.Any(s=>s.Rig!=null);
            UtilityText(movement,animated?"为每种情绪选择内置动作、嘴型和静态备用表情。":"为每种情绪指定静态表情。未指定时沿用台词本身的表情。");
            var styles=AppearanceOptions("选择情绪","edit-mood",Deliveries.Select(m=>m.Name+"  ·  "+m.Key),1);
            ExplainField(movement,"要配置的情绪",styles);
            var clips=new[]{"Idle:0"}.Concat(pack.models.Values.SelectMany(m=>m.clips)).Concat(pack.motions.emotions.Values.Where(m=>m.clip!=null).Select(m=>m.clip)).Distinct().ToArray();
            var clip=AppearanceOptions("内置动作","edit-clip",clips.Select(key=>
                 (pack.motions.clips.ContainsKey(key)?pack.motions.clips[key]+"  ·  ":key=="Idle:0"?"待机  ·  ":"")+key),0);
            if(animated)ExplainField(movement,"内置动作",clip);
            var voice=animated?EditText(movement,"说话嘴型偏移（−100 到 100）","edit-mouth-form","0",5):new TextBox();
            var still=AppearanceOptions("指定静态表情","edit-action-face",new[]{"使用台词原表情"}.Concat(ShellFaceLabels),0);
            ExplainField(movement,"静态立绘",still);
            var bindings=new Dictionary<string,ActionRule>();bool loading=false;
            Action loadMapping=delegate{
                if(styles.SelectedIndex<0)return;
                loading=true;
                var d=Deliveries[styles.SelectedIndex];ActionRule r;
                if(!bindings.TryGetValue(d.Key,out r))pack.motions.emotions.TryGetValue(d.Key,out r);
                clip.SelectedIndex=Math.Max(0,Array.IndexOf(clips,r==null?null:r.clip));
                voice.Text=(r!=null&&r.form.HasValue?r.form.Value:d.Form).ToString();
                still.SelectedIndex=r==null||r.face==null?0:Array.IndexOf(ShellFaces,r.face)+1;
                loading=false;
            };
            Action setMapping=delegate{
                if(loading||styles.SelectedIndex<0||clip.SelectedIndex<0)return;
                int offset;if(!Int32.TryParse(voice.Text,out offset))offset=101;
                bindings[Deliveries[styles.SelectedIndex].Key]=new ActionRule{clip=clips[clip.SelectedIndex],form=offset,face=still.SelectedIndex<=0?null:ShellFaces[still.SelectedIndex-1]};
            };
            styles.SelectionChanged+=delegate{loadMapping();};clip.SelectionChanged+=delegate{setMapping();};still.SelectionChanged+=delegate{setMapping();};voice.TextChanged+=delegate{setMapping();};loadMapping();
            var bubble=tab("气泡","theme");
            var sample=new Grid{Margin=new Thickness(0,3,0,3),MinHeight=92};
            AutomationProperties.SetAutomationId(sample,"edit-bubble-preview");
            bubble.Children.Add(sample);
            UtilityText(bubble,"仅预览「跟随角色」主题。已选的固定配色仍然优先。");
            var presets=new[]{"signal","night","mint","paper"};var badges=new[]{"tv","moon","leaf","none"};var trims=new[]{"wave","stars","none"};
            var original=pack.bubble;
            var preset=AppearanceOptions("角色主题","edit-preset",new[]{"粉白放送","深蓝夜映","薄荷绿","经典暖白"},Array.IndexOf(presets,original.preset));
            var badge=AppearanceOptions("气泡图标","edit-badge",new[]{"天线电视","月牙","叶子","无"},Array.IndexOf(badges,original.badge));
            var trim=AppearanceOptions("气泡装饰","edit-trim",new[]{"声波","星图","无"},Array.IndexOf(trims,original.trim));
            ExplainField(bubble,"基础主题",preset);
            var twocolumns=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            var aLeft=new StackPanel{Margin=new Thickness(0,0,5,0)};var aRight=new StackPanel{Margin=new Thickness(5,0,0,0)};
            twocolumns.Children.Add(aLeft);twocolumns.Children.Add(aRight);bubble.Children.Add(twocolumns);
            ExplainField(aLeft,"标题图标",badge);ExplainField(aRight,"装饰",trim);
            var accent=EditText(aLeft,"强调色（#RRGGBB）","edit-accent",original.accent,7);
            var outline=EditText(aRight,"轮廓色（#RRGGBB）","edit-outline",original.outline,7);
            var preview=EditText(bubble,"气泡预览文字","edit-sample",book.sampleText,90);
            preset.SelectionChanged+=delegate{
                int i=preset.SelectedIndex;if(i<0)return;
                if(presets[i]==original.preset){
                    badge.SelectedIndex=Array.IndexOf(badges,original.badge);trim.SelectedIndex=Array.IndexOf(trims,original.trim);
                    accent.Text=original.accent;outline.Text=original.outline;
                }else{
                    var baseTheme=Packs.themes[presets[i]];
                    badge.SelectedIndex=Array.IndexOf(badges,baseTheme.badge);trim.SelectedIndex=Array.IndexOf(trims,baseTheme.trim);
                    accent.Text=baseTheme.accent;outline.Text=baseTheme.outline;
                }
            };
            Func<string,bool> colorOK=value=>System.Text.RegularExpressions.Regex.IsMatch(value,"^#[0-9a-fA-F]{6}$");
            bool scheduled=false;
            Action draw=delegate{
                if(scheduled||_closing)return;
                scheduled=true;
                win.Dispatcher.BeginInvoke(new Action(delegate{
                    scheduled=false;
                    if(_closing||_packEditor!=win||preset.SelectedIndex<0||badge.SelectedIndex<0||trim.SelectedIndex<0)return;
                    var key=presets[preset.SelectedIndex];
                    var next=(key==original.preset?original:Packs.themes[key]).Duplicate();
                    next.badge=badges[badge.SelectedIndex];next.trim=trims[trim.SelectedIndex];
                    if(colorOK(accent.Text))next.accent=accent.Text;
                    if(colorOK(outline.Text))next.outline=outline.Text;
                    next.styled=next.styled || key!=original.preset || next.badge!=original.badge || next.trim!=original.trim ||
                        next.accent!=original.accent || next.outline!=original.outline;
                    new BubbleSample(sample,pack.primary,FollowSpeakerTheme,1,.91,
                        String.IsNullOrWhiteSpace(preview.Text)?book.sampleText:preview.Text,
                        null,null,null,null,next,String.IsNullOrWhiteSpace(name.Text)?pack.name:name.Text.Trim());
                }));
            };
            foreach(var value in new[]{accent,outline,preview,name})value.TextChanged+=delegate{draw();};
            foreach(var value in new[]{preset,badge,trim})value.SelectionChanged+=delegate{draw();};
            draw();
            pages.SelectedIndex=0;
            bool saving=false;
            var save=UtilityButton(actions,"保存并重新扫描","edit-save",delegate{});
            var cancel=UtilityButton(actions,"取消","edit-cancel",()=>win.Close());
            save.Click+=async delegate{
                if(saving || _closing)return;
                try{
                    var changes=new Dictionary<string,object>();var info=new Dictionary<string,object>();
                    PutIfChanged(changes,"name",pack.name,name);
                    PutIfChanged(info,"description",book.description,description);
                    PutIfChanged(info,"address",book.address,address);
                    PutIfChanged(info,"activity",book.activity,activity);
                    PutIfChanged(info,"focus",book.focus,focus);
                    PutIfChanged(info,"sampleText",book.sampleText,preview);
                    string t=tone.SelectedIndex==0?"bright":"quiet";if(t!=book.tone)info["tone"]=t;
                    var opt=choices.Text.Split('|').Select(x=>x.Trim()).ToArray();
                    if(!opt.SequenceEqual(book.options))info["options"]=opt;
                    var ranks=levels.Text.Split('|').Select(x=>x.Trim()).ToArray();
                    if(!ranks.SequenceEqual(book.levels))info["levels"]=ranks;
                    var values=thresholds.Text.Replace('，',',').Split(',').Select(x=>Int32.Parse(x.Trim())).ToArray();
                    if(values.Length!=4 || values[0]!=0 || values[3]>100 || values[1]<=values[0] || values[2]<=values[1] || values[3]<=values[2])
                        throw new InvalidDataException("好感门槛需要从 0 开始的四个递增整数，最高为 100。");
                    if(!values.SequenceEqual(book.thresholds))info["thresholds"]=values;
                    if(info.Count>0)changes["persona"]=info;
                    var a=new Dictionary<string,object>();
                    if(selected==null){a["add"]=true;a["label"]=display.Text.Trim();}
                    else PutIfChanged(a,"label",selected.label,display);
                    if(!String.IsNullOrWhiteSpace(png.Text))a["png"]=png.Text.Trim().Trim('"');
                    if(selected==null||selected.half!=(frame.SelectedIndex==1))a["framing"]=frame.SelectedIndex==1?"half":"full";
                    if(primary.IsChecked==true&&(selected==null||selected.shell!=pack.primary))a["primary"]=true;
                    if(a.Count>0){a["key"]=selected==null?newId:selected.key;changes["skin"]=a;}
                    if(pending.Count>0)changes["rows"]=pending.Values.OrderBy(x=>(int)x["index"]).ToArray();
                    if(bindings.Count>0)changes["emotions"]=bindings;
                    var theme=new Dictionary<string,object>();
                    if(presets[preset.SelectedIndex]!=original.preset)theme["preset"]=presets[preset.SelectedIndex];
                    if(badges[badge.SelectedIndex]!=original.badge || theme.ContainsKey("preset"))theme["badge"]=badges[badge.SelectedIndex];
                    if(trims[trim.SelectedIndex]!=original.trim || theme.ContainsKey("preset"))theme["trim"]=trims[trim.SelectedIndex];
                    if(theme.ContainsKey("preset")){theme["accent"]=accent.Text.Trim();theme["outline"]=outline.Text.Trim();}
                    else{PutIfChanged(theme,"accent",original.accent,accent);PutIfChanged(theme,"outline",original.outline,outline);}
                    if(theme.Count>0)changes["bubble"]=theme;
                    if(changes.Count==0){status.Text="没有需要保存的修改。";return;}
                    saving=true;save.IsEnabled=cancel.IsEnabled=pages.IsEnabled=false;status.Text="正在核对配置并备份旧包…";
                    var request=new{kind="edit",id=pack.id,revision=pack.revision,patch=changes,protect=ProtectActivePack()};
                    var result=await Task.Run(()=>ScanPacks(_root,request));
                    if(_closing || _packEditor!=win)return;
                    adopt(result);saving=false;win.Close();
                }catch(FormatException){status.Text="好感门槛需要四个整数，用逗号分隔。";}
                 catch(OverflowException){status.Text="数值超出了范围。";}
                 catch(Exception ex){status.Text=ex.Message;}
                finally{saving=false;save.IsEnabled=cancel.IsEnabled=pages.IsEnabled=true;}
            };
            win.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(saving&&!_closing)e.Cancel=true;};
            win.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape&&!saving){win.Close();e.Handled=true;}};
            win.Closed+=delegate{_packEditor=null;parent.IsEnabled=true;};
            parent.IsEnabled=false;win.Show();
        }
    }
}
