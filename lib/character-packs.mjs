/**
 * UkaDesk local character packs, format 1. One reader is shared by the desktop
 * bridge, backup preview, panel and authoring tool. No scripts from packs run.
 */
import zlib from 'node:zlib';
import fs from 'node:fs';
import path from 'node:path';
import { createHash, randomUUID } from 'node:crypto';

const MB=1024*1024;
const schema=1;
const obj=x=>!!x && typeof x==='object' && !Array.isArray(x);
const hash=bytes=>createHash('sha256').update(bytes).digest('hex');
const badKeys=new Set(['__proto__','constructor','prototype','__type']);
const blockedNames=/^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i;
export function characterId(id){
  return typeof id==='string' && /^[a-z][a-z0-9_]{0,31}$/.test(id) && id!=='pet' &&
    !badKeys.has(id) && !blockedNames.test(id);
}
const groups=/^[A-Za-z][A-Za-z0-9_@.-]{0,63}$/;
const clipPattern=/^([A-Za-z][\w@.-]{0,63}):(\d{1,3})$/;
function check(ok,desc){if(!ok)throw new Error(desc);}
function string(x,desc,max=100){
  check(typeof x==='string' && x.trim() && x.length<=max && !/[\u0000-\u0008\u000b\u000c\u000e-\u001f]/.test(x),desc);
  return x.trim();
}
function title(x,desc,max=50){
  const s=string(x,desc,max);check(!/[\r\n\t]/.test(s),desc);return s;
}
function tuple(a,n,desc,limit=180){
  check(Array.isArray(a)&&a.length===n,desc+' 需要 '+n+' 项');
  return a.map((x,i)=>string(x,desc+' 第 '+(i+1)+' 项',limit));
}
function integer(x,low,high,label){
  check(Number.isInteger(x)&&x>=low&&x<=high,label+' 应在 '+low+' 至 '+high+' 之间');return x;
}
function safePart(p){
 return p && p.length<=160 && !/[\x00-\x1f\\:*?"<>|#%]/u.test(p) && !/^[. ]|[. ]$/.test(p) && !blockedNames.test(p);
}
function filePath(base,rel,asDir=false,optional=false){
  check(typeof rel==='string'&&rel.length>0&&rel.length<=340&&rel.split('/').every(safePart),'路径必须是包内相对路径，用 / 分隔目录');
  let file=base;
  for(const part of rel.split('/')){
    file=path.join(file,part);
    const st=fs.lstatSync(file,{throwIfNoEntry:false});
    if(!st && optional)return null;
    check(st&&!st.isSymbolicLink(),'缺少文件或路径为链接 '+rel);
  }
  const st=fs.lstatSync(file);
  check(asDir?st.isDirectory():st.isFile(),rel+' 文件类型不符');
  return file;
}
function bytes(file,max){
  check(fs.statSync(file).size<=max,path.basename(file)+' 超过大小限制');
  return fs.readFileSync(file);
}
function parse(data,desc){
  try{
    const value=JSON.parse(new TextDecoder('utf8',{fatal:true}).decode(data).replace(/^\uFEFF/,''),(k,v)=>{
       if(badKeys.has(k))throw new Error('保留字段');return v;
    });
    check(obj(value),'需要 JSON 对象');
    function verifyDepth(item,depth=0){
      if(item&&typeof item==='object'){
        check(depth<34,'数据层次过深');
        for(const child of Object.values(item))verifyDepth(child,depth+1);
      }else if(typeof item==='number')check(Number.isFinite(item),'数值不正确');
    }
    verifyDepth(value);
    return value;
  }catch{throw new Error(desc+' 格式无效，请检查 UTF-8、JSON 逗号及保留字段');}
}
function read(base,rel,required=true,max=MB){
  const p=filePath(base,rel,false,!required);
  return p?parse(bytes(p,max),rel):{};
}
function png(data,label,limit=4096){
  check(data.length>32 && data.subarray(0,8).toString('hex')==='89504e470d0a1a0a' && data.toString('ascii',12,16)==='IHDR' &&
     data.readUInt32BE(16)>0 && data.readUInt32BE(20)>0 && data.readUInt32BE(16)<=limit && data.readUInt32BE(20)<=limit &&
     data.toString('ascii',data.length-8,data.length-4)==='IEND',label+' 需要有效 PNG，边长不超过 '+limit);
  let offset=8,hasPixels=false,count=0;
  while(offset<data.length){
    check(offset+12<=data.length && ++count<=16384,label+' 的 PNG 文件不完整');
    const length=data.readUInt32BE(offset);
    const tag=data.toString('ascii',offset+4,offset+8),end=offset+8+length;
    check(end+4<=data.length && (offset!==8||length===13),label+' 的 PNG 文件不完整');
    if(zlib.crc32)check(zlib.crc32(data.subarray(offset+4,end))===data.readUInt32BE(end),label+' 的 PNG 数据损坏');
    if(tag==='IDAT'&&length>0)hasPixels=true;
    if(tag==='IEND')check(!length && end+4===data.length,label+' 的 PNG 结尾错误');
    offset=end+4;
  }
  check(hasPixels,label+' 的 PNG 缺少像素数据');
}
const faces=['normal','happy','sad','surprise','sleepy','think','bashful'];
const emotionList='calm smile wink tease curious question think surprise shock bashful doubt protest sheepish concern wistful moved sleepy cry'.split(' ');
function checkPoster(dir){
  const folder=filePath(dir,'surface0.png');
  const fingerprint=createHash('sha256');
  function checkArt(file,rel){
    const data=bytes(file,16*MB);
    png(data,rel);
    fingerprint.update(JSON.stringify([rel,data.length])).update(data);
  }
  checkArt(folder,'surface0.png');
  if(fs.existsSync(path.join(dir,'portraits.json')))throw new Error('扩展包静态图请使用 faces.json');
  const map=read(dir,'faces.json',false);
  fingerprint.update(JSON.stringify(map));
  const seen=new Set(['surface0.png']);
  function image(rel){
    if(!rel||seen.has(rel))return;
    check(typeof rel==='string' && /\.png$/i.test(rel),'表情与口型只可使用 PNG');
    checkArt(filePath(dir,rel),rel);seen.add(rel);
  }
  if(map.faces!=null)check(obj(map.faces),'faces.json 的 faces 必须是对象');
  for(const [name,face] of Object.entries(map.faces||{})){
    check(faces.includes(name) && obj(face),'未知的表情 '+name);
    image(face.base);
    if(face.overlay!=null){
      check(Array.isArray(face.overlay)&&face.overlay.length<=12,'每个表情最多 12 个叠层');
      for(const overlay of face.overlay){check(obj(overlay)&&overlay.src,'缺少叠层图');image(overlay.src);}
    }
  }
  image(map.mouth?.src);
  for(const f of ['talk.png',...faces.map((_,i)=>'surface'+i+'.png')]){
    if(filePath(dir,f,false,true))image(f);
  }
  return fingerprint.digest('hex');
}
const baseColors={
  signal:{night:false,badge:'tv',trim:'wave',top:'#FFF7F9',bottom:'#FFFEFD',ink:'#392738',accent:'#AD2856',outline:'#F58CAB',primary:'#C13363',buttonText:'#FFFFFF',secondary:'#FDEBF0',edge:'#F3BDCE',hover:'#FAD6E2',active:'#FCE1EB',rim:'#FFFBFC',shadow:'#562337',primaryHover:'#A71F51',close:'#97526B'},
  night:{night:true,badge:'moon',trim:'stars',top:'#28354E',bottom:'#19233A',ink:'#F3F8FF',accent:'#ACDEFF',outline:'#89C9FF',primary:'#9DD8FF',buttonText:'#162840',secondary:'#2B405B',edge:'#587DA2',hover:'#3C5574',active:'#394F6B',rim:'#172136',shadow:'#09142B',primaryHover:'#C1E7FF',close:'#CEE8FF'},
  mint:{night:false,badge:'leaf',trim:'wave',top:'#ECFAF3',bottom:'#FCFFFE',ink:'#173C35',accent:'#116859',outline:'#55BA9E',primary:'#146A59',buttonText:'#FFFFFF',secondary:'#DDF5EB',edge:'#99D6C6',hover:'#CCE9DE',active:'#CEEEE2',rim:'#FBFFFD',shadow:'#143B34',primaryHover:'#115044',close:'#345E57'},
  paper:{night:false,badge:'none',trim:'none',top:'#FFFDF8',bottom:'#FFFDF8',ink:'#241F1C',accent:'#913F46',outline:'#D7C9B6',primary:'#913F46',buttonText:'#FFFFFF',secondary:'#FAE9E5',edge:'#D7C9B6',hover:'#F4D8D4',active:'#FAE9E5',rim:'#FFFDF8',shadow:'#40291B',primaryHover:'#6D2733',close:'#913F46'}
};
function palette(input){
 const preset=input.preset??'mint';
 check(Object.hasOwn(baseColors,preset),'bubble.json 的 preset 需为 signal / night / mint / paper');
 const b={...baseColors[preset]};
 for(const k of Object.keys(input)){
   if(k==='preset')continue;
   check(Object.hasOwn(b,k),'bubble.json 不支持字段 '+k);
   const x=input[k];
   if(k==='badge')check(['tv','moon','leaf','none'].includes(x),'未知的气泡图标');
   else if(k==='trim')check(['wave','stars','none'].includes(x),'未知的气泡装饰');
   else if(k==='night')check(typeof x==='boolean','night 必须为布尔值');
   else check(typeof x==='string'&&/^#[a-f0-9]{6}$/i.test(x),'bubble.json 的 '+k+' 需要 #RRGGBB');
   b[k]=x;
 }
 return {...b,preset,styled:preset!=='paper'||Object.keys(input).length>1};
}
function motions(raw){
 const emotions={}, clips={},gestures={};
 for(const key of ['emotions','clips','gestures','lip','hitAreas'])if(raw[key]!=null)check(obj(raw[key]),'motions.json 的 '+key+' 需要对象');
 const goodClip=x=>typeof x==='string'&&clipPattern.test(x)&&!badKeys.has(x.split(':')[0]);
 for(const [key,v] of Object.entries(raw.emotions||{})){
   const value=typeof v==='string'?{clip:v}:v;
   check(emotionList.includes(key)&&obj(value),'未知情绪 '+key);
   if(value.clip!=null)check(goodClip(value.clip),'动作应写成 组名:序号，检查 '+key);
   if(value.face!=null)check(faces.includes(value.face),'未知静态表情 '+key);
   emotions[key]={clip:value.clip,face:value.face,label:value.label==null?undefined:title(value.label,key,18),
     form:value.form==null?undefined:integer(value.form,-100,100,'嘴型偏移')};
 }
 for(const [key,v] of Object.entries(raw.clips||{})){
   check(goodClip(key),'无效的动作 '+key);clips[key]=title(v,'动作名称',32);
 }
 for(const [key,v] of Object.entries(raw.gestures||{})){
   check(['head','face','body','foot','rest'].includes(key),'未知的互动区域 '+key);
   const list=typeof v==='string'?[v]:v;
   check(Array.isArray(list)&&list.length<=32&&list.every(x=>goodClip(x)||faces.includes(x)),'无效互动动作 '+key);
   gestures[key]=list;
 }
 const lip={open:'ParamMouthOpenY',form:'ParamMouthForm',hide:[],...raw.lip};
 check([lip.open,lip.form].every(x=>typeof x==='string'&&groups.test(x))&&Array.isArray(lip.hide)&&lip.hide.length<=12&&lip.hide.every(x=>typeof x==='string'&&groups.test(x)),'口型参数无效');
 const hitAreas=['face','head','foot','body'].map((key,i)=>title(raw.hitAreas?.[key]??['Face','Hair','Foot','Body'][i],'点击区域',48));
 const portraitCues={};
 if(raw.portraitCues!=null)check(obj(raw.portraitCues),'portraitCues 必须是动作映射');
 const standard="default behind cross point hug think read tea hello rub stretch turn".split(" ");
 const mini="default hips sign hug cover tea behind hello cheer sit knees sleep cross".split(" ");
 for(const [name,row] of Object.entries(raw.portraitCues||{})){
   check(obj(row)&&groups.test(name)&&standard.includes(row.standard)&&mini.includes(row.mini),'分层姿势无效 '+name);
   portraitCues[name]={standard:row.standard,mini:row.mini,expression:integer(row.expression,0,16,'expression')};
 }
 const resetParameters=raw.resetParameters??[];
 check(Array.isArray(resetParameters)&&resetParameters.length<=48&&
   resetParameters.every(x=>typeof x==='string' && /^[A-Za-z][A-Za-z0-9_]{0,63}$/.test(x) && !badKeys.has(x) && x!==lip.open && !lip.hide.includes(x)) &&
   new Set(resetParameters).size===resetParameters.length,'resetParameters 需要不重复的模型参数，不能包含开口或隐藏通道');
 check(raw.spokenHits==null||typeof raw.spokenHits==='boolean','spokenHits 必须为布尔值');
 return {emotions,clips,gestures,portraitCues,resetParameters,spokenHits:raw.spokenHits===true,lip:{open:lip.open,form:lip.form,hide:lip.hide},hitAreas};
}



// A pack may select the application-owned renderer only for the built-in identity.
// Paths, scripts and motion definitions cannot be supplied by a character pack.
const shioriClips = ['Idle:0','Greet:0','Greet:1','Page:0','Page:1','Hold:0','Hold:1',
 'React:0','React:1','React:2','React:3','Rest:0','Touch:0','Touch:1'];
const defaults={
 random:'我在这里，想聊什么都行。',chat:'最近有没有特别想和我分享的事？',firstBoot:'你好，{nickname}。以后一起看番吧。',selfIntro:'想听我说话，点一下就好。',close:'下次见。',click:'嗯，我在。',nade:'摸到了。',poke:'怎么啦？',hug:'一起待一会儿吧。',praise:'谢谢你。',soft:'嗯，没关系。',manyPats:'好啦，休息一下。',lateNight:'夜深了，记得休息。',goodnight:'晚安。',invite:'今天想一起做什么？',option1:'好，一起聊聊。',option2:'我就在这里陪着你。',later:'好，等你有空。',recall1:'上次的约定我还记得。',recall2:'上次一起安静地待了一会儿。',episodeMemory1:'还记得那张明信片吗？',episodeMemory2:'下次还一起看星星吧。',dutyDone:'辛苦了，今天的任务完成了。',focusDone:'时间到了，放松一下吧。',rest:'我也休息一下。',finale:'看完了，片尾也很好看。',bump:'已经帮你记好了。',quick:'记下了。',catchupFull:'终于赶上进度了。',bumpRapid:'今天看了好多。',worry:'记得休息一下。',menuOpen:'需要我帮忙吗？',openPanel:'一起看看排片吧。',wheel:'这个大小怎么样？',midnight:'新的一天开始了。',morning:'早上好。',noon:'记得吃午饭。',evening:'晚上好。',night:'今天也辛苦了。',hourly:'现在是 {hour} 点。',idleLong:'等你有空，我们再聊。',birthday:'生日快乐！',anniversary:'我们已经认识 {days} 天了。',todayHas:'今天有 {count} 部。',todayEmpty:'今天没有排片。',todayBehind:'有 {behind} 部待补。',todayNext:'下一部是《{name_cn}》。',catchup:'慢慢看，别着急。',pending:'还有待补的条目。',askSync:'现在同步 Bangumi 吗？',syncOk:'同步完成。',refresh:'排片更新了。',powerOn:'进入省电模式。',powerOff:'恢复动画。',guess:'猜一个数字吧。',rps:'来猜拳吧。',win:'你赢了！',lose:'这次我先赢一局。',tie:'平局。',newLetter:'有新年信，记得看看。'
};
function buildBook(id,name,p,lines,story){
 const legacy=id==='tiara';
 if(p.usePackVoice!=null)check(typeof p.usePackVoice==='boolean','人格 usePackVoice 需要布尔值');
 const usePackVoice=!legacy||p.usePackVoice===true;
 const address=title(p.address??(usePackVoice?'你':'邻座'),'默认称呼',12);
 check(!/[{}]/.test(address),'称呼不能含大括号');
 const levels=tuple(p.levels??['初识','熟络','默契','信赖'],4,'关系阶段',28);
 const thresholds=p.thresholds??[0,20,45,75];
 check(Array.isArray(thresholds)&&thresholds.length===4&&thresholds[0]===0&&thresholds.every((x,i)=>Number.isInteger(x)&&x<=100&&(!i||x>thresholds[i-1])),'好感门槛 thresholds 需要从 0 开始的四个递增整数，最高 100');
 const book={id,usePackVoice,description:string(p.description??name+'，你的桌面伙伴。','简介',260),
    address,activity:title(p.activity??'一起坐坐','专属活动',24),focus:title(p.focus??'一起专注','专注名称',24),
    options:tuple(p.options??['聊聊天','陪我坐一会儿'],2,'互动选项',22),levels,thresholds,
    tone:p.tone??'quiet',fallback:string(p.fallback??'我在。','缺省台词',120),
    emptySchedule:string(p.emptySchedule??'今天没有排片。','空番单',160),
    sampleText:string(p.sampleText??'你好，今天想看什么？','预览台词',90)};
 check(['quiet','bright'].includes(book.tone),'tone 请选择 bright 或 quiet');
 const stories=story.stories??[];
 check(Array.isArray(stories)&&stories.length<=60,'stories 需要短篇数组');
 const keys=new Set();
 book.stories=stories.map((row,i)=>{
   check(Array.isArray(row)&&row.length===10,'短篇 '+(i+1)+' 需要 10 个字段');
   let key=title(row[0],'短篇编号',95);
   const existing=legacy&&['first-page','after-credits','next-season','two-cups','after-duty','president-note'].includes(key);
   if(!existing&&!key.startsWith(id+'-'))key=id+'-'+key;
   check((existing||/^[a-z0-9_]+-[a-z0-9_-]{1,60}$/.test(key))&&!keys.has(key),'短篇编号重复或格式无效 '+key);
   keys.add(key);
   check(/^\d{1,3}$/.test(String(row[7]))&&Number(row[7])<=100,'剧情门槛无效');
   return [key,...row.slice(1).map((x,j)=>j===6?String(x):string(x,'故事字段',800))];
 });
 book.episode=title(story.episode??'窗台上的明信片','故事标题');
 book.endpoints=tuple(story.endpoints??['去寄明信片','再看一会儿星星'],2,'故事分支',24);
 const opening=story.opening??[['窗台上有一张没写完的明信片。','上面画了一颗星星。'],['你想把它送给谁呢？','窗外的风翻动了纸页。'],['要现在去寄吗？','我们有两个选择。']];
 const endings=story.endings??[[['信箱在路口。','明信片落进了信箱。'],['有人会收到这颗星星。','记下了这一次选择。']],[['先看看今晚的天空吧。','夜色里，星光渐渐亮了起来。'],['明天再寄也来得及。','记下了这一次选择。']]];
 check(Array.isArray(opening)&&opening.length===3&&Array.isArray(endings)&&endings.length===2,'长篇需要三幕开头和两个结局');
 book.opening=opening.map(row=>tuple(row,2,'对白',480));
 book.endings=endings.map(side=>{check(Array.isArray(side)&&side.length===2,'每个结局需要两幕');return side.map(row=>tuple(row,2,'对白',480));});
 book.letter=tuple(story.letter??['新的一年','谢谢你的陪伴。','新年快乐。'],3,'来信',400);
 book.sample=tuple(story.sample??['初见','你好。','灯亮了。','以后请多关照。','又是新的一天。'],5,'对白示例',360);
 const pools={};let count=0;
 for(const [key,rows] of Object.entries(lines)){
   if(legacy&&['menu','version','note'].includes(key)){pools[key]=rows;continue;}
   check(/^[a-zA-Z][a-zA-Z0-9_]{0,47}$/.test(key)&&Array.isArray(rows)&&rows.length<=500,'台词池 '+key+' 格式无效');
   pools[key]=rows.map((row,i)=>{
     const label='dialogue.json '+key+'['+i+']';
     const item=typeof row==='string'?{text:row}:row;
     check(obj(item),label+' 需要台词');
     const text=string(item.text,label,320);
     const face=item.face??'normal',delivery=item.delivery??'auto';
     check(faces.includes(face),label+' 的 face 无效');
     check(delivery==='auto'||emotionList.includes(delivery),label+' 的 delivery 无效');
     if(item.when!=null)check(obj(item.when),label+' 的条件无效');
     count++;
     return {...item,text,face,...(!usePackVoice&&item.delivery==null?{}:{delivery})};
   });
 }
 check(count>0&&count<=4000,'请提供 1–4000 条台词');
 book.count=count;
 if(usePackVoice){
   for(const [k,text] of Object.entries(defaults))if(!pools[k]?.length)pools[k]=[{text,face:'normal',delivery:'calm'}];
   for(let i=0;i<4;i++){
     if(!pools['greet'+i]?.length)pools['greet'+i]=pools.greet0??pools.firstBoot;
     if(!pools['touch'+i]?.length)pools['touch'+i]=pools.nade;
     if(!pools['closeChat'+i]?.length)pools['closeChat'+i]=pools.chat;
   }
 }
 book.pools=pools;return book;
}



function compilePack(root,base,folder,aliases,issues){
 const dir=filePath(base,folder,true), manifest=read(dir,'character.json',true,64*1024);
 const {id}=manifest;
 check(manifest.schema===schema,'不支持的角色包版本，当前支持 schema 1');
 check(characterId(id)&&id===folder,'角色 ID 需与文件夹名一致，只用小写英文字母、数字和下划线，以字母开头');
 const name=title(manifest.name,'角色名称',24);check(!/[{}<>]/.test(name),'角色名不能含大括号或尖括号');
 const version=title(manifest.version??'1.0.0','版本号',30);
 const info={id,name,version,order:integer(manifest.order??100,0,100000,'排序'),
    book:buildBook(id,name,read(dir,'persona.json',false),read(dir,'dialogue.json'),read(dir,'stories.json',false)),
    bubble:palette(read(dir,'bubble.json',false)),motions:motions(read(dir,'motions.json',false)),skins:[],models:{}};
 info.poolCounts=Object.fromEntries(Object.entries(read(dir,'dialogue.json')).filter(([,v])=>Array.isArray(v)).map(([k,v])=>[k,v.length]));
 const art=read(dir,'art.json');
 check(Array.isArray(art.skins)&&art.skins.length>=1&&art.skins.length<=24,'art.json 需要 1–24 款立绘');
 const keys=new Set(), posters=new Map();
 for(const item of art.skins){
   check(obj(item)&&typeof item.key==='string'&&/^[a-z][a-z0-9_-]{0,39}$/.test(item.key)&&!badKeys.has(item.key)&&!keys.has(item.key),'立绘 key 重复或格式不正确');
   keys.add(item.key);
   const shell=aliases[id]?.[item.key]??(id+'--'+item.key);
   const shared=item.sharedShell;
   let folderRel='';
   if(shared!=null){
     check(id==='tiara'&&shared===shell&&['master','tiara-a','tiara-c','tiara2'].includes(shared),'sharedShell 只供旧版内置套装使用');
     check(fs.existsSync(path.join(root,'shell',shell,'surface0.png')),'旧版立绘不存在 '+shell);
   }else{
     const p=filePath(dir,item.art,true);
     if(!posters.has(p))posters.set(p,checkPoster(p));
     folderRel=item.art;
   }
   let model='';
   if(item.renderer!=null){
     check(item.renderer==='shiori' && id==='tiara' &&
         ['tiara-a','tiara-c'].includes(item.key) && item.portraitParameter==='ParamPortrait' &&
         !item.automatic&&!item.model,'只有栞的内置全身和半身能启用动态渲染');
     model='shiori';
     if(!info.models.shiori){
       info.models.shiori={manifest:'{}',files:[],clips:shioriClips};
       const selected=[...Object.values(info.motions.emotions).map(v=>v.clip),
         ...Object.values(info.motions.gestures).flat().filter(x=>!faces.includes(x))];
       const missing=selected.filter(x=>x&&!shioriClips.includes(x));
       if(missing.length)issues.push(folder+' · 未找到 '+[...new Set(missing)].join('、')+'，对应动作回到待机。');
     }
   }else if(item.model!=null){
     issues.push(folder+' · 外部动态模型未载入，当前使用静态立绘。');
   }
   const frame=item.framing??'full';check(['full','half'].includes(frame),'framing 需为 full 或 half');
   const half=frame==='half', bottom=item.bottom??(half?.646:.964), top=item.top??.012;
   check(Number.isFinite(bottom)&&Number.isFinite(top)&&bottom>=.2&&bottom<=1.25&&top>=0&&top<bottom-.05,'裁切参数无效');
   const label=title(item.label??item.key,'立绘名称',46);
   const portraitParameter=model?(item.portraitParameter??null):null;
   if(portraitParameter!==null){
      check(typeof portraitParameter==='string' && /^[A-Za-z][A-Za-z0-9_]{0,63}$/.test(portraitParameter) &&
        !badKeys.has(portraitParameter) && !info.motions.resetParameters.includes(portraitParameter) && ![info.motions.lip.open,info.motions.lip.form].includes(portraitParameter),
        'portraitParameter 必须是单独的构图参数');
   }
   if(item.automatic!=null){
     check(obj(item.automatic)&&!item.sharedShell&&!item.model&&!portraitParameter,'自动构图只引用本包的两套立绘');
   }
   info.skins.push({shell,key:item.key,label,art:folderRel,model,half,bottom,top,portraitParameter});
   if(item.key===art.primary)info.primary=shell;
 }
 // Resolution is confined to concrete views in this pack. No alias chains.
 for(const entry of art.skins){
   if(entry.automatic==null)continue;
   const {full,half,threshold=.7}=entry.automatic;
   const find=key=>art.skins.find(v=>v.key===key && !v.automatic);
   const large=find(full),small=find(half);
   check(large && small && large!==small && (large.framing??'full')==='full' && small.framing==='half','自动构图需要同一包内的全身和半身立绘');
   check(Number.isFinite(threshold)&&threshold>=.5&&threshold<=2,'自动构图切换比例需介于 0.5 和 2.0');
   const a=info.skins.find(s=>s.key===full),b=info.skins.find(s=>s.key===half);
   info.skins.find(s=>s.key===entry.key).automatic={full:a.shell,half:b.shell,threshold};
 }
 if(art.primary!=null)check(info.primary,'primary 需要指向已声明的立绘');
 info.primary??=info.skins[0].shell;
 // Include every PNG actually read (also nested face bases, overlays and mouth).
 info.artRevision=hash(JSON.stringify([...posters.values()]));
 return info;
}
function reason(e){
 if(e.code)return '文件访问失败（'+e.code+'）';
 return String(e.message||'读取失败').replace(/[\r\n]/g,' ').slice(0,180);
}
// Keep the original account and shell keys when upgrading a TIARA install.
const historicalBindings={
  tiara:{master:'master','tiara-a':'tiara-a','tiara-c':'tiara-c',tiara2:'tiara2'}
};
function alignBindings(root,base,issues){
  let supplied={};
  try{supplied=read(base,'bindings.json',false,64*1024);}
  catch(e){issues.push('bindings.json · '+reason(e));}
  if(!Object.keys(supplied).length&&!Object.keys(historicalBindings).some(id=>fs.existsSync(path.join(base,id))))return {};
  if(Object.entries(historicalBindings).some(([id,rows])=>Object.entries(rows).some(([key,x])=>supplied[id]?.[key]!==x)) ||
     Object.entries(supplied).some(([id,rows])=>!obj(rows)||Object.keys(rows).some(k=>!Object.hasOwn(historicalBindings[id]||{},k))))
    issues.push('bindings.json · 请还原兼容表，当前沿用旧版立绘编号。新角色无需加入此表。');
  return historicalBindings;
}
export function readPackCatalog(root){
 const base=path.join(root,'characters');
 const result={schema,items:[],issues:[],reserved:[],themes:Object.fromEntries(Object.keys(baseColors).map(preset=>[preset,palette({preset})]))};
 if(!fs.existsSync(base)){
   if(fs.existsSync(path.join(root,'player','index.html'))){
     result.reserved=Object.values(historicalBindings).flatMap(row=>Object.values(row));
     result.issues.push('未找到 characters 目录，原有手账继续保留。');
   }
   return result;
 }
 const issues=result.issues;
 let folders,aliases;
 try{
  filePath(root,'characters',true);
  aliases=alignBindings(root,base,issues);
  for(const [id,rows] of Object.entries(aliases)){
    check(characterId(id)&&obj(rows),'bindings.json 的角色标识无效');
    for(const [key,name] of Object.entries(rows)){
      check(typeof name==='string'&&/^[A-Za-z][A-Za-z0-9_-]{0,63}$/.test(name)&&!badKeys.has(name)&&!result.reserved.includes(name),'bindings.json 立绘名称冲突');
      result.reserved.push(name);
    }
  }
  folders=fs.readdirSync(base,{withFileTypes:true}).filter(e=>!e.name.startsWith('.')&&!e.name.startsWith('_')&&(e.isDirectory()||e.isSymbolicLink())).map(e=>e.name);
 }catch(e){issues.push('characters · '+reason(e));return result;}
 const known=new Set(),ids=new Set(),reserved=Object.keys(aliases);
 folders.sort((a,b)=>Number(reserved.includes(b))-Number(reserved.includes(a))||a.localeCompare(b,'en'));
 let total=0;
 for(const folder of folders){
  try{
   if(result.items.length>=80){issues.push('角色包数量达到 80，其他包暂不载入。');break;}
   const pack=compilePack(root,base,folder,aliases,issues);
   check(!ids.has(pack.id),'角色 ID 重复');
   for(const s of pack.skins){
     check(!known.has(s.shell.toLowerCase()) && (!result.reserved.includes(s.shell) || Object.values(aliases[pack.id]||{}).includes(s.shell)),'立绘 ID 已被其他角色占用');
     if(pack.id!=='tiara')check(!['master','tiara-a','tiara-c','tiara2'].includes(s.shell),'不能替换旧版立绘');
   }
   const size=Buffer.byteLength(JSON.stringify(pack));
   check(size<=4*MB && total+size<=20*MB,'配置或台词过大');
   total+=size;
   const srcDir=path.join(base,pack.id);
   const inputs=['character','art','persona','dialogue','stories','motions','bubble'].map(k=>{
     const file=filePath(srcDir,k+'.json',false,true);
     return file?hash(bytes(file,MB)):'';
   });
   pack.revision=hash(inputs.join('|')+JSON.stringify(pack)+pack.skins.map(view=> {
     if(!view.art)return '';
     const location=path.join(base,pack.id,view.art);
     return fs.readdirSync(location,{withFileTypes:true}).filter(f=>f.isFile() && /\.(?:png|json)$/i.test(f.name)).map(f=>f.name+fs.statSync(path.join(location,f.name)).mtimeMs).join('|');
   }).join('|'));
   ids.add(pack.id);for(const s of pack.skins)known.add(s.shell.toLowerCase());
   result.items.push(pack);
  }catch(e){issues.push(folder.slice(0,64)+' · '+reason(e));}
 }
 for(const id of reserved)if(!ids.has(id) && !folders.includes(id))issues.push('内置角色包 '+id+' 不在目录中，原档案仍保留。');
 result.items.sort((a,b)=>a.order-b.order || a.id.localeCompare(b.id,'en'));
 return result;
}
export function indexCatalog(catalog){
 const byId=new Map(),byShell=new Map();
 for(const pack of catalog.items){
   byId.set(pack.id,pack);
   for(const view of pack.skins)byShell.set(view.shell,{pack,view});
 }
 return {catalog,byId,byShell};
}
// A parked notebook is still owned even while its package is off disk.
export function checkNewIdentity(root,id){
 const dir=path.join(root,'data');
 if(!fs.existsSync(dir))return;
 check(!fs.existsSync(path.join(dir,'.migration-pending.json')),'请先完成本机资料迁移');
 const current=read(dir,'state.json',false,16*MB);
 const incoming=read(dir,'companion-import.json',false,16*MB);
 const pending=incoming.id && current.companion_import!==incoming.id?incoming.companion_profiles:null;
 check(!Object.hasOwn(current.companion_profiles||{},id)&&!Object.hasOwn(pending||{},id),
  '此 ID 已有手账。恢复原伙伴请放回原包后重新扫描。新伙伴请换 ID 或留空自动生成。');
}
export function checkActivePack(root,guard){
 if(guard==null)return;
 const {byShell}=indexCatalog(readPackCatalog(root));
 check(characterId(guard.id)&&byShell.get(guard.shell)?.pack.id===guard.id,
    '当前伙伴的角色包或立绘不可用。请修复或切换伙伴后再保存，本次没有写入。');
}
const introduction='你好，{nickname}。我是{character}，以后请多关照。';
export function createPack(root,id,display,pngPath,guard){
 check(characterId(id)&&id!=='tiara','ID 需以小写字母开头，只能使用小写字母、数字、下划线，最多 32 个字符');
 const name=title(display,'显示名称',24);
 checkNewIdentity(root,id);
 checkActivePack(root,guard);
 const base=path.join(root,'characters');fs.mkdirSync(base,{recursive:true});
 filePath(root,'characters',true);
 check(!Object.hasOwn(historicalBindings,id)&&!fs.existsSync(path.join(base,id)),'角色 ID 已存在或受保留，不覆盖已有文件');
 if(pngPath)check(typeof pngPath==='string'&&!/^(?:\\\\|\/\/)/.test(pngPath),'请选择本地 PNG');
 const image=pngPath?path.resolve(pngPath):path.join(root,'panel','icon-180.png');
 check(!/^(?:\\\\|\/\/)/.test(image)&&/\.png$/i.test(image),'请选择本地 PNG');
 const st=fs.lstatSync(image);check(st.isFile()&&!st.isSymbolicLink(),'请选择普通 PNG 文件');
 const cover=bytes(image,16*MB);png(cover,'立绘');
 const temp=path.join(base,'.new-'+randomUUID());
 const folder=path.join(temp,id);
 try{
   fs.mkdirSync(path.join(folder,'art','default'),{recursive:true});
   const save=(file,content)=>fs.writeFileSync(path.join(folder,file),JSON.stringify(content,null,2)+'\n',{flag:'wx'});
   save('character.json',{schema:1,id,name,version:'1.0.0',order:100});
   save('art.json',{primary:'default',skins:[{key:'default',label:'日常',art:'art/default',framing:'full'}]});
   save('persona.json',{description:'喜欢记下日常小事的桌面伙伴。',address:'朋友',tone:'bright',fallback:'我在。',activity:'一起散步',focus:'陪你专心',options:['去窗边','在这里坐坐'],levels:['初见','相熟','知心','老朋友'],thresholds:[0,20,45,75],sampleText:'今天有什么好消息？',emptySchedule:'今晚没有排片。休息一下吧。'});
   save('dialogue.json',{
     firstBoot:[{text:introduction,face:'happy',delivery:'smile'}],
     greet0:[{text:'欢迎回来，{nickname}。',face:'happy',delivery:'smile'}],
     chat:[{text:'今天最想记住的那一刻，是什么时候？',face:'think',delivery:'curious'}],
     random:[{text:'风动了一下，我差点把它当成敲门声。',face:'normal',delivery:'calm'}],
     click:[{text:'怎么啦？我在听。',face:'normal',delivery:'question'}],
     nade:[{text:'好轻呀。',face:'happy',delivery:'smile'}],
     invite:['去哪里歇一会儿？'],option1:['窗外的云正好。'],option2:['好，就坐在这儿。']
   });
   save('stories.json',{stories:[[id+'-window','窗前','窗外飘过一朵云。','说它像猫','说它像船','我也看见那对耳朵了。','它要驶向哪里呢？','0','还记得我们看过的猫咪云吗？','上次那艘云做的船，已经到家了吗？']]});
   save('motions.json',{emotions:{smile:{face:'happy',clip:'Idle:0',form:55},curious:{face:'think',clip:'Idle:0'}},gestures:{head:'happy',face:'surprise'},lip:{open:'ParamMouthOpenY',form:'ParamMouthForm',hide:[]}});
   save('bubble.json',{preset:'mint',badge:'leaf',trim:'wave',accent:'#116859',outline:'#55BA9E'});
   fs.writeFileSync(path.join(folder,'art','default','surface0.png'),cover,{flag:'wx'});
   const verified=compilePack(root,temp,id,{},[]);
   const finalDir=path.join(base,id);check(!fs.existsSync(finalDir),'目标已存在');
   const current=readPackCatalog(root);
   check(current.items.length<80 && Buffer.byteLength(JSON.stringify(current.items))+Buffer.byteLength(JSON.stringify(verified))<=20*MB,'角色包总容量或数量已达上限');
   checkNewIdentity(root,id);
   checkActivePack(root,guard);
   fs.renameSync(folder,finalDir);
   return id;
 } finally {
   // This unique staging directory was created by this operation only.
   if(path.dirname(temp)===base && path.basename(temp).startsWith('.new-'))fs.rmSync(temp,{force:true,recursive:true});
 }
}

// Read once per installation. The desktop atomically updates the generation
// marker after a successful rescan. Only metadata, never art, goes to the panel.
const snapshots=new Map();
export function installedPacks(root){
 const generation=path.join(root,'cache','character-packs.json');
 let value='';
 try{value=fs.readFileSync(generation,'utf8').slice(0,192);}catch{}
 const saved=snapshots.get(root);
 if(saved && saved.value===value)return saved.index;
 const index=indexCatalog(readPackCatalog(root));
 if(snapshots.size>=16)snapshots.clear();
 snapshots.set(root,{value,index});
 return index;
}



// Editing is a complete, prevalidated replacement. Existing files (including
// local edits, artwork and unknown notes) remain in an ignored rollback folder.
function checkTree(src,budget={count:0,bytes:0},depth=0){
 check(depth<=14,'素材文件夹嵌套过深');
 for(const entry of fs.readdirSync(src,{withFileTypes:true})){
   const f=path.join(src,entry.name);
   check(!entry.isSymbolicLink()&&(entry.isDirectory()||entry.isFile()),'不支持链接文件 '+entry.name);
   if(entry.isDirectory())checkTree(f,budget,depth+1);
   else{budget.count++;budget.bytes+=fs.statSync(f).size;}
   check(budget.count<=3000&&budget.bytes<=384*MB,'单个角色包文件过多或过大');
 }
}
function applyPatch(folder,patch){
 const load=name=>read(folder,name+'.json',false);
 const save=(name,value)=>fs.writeFileSync(path.join(folder,name+'.json'),JSON.stringify(value,null,2)+'\n');
 check(obj(patch),'未提供编辑内容');
 if(patch.name!=null){
   const before=load('character'),lines=load('dialogue');
   // Upgrade only the exact generated introduction from the previous release.
   const oldLine=lines.firstBoot?.[0];
   if(oldLine && oldLine.text===introduction.replace('{character}',()=>before.name) &&
        oldLine.face==='happy' && oldLine.delivery==='smile' &&
        Object.keys(oldLine).length===3 && !Object.hasOwn(historicalBindings,before.id)){
     oldLine.text=introduction;save('dialogue',lines);
   }
   save('character',{...before,name:patch.name});
 }
 if(obj(patch.persona)){
    const p=load('persona');
    for(const k of ['description','address','activity','focus','tone','sampleText','levels','thresholds','options'])
      if(Object.hasOwn(patch.persona,k))p[k]=patch.persona[k];
    save('persona',p);
 }
 if(obj(patch.bubble)){
    const before=load('bubble');
    const base=patch.bubble.preset && patch.bubble.preset!==before.preset?{}:before;
    save('bubble',{...base,...patch.bubble});
 }
 if(Array.isArray(patch.rows)&&patch.rows.length){
    const pools=load('dialogue');
    for(const row of patch.rows){
      check(obj(row)&&typeof row.pool==='string'&&/^[A-Za-z][A-Za-z0-9_]{0,47}$/.test(row.pool)&&!badKeys.has(row.pool),'台词池名称无效');
      let group=Object.hasOwn(pools,row.pool)?pools[row.pool]:(pools[row.pool]=[]);
      check(Array.isArray(group),'无法修改该台词池');
      const at=integer(row.index,0,group.length,'台词位置');
      const prior=group[at];
      const item=typeof prior==='string'?{text:prior}:prior||{};
      group[at]={...item,text:string(row.text,'台词',320),face:row.face??item.face??'normal',delivery:row.delivery??item.delivery??'auto'};
    }
    save('dialogue',pools);
 }
 if(obj(patch.emotions)){
    const before=load('motions');before.emotions??={};
    for(const [k,rule] of Object.entries(patch.emotions)){
      check(emotionList.includes(k)&&obj(rule),'情绪配置无效');
      const old=before.emotions[k];
      const next=typeof old==='string'?{clip:old}:{...old};
      for(const key of ['clip','form','face'])if(Object.hasOwn(rule,key)){
        if(rule[key]===null||rule[key]==='')delete next[key];else next[key]=rule[key];
      }
      before.emotions[k]=next;
    }
    save('motions',before);
 }
 if(obj(patch.skin)){
   const v=patch.skin;
   const art=load('art');
   let item=art.skins.find(x=>x.key===v.key);
   if(v.add===true){
     check(!item && typeof v.key==='string'&&/^[a-z][a-z0-9_-]{0,39}$/.test(v.key),'新立绘编号无效或重复');
     check(v.png,'新立绘需要本机 PNG 作为备用图');
     item={key:v.key,label:v.label||'新立绘'};art.skins.push(item);
   }
   check(item,'未找到要编辑的立绘');
   if(v.label!=null)item.label=title(v.label,'套装名称',46);
   if(v.primary===true)art.primary=item.key;
   if(v.png || v.model || v.framing!=null || v.removeModel)check(!item.sharedShell&&!item.automatic,'自动构图或分层立绘请修改实际套装，或新增一套立绘。');
   if(v.png){
     check(typeof v.png==='string' && path.isAbsolute(v.png)&&!/^(?:\\\\|\/\/)/.test(v.png)&&/\.png$/i.test(v.png),'请指定本机 PNG');
     check(!fs.lstatSync(v.png).isSymbolicLink(),'不支持图片链接');
     const data=bytes(v.png,16*MB);png(data,'立绘');
     item.art='art/'+item.key+'-'+randomUUID();
     const to=path.join(folder,item.art);fs.mkdirSync(to,{recursive:true});
     fs.writeFileSync(path.join(to,'surface0.png'),data,{flag:'wx'});
   }
   if(v.framing!=null && v.framing!==item.framing){item.framing=v.framing;delete item.top;delete item.bottom;}
   check(!v.model,'此版本只接受本机静态立绘');
   if(v.removeModel){delete item.model;delete item.renderer;delete item.portraitParameter;}
   save('art',art);
 }
}
export function editPack(root,id,revision,patch,guard){
 checkActivePack(root,guard);
 check(characterId(id),'无效角色 ID');
 const base=filePath(root,'characters',true),source=filePath(base,id,true);
 const current=()=>readPackCatalog(root).items.find(x=>x.id===id);
 check(current()?.revision===revision && typeof revision==='string','该包已被修改。请重新扫描后再编辑。');
 const aliases=alignBindings(root,base,[]);
 checkTree(source);
 const history=path.join(base,'.history');
 if(!fs.existsSync(history))fs.mkdirSync(history);
 check(fs.lstatSync(history).isDirectory()&&!fs.lstatSync(history).isSymbolicLink(),'无法使用角色包备份目录');
 const temp=path.join(base,'.edit-'+randomUUID()), staged=path.join(temp,id);
 const previous=path.join(history,id+'-'+new Date().toISOString().replace(/[:.]/g,'-')+'-'+randomUUID().slice(0,8));
 try{
   fs.mkdirSync(temp);
   fs.cpSync(source,staged,{recursive:true,errorOnExist:true,force:false});
   applyPatch(staged,patch);
   checkTree(staged);
   const warnings=[];
   const next=compilePack(root,temp,id,aliases,warnings);
   check(Buffer.byteLength(JSON.stringify(next))<=4*MB,'编辑后的配置过大');
   check(current()?.revision===revision,'文件已变化，请重新扫描');
   checkActivePack(root,guard);
   fs.renameSync(source,previous);
   try{
     fs.renameSync(staged,source);
     check(!!current(),'角色包读回不一致');
     checkActivePack(root,guard);
   }catch(error){
     if(fs.existsSync(source))fs.renameSync(source,staged);
     fs.renameSync(previous,source);
     throw error;
   }
   return {id,backup:path.basename(previous)};
 }finally{
    if(path.dirname(temp)===base && path.basename(temp).startsWith('.edit-'))fs.rmSync(temp,{recursive:true,force:true});
 }
}
