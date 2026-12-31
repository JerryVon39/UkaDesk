// Directional pose lattice with an orthographic lens at +Z and positive Y down.
// Geometry and UV coordinates are kept separate. The finished head never supplies a texture.
const {cos,sin,exp,max,min,sqrt,abs,PI}=Math;
const clamp=(v,l=0,h=1)=>min(h,max(l,v));
const mix=(a,b,t)=>a+(b-a)*t;
const ease=v=>{const t=clamp(v);return t*t*(3-2*t)};
const g=(v,r)=>exp(-(v*v)/(r*r));
const rad=a=>PI*a/180;
const axial=(x,y)=>200+(y-185)*.143;
function surface(name,mat,crop,make,step=5.0){
 const [x0,y0,x1,y1]=crop,nx=Math.ceil((x1-x0)/step),ny=Math.ceil((y1-y0)/step);
 const pos=[],uv=[],index=[];
 for(let j=0;j<=ny;j++)for(let i=0;i<=nx;i++){
   const u=i/nx,v=j/ny,x=mix(x0,x1,u),y=mix(y0,y1,v);
   const [a,b,c,t=x,r=y]=make(x,y,u,v);
   if(!Number.isFinite(a+b+c))throw Error('Non-finite geometry '+name);
    pos.push(a,b,c);uv.push(t/416,r/360);
   if(i&&j){
    const d=j*(nx+1)+i,a=d-nx-2,b=a+1,c=d-1;
    index.push(a,b,d,d,c,a);
   }
 }
 return {name,mat,pos,uv,index};
}
function scalp(x,y){
 const summit=ease((y-18)/123);
 const edge=(x-201)/158;
 return 24+105*(.29+.71*summit)*(1-edge*edge)+9*g(x-206,64)*g(y-192,48);
}
function cheek(x,y){
 const u=x-axial(x,y);
 const chin=ease((y-259)/52);
 const t=u/(112-chin*22);
 return 112-50*t*t-14*chin-16*ease((170-y)/87)+3*g(u,26)*g(y-251,26);
}
function eye(x,y,isNear){
 const cx=isNear?156:256,cy=isNear?235:220;
 const u=x-cx,v=y-cy;
 const z=(isNear?100.5:92)+(isNear?.205:-.326)*u-.00095*u*u-.034*v;
 return [x,y,z];
}
export function headParts(){
 const parts=[];
 const add=(...args)=>parts.push(surface(...args));
 // The far side of the bob rolls around the skull. The nape recedes behind the collar.
 add('Bob','back',[0,72,380,349],(x,y)=>{
    const t=ease((y-123)/160);
    return [x,y,(-15-33*t)*g(x-221,85)-7*t+8*g(x-73,46)];
 });
 // The old left ear is a small baked-in fragment. Use the intact one in reverse
 // on the newly revealed side. It is rotated on the inclined ear-to-ear axis.
 add('EarAway','ear',[265,202,326,274],(x,y)=>[x,y,2-.3*(x-296)]);
 function reveal(){add('EarVisible','ear',[265,202,326,274],(x,y)=>{
    const a=296-x,b=y-238,angle=rad(7);
    return [114+.91*(a*cos(angle)-b*sin(angle)),246+.88*(b*cos(angle)+a*sin(angle)),4+.22*a-.004*b*b];
 });}
 add('Mandible','skin',[94,80,308,319],(x,y)=>[x,y,cheek(x,y)],4.2);
 add('EyeNear','near',[90,189,194,272],(x,y)=>eye(x,y,true),1.8);
 add('EyeFar','far',[211,176,319,252],(x,y)=>eye(x,y,false),1.8);
 add('Bridge','nose',[199,238,222,262],(x,y)=>[x,y,122-.025*(x-210)**2]);
 add('Smile','mouth',[187,260,241,291],(x,y)=>[x,y,109-.04*(y-275)-.003*(x-216)**2]);
 add('Crown','crown',[48,16,352,243],(x,y)=>[x,y,scalp(x,y)]);
 add('NearLock','curl',[58,150,160,324],(x,y)=>{
    const t=ease((y-201)/102);
    return [x,y,scalp(x,y)-t*(62-36*ease((x-111)/37))+11*g(y-245,30)];
 },3.2);
 reveal();
 // Curl in front of the ear. Its lower edge follows the original inside ink.
 add('Rim','curl',[0,0,1,1],(a,b,u,v)=>{
   const y=158+v*150;
   const start=73+15*ease((y-197)/28)+10*ease((y-231)/24)+7*ease((y-249)/20)+11*ease((y-266)/9)+38*ease((y-277)/9);
   const x=mix(start,156,u),t=ease((y-201)/102);
   return [x,y,scalp(x,y)-t*(62-36*ease((x-111)/37))+11*g(y-245,30),x,y];
 },.027);
 add('FarLock','temple',[243,111,327,219],(x,y)=>[x,y,scalp(x,y)+2],3.5);
 add('Ticket','pin',[259,98,329,162],(x,y)=>[x,y,scalp(x,y)+2]);
 add('Brows','brow',[100,147,290,202],(x,y)=>[x,y,x<205?103+.3*(x-150):99-.48*(x-251)]);
 const hairRoot=parts.splice(parts.findIndex(p=>p.name==='NearLock'),2);
 parts.splice(2,0,...hairRoot);
 return parts;
}
// Bake the local pitch before the horizontal turn. Keep the nape behind the collar.
export function turn(parts,yaw,pitch=0){
 const P=sin(rad(pitch)),D=cos(rad(pitch)),lt=clamp(-yaw/15),rt=clamp(yaw/18);
 const t=yaw/28,C=cos(rad(yaw)),S=sin(rad(yaw)),roll=.097;
 const data=[];
 for(const p of parts){
   const pos=[];
   for(let i=0;i<p.pos.length;i+=3){
    const [x,y,z]=[p.pos[i],p.pos[i+1],p.pos[i+2]];
    const cx=198+.10*(y-186),u=x-cx;
    const dx=u*(C-1)+z*S;
    let a=x+dx,b=y-roll*dx,c=z*C-u*S;
    const n=p.name;
    const lock=n==='NearLock'||n==='Rim';
    // The crown and underlying hair share the same 3D seam down the near temple.
    const rim=t*(28*g(x-74,74)*g(y-113,85)+10*g(x-71,50)*g(y-180,53));
    if(n==='Bob'){
      const blend=(1-ease((x-96)/108))*(1-ease((y-198)/59));
      const corrected=u*(C-1)+scalp(x,y)*S;
      b=mix(b+t*2*g(x-85,45),y-roll*corrected,blend);
      a=mix(a+t*(-5-7*ease((y-181)/90)+19*g(x-333,55)*g(y-225,71)),x+corrected-rim,blend);
      // Tilt the undercut towards the neck. Keep the silhouette continuous behind the jaw.
      b+=t*(11*g(x-176,58)*g(y-319,32)+6*g(x-276,55)*g(y-286,46));
      a+=t*(9*g(x-174,62)*g(y-325,45)+4*g(x-313,32)*g(y-261,49));
    }
    if(n==='Bob'&&lt>0){
      // Match the clipped crown outline on the exposed temple before letting
      // the lower hair fall behind the ear. The stacked source edges coincide.
      const alpha=ease((x-186)/102)*(1-ease((y-184)/52));
      const delta=u*(C-1)+scalp(x,y)*S;
      a=mix(a,x+delta-rim+t*2*g(x-317,28)*g(y-210,42),alpha);
      b=mix(b,y-roll*delta,alpha);
    }
    if(n==='Crown'||lock){
      a-=rim*(lock?1-ease((y-210)/50):1);
      a+=t*2*g(x-317,28)*g(y-210,42);
    }
    if(n==='EyeFar')b+=t*(220-y)*.074;
    if(n==='Ticket'){a+=t*.08*(x-295);b+=t*.1*(131-y)}
    if(n==='Mandible'){
      // Change the jaw silhouette without flattening the far cheek.
      const ch=ease((y-262)/49);
      a+=t*(7*ch*g(x-242,38)+7.5*g(x-294,33)*g(y-224,49)-13*g(x-112,32)*g(y-223,58));
      b+=t*(3*ch+1.8*g(x-283,27)*g(y-264,22));
    }
    // Hide a receding ear by the solid cheek rather than dissolving both ears.
    if(n==='EarVisible'){
      a+=t*10+40*(1-rt)+9*lt; b+=3.5+3*(1-rt);
    }
    if(n==='EarAway'){
      a-=rt*27+lt*10;
      a-=rt*(x-296)*.15;
      b+=rt*2;
    }
    if(n==='EyeFar')a-=t*5.1;
    if(n==='Smile')a+=1.8*t;
    if(n==='Ticket')a-=3.1*t;
    if(n==='Rim'&&y>249&&x>111){
      b-=t*1.5*ease((x-111)/33)*g(y-271,11);
    }
    // The parting, clip and swept lock are asymmetric. Turning left reveals the
    // opposite temple and does not mirror the right-hand view.
    if(lt){
     if(n==='Mandible'){
       a+=lt*(-13*g(x-113,39)*g(y-223,63)+8*g(x-290,30)*g(y-230,65)+3*g(x-219,34)*g(y-307,22));
       b+=lt*(3.7*ease((y-253)/58)+1.1*g(x-141,37)*g(y-263,36));
     }
     if(n==='Crown'||n==='FarLock'||n==='Ticket'||n==='Bob'||lock){
       const edge=ease((x-254)/92);
       a+=lt*(7*g(x-115,36)*g(y-205,79)+edge*8*g(y-170,80));
       if(n==='Bob')a-=lt*6*g(x-288,79)*g(y-273,83);
       if(lock) a+=lt*10*ease((x-104)/42)*g(y-270,24);
       if(n==='Crown'||n==='FarLock')a+=lt*4*g(y-193,29)*g(x-272,29);
       if(n==='Crown'||n==='Ticket'||n==='Bob'||n==='FarLock')a+=lt*5*g(x-320,30)*g(y-125,45);
       if(n==='Ticket')a+=lt*(1.3-.105*(x-296));
     }
     if(n==='EyeNear')a+=lt*6.6;
     if(n==='EyeFar')a+=lt*1.2;
     if(n==='Bridge')a+=lt*1.5;
    }
    let depth=z;
    if(n==='Bob'){
      const join=(1-ease((x-96)/108))*(1-ease((y-190)/63));
      depth=mix(z,scalp(x,y),join);
      depth=mix(depth,scalp(x,y),ease((x-223)/90)*(1-ease((y-175)/65)));
    }
    // Shape the lower edge of the face during a nod. The high bridge and the
    // front fringe travel further than the ears; the roots stay on the cranium.
    const v=y-183, dz=(D-1)*depth-P*v;
    b+=v*(D-1)+P*(depth-10);
    a+=S*dz*.78+.082*P*(depth-10);
    c+=C*dz;
    if(n==='Mandible') b-=P*21*ease((y-273)/38);
    if(lock)b-=P*10*ease((y-246)/61);
    if(n==='EarVisible'||n==='EarAway')b+=P*25;
    if(n==='Brows')b+=P*5;
    if(n==='Bob')b+=P*8*ease((y-245)/57);
    pos.push(a,b,c);
   }
   data.push({...p,pos:new Float32Array(pos),opacity:1});
 }
 return data;
}
// Smooth moving frame on 25 authored poses. The neutral and end poses are
// interpolated exactly. End tangents are one-sided to avoid any abrupt stop.
function coefficients(x){
 const k=2*clamp(x,-1,1)+2, j=Math.min(3,Math.floor(k)), t=k-j,t2=t*t,t3=t2*t;
 const out=[0,0,0,0,0];
 function add(i,w){if(i<0){out[0]+=2*w;out[1]-=w}
  else if(i>4){out[4]+=2*w;out[3]-=w}else out[i]+=w}
 add(j-1,(-t+2*t2-t3)*.5);add(j,1-2.5*t2+1.5*t3);
 add(j+1,.5*t+2*t2-1.5*t3);add(j+2,.5*(t3-t2));
 return out;
}
export function makeCage(){
 const src=headParts(),forms=[],dirs=[-1,-.5,0,.5,1];
 for(const y of dirs)for(const x of dirs){
    const yaw=x*(x<0?15:18);
    forms.push(turn(src,yaw,y*8.5).map(p=>p.pos));
 }
 const working=src.map(part=>({...part,opacity:1,pos:new Float32Array(part.pos.length),
  uv:new Float32Array(part.uv),index:new Uint32Array(part.index)}));
 const secondary=src.map(p=>{
    const factor=p.name==='Bob'?1:p.name==='Crown'?.26:['Rim','NearLock','FarLock'].includes(p.name)?.65:0;
    if(!factor)return null;
    return Float32Array.from(p.pos.filter((x,i)=>i%3===1),y=>factor*(.08+.92*ease((y-153)/146)));
 });
 return function pose(s){
   const X=coefficients(s.headX),Y=coefficients(s.headY);
   for(let k=0;k<working.length;k++){
     const part=working[k],pos=part.pos;
     pos.fill(0);
     for(let j=0;j<5;j++)for(let i=0;i<5;i++){
       const w=Y[j]*X[i];if(Math.abs(w)<1e-8)continue;
       const p=forms[5*j+i][k];
       for(let a=0;a<pos.length;a++)pos[a]+=p[a]*w;
     }
     const f=secondary[k];
     if(f&&s.hair)for(let a=0;a<pos.length;a+=3)pos[a]+=f[a/3]*s.hair*4;
     if(part.name==='Brows')for(let a=0;a<pos.length;a+=3){
       const x=src[k].pos[a],left=x<204;
       const u=clamp(left?(x-113.4)/49.4:(278.6-x)/59.2),e=s.browForm||0;
       pos[a+1]+=-11*(left?s.browR:s.browL)+e*(.45-u)*17+max(0,e)*7*sin(PI*u);
     }
   }
   return working;
 };
}
