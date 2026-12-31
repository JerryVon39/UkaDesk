// Motion and speech share a clock, but only speech owns the mouth opening.
import {clips} from './clips.mjs';

const clamp=(x,lo=-1,hi=1)=>Math.max(lo,Math.min(hi,x));
const smooth=t=>t*t*(3-2*t);
const defaults=Object.freeze({
  AngleX:0,AngleY:0,AngleZ:0,BodyAngleX:0,BodyAngleZ:0,EyeLOpen:1,EyeROpen:1,
  EyeSmile:0,EyeBallX:0,EyeBallY:0,BrowLY:0,BrowRY:0,BrowForm:0,Pupil:0,
  MouthForm:.37,Pout:0,Nod:0,Blush:.29,Tear:0,Jewel:0,Wave:0,Point:0,Raise:0,Book:0
});

export function sampleTrack(points,t){
  if(t<=points[0])return points[1];
  for(let i=2;i<points.length;i+=2)if(t<=points[i]){
    const u=(t-points[i-2])/(points[i]-points[i-2]);
    return points[i-1]+(points[i+1]-points[i-1])*smooth(u);
  }
  return points.at(-1);
}

export function speech(){
  let last=0,lip=null;
  function command(text,now){
    const [kind,token,...fields]=text.split(':'),id=Number(token);
    if(!Number.isSafeInteger(id)||id<1||fields.some(f=>f.trim()===''||!Number.isFinite(Number(f))))return;
    if(kind==='talk'){
      if(id<=last||fields.length!==1||Math.abs(+fields[0])>100)return;
      last=id;
      lip={id,bias:Number(fields[0])*.01,amount:0,target:0,width:0,at:now,until:now,ending:false};
    }else if(lip&&!lip.ending&&id===lip.id){
      if(kind==='stop'&&!fields.length){lip.ending=true;return}
      const [target,width,duration]=fields.map(Number);
      if(kind!=='phon'||fields.length!==3||target<0||target>100||Math.abs(width)>100||duration<=0||duration>320)return;
      lip.target=target*.01;lip.width=width*.009;lip.until=now+duration;
    }
  }
  function sample(now,form,pout){
    if(!lip)return {mouth:0,form,pout};
    const dt=clamp(now-lip.at,0,100);
    lip.at=now;
    if(now-lip.until>3000)lip.ending=true;
    const on=!lip.ending&&now<lip.until;
    const target=on?lip.target:0;
    lip.amount+=(target-lip.amount)*(1-Math.exp(-dt/(target>lip.amount?25:32)));
    if(lip.amount<.009)lip.amount=0;
    const value=lip.amount;
    if(!lip.ending)form=clamp(form+(lip.bias+(on?lip.width:0)-form)*(on?.64:.38));
    if(lip.ending&&!value)lip=null;
    return {mouth:value*(.92-.04*value),form,pout:pout*(1-.76*Math.min(1,value*1.55))};
  }
  return {command,sample,reset(){lip=null}};
}

export function framePose(mode,p,look,voice){
  const mix=(a,b)=>clamp(a+clamp(b)*(1-.62*Math.abs(a)));
  return {
    mode,headX:mix(p.AngleX/19,look.headX),headY:mix(-p.AngleY/17+.31*p.Nod,look.headY),
    gazeX:mix(p.EyeBallX*1.16,look.gazeX),gazeY:mix(-p.EyeBallY*1.28,look.gazeY),
    bodyX:mix(p.BodyAngleX/8.5,look.bodyX),bodyY:mix(.16*p.Nod-.011*p.AngleY,look.bodyY),
    roll:clamp(look.roll-.40*p.AngleZ-.16*p.BodyAngleZ,-5.6,5.6),
    leftLid:p.EyeLOpen,rightLid:p.EyeROpen,smile:p.EyeSmile,pupil:p.Pupil,
    browL:p.BrowLY,browR:p.BrowRY,browForm:p.BrowForm,
    blush:p.Blush,tear:p.Tear,jewel:p.Jewel,book:p.Book,wave:p.Wave,point:p.Point,raise:p.Raise,
    ...voice,breath:look.breath,hair:look.hair,cape:look.cape,ribbon:look.ribbon
  };
}

// Critical damping is integrated analytically. The independent spring rates
// preserve eye, head, chest and fabric timing across the four desktop rates.
function pursuit(){
  const filters={};
  function step(key,target,rate,dt){
    const f=filters[key]||(filters[key]={x:0,v:0});
    const a=f.x-target,b=f.v+rate*a,e=Math.exp(-rate*dt);
    f.x=target+(a+b*dt)*e;f.v=(f.v-rate*b*dt)*e;
    return f.x;
  }
  return (x,y,p,t,dt)=>{
    const chest=v=>v*(.36+.64*Math.abs(v));
    const bodyX=step('bx',chest(x),17,dt),bodyY=step('by',chest(y),18,dt);
    const headX=step('hx',x,28,dt),headY=step('hy',y,26,dt);
    const drift=(key,v,rate,amount)=>clamp((step(key,v,rate,dt)-v)*amount);
    return {bodyX,bodyY,headX,headY,gazeX:step('ex',x,89,dt),gazeY:step('ey',y,88,dt),
      roll:step('z',-.98*headX*(1-Math.abs(headY)*.42),19,dt),
      hair:drift('hair',.92*headX+.08*bodyX+p.AngleX/22,13,1.55),
      cape:drift('cape',bodyX+.11*bodyY+p.BodyAngleX/9,11,1.27),
      ribbon:drift('ribbon',bodyX+.10*bodyY+p.Book*.6,8.5,1.7),
      breath:.50*Math.sin(1.72*t)+.14*Math.sin(3.44*t)};
  };
}

export function createMotion(){
  const lips=speech();
  let p=defaults,source=null,clip=clips['Idle:0'],start=null,previous=null;
  let follow=1,aimX=0,aimY=0,expires=0,pursue=pursuit();
  function play(id,now){
    if(!Object.hasOwn(clips,id))return false;
    source=p;clip=clips[id];start=now;return true;
  }
  function aim(x,y,now){
    if(!Number.isFinite(x)||!Number.isFinite(y)||Math.max(Math.abs(x),Math.abs(y))>1000)return;
    const strength=[0,.52,1.02][follow]/Math.max(1000,Math.hypot(x,y));
    aimX=clamp(x*strength);aimY=clamp(-y*strength);expires=now+1550;
  }
  function sample(now,mode){
    const dt=previous==null?.016:clamp((now-previous)*.001,0,.08);
    if(previous!==null&&now-previous>400)pursue=pursuit();
    previous=now;
    if(now>expires)aimX=aimY=0;
    start??=now;
    let t=(now-start)*.001;
    if(t>=clip.duration){
      t-=clip.duration;clip=clips['Idle:0'];t%=clip.duration;
      source=null;start=now-t*1000;
    }
    const a={...defaults};
    for(const [name,track] of Object.entries(clip.tracks))a[name]=sampleTrack(track,t);
    if(source){
      const weight=smooth(clamp(t/Math.min(.15,clip.fadeIn),0,1));
      for(const name of Object.keys(defaults))a[name]=source[name]+(a[name]-source[name])*weight;
      if(weight===1)source=null;
    }
    p=a;
    const attention=clip===clips['Rest:0']?.08+.4*(p.EyeLOpen+p.EyeROpen):1;
    return framePose(mode,p,pursue(aimX*attention,aimY*attention,p,now*.001,dt),lips.sample(now,p.MouthForm,p.Pout));
  }
  return {play,aim,sample,speech:lips.command,
    follow(n){if([0,1,2].includes(n))follow=n;aimX=aimY=0},
    rest(){p=defaults;clip=clips['Idle:0'];source=null;start=previous=null;lips.reset();pursue=pursuit();aimX=aimY=0}
  };
}