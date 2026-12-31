// Shiori · upper body, hands and ledger.
// X right, Y down, Z toward camera. Unit angles and spring offsets come from the host.
// One call owns no time state, no I/O and no transform outside the caller's save stack.
const bodyUnit=x=>Number.isFinite(x)?Math.max(-1,Math.min(1,x)):0;
const bodyRad=d=>d*Math.PI/180;
const shoulderEase=x=>{x=Math.max(0,Math.min(1,x));return x*x*(3-2*x)};
export function bodyPose(state){
 const mode=state.mode==='half'?'half':'full',half=mode==='half';
 const side=bodyUnit(state.bodyX),pitch=bodyUnit(state.bodyY);
 const headX=bodyUnit(state.headX),headY=bodyUnit(state.headY);
 const breath=bodyUnit(state.breath),cape=bodyUnit(state.cape),ribbon=bodyUnit(state.ribbon);
 const yaw=bodyRad(15*side),R=bodyRad(-1.3*side),P=bodyRad(4.6*pitch);
 const C=Math.cos(yaw),S=Math.sin(yaw),cr=Math.cos(R),sr=Math.sin(R),cp=Math.cos(P),sp=Math.sin(P);
 const cy=half?408:387,wy=half?545:473;
 // Local pitch followed by yaw. The shoulder roll is shared by the visible and
 // hidden contact surfaces. The belt peels away gradually from this rigid frame.
 const turn=([x,y,z],weight=1)=>{
   const v=y-wy,w=cp*z-sp*v;
   const a=C*(x-210)+S*w, b=wy-cy+cp*v+sp*z;
   const ax=210+5.6*side+cr*a-sr*b,ay=cy+sr*a+cr*b-2.5*breath;
   return [x+weight*(ax-x),y+weight*(ay-y),z+weight*(-S*(x-210)+C*w-z)];
 };
 const waist=[210,wy,0],neck=turn([214,325,6]);
 const pin=turn(half?[230,369,87]:[235,350,77]);
 const shoulders=(half?[[127,361,25],[286,361,-21]]:[[154,354,22],[282,356,-19]]).map(v=>turn(v));
 const front=half?[[262,439,163],[342,423,119],[303,585,76],[229,597,120]]:
         [[256,402,139],[324,389,100],[297,516,65],[240,528,104]];
 const thickness=half?[-12,-10,-19]:[-10,-8,-16];
 // All motion is applied in the local chest frame before the common yaw and
 // pitch. The support hand and the entire cover are one rigid contact group.
 const raise=bodyUnit(state.raise),wave=bodyUnit(state.wave),point=bodyUnit(state.point),lift=bodyUnit(state.book);
 const angle=bodyRad(-(half?2.1:2.65)*lift),cc=Math.cos(angle),ss=Math.sin(angle);
 const cx=half?274:269,cyBook=half?540:470;
 function held(v,f=1){
   if(!lift||!f)return v;
   const [x,y,z]=v,dx=x-cx,dy=y-cyBook;
   return [x+f*((cc-1)*dx-ss*dy-1.75*lift),y+f*(ss*dx+(cc-1)*dy-(half?4.8:5.3)*lift),z+f*lift*2.1];
 }
 const support=(v,f)=>turn(held(v,f));
 const book=[...front,...front.map(v=>v.map((x,i)=>x+thickness[i]))].map(v=>support(v));
 // The pointing fingertip slides on the page. Turn its hand about the contact
 // point; the wrist follows that pose and blends into the anchored elbow.
 const handRoot=half?[277,464,164-.074*(277-185)]:[11,384,136];
 const slideX=5.7*point+.8*wave,slideY=4.5*point-1.5*raise+wave;
 const handAngle=bodyRad(half?5.2*point+3.4*raise+1.9*wave:7.7*raise+1.3*point);
 const c1=Math.cos(handAngle),s1=Math.sin(handAngle),palmAngle=bodyRad(10.2*wave+1.6*point);
 const c2=Math.cos(palmAngle),s2=Math.sin(palmAngle);
 const elbowOffset=half?[-3*raise,-5*raise,3*raise]:[-7*raise,-7.5*raise,3*raise];
 function elbow(v,f){
   return turn([v[0]+f*elbowOffset[0],v[1]+f*elbowOffset[1],v[2]+f*elbowOffset[2]]);
 }
 function gesture(v,fore=false){
   if(!(wave||point||raise||half&&lift))return turn(v);
   let [x,y,z]=v;
   if(half){
     const a=x-handRoot[0],b=y-handRoot[1];
     const to=held([x+slideX+(c1-1)*a-s1*b,y+slideY+s1*a+(c1-1)*b,z-.55*slideX-.39*slideY]);
     if(!fore)return turn(to);
     const f=shoulderEase((x-85)/55);
     return turn([x+(1-f)*elbowOffset[0]+f*(to[0]-x),y+(1-f)*elbowOffset[1]+f*(to[1]-y),
       z+(1-f)*elbowOffset[2]+f*(to[2]-z)]);
   }
   // Both sides of the cuff follow the forearm. Only the open palm and
   // fingertips rotate about the wrist, with zero extra torque at the seam.
   const w=shoulderEase((93-x)/24)*shoulderEase((413-y)/14);
   const a=x-90,b=y-402;
   x+=w*((c2-1)*a-s2*b);y+=w*(s2*a+(c2-1)*b);
   return turn([116+c1*(x-116)-s1*(y-466)+elbowOffset[0],
     466+s1*(x-116)+c1*(y-466)+elbowOffset[1],z+elbowOffset[2]]);
 }
 const index=gesture(handRoot),indexBase=half?support(handRoot):index;
 const grip=support(half?[294+(231-282)*1.4,545+(477-482)*1.4,127+(129-.24*26-107)*1.23]:[231,477,129-.24*26]);
 return {mode,side,pitch,headX,headY,breath,cape,ribbon,neck,pin,shoulders,waist,book,index,grip,turn,
   support,gesture,elbow,raise,lift,indexBase};
}

const bodyPathCache=new Map();
const bodyVerbs={M:1,L:1,Q:2,C:3,Z:0};
function bodyCommands(d){
 let result=bodyPathCache.get(d);
 if(result)return result;
 const raw=d.match(/[MLQCZ]|-?(?:\d+\.?\d*|\.\d+)/g);
 result=[];
 for(let j=0;j<raw.length;){
   const cmd=raw[j++],count=bodyVerbs[cmd];
   if(count===undefined)throw Error('Unknown body command '+cmd);
   result.push(cmd);
   for(let k=0;k<count*2;k++)result.push(Number(raw[j++]));
 }
 bodyPathCache.set(d,result);
 return result;
}

// Vector paint tools. All dimensions are in the neutral illustration coordinate space.
function bodyTools(g,p){
 g.lineCap='round';g.lineJoin='round';
 const half=p.mode==='half',s=p.side,ink='#291b1b',seam='#815344';
 const clamp=(t,a=0,b=1)=>Math.max(a,Math.min(t,b));
 const mix=(a,b,t)=>[a[0]+(b[0]-a[0])*t,a[1]+(b[1]-a[1])*t];
 const stops=(a,v)=>{v.forEach((q,i)=>Array.isArray(q)?a.addColorStop(...q):a.addColorStop(i/(v.length-1),q));return a};
 const grad=(a,b,...v)=>stops(g.createLinearGradient(...a.slice(0,2),...b.slice(0,2)),v);
 function map(d,fn){
   if(!fn)return new Path2D(d);
   const out=new Path2D(),args=bodyCommands(d);
   for(let i=0;i<args.length;){
     const cmd=args[i++];
     if(cmd==='Z'){out.closePath();continue}
     const a=fn(args[i++],args[i++]);
     if(cmd==='M')out.moveTo(a[0],a[1]);
     else if(cmd==='L')out.lineTo(a[0],a[1]);
     else{
       const b=fn(args[i++],args[i++]);
       if(cmd==='Q')out.quadraticCurveTo(a[0],a[1],b[0],b[1]);
       else {
         const c=fn(args[i++],args[i++]);
         out.bezierCurveTo(a[0],a[1],b[0],b[1],c[0],c[1]);
       }
     }
   }
   return out;
 }
 function draw(d,a,b,w=.93){
   if(a){g.fillStyle=a;g.fill(d)}
   if(b){g.strokeStyle=b;g.lineWidth=w;g.stroke(d)}
   return d;
 }
 const clip=(d,fn)=>{g.save();g.clip(d);fn();g.restore()};
 const poly=(pts,a,b,w)=>{const v=new Path2D();pts.forEach(([x,y],i)=>i?v.lineTo(x,y):v.moveTo(x,y));v.closePath();return draw(v,a,b,w)};
 const dot=([x,y],rx,ry,a,b,w,angle=0)=>{const v=new Path2D();v.ellipse(x,y,rx,ry,angle,0,Math.PI*2);return draw(v,a,b,w)};
 const soft=([x,y],rx,ry,color,angle=0)=>{g.save();g.translate(x,y);g.rotate(angle);g.scale(rx,ry);
   const f=stops(g.createRadialGradient(0,0,0,0,0,1),[color,color.slice(0,7)+'00']);g.fillStyle=f;g.fillRect(-1,-1,2,2);g.restore()};
 const shade=(d,x,y,fill)=>{g.save();g.translate(x,y);draw(d,fill);g.restore()};
 const brush=f=>{
   const shape=(d,fill,stroke,w)=>draw(map(d,f),fill,stroke,w);
   const line=(d,col=ink,w=.85)=>shape(d,null,col,w);
   const paint=(d,fill,detail,stroke=ink,w=1.12)=>{const path=shape(d,fill);clip(path,detail);draw(path,null,stroke,w);return path};
   const linear=(x,y,u,v,...colors)=>grad(f(x,y),f(u,v),...colors);
   const ellipse=(x,y,rx,ry,...args)=>dot(f(x,y),rx,ry,...args);
   return {shape,line,paint,linear,ellipse,F:f};
 };
 const gold=(from,to)=>grad(from,to,[0,'#be6c21'],[.18,'#ffcf77'],[.46,'#ef9e36'],[.69,'#ec9c37'],[.88,'#ffe09a'],[1,'#b86b2d']);
 return {g,p,half,s,ink,seam,clamp,mix,grad,draw,clip,map,poly,dot,soft,shade,brush,gold};
}


// Projection of the torso: the clasp rides the front arc, sleeve roots stay on the clavicle.
// The two crops have different tunics, arm lengths and book positions.
function bodyTailoring(t){
 const {p,half,s,ink,seam,g,clamp,mix,grad,draw,map,poly,dot,soft,shade,brush,gold,clip}=t;
 const front=(x,y,z)=>{
   const v=clamp((472-y)/66),f=v*v*(3-2*v);
   const a=half ? 230+1.27*(x-235)+(210-(230+1.27*(210-235)))*(1-f) : x;
   const b=half ? 305+(y-305)*1.41 : y;
   return p.turn([a,b,z*(half?1.13:1)],f);
 };
 const chest=(x,y)=>front(x,y,Math.max(4,74-62*((x-225)/91)**2));
 const trim=(x,y)=>front(x,y,Math.max(-3,84-78*((x-229)/92)**2));
 const raw=brush((x,y)=>[x,y]);
 const low=(x,y)=>[x+(s*3.5+.8*p.cape)*clamp((652-y)/150),y];
 const placket='M233 349 Q253 382 240 414 Q233 437 224 462';
 function skirt(){
   if(!half)return;
   const {shape,paint,line,linear}=brush(low);
   paint('M132 523 Q209 509 281 524 C315 586 344 639 385 712 L38 715 Q69 602 132 523Z',
     linear(85,552,338,674,'#243633','#354744','#152321'),()=>{
     shape('M133 532 Q95 590 61 697 L103 697 Q113 605 154 530Z','#243330');
     shape('M165 541 Q131 634 106 692 L124 690 Q143 606 173 538Z','#152825');
     shape('M209 544 C217 606 195 654 201 700 L219 703 L219 536Z','#10211f');
     shape('M223 535 Q252 643 250 715 L275 709 Q257 592 236 530Z','#202e2b');
     shape('M266 516 Q309 632 322 686 L343 687 Q305 564 275 530Z','#132220');
     line('M158 545 Q123 631 109 706 M192 547 Q176 616 171 703 M213 546 Q218 628 211 698 M237 555 Q263 652 263 699 M270 554 Q302 616 320 699','#121d1d',1.05);
     shape('M122 517 Q256 507 304 531 L314 590 Q262 554 109 580Z','#0d191852');
   });
 }
 function belt(){
    const {paint,shape,line,linear}=brush((x,y)=>front(x,y,59-53*clamp(Math.abs(x-210)/56)));
    paint('M157 453 Q193 460 257 453 L272 453 Q277 469 277 482 Q230 493 156 482 Q153 468 157 453Z',
     linear(159,467,279,471,'#111e1d','#293b39','#192a28'),()=>{
       shape('M158 452 L208 457 Q195 459 175 483 L150 486Z','#151f20');
       shape('M209 458 L225 461 Q246 475 247 488 L222 490 Q231 478 209 458','#324543');
       shape('M252 454 L276 454 L293 488 L232 490 C256 481 236 461 252 454Z','#172523');
       line('M160 459 Q217 464 268 456','#485853',.48);
       line('M154 479 Q200 488 264 481','#0e1414',.68);
     });
 }
 function blouse(){
  const {shape,line,paint,linear,ellipse}=brush(chest);
  paint('M144 367 Q163 334 193 330 L249 331 Q279 331 294 364 C300 391 296 414 279 433 L268 472 L164 470 C160 440 134 417 144 367Z',
    linear(213,354,234,462,'#e9c09b','#ffead3','#ffe9ce','#edc3a0'),()=>{
     shape('M149 365 Q192 325 249 337 L280 379 Q253 368 231 367 Q190 401 195 444 L173 469 L112 439Z','#cb9c7a');
     shape('M195 447 Q208 429 220 407 C219 427 207 443 216 457 L195 453Z','#ce9f7f');
     shape('M166 439 Q173 460 191 444 L185 461 L176 471 L167 471Z','#b8866b');
     shape('M230 447 Q225 441 231 422 Q211 447 219 462 L224 460Z','#d6a482');
     shape('M255 383 C261 394 264 424 255 437 Q270 419 269 405 L279 433 Q280 444 277 456 L248 468 Q256 458 247 449 Q260 419 255 383Z','#d4a280');
     shape('M238 452 C239 447 243 445 246 424 L240 452Z','#ffe6c4');
     line(placket,'#945f46',.82);line('M237 350 Q257 383 245 414 Q238 437 229 462','#fff6dc',1.2);
     line('M220 364 C218 393 211 418 198 435 M262 382 Q273 405 263 423 M213 468 Q218 454 226 445','#995f48',.51);
     shape('M141 328 L241 323 L309 342 L288 402 Q262 390 234 363 Q212 389 204 407 Q184 439 185 450 Q167 460 126 437Z','#91523251');
     for(const [x,y] of [[244.8,380.4],[242.8,411.2],[234.9,440.8]]){
       ellipse(x+.9,y+1.6,3.05,3.63,'#99513438');
       ellipse(x,y,half?3.15:2.65,half?3.56:2.95,linear(x,y-4,x+2,y+3,'#fff7d8','#ce9762'),'#79492e',.68,-.22);
       ellipse(x-.56,y-1,1.12,.69,'#fff5d1');
     }
     soft(chest(271,441),53,90,'#7943258c',.2);
  });
 }
 const leftOuter=(x,y)=>{
   const a=half ? 230+(x-235)*1.24 : x;
   const b=half ? 306+(y-306)*1.32 : y;
   const u=clamp((x-75)/137);
   const v=clamp((y-331)/116);
   const z=-12+92*(1-(1-u)**2)+3*v;
   const r=p.turn([a,b,z],1);
   // Roll the sleeve opening towards the viewer on the near side.
   const edge=v*v*clamp((186-x)/95);
   return [r[0]+s*clamp((186-x)/75)*(-6+v*10)+p.cape*edge*4.8-1.6*p.raise*edge,
     r[1]+s*v*(1-u)*8+(1.9*p.cape+1.4*p.pitch-4.2*p.raise)*edge];
 };
 const rightOuter=(x,y)=>{
   const a=half ? 230+(x-235)*1.27 : x;
   const b=half ? 304+(y-304)*1.32 : y;
   const u=clamp((x-235)/112),v=clamp((y-331)/118);
   const z=79-104*(u**1.16);
   const r=p.turn([a,b,z],1);
   const edge=v*v*u;
   return [r[0]+s*u*(4.5-3*v)+p.cape*edge*4.6,
     r[1]-s*v*u*7-(1.7*p.cape-1.3*p.pitch+1.9*p.lift)*edge];
 };
 function lining(){
   const l=brush(leftOuter),r=brush(rightOuter);
   l.paint('M68 440 C71 405 110 387 144 413 L183 442 C148 455 96 473 68 440Z',
    l.linear(70,427,166,442,'#121c1b','#23302c','#0c1414'),()=>{
      l.shape('M77 448 Q95 426 148 443 Q106 447 99 462Z','#0f1a18');
    });
   r.paint('M283 444 Q295 404 339 406 Q368 451 320 459Z',r.linear(299,441,341,432,'#0c1815','#293530'),()=>{
    r.line('M299 444 Q328 455 346 444','#556054',.7);
   });
 }
 function mantle(){
   const l=brush(leftOuter),r=brush(rightOuter);
   // Both lapels meet under the collar clasp. The physical overlap does not
   // invert when crossing the frontal pose. Continuity comes from their own surfaces.
   function right(){
    r.paint('M228 341 L239 319 Q255 327 278 334 Q301 340 313 380 C328 397 347 409 351 439 Q351 445 345 448 Q338 423 304 448 L291 435 C279 404 248 397 228 353Z',
     r.linear(239,351,334,440,'#38534f','#304844','#223936','#273937'),()=>{
       r.shape('M276 335 Q300 352 302 376 Q319 392 325 398 Q312 392 306 388 Q316 404 339 417 Q307 408 295 379 C294 368 288 347 276 335Z','#49625d');
       r.shape('M279 347 C293 368 281 383 314 422 Q291 416 289 441 L258 404 Q285 410 274 374 Q282 393 286 393 Q286 366 279 347Z','#172b2a');
       r.shape('M282 333 Q296 345 299 360 Q287 341 280 340 L246 330Z','#58716a');
       r.shape('M230 335 L244 315 L278 332 Q269 359 244 377 L226 356Z','#1124218e');
       r.line('M255 363 C269 393 289 395 302 437 M291 358 Q302 367 308 388 M344 438 Q346 444 342 450','#182827',.8);
       r.line('M238 346 C248 376 271 386 289 417 Q292 425 302 434 Q328 410 350 430',r.linear(236,350,343,422,'#ba692d','#ffca65','#dfa34e','#ffc96d'),half?2.8:2.14);
       r.line('M243 358 Q252 376 265 388 M326 424 Q334 423 343 427','#ffe4a0',.56);
    });
   }
   function left(){
    l.paint('M68 440 Q73 416 100 385 C119 361 124 341 152 334 Q170 328 190 318 L231 336 C232 360 222 384 207 396 Q191 410 183 439 Q181 449 169 445 C147 437 127 407 102 413 Q78 416 68 440Z',
      l.linear(124,328,204,451,'#324a46','#354e49','#2f4843','#203632'),()=>{
      l.shape('M64 438 Q84 386 103 382 C127 364 131 344 154 335 Q118 347 117 388 Q100 418 64 438Z','#43605c');
      l.shape('M72 419 C105 397 128 379 147 349 C135 383 120 393 119 400 Q100 405 72 419Z','#1b302e');
      l.shape('M152 350 C158 367 139 399 160 431 L187 446 Q178 427 168 409 Q175 409 179 415 Q174 399 166 390 Q166 403 159 406 C151 395 154 376 157 365Z','#1a2d2b');
      l.shape('M153 366 C140 386 136 403 145 418 Q137 401 153 366Z','#60746b70');
      l.shape('M150 336 L200 312 L232 328 L226 353 Q212 373 190 354 L179 361 Q169 340 150 336Z','#142b29ab');
      l.shape('M203 408 L229 351 L247 381 L210 422 L177 462 L176 433Z','#1c312f75');
      l.line('M80 411 Q101 386 111 364 M133 398 C144 378 152 371 151 356 M156 420 Q169 426 176 446','#1a2928',.68);
      l.line('M70 428 C87 402 118 399 143 420 Q166 436 176 436 Q184 414 200 397 C214 382 222 368 224 347',
       l.linear(70,423,224,349,'#c4782e','#ffcc74','#ecad50','#f5b94e','#d37b24'),half?2.95:2.24);
      l.line('M86 413 Q102 404 119 410 M146 421 Q165 435 175 435 M205 390 Q218 373 220 365','#ffe8ad',.6);
      soft(leftOuter(166,347),49,14,'#0b121b6b',.51);
    });
   }
   right();left();
 }
 function neck(){
   // The neck shadow is cast by the jaw. The collar opening has its own depth.
   const n=brush((x,y)=>{
     const a=clamp((y-282)/56);
     const bx=214+(x-214)*(half?1.15:1);
     const by=y+(half?clamp((y-303)/30)*13:0);
     const throat=p.turn([bx,by,12]);
     const rootX=bx+8*s+5*p.headX*(1-a),rootY=by-1.5*s+3.7*p.headY;
     return [rootX+a*(throat[0]-rootX),rootY+a*(throat[1]-rootY)];
   });
   // A rear facing beneath both leaves closes the wedge at upper-right pitch.
   n.shape('M187 319 Q228 307 245 319 Q251 326 253 338 L203 343Z','#8d5949',ink,.83);
   n.paint('M192 276 L239 275 Q235 308 242 322 L247 333 Q225 340 216 346 L183 325 Q195 320 192 276Z',
    n.linear(211,292,222,339,'#b96a57','#f1a185','#ffdec1'),()=>{
     n.shape('M183 278 L249 272 L244 306 Q230 321 196 325Z', '#a84e453c');
     n.shape('M227 311 Q234 324 241 338 L249 345 L245 307Z','#ffd6bb');
     n.line('M233 317 L236 324','#c67f6b',.7);
   });
 }
 function collar(){
   const collarMap=(x,y)=>{
     const v=clamp((y-314)/24);
     const u=clamp((x-173)/63);
     const z=(14+60*u)*(1-v)+(clamp(1-((x-230)/89)**2)*84)*v;
     const point=front(x,y,z);
     const w=clamp((y-309)/28);
     const bx=214+(x-214)*(half?1.38:1)+s*6.8+p.headX*1.15;
     return [bx*(1-w)+point[0]*w,point[1]+(1-w)*p.headY*1.5];
   };
   const q=brush(collarMap);
   const l='M166 331 Q176 323 188 314 Q191 312 196 316 Q214 326 232 336 Q220 363 203 356 Q184 350 166 331Z';
   const r='M232 336 Q239 326 237 316 Q240 313 245 318 Q268 328 266 345 C265 362 250 361 232 341Z';
   for(const v of [l,r])shade(map(v,collarMap),1,5,'#1019156b');
   q.paint(r,q.linear(239,316,265,350,'#c79474','#ffead2','#ffe7ca'),()=>{
      q.shape('M232 314 L251 311 Q240 326 250 341 Q241 334 231 340Z','#ce9f81');
      q.line('M245 321 Q261 329 264 340','#fff6da',1.15);
   });
   q.paint(l,q.linear(180,322,215,357,'#dbb299','#ffe4c6','#ffebd0'),()=>{
     q.shape('M160 329 L190 304 L220 323 Q217 340 173 340Z','#c59880aa');
     q.line('M177 339 Q201 363 214 355 Q221 352 227 343','#fff6d9',1.05);
     q.line('M186 318 Q191 315 196 319','#89543c',.6);
   });
   const jewel=(x,y)=>{
      const a=(x-235)*(half?1.30:1),b=(y-350)*(half?1.34:1);
      return [p.pin[0]+a*(1-.105*s)-.045*b,p.pin[1]+b*(1-.018*p.pitch)-.025*a*s];
   };
   const j=brush(jewel);
   j.shape('M220 352 L232 338 L249 349 L237 368Z','#0c1514c9',ink,.76);
   j.shape('M222 351 L234 339 L247 349 L236 362Z',gold(p.pin.slice(0,2).map(v=>v-11),p.pin.slice(0,2).map(v=>v+11)),ink,.92);
   j.shape('M226 351 L234 343 L243 349 L236 357Z',j.linear(229,344,238,356,'#fff8ca','#ffb049','#be662c'));
   j.shape('M234 343 L243 349 L236 354Z','#f5912e');
   j.line('M225 349 L234 340 L243 346','#ffdda1',.62);
   j.ellipse(234.8,346.4,1.55,1.1,'#fff7cc');
 }
 return {skirt,blouse,belt,lining,mantle,neck,collar};
}


// The two gestures use different forearms. Wrists, hands and sleeve openings
// stay attached to the same rotated landmarks used in the blockout.
function bodyLimbs(t){
 const {p,half,s,ink,clamp,brush,soft,shade,map,grad,dot,gold}=t;
 const tan='#c99776',pale='#fff3dc',hem='#5b3629',rose='#a24f41',contour='#572b27';
 const cuffButton=(q,x,y,r=3)=>{
   q.ellipse(x+.5,y+1,r,r+.3,'#9858327a');
   q.ellipse(x,y,r,r+.32,q.linear(x,y-r,x,y+r,'#fff1be','#e6bb88','#c98142'),hem,.72,-.3);
   q.ellipse(x-.42*r,y-.4*r,r*.39,r*.23,'#fff9db');
   q.line('M'+(x-.68)+' '+y+' L'+(x+.68)+' '+(y+.24),'#8f5637',.5);
 };
 const cream=(q,a,b,c,d)=>q.linear(a,b,c,d,'#cf9f80','#ffe9cc','#ffecd5','#f7d5b7','#bb8566');
 const peach=(q,a,b,c,d)=>q.linear(a,b,c,d,'#ffefda','#ffe0ca','#ffdbc4','#ffb199');
 function upper(){
  const left=brush((x,y)=>p.elbow(half?[91+1.25*(x-116),523+1.32*(y-466),35]:[x,y,26],shoulderEase((y-384)/74)));
  left.paint('M80 464 Q87 404 125 381 Q149 370 160 411 C176 431 171 464 158 479 Q143 494 116 491 Q85 487 80 464Z',
    cream(left,88,405,168,454),()=>{
    left.shape('M77 444 Q127 415 153 449 L147 482 L177 477 L176 407 L113 357Z',tan);
    left.shape('M132 469 Q161 456 166 431 Q164 451 152 472Z','#b77e5e');
    left.line('M140 435 Q149 447 145 462 M164 442 Q160 457 148 464',hem,.73);
    left.shape('M67 442 L108 380 L198 428 L175 456 Q119 398 67 442Z','#8d4c3250');
  });
  const right=brush((x,y)=>p.support(half?[328+1.13*(x-315),559+1.37*(y-487),3]:[x,y,3],.23*shoulderEase((y-420)/61)));
  right.paint('M274 400 Q306 385 330 422 Q337 451 343 465 Q348 488 322 504 Q293 508 282 491 Q270 446 274 400Z',
    cream(right,305,416,338,495),()=>{
    right.shape('M264 409 L309 393 Q339 414 340 468 Q321 438 292 459Z',tan);
    right.shape('M319 419 Q335 439 337 456 L329 447 L324 449Z','#8655375c');
    right.line('M335 461 Q332 458 325 455','#815442',.75);
  });
 }
 function grip(){
  const X=half?294:282,Y=half?545:482,Z=half?127:107;
  const scale=half?1.4:1;
  const proj=(x,y,z)=>p.support([X+(x-282)*scale,Y+(y-482)*scale,Z+(z-107)*(half?1.23:1)],1-.77*shoulderEase((x-304)/39));
  const fore=(x,y)=>proj(x,y,104-(74.5-11.5*s)*clamp((x-288)/57));
  const q=brush(fore);
  q.paint('M280 479 C291 457 303 443 321 455 Q347 464 343 483 Q338 507 323 519 Q307 533 288 521 Q274 515 270 493Z',
   cream(q,289,448,316,527),()=>{
    q.shape('M266 458 Q301 473 318 473 Q327 475 329 482 Q325 489 318 485 L297 479 L303 490 Q312 495 319 495 Q309 498 301 495 L308 516 Q294 510 276 511Z','#d5a889');
    q.shape('M293 468 Q299 450 307 458 Q308 462 293 468Z','#c08f70');
    q.shape('M273 486 Q284 497 296 500 L300 510 Q306 502 311 504 L330 512 L337 496 Q337 520 311 534 L270 518Z','#bd896e');
    q.shape('M278 455 L291 464 Q313 464 316 501 Q310 508 286 513 L274 500Z','#844d392b');
    q.line('M295 477 C305 475 316 471 326 478 M295 490 Q304 497 316 495 M299 509 L303 517 M300 459 Q305 456 309 462',hem,.7);
    q.line('M314 455 Q335 457 341 480 M302 486 Q319 494 327 491',pale,1.25);
  });
  const cuff=brush((x,y)=>proj(x,y,108-(x-281)*.6));
  cuff.paint('M275 463 C291 460 304 467 305 474 Q307 495 296 504 Q291 508 271 501 C268 496 269 477 275 463Z',
    cream(cuff,281,462,292,504),()=>{
      cuff.shape('M268 478 Q282 488 305 490 L305 504 L260 503Z','#b5806073');
      cuff.shape('M272 458 C286 468 292 489 276 501 L261 489Z','#8f6247');
      cuff.line('M301 472 Q304 489 295 500 Q286 503 274 497','#ffefd3',.91);
      cuff.line('M273 463 C290 464 293 490 273 499',hem,1);
      cuffButton(cuff,291,497,3);
  },hem,1.04);
  const hand=brush((x,y)=>proj(x,y,109+20*clamp((284-x)/22)-.24*Math.max(0,257-x)));
  hand.paint('M283 473 Q276 469 272 461 C267 454 261 449 254 448 L249 446 Q244 446 242 450 C240 455 245 457 255 457 Q250 459 243 458 L236 458 Q230 458 230 464 Q230 467 233 468 Q228 469 229 473 Q229 476 233 478 Q229 480 230 484 Q230 486 233 487 Q229 493 236 495 Q252 500 266 496 L278 494 Q286 487 283 473Z',
    peach(hand,259,449,250,499),()=>{
      hand.shape('M228 458 Q238 464 254 462 Q247 465 241 464 L231 463 Q228 464 237 468 L232 469 Q231 474 237 478 L234 478 Q231 483 238 487 L234 487 Q232 491 238 493 L252 498 L220 497Z','#ffb298');
      hand.shape('M255 499 Q280 493 282 470 L290 473 L282 499Z','#d47660a6');
      hand.shape('M261 455 Q250 459 246 457 L235 450 L237 461 Q255 462 261 455Z','#e5866f70');
      hand.line('M232 468 Q238 468 243 470 M232 477 Q240 478 244 480 M232 487 L241 489 M250 458 L260 456',rose,.9);
      hand.line('M232 461 Q235 459 245 460 M247 448 Q254 449 260 452 M233 471 L237 470','#fff3df',.92);
      hand.ellipse(246,450,2.54,1.43,'#fff2dcec');
      soft(hand.F(269,467),11,8,'#ff937244');
   },contour,1.06);
 }
 function welcome(){
  const q=brush((x,y)=>p.gesture([x,y,29+72*clamp((471-y)/65)]));
  q.paint('M75 466 C69 453 85 422 93 405 Q103 395 115 403 Q139 408 144 428 Q151 445 144 477 Q139 493 127 497 Q119 499 109 492 Q85 485 75 466Z',cream(q,73,430,144,483),()=>{
    q.shape('M70 427 L92 412 L122 408 Q126 433 124 436 L114 425 Q113 439 107 450 Q105 440 99 433 Q93 448 95 463 Q85 460 82 435Z','#d7a584');
    q.shape('M74 463 Q82 473 99 479 Q103 466 112 451 C117 444 120 480 126 485 Q133 492 150 471 L136 509 L94 497Z','#d2a584');
    q.shape('M137 416 Q142 442 135 477 L146 460 L152 432Z','#b77f62');
    q.line('M92 427 Q83 446 93 459 M108 431 Q111 438 108 445 M117 417 Q125 424 123 433 M143 436 Q144 451 135 477',hem,.67);
    q.line('M78 462 Q87 474 97 476 M114 446 Q119 446 122 461',pale,1);
  });
  const cuff=brush((x,y)=>p.gesture([x,y,103-.32*(y-398)]));
  cuff.paint('M72 412 Q78 387 96 384 Q102 383 105 391 L117 413 C120 424 104 437 94 437 Q86 436 83 430Z',
    cream(cuff,78,409,111,424),()=>{
     cuff.shape('M66 418 L89 404 Q89 421 113 431 L97 444Z','#c89a7c');
     cuff.shape('M72 398 L101 384 Q103 407 76 417Z','#8d6045');
     cuff.line('M74 414 Q100 410 100 387 M77 414 L88 432',hem,.89);
     cuff.line('M96 434 Q111 429 114 418',pale,1.07);
     cuffButton(cuff,90,425,2.95);
  },hem);
  const hand=brush((x,y)=>p.gesture([x,y,103+33*clamp((90-x)/79)]));
  hand.paint('M97 397 C93 391 90 378 86 373 Q80 365 71 364 L59 362 L45 356 C39 354 37 358 42 364 Q49 370 59 372 Q51 377 45 378 C27 375 13 374 12 380 Q12 381 13 382 Q5 386 12 390 L16 390 Q18 393 28 394 L43 400 Q57 407 73 405 L81 411 Q91 408 97 397Z',
   peach(hand,64,359,49,407),()=>{
    hand.shape('M7 378 Q11 389 34 387 C45 386 49 392 55 396 Q66 390 72 388 Q59 395 57 397 Q46 397 39 392 Q41 402 82 402 L98 395 Q90 408 83 414 L52 413 L10 395Z','#f1a4889e');
    hand.shape('M34 361 Q40 356 51 365 L63 370 Q65 373 56 375 L35 371Z','#de795d76');
    hand.line('M12 382 C20 379 31 381 42 384 L49 385 M15 391 Q13 386 20 386 C37 383 41 390 50 391 M33 396 Q24 390 28 388 Q32 386 37 389 Q45 395 54 396 M52 375 L62 371 M58 391 Q72 380 83 385 M69 405 Q79 406 86 403',rose,.84);
    hand.line('M16 378 Q22 376 37 379 M43 357 L54 362 M67 366 Q83 366 86 379','#fff6dc',1.04);
    soft(hand.F(73,385),14,7,'#f99d7f3c');
  },contour,1.05);
 }
 function point(){
  const q=brush((x,y)=>p.gesture([x,y,41+114*clamp((x-65)/97)+14*(s*s-s)*clamp((140-x)/69)],true));
  q.paint('M52 533 Q40 518 48 490 Q57 467 81 464 Q95 461 116 476 Q130 471 153 482 L167 518 C159 549 146 562 111 566 C95 568 65 549 52 533Z',cream(q,65,466,96,566),()=>{
    q.shape('M36 484 Q56 517 69 500 Q89 469 115 478 Q97 479 92 488 L58 531 L30 518Z','#d6a789');
    q.shape('M99 509 Q116 494 143 492 Q128 496 103 518 Q96 520 99 509Z','#d2a382');
    q.shape('M109 503 Q132 469 136 480 L154 485 Q137 482 109 503Z','#c69879');
    q.shape('M48 546 L77 530 Q81 526 86 531 L116 554 L153 529 Q153 556 120 570 L73 561Z','#c79372');
    q.shape('M119 551 Q135 531 142 499 Q151 498 158 525Z','#c99670');
    q.line('M60 535 Q77 507 102 482 Q107 477 115 476 M122 549 Q138 526 142 506 M132 531 Q148 525 149 515 M82 476 Q93 471 100 476',hem,.7);
    q.line('M52 515 Q62 525 72 512 M88 530 L99 537 M66 485 Q75 474 82 474',pale,1.06);
  });
  const cuff=brush((x,y)=>p.gesture([x,y,163-.48*(186-x)]));
  cuff.paint('M145 482 Q157 476 188 469 Q195 469 199 485 L199 513 Q183 522 153 533 Q143 537 139 518 Q135 495 145 482Z',
    cream(cuff,160,474,168,530),()=>{
    cuff.shape('M136 520 Q166 510 196 494 L198 514 L140 546Z','#cb9776');
    cuff.shape('M191 468 Q173 479 182 502 L195 510 L205 483Z','#8c5d48');
    cuff.line('M141 492 Q137 513 147 529 M193 471 Q174 475 183 505 Q186 511 193 511',hem,.77);
    cuff.line('M144 488 Q147 483 165 479 M151 531 L187 518',pale,1.14);
    cuffButton(cuff,169,516,3.56);
  },hem,1.07);
  const hand=brush((x,y)=>p.gesture([x,y,164-.074*(x-185)]));
  hand.paint('M184 481 Q199 469 220 451 Q226 446 234 449 L254 451 L275 458 C282 462 277 470 268 467 L238 462 Q252 469 251 474 Q251 479 246 482 Q247 488 241 491 Q238 498 230 499 Q227 500 224 496 Q215 504 198 505 L186 511 Q179 502 184 481Z',
    peach(hand,223,447,228,506),()=>{
      hand.shape('M179 475 Q185 491 193 499 Q211 501 225 490 Q227 488 231 493 L241 486 L248 472 L250 459 L284 463 L257 514 L174 519Z','#f09b81a8');
      hand.shape('M218 499 L225 488 Q227 493 235 495 L250 489 L244 502Z','#d579637f');
      hand.line('M234 459 L240 463 M232 469 C236 476 243 477 246 482 M229 479 Q233 486 241 491 M223 497 L228 490 M227 494 Q229 497 233 497',rose,.97);
      hand.line('M203 469 Q222 450 226 450 M240 452 L254 453 L269 458 M239 468 Q246 471 247 474','#fff5df',1.38);
      hand.ellipse(272,462,3.2,1.38,'#fff6e1bf',null,1,.27);
      soft(hand.F(213,488),13,8,'#ff906d38');
   },contour,1.14);
 }
 return {upper,grip,gesture:half?point:welcome};
}


// Cover, endpapers, page block, rounded spine and a double fillet are distinct surfaces.
function bodyNotebook(t){
 const {p,g,half,s,ink,grad,draw,map,shade,clip,dot,poly,brush,mix,gold,soft}=t;
 const [a,b,c,d,e,f,k,h]=p.book;
 const uv=(q,r,u,v,x,y)=>mix(mix(q,r,x/88),mix(v,u,x/88),y/156);
 const cover=(x,y)=>uv(a,b,c,d,x,y), rear=(x,y)=>uv(e,f,k,h,x,y);
 const top=(x,y)=>uv(e,f,b,a,x,y*156/14);
 const spine=(x,y)=>uv(e,a,d,h,x*88/12,y);
 const edge=brush(top),bind=brush(spine),lid=brush(cover),deck=brush(rear);
 const border='M4 0 L84 0 Q88 0 88 4 L88 152 Q88 156 84 156 L4 156 Q0 156 0 152 L0 4 Q0 0 4 0Z';
 const motif='M0 0 C-3 8 8 8 8 3 C8 0 5 -.3 5 3 C5 8 16 10 19 6 C21 4 18 3 17 4 C14 6 10 14 5 14 C-1 14 -1 9 2 9 C7 9 10 18 6 21 C3 23 3 20 4 19 Q14 10 20 11';
 return ()=>{
   // Cast shadows on clothing or arm, keeping the cut-out silhouette clean.
   g.save();g.globalCompositeOperation='source-atop';
   soft(cover(35,92),half?83:65,half?122:100,'#23151377',.2);
   const shadow=map(border,rear);
   shade(shadow,-5,5,'#452b2538');
   g.restore();
   const tail=mix(cover(27,156),rear(27,156),.52);
   // Material coordinate y=0 is sewn in. Deflection grows towards the free tip.
   const ribbon=brush((x,y)=>{
      const free=Math.max(0,y/35),swing=p.ribbon*free*free;
      return [tail[0]+x+(.10-.055*s)*y+swing*9,tail[1]+y*(half?1.08:.98)-swing*p.ribbon*1.35-x*p.ribbon*free*.18];
   });
   ribbon.paint('M-7 -10 L8 -10 Q6 10 10 33 L1 23 L-6 35Z',ribbon.linear(-7,8,10,8,'#b66320','#ffb436','#ffca52','#c17822'),()=>{
     ribbon.shape('M-10 -9 L10 -10 L9 6 L-8 13Z','#8c411c91');
     ribbon.line('M-4 11 L-4 29','#ffe27e',.58);
   },'#4d2b1b',.87);
   deck.shape(border,'#222721','#1d1816',1.5);
   poly([f,k,c,b],'#d6b694',ink,1.22);
   edge.shape('M1 1 L86 1 L86 13 L2 13Z',edge.linear(5,0,5,14,'#ab7756','#efd5a9','#fff2cd','#d2976a'),ink,1);
   for(const y of [3,5,7.2,10.3,11.5]){
      edge.line('M5 '+y+' Q35 '+(y+.65)+' 82 '+(y-.2),y===7.2?'#fff0cc':'#c19673',y===7.2?.71:.38);
   }
   edge.line('M4 1 L84 1','#f7d28c',1.12);
   bind.paint('M0 7 Q0 -1 5 0 Q11 0 12 5 L12 154 Q7 159 0 151Z',
     bind.linear(-1,40,12,40,'#131716','#444336','#262821','#161912'),()=>{
       bind.line('M2 1 L2 155','#6b6247',.81);
       for(const v of [13,18,137,142]){
         bind.line('M0 '+(v-2)+' Q5 '+v+' 12 '+v,'#b68842',.87);
       }
     },'#1a1513',1.1);
   const fill=lid.linear(15,0,60,156,'#3c3c2f','#303326','#292d22','#1d251c');
   lid.paint(border,fill,()=>{
      lid.shape('M-4 -2 L6 -1 Q5 80 7 157 L-6 157Z','#1c201d');
      lid.line('M5 1 Q3 76 6 157','#0e100f',1.48);
      lid.line('M7 1 L7 154','#494535',.76);
      lid.line('M1 3 Q42 2 83 2 Q86 2 86 5 L86 114','#656354',.89);
      const trim=gold(cover(8,7),cover(79,148));
      lid.line('M11 7 L82 7 L82 149 L11 149Z',trim,1.86);
      lid.line('M14 10 L79 10 L79 146 L14 146Z','#be8943',.65);
      lid.line('M17 7 L48 7 M82 101 L82 134 M33 149 L63 149','#ffe9a7',.67);
      for(const [u,v,n,m] of [[12,8,1,1],[81,8,-1,1],[12,148,1,-1],[81,148,-1,-1]]){
        const scroll=brush((x,y)=>cover(u+x*n*.88,v+y*m*.88));
        scroll.line(motif,trim,1.02);
        scroll.shape('M6 5 L10 8 L8 11 L5 8Z',trim);
        scroll.ellipse(15,15,.85,.8,'#ffd16c');
      }
      const base=map('M-2 94 Q1 86 12 88 Q28 81 47 104 Q62 112 48 135 L2 138Z',cover);
      shade(base,1,4,'#130e0c3d');
      if(half){
        g.save();g.translate(p.index[0]-p.indexBase[0],p.index[1]-p.indexBase[1]);
        lid.shape('M0 17 Q25 22 46 40 Q57 48 45 48 L1 41Z','#130e0c39');g.restore();
      }
   },'#1b1715',1.24);
   dot(cover(66,7),1.2,.62,'#ffdea6');
   dot(cover(14,10),.8,.6,'#fff6d4');
 };
}


const beltClipPath='M168 455 L262 455 L274 483 L292 516 L460 516 L460 1040 L-60 1040 L-60 497 L142 497 L158 486Z';
let beltClip;
export function paintBody(ctx,state,lowerImage){
 const p=bodyPose(state);
 ctx.save();
 try{
   const t=bodyTools(ctx,p),{g}=t;
   const uniform=bodyTailoring(t),arm=bodyLimbs(t),book=bodyNotebook(t);
   if(t.half)uniform.skirt();else{
     if(!lowerImage)throw Error('Full body requires the unposed skirt and legs.');
     g.save();
     if(!beltClip)beltClip=new Path2D(beltClipPath);
     g.clip(beltClip);
     g.drawImage(lowerImage,-46,-35,474,1088);
     g.restore();
     const q=t.brush((x,y)=>[x,y]);
     q.shape('M158 474 L177 474 L175 486 L158 487 L159 485Z',q.linear(158,482,174,486,'#102020','#253433','#21312f'));
     q.line('M156 488 L159 485 L158 479','#101717',1.05);
   }
   uniform.blouse();uniform.belt();
   uniform.lining();arm.upper();
   uniform.mantle();uniform.neck();uniform.collar();
   book();arm.grip();arm.gesture();
   return p;
 }finally{ctx.restore()}
}
