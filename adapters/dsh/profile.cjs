'use strict'
// Run inside the installed desktop host's bundled Node. Never open a chat,
// session database, credentials or package manager. No code from the profile runs.
const fs = require('node:fs')
const path = require('node:path')
const { pathToFileURL, fileURLToPath } = require('node:url')
const { createHash, randomUUID } = require('node:crypto')
const { isDeepStrictEqual: equal } = require('node:util')
const [action, profile='', restoreId] = process.argv.slice(2)
const id = 'ukadesk-agent-events'
const patch = path.join(profile,'cordis.patch.yml')
const home = path.join(profile,id)
const modulePath = path.join(home,'index.mjs')
const archive = path.join(home,'backups')
const descriptor = { insert:[{ id, name:modulePath.replaceAll('\\','/') }] }
const marker = '// DeepSeek Harness Desktop host plugin. No client component or approval handler.'
const backupIdPattern = /^\d{13}-[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/
const hash = bytes => bytes == null ? null : createHash('sha256').update(bytes).digest('hex')
const text = bytes => bytes == null ? '' : bytes.toString('utf8')
const fail = message => { const error=new Error(message);error.safe=true;throw error }
let parseEntryYaml, loadOptionalPatches, yaml
function stat(file) {
  const s=fs.lstatSync(file,{throwIfNoEntry:false})
  if(s?.isSymbolicLink())fail('dsh 配置或插件路径含有链接，已停止操作。')
  return s
}
function read(file) {
  const s=stat(file)
  if(!s)return null
  if(!s.isFile() || s.nlink!==1 || s.size>8*1024*1024)fail('dsh 配置文件类型、大小或链接状态异常，已停止操作。')
  return fs.readFileSync(file)
}
function ensureDir(dir) {
  if(!stat(dir))fs.mkdirSync(dir,{mode:0o700})
  if(!stat(dir).isDirectory())fail('dsh 插件目录异常，已停止操作。')
}
function write(file,bytes) {
  if(bytes===null){ if(stat(file))fs.unlinkSync(file);return }
  const tmp=path.join(path.dirname(file),'.uka-'+randomUUID()+'.tmp')
  try {
    fs.writeFileSync(tmp,bytes,{mode:0o600,flag:'wx',flush:true})
    fs.renameSync(tmp,file)
  } finally { if(fs.existsSync(tmp))fs.unlinkSync(tmp) }
}
function matchesPlugin(item) {
  if(item?.id===id)return true
  const name=item?.name
  if(typeof name!=='string')return false
  if(name===id)return true
  try {
    const target=name.startsWith('file:')?fileURLToPath(name):path.resolve(profile,name)
    return path.normalize(target).toLowerCase()===modulePath.toLowerCase()
  } catch {return false}
}
function decode(bytes) {
  const source=text(bytes)
  if(bytes!==null && !Buffer.from(source).equals(bytes))fail('dsh 的配置文件应使用 UTF-8 编码。')
  const values=bytes===null?[]:parseEntryYaml(source)
  if(!Array.isArray(values))fail('dsh 配置应为 YAML 列表，已保留原文件。')
  const index=values.findIndex(v=>equal(v,descriptor))
  let disabled=false
  for(const [n,row] of values.entries()) {
    if(n===index)continue
    const items=[row,...(Array.isArray(row?.insert)?row.insert:[row?.insert])]
    for(const item of items) {
      if(!matchesPlugin(item))continue
      if(item.disabled===true || row.disabled===true || row.remove===true) {
        disabled=true
        continue
      }
      fail('已有同名插件或自定义配置，已保留原文件。请检查 dsh 的插件列表。')
    }
  }
  return {source,values,index,disabled}
}
function edit(original,add) {
  const {source,values,index}=decode(original)
  if(add===(index!==-1))return original
  const next=values.slice()
  if(add)next.push(descriptor);else next.splice(index,1)
  const nl=source.includes('\r\n')?'\r\n':'\n'
  const row=JSON.stringify(descriptor)
  const doc=yaml.parseDocument(source)
  let result
  if(add && original===null)result='- '+row+nl
  else if(add && doc.contents?.flow) {
    const stop=doc.contents.range[1]-1
    const left=source.slice(0,stop)
    result=left+(values.length && !left.trimEnd().endsWith(',')?', ':'')+row+source.slice(stop)
  } else if(add) {
    const pos=doc.contents.range[2]
    const indentation=' '.repeat(doc.contents.range[0]-source.lastIndexOf('\n',doc.contents.range[0]-1)-1-(source.startsWith('\uFEFF')&&doc.contents.range[0]===1?1:0))
    result=source.slice(0,pos)+(source[pos-1]==='\n'?'':nl)+indentation+'- '+row+nl+source.slice(pos)
  } else {
    // Keep comments and later additions byte-for-byte. Match the actual
    // AST item, never a lookalike JSON string inside a comment.
    const [start,end]=doc.contents.items[index].range
    if(doc.contents.flow) {
      let left=source.slice(0,start), right=source.slice(end)
      if(/,[\t ]*$/.test(left))left=left.replace(/,[\t ]*$/,'')
      else right=right.replace(/^[\t ]*,/,'')
      result=left+right
    } else {
      const from=source.lastIndexOf('\n',start-1)+1
      const prefix=source.slice(from,start)
      if(!/^\uFEFF?[ \t]*-[ \t]+$/.test(prefix))fail('dsh 中这条登记的格式已改变，无法安全移除。')
      const lineStart=from+(prefix.startsWith('\uFEFF')?1:0)
      const tail=source.slice(end)
      const replaced=source[end-1]==='\n'?'':nl
      result=source.slice(0,lineStart)+(next.length?'':'[]'+replaced)+
        (source[end-1]==='\n'?tail:tail.replace(/^\r?\n/,''))
    }
  }
  const bytes=Buffer.from(result)
  if(!equal(decode(bytes).values,next))fail('无法保留其他 dsh 配置，本次没有写入。')
  return bytes
}
function snapshot() {return {config:read(patch),code:read(modulePath)}}
function hashes(s) {return {config:hash(s.config),code:hash(s.code)}}
function backup(before,after) {
  ensureDir(home);ensureDir(archive)
  const key=Date.now()+'-'+randomUUID()
  const dir=path.join(archive,key)
  fs.mkdirSync(dir,{mode:0o700})
  for(const kind of ['config','code'])if(before[kind]!==null)write(path.join(dir,kind+'.bak'),before[kind])
  write(path.join(dir,'record.json'),Buffer.from(JSON.stringify({before:hashes(before),after:hashes(after),action})))
  prior(key)
  return key
}
function prior(key) {
  if(!backupIdPattern.test(key))fail('dsh 备份编号不正确。')
  const dir=path.join(archive,key)
  if(!stat(dir)?.isDirectory())fail('未找到指定的 dsh 备份。')
  const record=JSON.parse(text(read(path.join(dir,'record.json'))))
  const restore={config:read(path.join(dir,'config.bak')),code:read(path.join(dir,'code.bak'))}
  if(!equal(hashes(restore),record.before))fail('dsh 备份未通过校验，已停止恢复。')
  return {record,restore}
}
function lastBackup() {
  if(!stat(archive))return null
  return fs.readdirSync(archive).filter(v=>backupIdPattern.test(v)).sort().at(-1)??null
}
function canRollback(key,now,disabled) {
  if(!key || disabled)return false
  try {return equal(prior(key).record.after,hashes(now))}
  catch {return false}
}
function plan(before,current,latest) {
  if(action==='Install' || action==='Preview')return {config:edit(before.config,true),code:current}
  if(action==='Rollback') {
    const key=restoreId||latest
    if(!key)fail('没有可恢复的 dsh 备份。')
    const {record,restore}=prior(key)
    if(!equal(hashes(before),record.after))fail('备份后 dsh 配置发生过变化。为保护后续修改，已停止恢复。')
    return restore
  }
  if(action==='Uninstall') {
    if(decode(before.config).index===-1)return before
    // Unchanged installation: restore the original bytes, including absence.
    // Edited profile: remove only the inserted row, preserving other changes.
    if(latest){
      const {record,restore}=prior(latest)
      if(record.after.config===hash(before.config) && decode(restore.config).index===-1)
        return {config:restore.config,code:restore.code}
    }
    return {config:edit(before.config,false),code:null}
  }
  fail('未知的 dsh 操作。')
}
function commit(before,after) {
  if(equal(hashes(before),hashes(after)))return null
  const key=backup(before,after)
  if(!equal(hashes(before),hashes(snapshot())))fail('dsh 配置已被其他程序修改，请刷新后重试。')
  const fields=after.code===null?['config','code']:['code','config']
  const files={config:patch,code:modulePath}
  const changed=[]
  try {
    for(const part of fields) {
      if(hash(before[part])===hash(after[part]))continue
      if(hash(read(files[part]))!==hash(before[part]))fail('dsh 配置已被其他程序修改，请刷新后重试。')
      write(files[part],after[part])
      changed.push(part)
    }
    const parsed=loadOptionalPatches('dsh',patch)??[]
    const enabled=parsed.some(row=>row.insert?.some?.(item=>item.id===id && item.name===pathToFileURL(modulePath).href))
    if(enabled!==(decode(after.config).index!==-1) || !equal(hashes(after),hashes(snapshot())))
      fail('dsh 插件登记校验失败。')
    return key
  } catch (error) {
    for(const part of changed.reverse()) {
      if(hash(read(files[part]))===hash(after[part]))write(files[part],before[part])
    }
    throw error
  }
}
function main() {
  if(!/^[a-z]:[\\/]/i.test(profile) || path.resolve(profile)!==profile || /[\r\n\0]/.test(profile) ||
      path.basename(profile)!=='desktop' || path.basename(path.dirname(profile))!=='profiles')
    fail('请选择本机 dsh 的 profiles/desktop 配置目录。')
  for(let p=profile;p!==path.dirname(p);p=path.dirname(p))stat(p)
  if(!stat(profile)?.isDirectory() || !stat(path.join(profile,'package.json'))?.isFile())
    fail('请先打开一次 DeepSeek Harness 桌面版以创建配置。')
  if(restoreId && action!=='Rollback')fail('此操作不接受备份编号。')
  const bundled=require('node:module').createRequire(path.join(path.dirname(process.execPath),'resources','app.asar','dsh','package.json'))
  ;({parseEntryYaml}=bundled('@deepseek-ai/cordis-plugin-include'))
  const host=bundled('@deepseek-ai/dsh-app-boot')
  if(host.getDshRuntimeVersion()!=='0.3.0-rc.3')fail('当前 dsh 桌面版本不兼容，未改动配置。')
  loadOptionalPatches=host.loadOptionalPatches
  yaml=bundled('yaml')
  stat(home);stat(archive)
  const before=snapshot()
  const current=read(path.join(__dirname,'ukadesk-events.mjs'))
  if(!current || !text(current).startsWith(marker))fail('未找到随包提供的 dsh 适配器。')
  const latest=lastBackup()
  const priorState=decode(before.config)
  if(before.code && (!text(before.code).startsWith(marker) ||
      (hash(before.code)!==hash(current) && (!latest || prior(latest).record.after.code!==hash(before.code)))))
    fail('同名 dsh 插件不属于本安装或已被手动修改，已保留原文件。')
  if(priorState.disabled && action!=='Status')fail('此插件已在 dsh 配置中停用。请先确认停用设置，未改动配置。')
  const after=action==='Status'?before:plan(before,current,latest)
  const wouldChange=!equal(hashes(after),hashes(before))
  const backupId=action==='Status'||action==='Preview'?null:commit(before,after)
  const now=snapshot()
  const {index,disabled}=decode(now.config)
  const last=lastBackup()
  console.log(JSON.stringify({action,changed:backupId!==null,backupId,selected:index!==-1 && !disabled,
    matchesSource:now.code!==null && hash(now.code)===hash(current),latest:last,disabled,wouldChange,
    canRollback:canRollback(last,now,disabled)}))
}
try {main()} catch(error) {
  console.error('UkaDesk: '+(error.safe?error.message:'无法处理 dsh 配置，请检查目录权限、客户端版本和 YAML 格式。'))
  process.exitCode=1
}
