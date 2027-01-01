using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Input;

namespace UkagakaBangumi
{
    public partial class PetWindow
    {
        TabControl _wardrobeTabs;
        string _parkedShell;
        string _publishedBinding;
        Action _refreshPackMarker;
        object ProtectActivePack(){
            return RegisteredView(_shellName)==null?null:(object)new{id=_who,shell=_shellName};
        }
        void AnnounceBinding(){
            if(!_profilesBound||_closing||_applyingImport)return;
            if(_refreshPackMarker!=null)_refreshPackMarker();
            if(_selfTest)return;
            string signature=_who+"|"+_shellName+"|"+_roleRevision+"|"+(_parkedShell??"");
            if(signature==_publishedBinding)return;
            string nonce=Guid.NewGuid().ToString("N");
            try{
                WritePetCache("active-character.json",new{
                    pid=System.Diagnostics.Process.GetCurrentProcess().Id,
                    id=_who,shell=_shellName,revision=nonce,parked=_parkedShell
                });
                _publishedBinding=signature;
            }catch(Exception e){Log("binding marker "+e.GetType().Name);}
        }
        string RecoveredName(){
            var v=RegisteredView(_parkedShell);
            return v==null?null:v.Owner.name;
        }
        void OpenPackLibrary() { OpenAppearanceAt(AppearanceTarget.Packs); }
        void AdoptPacks(PackList update){
            PackInfo prior=Registered(_who),current;
            PackView selected;
            if(!update.People.TryGetValue(_who,out current) && prior!=null)
                throw new InvalidDataException("正在使用的角色包未通过检查。请先修复该包，或换成其他伙伴后再扫描。");
            if(update.Views.TryGetValue(_shellName,out selected)){
                if(selected.Owner.id!=_who)throw new InvalidDataException("当前立绘被重新分配。请先切换伙伴。");
            }else if(RegisteredView(_shellName)!=null)
                throw new InvalidDataException("当前立绘已移除，请先换到其他立绘后再扫描。");
            bool change=prior==null || current==null || prior.revision!=current.revision ||
                (_localIdx>=0 && Array.IndexOf(update.LiveNames,_homeSkin==null?_shellName:_homeSkin.Name)!=_localIdx);
            Packs=update;
            LoadRoleBooks();
            if(change){
                LeaveRole();
                UnloadLocalSurface();_localIdx=-1;_localFailed=false;
                LoadTalks();BuildLines();_linesReady=true;
                LoadShell();ApplyBubbleTheme();RefreshCompanion();RefreshFocus();
                if(!_bubbleIsReminder)_bubbleHeading.Text=SpeakerName;
            }
            if(!String.IsNullOrEmpty(_previousShellName)&&!ShellOptions().Contains(_previousShellName))_previousShellName=null;
            if(!String.IsNullOrEmpty(_parkedShell) && !_profilesReadError)SaveState();
            try{WritePetCache("character-packs.json",new{generation=Guid.NewGuid().ToString("N")});}
            catch(Exception e){Log("pack refresh marker "+e.GetType().Name);}
            AnnounceBinding();
            Log("character rescan count="+Packs.items.Length+" views="+Packs.Names.Length+" issues="+Packs.issues.Length);
        }
        static TextBox PackField(string label,string id,int max){
            var field=new TextBox{MaxLength=max,Padding=new Thickness(6,4,6,4),MinHeight=29,VerticalContentAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(field,label);AutomationProperties.SetAutomationId(field,id);
            return field;
        }
        void BuildPackLibrary(StackPanel panel,StackPanel manage,Window win,Action<string> choose,Action<bool> wait,Action rebuild){
            var top=new DockPanel{LastChildFill=true,Margin=new Thickness(0,0,0,7)};
            var scan=UtilityButton(top,"重新扫描","packs-scan",delegate{});
            DockPanel.SetDock(scan,Dock.Right);
            var summary=ScheduleText("",16,ScheduleInk,true);summary.VerticalAlignment=VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(summary,"packs-summary");top.Children.Add(summary);panel.Children.Add(top);
            var list=new ListBox{Background=Brushes.White,MaxHeight=216,BorderBrush=Tint("#CCDBE4"),BorderThickness=new Thickness(1),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(2)};
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(list,"已安装的角色包");AutomationProperties.SetAutomationId(list,"packs-list");
            panel.Children.Add(list);
            var info=ScheduleText("",12,ScheduleMuted);info.TextWrapping=TextWrapping.Wrap;info.Margin=new Thickness(0,6,0,4);
            AutomationProperties.SetAutomationId(info,"packs-selection");panel.Children.Add(info);
            var row=new WrapPanel{Margin=new Thickness(0,2,0,5)};panel.Children.Add(row);
            Func<PackInfo> target=delegate{return list.SelectedIndex>=0 && list.SelectedIndex<Packs.items.Length?Packs.items[list.SelectedIndex]:null;};
            var view=UtilityButton(row,"预览角色","packs-preview",()=>{var item=target();if(item!=null)choose(item.primary);});
            EmphasizeToolButton(view);
            var edit=UtilityButton(row,"编辑","packs-edit",delegate{});
            var folder=UtilityButton(row,"打开此包","packs-reveal",()=>{var item=target();if(item!=null)OpenFolder(Path.Combine("characters",item.id));});
            WardrobeLabel(manage,"添加伙伴",true);
            WardrobeLabel(manage,"将已有角色文件夹放进角色包目录，点「重新扫描」。预览后点「应用」才会切换伙伴。");
            UtilityButton(manage,"打开角色包目录","packs-directory",()=>OpenFolder("characters"));
            WardrobeRule(manage);
            var note=ScheduleText("",12,ScheduleMuted);note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,1,0,6);
            AutomationProperties.SetAutomationId(note,"packs-feedback");panel.Children.Add(note);
            var recover=UtilityButton(panel,"预览原伙伴","packs-restore",delegate{
                if(RegisteredView(_parkedShell)!=null)choose(_parkedShell);
            });
            var marked=new System.Collections.Generic.Dictionary<string,TextBlock>();
            _refreshPackMarker=delegate{
                foreach(var pair in marked){
                    var member=Registered(pair.Key);
                    if(member!=null)pair.Value.Text=member.name+(member.id==_who?"  ·  使用中":"");
                }
                string found=RecoveredName();
                recover.Visibility=found==null?Visibility.Collapsed:Visibility.Visible;
                if(found!=null)recover.Content="找到了 "+found+"，预览后切回";
            };
            win.Closed+=delegate{_refreshPackMarker=null;};
            var problems=new Expander{Header="需要检查的角色包",Visibility=Visibility.Collapsed,Margin=new Thickness(0,2,0,8)};
            var errors=ScheduleText("",12,Tint("#94384F"));errors.TextWrapping=TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(errors,"packs-problems");problems.Content=errors;manage.Children.Add(problems);
            var starter=new Expander{Header="新建角色包",Margin=new Thickness(0,4,0,4),IsExpanded=true,Foreground=ScheduleInk};
            AutomationProperties.SetAutomationId(starter,"packs-create-panel");
            manage.Children.Add(starter);
            var inputs=new StackPanel{Margin=new Thickness(0,9,0,0)};starter.Content=inputs;
            WardrobeLabel(inputs,"只填名字即可。未选 PNG 时使用 UkaDesk 图标，以后可在「编辑」中换图。");
            var name=PackField("角色名","packs-name",24);var id=PackField("角色 ID","packs-id",32);
            inputs.Children.Add(ScheduleText("角色名",12,ScheduleMuted));inputs.Children.Add(name);
            inputs.Children.Add(ScheduleText("固定 ID（可留空自动生成）",12,ScheduleMuted));inputs.Children.Add(id);
            var file=PackField("本地 PNG 路径","packs-png",500);
            var picture=new DockPanel{Margin=new Thickness(0,7,0,6)};
            var browse=UtilityButton(picture,"选择 PNG","packs-browse",delegate{});
            browse.Click+=delegate{
                var dlg=new Microsoft.Win32.OpenFileDialog{Title="选择静态立绘或备用图",Filter="PNG 图片|*.png",Multiselect=false,CheckFileExists=true};
                if(dlg.ShowDialog(win)==true)file.Text=dlg.FileName;
            };
            DockPanel.SetDock(browse,Dock.Right);file.Margin=new Thickness(0,0,8,6);picture.Children.Add(file);inputs.Children.Add(picture);
            var create=UtilityButton(inputs,"创建本机角色包","packs-create",delegate{});
            var createResult=ScheduleText("",12,ScheduleMuted);createResult.TextWrapping=TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(createResult,"packs-create-result");inputs.Children.Add(createResult);
            list.MouseDoubleClick += (sender,e) =>
            {
                var source = e.OriginalSource as DependencyObject;
                if (source != null && ItemsControl.ContainerFromElement(list,source) is ListBoxItem && target()!=null)
                { e.Handled = true; choose(target().primary); }
            };
            list.KeyDown += (sender,e) =>
            {
                if(e.Key==Key.Enter && target()!=null){e.Handled=true;choose(target().primary);}
            };
            list.SelectionChanged+=delegate{
                var p=target();view.IsEnabled=folder.IsEnabled=edit.IsEnabled=p!=null;
                if(p==null){info.Text="";return;}
                info.Text=p.book.description+"\nID  "+p.id+"   ·   v"+p.version+"   ·   "+p.book.count+" 句台词   ·   "+p.skins.Length+" 套立绘";
            };
            Action<string> render=delegate(string selected){
                marked.Clear();list.Items.Clear();int chosen=0;
                foreach(var p in Packs.items){
                    var bar=new DockPanel{Margin=new Thickness(6,6,6,6)};
                    var swatch=new Border{CornerRadius=new CornerRadius(7),Width=15,Height=15,BorderBrush=Tint(p.bubble.outline),BorderThickness=new Thickness(1.5),Background=Tint(p.bubble.primary),
                        Margin=new Thickness(2,0,9,0),VerticalAlignment=VerticalAlignment.Center};
                    DockPanel.SetDock(swatch,Dock.Left);bar.Children.Add(swatch);
                    var types=ScheduleText(p.skins.Any(v=>v.Rig!=null)?"动态立绘":"静态 / 分层",12,ScheduleMuted);
                    types.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(types,Dock.Right);bar.Children.Add(types);
                    var label=ScheduleText(p.name+(p.id==_who?"  ·  使用中":""),14,ScheduleInk,true);
                    marked[p.id]=label;
                    label.TextTrimming=TextTrimming.CharacterEllipsis;bar.Children.Add(label);
                    var entry=new ListBoxItem{Content=bar,Tag=p.id,HorizontalContentAlignment=HorizontalAlignment.Stretch};
                    AutomationProperties.SetName(entry,p.name);AutomationProperties.SetAutomationId(entry,"pack-"+p.id);
                    if(p.id==selected)chosen=list.Items.Count;
                    list.Items.Add(entry);
                }
                if(list.Items.Count>0){list.SelectedIndex=chosen;list.ScrollIntoView(list.SelectedItem);}else{view.IsEnabled=folder.IsEnabled=edit.IsEnabled=false;}
                summary.Text=Packs.items.Length+" 位伙伴 · "+Packs.Names.Length+" 套立绘";
                string[] absent=_people.Keys.Where(key=>key!=OriginalId && Registered(key)==null).ToArray();
                var notes=Packs.issues.Concat(absent.Select(key=>key+" · 未安装，手账仍在本机保留。")).ToArray();
                errors.Text=String.Join("\n",notes);problems.Visibility=notes.Length==0?Visibility.Collapsed:Visibility.Visible;
                problems.IsExpanded=notes.Length>0;
                if(_refreshPackMarker!=null)_refreshPackMarker();
            };
            edit.Click+=delegate{
                var item=target();if(item==null)return;
                EditPack(win,item,updated=>{
                    try{AdoptPacks(updated);rebuild();render(item.id);}
                    catch(InvalidDataException ex){note.Text="文件已保存，尚未载入。"+ex.Message+" 修复后请重新扫描。";return;}
                    note.Text="保存完成。旧版保留在 characters\\.history。";
                });
            };
            render(_who);
            bool busy=false;
            Action<bool> rescan=async delegate(bool add){
                if(busy || _closing)return;
                string next=add?id.Text.Trim():target()==null?_who:target().id;
                if(add && next.Length==0)next="role_"+Guid.NewGuid().ToString("N").Substring(0,10);
                string display=name.Text.Trim(),picturePath=file.Text.Trim().Trim('"');
                if(add && (display.Length==0 || !ValidRoleId(next))){
                    createResult.Text="请填写角色名。ID 仅支持小写字母开头的英文、数字和下划线。";return;
                }
                if(add&&(_profilesReadError||_people.ContainsKey(next))){
                    createResult.Text=note.Text=_profilesReadError?"请先检查只读档案，再创建伙伴。":
                        "这个 ID 已有关联手账。恢复请放回原包后重新扫描。新建请留空自动生成 ID。";
                    return;
                }
                object args=add?(object)new{id=next,name=display,png=picturePath,protect=ProtectActivePack()}:null;
                busy=true;wait(true);note.Text="正在检查本机文件…";
                try{
                    var updated=await Task.Run(()=>ScanPacks(_root,args));
                    if(_closing||win!=_appearanceWindow)return;
                    try{AdoptPacks(updated);rebuild();render(next);}
                    catch(InvalidDataException ex){
                        note.Text=(add?"文件已创建，尚未载入。":"")+ex.Message;
                        if(add)createResult.Text=note.Text;
                        return;
                    }
                    if(add){
                        name.Clear();id.Clear();file.Clear();starter.IsExpanded=false;
                        note.Text="已创建 "+display+"。点「预览角色」查看，当前伙伴未切换。";
                    }else if(RecoveredName()!=null)note.Text="原立绘已恢复。当前伙伴保持不变，可预览后点「应用」切回。";
                    else note.Text=updated.issues.Length==0?"扫描完成。所有角色包均可用。":"已显示可用角色，详情请看下方提示。";
                }catch(Exception error){
                    note.Text=error.Message;
                    if(add)createResult.Text=note.Text;
                }finally{busy=false;if(!_closing&&win==_appearanceWindow)wait(false);}
            };
            scan.Click+=delegate{rescan(false);};
            create.Click+=delegate{rescan(true);};
        }
    }
}
