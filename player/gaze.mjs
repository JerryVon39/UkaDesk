// Build two eye sockets on top of the head cage.
// u runs from screen left to screen right for BOTH eyes. R is on the left.
// The eyelid is attached to the skull, the round iris sits on its own shallow spherical cap.
import {motor} from './motor.mjs';
const rad=Math.PI/180;
const clamp=(x,a=0,b=1)=>Math.max(a,Math.min(b,x));
function anchor(mesh,x,y){
 // UVs on the source socket are a regular lattice. Sample the triangular element.
 const {uv,pos}=mesh;
 let k=1;while(uv[k*2+1]===uv[1])k++;
 const n=uv.length/(2*k);
 const u=clamp((x/416-uv[0])/(uv.at(-2)-uv[0]))*(k-1),v=clamp((y/360-uv[1])/(uv.at(-1)-uv[1]))*(n-1);
 const i=Math.min(k-2,Math.floor(u)),j=Math.min(n-2,Math.floor(v)),a=u-i,b=v-j;
 const at=(h,q)=>pos[3*(k*j+i+h)+q];
 return [0,1,2].map(z=>at(0,z)*(1-Math.max(a,b))+at(1,z)*Math.max(0,a-b)+at(k,z)*Math.max(0,b-a)+at(k+1,z)*Math.min(a,b));
}
function lens(src,x,y,z,w,h,look,delta,pack,side){
 const [u,v,du,dv]=pack.slot,[px,py,width,height]=pack.rect;
 const nx=11,ny=12,uv=[],pos=[],index=[],r=42;
 const ox=side==='R'?160:253,oy=side==='R'?236.8:220.8;
 // Rotation around the painted iris centre foreshortens both irises alike.
 const sn=Math.sin(look),cs=Math.cos(look);
 for(let j=0;j<=ny;j++)for(let i=0;i<=nx;i++){
  const s=i/nx,t=j/ny,A=(px+width*s-ox)*w,B=(py+height*t-oy)*h;
  const H=Math.sqrt(Math.max(0,r*r-A*A-B*B))-r;
  pos.push(x+A*cs+H*sn+delta,y+B,z+H*cs-A*sn);
  uv.push((u+du*s)/2048,(v+dv*t)/1024);
  if(i&&j){const k=j*(nx+1)+i;index.push(k-nx-2,k-nx-1,k,k,k-1,k-nx-2)}
 }
 return {mat:'atlas',opacity:1,pass:'iris',name:src+side,pos,index,uv};
}
const fixed={
 // gaze is the horizontal displacement in design units, common to the two eyes.
 gaze:3.4,height:.47,tilt:0,converge:.40,nearWidth:54.3,farWidth:49.3,
 nearShift:-1.9,farShift:-.8,nearUp:.1,farUp:-.8,bend:1,
 upper:.971,lower:1.023,diameter:.971,sizeFar:.967,irisY:.963
};
// Fit the actual eyelid / lip vertices to the interpolated curved sockets
function imprint(layer,cage){
 const src=layer.pos,dst=new Float32Array(src.length);
 for(let i=0;i<src.length;i+=3){
   const q=anchor(cage,src[i],src[i+1]);dst[i]=q[0];dst[i+1]=q[1];dst[i+2]=q[2];
 }
 return {...layer,pos:dst};
}
function accent(map,key,slot,amount,shift=0){
 const [a,b,w,h]=slot.rect, [u,v,W,H]=slot.slot;
 const nx=Math.ceil(w/8),ny=Math.ceil(h/8),pos=[],uv=[],index=[];
 for(let j=0;j<=ny;j++)for(let i=0;i<=nx;i++){
   const x=i/nx,y=j/ny;
   pos.push(...anchor(map,a+x*w+shift,b+y*h));
   uv.push((u+x*W)/2048,(v+y*H)/1024);
   if(i&&j){const k=j*(nx+1)+i;index.push(k-nx-2,k-nx-1,k,k,k-1,k-nx-2)}
 }
 return {mat:'atlas',pass:'accent',name:key,opacity:clamp(amount),pos,uv,index};
}
export function solve(m,s,atlas){
 const c=fixed,measure={},items=[];
 const axis=s.headX,f=clamp(Math.abs(axis)*18/26);
 const l=clamp(-axis),r=clamp(axis),amount=l+r;
 const gaze=clamp(s.gazeX,-1,1),xTarget=3.65*gaze;
 const fixation=5200;
 for(const p of m){
  if(p.name==='Smile'){
   for(const q of motor('M',1,s.mouth,s.smile,s.form,s.pout))if(q.opacity>.001)items.push(imprint(q,p));
   continue;
  }
  const near=p.name==='EyeNear';
  if(!near&&p.name!=='EyeFar'){
   items.push(p);
   if(p.name==='Mandible'&&s.blush>.30){
     items.push(accent(p,'Blush',atlas.Blush,(s.blush-.29)*.87));
     items.push(accent(p,'Flush',atlas.Flush,(s.blush-.30)/.7));
   }
   if(p.name==='Ticket'&&s.jewel>.001)items.push(accent(p,'HairPinLight',atlas.HairPinLight,s.jewel,5*s.jewel-2));
   continue
  }
  const role=near?'screenLeft':'screenRight',side=near?'R':'L';
  const x0=near?152.45:255.7,y0=near?237.83:220.39;
  const [a,b,z]=anchor(p,x0,y0);
  const x1=near?124.6:225.9,x2=near?180.3:285.5;
  const oldL=anchor(p,x1,y0)[0],oldR=anchor(p,x2,y0)[0],span=oldR-oldL;
  const width=span+f*((axis>=0?(near?c.nearWidth:c.farWidth):(near?51:56))-span);
  const shift=axis>=0?f*(near?c.nearShift:c.farShift):l*(near?3.15:-5.7);
  const dy=axis>=0?-f*(near?c.nearUp:c.farUp):l*(near?.25:-.5);
  const sy=1+f*((near?c.upper:c.lower)-1);
  const pos=p.pos.slice();
  for(let j=0;j<pos.length;j+=3){
   const u=p.uv[2*j/3]*416,v=p.uv[2*j/3+1]*360;
   pos[j]=a+shift+(pos[j]-a)*(width/span);
   pos[j+1]=b+dy+(pos[j+1]-b)*sy;
   const bell=(d,r)=>Math.exp(-((d/r)**2));
   if(near){
    const blend=clamp((v-233)/20)*(.5+.24*amount);
    pos[j+1]+=blend*(1.74*bell(u-160,11)-1.34*bell(u-143,8)-2.07*bell(u-175,5));
    pos[j]+=blend*(.9*bell(u-167,11)-1.36*bell(u-177,4));
    pos[j]+=l*4*clamp((124-u)/19);
   }else{
    pos[j]-=(r*1.25+3.35*l)*clamp((u-283.5)/18);
    pos[j+1]+=f*.73*bell(u-264,12)*clamp((v-222)/18);
   }
  }
  const lid={...p,pos};
  const open=near?s.rightLid:s.leftLid;
  const layers=motor(side,open,0,s.smile);
  const white=layers.find(v=>v.pass==='white');
  const left=anchor(lid,x1,y0)[0],right=anchor(lid,x2,y0)[0],base=(left+right)/2;
  const u0=near?160:253,v0=near?236.8:220.8;
  const baked=anchor(lid,u0,v0);
  const look=Math.atan2((xTarget/42)*fixation+(200+axis*38-base),fixation);
  // One point of regard, with the original slight inward glance eased out at the sides.
  const offset=42*Math.sin(look)+(near?1:-1)*(.5+2.22*(1-amount))+.57*(1-amount);
  const x=base+clamp(offset,-5.65,5.9);
  const y=baked[1]+amount*(near?.24:.18)+3.4*clamp(s.gazeY,-1,1);
  const far=axis<0?near:!near;
  const w=1+f*(c.diameter*(far?c.sizeFar:1)-1),h=1+f*(c.irisY*(far?.983:1)-1);
  measure[role]={left,right,x,y,w,fraction:(x-left)/(right-left)};
  if(white&&white.opacity>.001&&open>.21){
    items.push(imprint(white,lid));
    for(const key of ['Iris','Pupil','Glints']){
      const iris=lens(key,x,y,z+4,key==='Pupil'?w*(1+.35*s.pupil):w,key==='Pupil'?h*(1+.20*s.pupil):h,look,key==='Glints'?-.32*gaze:0,atlas[key+side],side);
      iris.opacity=clamp((open-.21)/.07);
      items.push(iris);
    }
  }
  for(const q of layers)if(q.pass!=='white'&&q.opacity>.001)items.push(imprint(q,lid));
  if(!near&&s.tear>.001)items.push(accent(m.find(v=>v.name==='Mandible'),'Teardrops',atlas.Teardrops,s.tear));
 }
 return {items,measure};
}
