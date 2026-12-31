import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {clips} from '../player/clips.mjs';
import {sampleTrack,createMotion,speech} from '../player/motion.mjs';
import {bodyPose} from '../player/body.mjs';
import {makeCage} from '../player/skull.mjs';
import {motor} from '../player/motor.mjs';

test('栞的动作表匹配角色包，片段交接时两种构图都不会保留上一段表情',()=>{
  const book=JSON.parse(readFileSync(new URL('../characters/tiara/motions.json',import.meta.url),'utf8'));
  assert.deepEqual(Object.keys(clips).sort(),Object.keys(book.clips).sort());
  for(const entry of Object.values(book.emotions))assert(Object.hasOwn(clips,entry.clip));
  for(const [id,clip] of Object.entries(clips)){
    for(const points of Object.values(clip.tracks)){
      assert.equal(points.length%2,0);
      assert.equal(points[0],0);
      assert.equal(points.at(-2),clip.duration);
      for(let i=0;i<points.length;i+=2){
        if(i>0)assert(points[i]>points[i-2]);
        assert(Math.abs(sampleTrack(points,points[i])-points[i+1])<1e-8);
      }
    }
    for(const mode of ['half','full']){
      const m=createMotion();
      assert(m.play(id,0));
      for(let t=0;t<clip.duration*1000;t+=40){
        const state=m.sample(t,mode);
        assert.equal(state.mode,mode);
        for(const [key,v] of Object.entries(state))if(key!=='mode')assert(Number.isFinite(v),id+' '+key);
      }
      const end=m.sample(clip.duration*1000+180,mode);
      assert.equal(end.tear,0);
      assert.equal(end.pout,0);
      assert.equal(end.mouth,0);
    }
  }
  const m=createMotion();
  assert(!m.play('constructor',0));
  m.play('React:3',0);
  const old=m.sample(1200,'full');
  assert(old.tear>.4);
  m.play('Greet:1',1200);
  assert.equal(m.sample(1200,'half').tear,old.tear);
  const wink=m.sample(1760,'half');
  assert.equal(wink.tear,0);
  assert(wink.leftLid<.02&&wink.rightLid>.95);
  m.play('Greet:1',1760);
  assert(m.sample(2265,'half').leftLid<.02);
  m.rest();
  assert.equal(m.sample(2500,'full').leftLid,1);
});

test('口型跟随当前台词，忽略过期、越界和中断后的回调',()=>{
  const m=speech(),at=t=>m.sample(t,.37,0);
  m.command('talk:1:70',0);m.command('phon:1:90:30:310',0);
  assert(at(100).mouth>.6);
  m.command('talk:2:-15',110);
  m.command('phon:1:90:30:300',110);m.command('phon:2:110:20:200',112);
  m.command('phon:2:100:bad:150',113);
  assert.equal(at(145).mouth,0);
  m.command('phon:2:80:35:190',150);m.command('stop:1',151);
  assert(at(210).mouth>.55);
  m.command('stop:2',211);m.command('phon:2:60:25:100',220);
  for(let t=230;t<680;t+=16)at(t);
  assert.deepEqual(at(700),{mouth:0,form:.37,pout:0});
  m.reset();m.command('talk:2:0',720);m.command('phon:2:90:10:300',720);
  assert.equal(at(760).mouth,0);
});

test('跟随强度、停止回正和快速反向与帧率解耦',()=>{
  for(const fps of [30,60,90,120]){
    const m=createMotion();
    const samples=[];
    let t=0;
    function step(seconds){
      for(let i=0;i<Math.round(fps*seconds);i++)samples.push(m.sample(t+=1000/fps,'half'));
      return samples.at(-1);
    }
    m.follow(0);m.aim(960,100,t);
    assert(Math.abs(step(.5).gazeX)<.01);
    m.follow(1);m.aim(960,100,t);
    const light=step(.5);
    assert(light.gazeX>.43&&light.gazeX<.55);
    m.follow(2);m.aim(-960,120,t);
    const strong=step(.5);
    assert(strong.gazeX<-.9&&strong.headX<-.7&&strong.bodyX<-.7);
    assert(Math.abs(step(2).gazeX)<.01);
  }
});

test('九个方向的转动与眼口网格保持有效，半身食指留在书封上',()=>{
  const pose=makeCage();
  for(const x of [-1,-.5,0,.5,1])for(const y of [-1,0,1]){
    const state={...createMotion().sample(0,'half'),headX:x,headY:y,bodyX:x,bodyY:y};
    const parts=pose(state);
    for(const part of parts)assert(part.pos.every(Number.isFinite));
    const {book:[a,b,c,d],index:[u,v]}=bodyPose(state);
    const at=(i,j)=>i[0]+(j[0]-i[0])*(v-i[1])/(j[1]-i[1]);
    assert(v>a[1]&&v<c[1]&&u>at(a,d)&&u<at(b,c));
    for(const lane of ['L','R','M'])for(const m of motor(lane,(x+1)/2,(y+1)/2,x,y,.5)){
      assert(m.pos.every(Number.isFinite));
      assert(m.uv.every(n=>n>=0&&n<=1));
      if(lane!=='M'&&x===-1&&m.pass==='white')assert.equal(m.opacity,0);
    }
  }
});
