// Offline desktop renderer. Only local direction, pose, audio envelopes and
// acknowledgements cross the bridge. No network, cookies or user storage.
import {createStage,canvas} from './stage.mjs';
import {createMotion} from './motion.mjs';

const cfg=new URLSearchParams(location.search);
const webview=window.chrome?.webview;
const motion=createMotion();
const send=s=>webview?.postMessage(s);
const view=document.getElementById('stage');
const W=144,H=192,mask=new Uint8Array(W*H/8);
const meter=canvas(W,H).getContext('2d',{willReadFrequently:true});
const preview=cfg.get('mode')==='preview';
let half=cfg.get('view')==='half',revision=0,top,bottom;
let fps=60,ready=false,paused=false,failed=false,frameId=0,nextPaint=0;
let lastMask=0,aimingUntil=0,activeUntil=0,measureAt=0,frames=0;
let stage,screen,paintSurface,link=false,pipe=null,pending='';

function release(){
  if(pipe){
    try{webview.releaseBuffer(pipe.memory)}catch{}
    pipe=null;
  }
  pending='';
}
function fail(code){
  if(failed)return;
  failed=true;
  cancelAnimationFrame(frameId);
  release();send('error:'+code);
}
function disable(){
  release();link=false;send('disable');
}
function sharedBuffer(e){
  const memory=e.getBuffer();
  if(!link||failed){webview.releaseBuffer(memory);return}
  const {id,w,h}=e.additionalData;
  const n=w*h*4;
  release();
  if(!Number.isSafeInteger(id)||![w,h].every(k=>Number.isInteger(k)&&k>0)||n>16000000||memory.byteLength!==2*n){
    webview.releaseBuffer(memory);disable();return;
  }
  pipe={memory,id,w,h,busy:[false,false],bytes:[0,1].map(i=>new Uint8Array(memory,i*n,n)),
    pixels:[0,1].map(i=>new Uint32Array(memory,i*n,w*h))};
}

// Draw the transparent character at its true desktop resolution. WebGL reads
// from the bottom row first, matching the WPF bridge's inverted Pbgra32 bitmap.
function createScreen(){
  const gl=view.getContext('webgl2',{alpha:true,premultipliedAlpha:true,antialias:false});
  if(!gl)throw Error('WebGL 2 unavailable');
  const program=gl.createProgram();
  const build=(kind,source)=>{
    const shader=gl.createShader(kind);
    gl.shaderSource(shader,source);gl.compileShader(shader);
    if(!gl.getShaderParameter(shader,gl.COMPILE_STATUS))throw Error('Shader compilation failed');
    gl.attachShader(program,shader);gl.deleteShader(shader);
  };
  build(gl.VERTEX_SHADER,`#version 300 es
    uniform vec4 box;
    out vec2 uv;
    void main(){
      uv=vec2(gl_VertexID & 1,gl_VertexID >> 1);
      vec2 p=box.xy+uv*box.zw;
      gl_Position=vec4(2.*p.x-1.,1.-2.*p.y,0.,1.);
    }`);
  build(gl.FRAGMENT_SHADER,`#version 300 es
    precision highp float;
    in vec2 uv;
    uniform sampler2D surface;
    out vec4 pixel;
    void main(){pixel=texture(surface,uv);}`);
  gl.linkProgram(program);
  if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error('No surface program');
  gl.useProgram(program);
  const box=gl.getUniformLocation(program,'box');
  const texture=gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D,texture);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE);
  gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,true);
  gl.clearColor(0,0,0,0);
  function draw(surface,x,y,width,height){
    gl.viewport(0,0,view.width,view.height);gl.clear(gl.COLOR_BUFFER_BIT);
    gl.uniform4f(box,x,y,width,height);
    gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,surface);
    gl.drawArrays(gl.TRIANGLE_STRIP,0,4);
  }
  function deliver(){
    if(!link)return;
    const w=view.width,h=view.height;
    if(!pipe||pipe.w!==w||pipe.h!==h){
      const size=w+':'+h;
      if(size!==pending){pending=size;send('size:'+size)}
      return;
    }
    const b=pipe.busy.indexOf(false);
    if(b<0)return;
    try{
      gl.readPixels(0,0,w,h,gl.RGBA,gl.UNSIGNED_BYTE,pipe.bytes[b]);
      const pixels=pipe.pixels[b];
      let solid=0;
      for(let j=0;j<pixels.length;j++){
        const v=pixels[j];
        if(v>>>24){solid++;pixels[j]=(v&0xff00ff00)|((v&255)<<16)|((v>>>16)&255)}
      }
      if(solid<300||solid>pixels.length*.98)return;
      pipe.busy[b]=true;send('frame:'+pipe.id+':'+b);
      return pixels;
    }catch{disable()}
  }
  return {draw,deliver};
}

function publishMask(pixels,s,measure,scale,ox,oy){
  const w=view.width,h=view.height;
  mask.fill(0);
  let count=0,rgba;
  if(!pixels){
    meter.clearRect(0,0,W,H);meter.drawImage(view,0,0,W,H);
    rgba=meter.getImageData(0,0,W,H).data;
  }
  for(let y=0;y<H;y++){
    const row=(h-1-Math.floor((y+.5)*h/H))*w;
    for(let x=0;x<W;x++){
      const k=y*W+x;
      const alpha=pixels?pixels[row+Math.floor((x+.5)*w/W)]>>>24:rgba[k*4+3];
      if(alpha>38){mask[k>>3]|=1<<(k&7);count++}
    }
  }
  if(count<300||count>W*H*.97)return;
  const left=measure.screenLeft.left-18+8*s.bodyX,right=measure.screenRight.right+18+8*s.bodyX;
  const y=(measure.screenLeft.y+measure.screenRight.y)*.5-1.5*s.bodyX;
  const rect=(l,t,r,b)=>[(ox+l*scale)/innerWidth,(oy+t*scale)/innerHeight,
                          (ox+r*scale)/innerWidth,(oy+b*scale)/innerHeight];
  const boxes=[rect(left,y-68,right,y+83),rect(20,15,374,y+9),
    half?[0,2,0,2]:rect(48,833,319,1031),rect(-42,267,423,1040)].flat();
  send('mask:'+btoa(String.fromCharCode(...mask))+':'+boxes.map(v=>v.toFixed(5)).join(',')+(revision?':'+revision:''));
  if(!ready){ready=true;send('shiori:active');send('ready:tiara:'+(half?'half':'full'))}
}

function paint(now){
  if(innerWidth<3||innerHeight<3)return;
  if(!stage.healthy())return fail('device');
  const w=innerWidth,h=innerHeight;
  const ratio=Math.min(2,Math.max(1.5,devicePixelRatio+.25),Math.sqrt(1800000/(w*h)));
  const width=Math.round(w*ratio),height=Math.round(h*ratio);
  if(width!==view.width||height!==view.height){view.width=width;view.height=height;lastMask=0}
  const s=motion.sample(now,half?'half':'full');
  const {measure}=stage.paint(s);
  const scale=Math.min((w-2)/474,(h-2)/(1088*(bottom-top)));
  const x=(w-474*scale)/2+46*scale,y=h-1088*scale*bottom-(half?0:2)+35*scale;
  screen.draw(paintSurface,(x-60*scale)/w,y/h,520*scale/w,(half?668:1040)*scale/h);
  const pixels=screen.deliver();
  if(preview){
    if(!measureAt){measureAt=now;frames=0}
    else if(++frames&&now-measureAt>=1200){
      send('fps:'+Math.round(1000*frames/(now-measureAt)));measureAt=now;frames=0;
    }
  }
  if(ready&&lastMask&&now-lastMask<(now<aimingUntil?50:now<activeUntil?66:230))return;
  if(ready&&preview&&lastMask)send('heartbeat');
  else publishMask(pixels,s,measure,scale,x,y);
  lastMask=now;
}
function tick(now){
  frameId=0;
  if(paused||failed)return;
  if(now+.4>=nextPaint){
    const interval=1000/fps;
    nextPaint=nextPaint&&now-nextPaint<interval?nextPaint+interval:now+interval;
    paint(now);
  }
  frameId=requestAnimationFrame(tick);
}

function command(text){
  if(!ready||failed||typeof text!=='string'||text.length>256)return;
  const [type,...args]=text.split(':'),now=performance.now();
  if(type==='ack'){
    const b=Number(args[1]);if(pipe&&pipe.id===Number(args[0])&&(b===0||b===1))pipe.busy[b]=false;
  }else if(text==='frames:start')link=!!webview.releaseBuffer;
  else if(text==='frames:off'){link=false;release()}
  else if(text==='pause'){
    paused=true;cancelAnimationFrame(frameId);frameId=0;motion.rest();measureAt=0;
  }else if(text==='resume'){
    paused=false;nextPaint=lastMask=0;if(!frameId)frameId=requestAnimationFrame(tick);
  }else if(/^options:(30|60|90|120):[012]$/.test(text)){
    fps=+args[0];motion.follow(+args[1]);nextPaint=measureAt=0;
  }else if(type==='frame'&&args.length===4){
    const [from,to,index]=args.slice(1).map(Number);
    if(!['half','full'].includes(args[0])||!Number.isSafeInteger(index)||index<=revision)return;
    if(!(from>=0&&from<to-.05&&to>=.2&&to<=1.25))return;
    half=args[0]==='half';top=from;bottom=to;revision=index;lastMask=0;activeUntil=now+600;
  }else if(!paused){
    if(type==='aim'&&args.length===2){motion.aim(+args[0],+args[1],now);aimingUntil=now+1550}
    else if(['talk','phon','stop'].includes(type))motion.speech(text,now);
    else if(type==='play'){
      const id=args.join(':');
      if(motion.play(id,now)){activeUntil=now+6400;send('played:'+id)}
      else send('clip-error');
    }
  }
}

async function start(){
  const rig=JSON.parse(cfg.get('rig')||'{}');
  if(!webview||cfg.get('key')!=='tiara'||rig.shiori!==true)return fail('runtime');
  top=rig.top??(half?.012:.01);bottom=rig.bottom??(half?.626:.99);
  if(!Number.isFinite(top)||!Number.isFinite(bottom)||!(top>=0&&top<bottom-.05&&bottom>=.2&&bottom<=1.25))return fail('crop');
  webview.addEventListener('message',e=>command(e.data));
  if(webview.releaseBuffer)webview.addEventListener('sharedbufferreceived',sharedBuffer);
  view.addEventListener('webglcontextlost',()=>fail('device'));
  paintSurface=canvas(1,1);
  screen=createScreen();stage=await createStage(paintSurface,1.25);
  frameId=requestAnimationFrame(tick);
}
window.addEventListener('error',()=>fail('script'));
window.addEventListener('pagehide',()=>{paused=true;cancelAnimationFrame(frameId);release()});
start().catch(()=>fail('asset'));
