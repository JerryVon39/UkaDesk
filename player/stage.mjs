// Two passes on one GPU surface, split at the neck so that a shoulder occludes
// the nape without also covering the chin. No renderer reads local app state.
import {solve} from './gaze.mjs';
import {makeCage} from './skull.mjs';
import {paintBody} from './body.mjs';
const boxW=448, boxH=400;
export async function load(src){
 const i=new Image();i.src='shiori-'+src;await i.decode();return i;
}
export function canvas(w,h){
 const c=document.createElement('canvas');c.width=Math.round(w);c.height=Math.round(h);return c;
}
export async function createStage(target,scale=1.5){
 const atlas={"Flush":{"rect":[127.25,231.25,164.75,57],"slot":[8,8,587,203]},"Blush":{"rect":[124.5,234.25,169.5,51.5],"slot":[611,8,604,184]},"Teardrops":{"rect":[123,226,165,43.75],"slot":[1231,8,588,156]},"IrisL":{"rect":[232,195.8,42,50],"slot":[309,617,150,178]},"IrisR":{"rect":[139,211.8,42,50],"slot":[475,617,150,178]},"GlintsL":{"rect":[241,199.8,26.5,36.5],"slot":[641,617,95,130]},"GlintsR":{"rect":[148,215.8,26.5,36.5],"slot":[752,617,95,130]},"HairPinLight":{"rect":[276.5,110.5,24,40],"slot":[863,617,86,143]},"PupilL":{"rect":[247,210.55,12.75,17.75],"slot":[965,617,46,64]},"PupilR":{"rect":[154,226.55,12.75,17.75],"slot":[1027,617,46,64]}};
 const inputs=['atlas','back','ear','skin','nose','crown','curl','temple','brow','pin','lower0'];
 const ready=Promise.all(inputs.map(n=>load(n+'.png')));const pose=makeCage();
 const images=await ready,lower=images.pop();inputs.pop();
 const c=canvas(2*boxW*scale,boxH*scale),gl=c.getContext('webgl2',{alpha:true,antialias:true,stencil:true,preserveDrawingBuffer:false,premultipliedAlpha:true});
 if(!gl)throw Error('WebGL 2 unavailable');
 const program=gl.createProgram(),textures=new Map();
 for(const [kind,src] of [[gl.VERTEX_SHADER,`#version 300 es
 layout(location=0) in vec3 pos;
 layout(location=1) in vec2 uv;
 out vec2 tex;
 void main(){tex=uv;gl_Position=vec4((pos.x+24.)/224.-1.,1.-(pos.y+20.)/200.,-pos.z/500.,1.);}`],
 [gl.FRAGMENT_SHADER,`#version 300 es
 precision highp float;
 in vec2 tex;
 out vec4 paint;
 uniform sampler2D page;
 uniform float opacity;
 void main(){vec4 rgba=texture(page,tex); if(rgba.a<0.001)discard;paint=rgba*opacity;}`]]){
   const shader=gl.createShader(kind);gl.shaderSource(shader,src);gl.compileShader(shader);
   if(!gl.getShaderParameter(shader,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(shader));
   gl.attachShader(program,shader);
 }
 gl.linkProgram(program);if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error('Shader failed');
 gl.useProgram(program);gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,true);
 gl.enable(gl.BLEND);gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);
 for(const name of inputs){
   const m=images[inputs.indexOf(name)],a=gl.createTexture();textures.set(name,a);gl.bindTexture(gl.TEXTURE_2D,a);
   gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,m);
   gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
   gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
   gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);
   gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE);
   gl.generateMipmap(gl.TEXTURE_2D);
 }

 const stores=new Map(),op=gl.getUniformLocation(program,'opacity'),W=c.width/2,H=c.height;
 const buffer=(target,array,type)=>{
   const b=gl.createBuffer();gl.bindBuffer(target,b);gl.bufferData(target,array,type);return b;
 };
 function draw(m){
   let v=stores.get(m.name);
   if(!v){
     const a=gl.createVertexArray();gl.bindVertexArray(a);
     const positions=buffer(gl.ARRAY_BUFFER,new Float32Array(m.pos.length),gl.DYNAMIC_DRAW);
     gl.enableVertexAttribArray(0);gl.vertexAttribPointer(0,3,gl.FLOAT,false,0,0);
     buffer(gl.ARRAY_BUFFER,new Float32Array(m.uv),gl.STATIC_DRAW);
     gl.enableVertexAttribArray(1);gl.vertexAttribPointer(1,2,gl.FLOAT,false,0,0);
     buffer(gl.ELEMENT_ARRAY_BUFFER,new Uint32Array(m.index),gl.STATIC_DRAW);
     v={a,positions,count:m.index.length};stores.set(m.name,v);
   }
   gl.bindVertexArray(v.a);gl.bindBuffer(gl.ARRAY_BUFFER,v.positions);
   gl.bufferSubData(gl.ARRAY_BUFFER,0,m.pos instanceof Float32Array?m.pos:new Float32Array(m.pos));
   gl.bindTexture(gl.TEXTURE_2D,textures.get(m.mat));gl.uniform1f(op,m.opacity);
   gl.drawElements(gl.TRIANGLES,v.count,gl.UNSIGNED_INT,0);
 }
 function paint(s,dest=target){
   const target=dest,g=dest.getContext('2d',{alpha:true});
   const {items,measure}=solve(pose(s),s,atlas);
   gl.clearColor(0,0,0,0);gl.disable(gl.STENCIL_TEST);gl.clear(gl.COLOR_BUFFER_BIT);
   gl.viewport(0,0,W,H);
   let inFront=false;
   for(const p of items){
     if(p.opacity<.001)continue;
     if(!inFront&&p.name!=='Bob'){inFront=true;gl.viewport(W,0,W,H)}
     if(p.pass==='white'||p.name==='MouthInside'){
       gl.enable(gl.STENCIL_TEST);gl.stencilMask(255);gl.clearStencil(0);gl.clear(gl.STENCIL_BUFFER_BIT);
       gl.stencilFunc(gl.ALWAYS,1,255);gl.stencilOp(gl.KEEP,gl.KEEP,gl.REPLACE);
     }else if(p.pass==='iris'||p.name==='MouthTongue'||p.name==='MouthTooth'){
       gl.stencilMask(0);gl.stencilFunc(gl.EQUAL,1,255);gl.stencilOp(gl.KEEP,gl.KEEP,gl.KEEP);
     }else gl.disable(gl.STENCIL_TEST);
     draw(p);
   }
   const height=s.mode==='full'?1040:668;
   if(target.width!==520*scale||target.height!==height*scale){target.width=520*scale;target.height=height*scale}
   g.setTransform(scale,0,0,scale,60*scale,0);g.clearRect(-60,0,520,height);g.imageSmoothingQuality='high';
   function layer(a){
     g.save();g.translate(214+s.bodyX*8,314-1.5*s.bodyX-2.5*s.breath+1.6*s.bodyY);
     g.rotate(s.roll*Math.PI/180);g.translate(-214,-314);
     g.drawImage(c,a,0,W,H,-24,-20,boxW,boxH);g.restore();
   }
   layer(0);
   const body=paintBody(g,s,lower);
   layer(W);
   return {body,measure};
 }
 return {paint,healthy:()=>!gl.isContextLost(),check:()=>gl.getError(),dispose(){gl.getExtension('WEBGL_lose_context')?.loseContext()}};
}
