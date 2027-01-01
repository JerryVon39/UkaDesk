'use strict'
// Private worker for the setup UI and the portable manager. Never read
// config.toml, manipulate trust, or invoke any command found in a profile.
const fs = require('node:fs')
const path = require('node:path')
const {createHash,randomUUID} = require('node:crypto')
const {isDeepStrictEqual} = require('node:util')
const [action,requested,restoreId] = process.argv.slice(2)
const events = ['UserPromptSubmit','Stop','Interrupt','PermissionRequest','PreToolUse','PostToolUse']
const matcher = '^request_user_input$'
const digest = bytes => bytes===null ? null : createHash('sha256').update(bytes).digest('hex')
const fail = message => { throw Object.assign(new Error(message),{safe:true}) }
const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value)

function stat(file) {
  const object=fs.lstatSync(file,{throwIfNoEntry:false})
  if(object?.isSymbolicLink()) fail('目标包含符号链接或目录联接，已停止。')
  return object
}
function checkParents(dir) {
  for(let item=dir;item!==path.dirname(item);item=path.dirname(item)){
    const entry=stat(item)
    if(entry&&!entry.isDirectory())fail('配置路径中存在普通文件，无法访问目录。')
  }
}
function read(file) {
  const object=stat(file)
  if(!object)return null
  if(!object.isFile() || object.nlink!==1 || object.size>8*1024*1024)
    fail('配置文件必须是没有硬链接的普通文件，最大 8 MiB。')
  return fs.readFileSync(file)
}
function ensure(dir) {
  if(!stat(dir))fs.mkdirSync(dir,{mode:0o700})
  if(!stat(dir)?.isDirectory())fail('备份位置不可用。')
}
function write(file,bytes) {
  if(bytes===null){if(stat(file))fs.unlinkSync(file);return}
  const tmp=path.join(path.dirname(file),'.ukadesk-'+randomUUID()+'.tmp')
  try {
    fs.writeFileSync(tmp,bytes,{flag:'wx',mode:0o600,flush:true})
    fs.renameSync(tmp,file)
  } finally {if(fs.existsSync(tmp))fs.unlinkSync(tmp)}
}

// JSON.parse discards duplicate keys. Reject ambiguous configuration before it
// can be normalized. Only scan complete tokens after validating the grammar.
function decode(bytes) {
  if(bytes===null)return {}
  const raw=bytes.toString('utf8')
  if(!Buffer.from(raw).equals(bytes))fail('hooks.json 必须是有效的 UTF-8。')
  const text=raw.replace(/^\uFEFF/,'')
  const value=JSON.parse(text)
  if(!isObject(value))fail('hooks.json 必须是 JSON 对象。')
  const keys=[]
  for (const match of text.matchAll(/"(?:[^"\\]|\\.)*"|[{}]|-?\d+(?:\.\d+)?(?:[Ee][+-]?\d+)?/g)) {
    const token=match[0]
    if(token==='{')keys.push(new Set())
    else if(token==='}')keys.pop()
    else if(token[0]==='"'){
      if(!/^\s*:/.test(text.slice(match.index+token.length)))continue
      const name=JSON.parse(token)
      if(keys.at(-1).has(name))fail('hooks.json 含重复键。请先手动核对。')
      keys.at(-1).add(name)
    } else if(!Number.isFinite(+token) || Math.abs(+token)>Number.MAX_SAFE_INTEGER)
      fail('hooks.json 含无法安全保留的数字。')
  }
  return value
}

function manage() {
  if(!['Status','Preview','Install','Uninstall','Rollback'].includes(action) ||
      !/^[a-z]:[\\/]/i.test(requested || '') || /[\r\n\0]/.test(requested))
    fail('需要指定有效操作及 Codex 本机绝对目录。')
  const profile=path.resolve(requested)
  if(profile===path.parse(profile).root)fail('请选择 Codex 配置目录。')
  checkParents(profile)
  if(!stat(profile)&&['Preview','Install'].includes(action)&&!stat(path.dirname(profile))?.isDirectory())
    fail('请先启动一次 Codex，或检查配置目录的上级目录。')
  const agent=path.join(profile,'ukadesk')
  const archive=path.join(agent,'adapter-backups')
  const code=read(path.join(__dirname,'relay.mjs'))
  if (!code)fail('找不到 relay.mjs。')
  const version=digest(code)
  const files={ config:path.join(profile,'hooks.json'), relay:path.join(agent,'codex-'+version+'.mjs') }
  checkParents(archive)
  const snapshot=()=>({config:read(files.config),relay:read(files.relay)})
  const hashes=data=>({config:digest(data.config),relay:digest(data.relay)})
  const before=snapshot()
  const ps=path.join(process.env.SystemRoot,'System32','WindowsPowerShell','v1.0','powershell.exe')
  if(!/^[a-z]:\\[\p{L}\p{N}_.\\-]+$/iu.test(ps) ||
      [process.execPath,files.relay].some(file=>!/^[a-z]:\\[\p{L}\p{M}\p{N} _.()\\-]+$/iu.test(file)))
    fail('解压目录和 Codex 目录支持中文、空格与括号。请避开命令解释器的特殊字符。')
  // A quoted executable alone is not an invocable command in Windows PowerShell.
  // A fixed launcher plus two literal paths works through either cmd or PowerShell.
  const prefix=ps+' -NoLogo -NoProfile -NonInteractive -Command "& '
  const installCommand=prefix+"'"+process.execPath+"' '"+files.relay+"'"+'"'
  const checked=new Map()
  // Treat exact legacy direct commands and wrapped commands as equally
  // usable. A new executable path would invalidate the user's review.
  function ours(entry) {
    if(typeof entry?.command!=='string')return null
    const lower=entry.command.toLowerCase()
    const marker=(agent+'\\codex-').toLowerCase()
    if(!lower.replaceAll('/','\\').includes(marker))return null
    if(checked.has(entry.command))return checked.get(entry.command)
    const direct=/^([a-z]:\\[\p{L}\p{M}\p{N}_.\\-]+\\node\.exe) "([^"]+)"$/iu.exec(entry.command)
    const wrapped=lower.startsWith(prefix.toLowerCase()) &&
      /^'([a-z]:\\[\p{L}\p{M}\p{N} _.()\\-]+\\node\.exe)' '([^']+)'"$/iu.exec(entry.command.slice(prefix.length))
    const match=direct||wrapped
    const node=match?.[1],relay=match?.[2]
    if(entry.type!=='command'||!relay||/[\r\n\0]/.test(entry.command)||
       path.dirname(relay).toLowerCase()!==agent.toLowerCase() ||
       !/^codex-[a-f0-9]{64}\.mjs$/i.test(path.basename(relay)) ||
       path.resolve(node)!==node||path.resolve(relay)!==relay)
      fail('发现手动修改的 UkaDesk 处理器，请先检查 hooks.json。')
    const hash=path.basename(relay).slice(6,-4).toLowerCase()
    const bytes=read(relay)
    if(bytes!==null&&digest(bytes)!==hash)
      fail('已安装的转发脚本与文件名摘要不符，请先检查脚本。')
    const result={missingRuntime:!stat(node)?.isFile()||!!wrapped&&!stat(ps)?.isFile(),
      missingRelay:bytes===null,hash}
    checked.set(entry.command,result)
    return result
  }
  function inspect(bytes,mode) {
    const data=decode(bytes)
    if(!Object.hasOwn(data,'hooks'))data.hooks={}
    if(!isObject(data.hooks))fail('hooks.json 的 hooks 不是对象。')
    let registered=0,matching=0,otherStop=false,changed=false,reused=false
    let missingRuntime=false,missingRelay=false,needsRelay=false
    const commands=new Set()
    for(const name of events) {
      if(!Object.hasOwn(data.hooks,name)&&mode!=='Install')continue
      const groups=Object.hasOwn(data.hooks,name)?data.hooks[name]:[]
      if(!Array.isArray(groups))fail('钩子分组格式不受支持。')
      const tool=name==='PreToolUse'||name==='PostToolUse'
      const make=cmd=>({...tool?{matcher}:{},hooks:[{type:'command',command:cmd,timeout:2}]})
      let found=false
      const keep=[]
      for(const group of groups) {
        if(!isObject(group)||!Array.isArray(group.hooks))fail('钩子组缺少 hooks 数组。')
        const mine=group.hooks.filter(ours)
        if(!mine.length) {
          if(name==='Stop')otherStop=true
          keep.push(group)
          continue
        }
        if(found||!isDeepStrictEqual(group,make(mine[0].command)))fail('UkaDesk 钩子被编辑、重复或与其他命令合并，请先核对。')
        found=true
        registered++
        const cmd=mine[0].command
        const item=ours(mine[0])
        const replace=item.missingRuntime || (item.missingRelay && item.hash!==version)
        missingRuntime ||= item.missingRuntime
        missingRelay ||= item.missingRelay
        if(!item.missingRuntime&&!item.missingRelay)matching++
        if(!replace && cmd!==installCommand)reused=true
        if(replace||item.hash===version)needsRelay=true
        commands.add(replace?installCommand:cmd)
        if(mode==='Uninstall') {changed=true;continue}
        if(mode==='Install' && replace) {changed=true;keep.push(make(installCommand))}
        else keep.push(group)
      }
      if(mode==='Install'&&!found){keep.push(make(installCommand));changed=true;needsRelay=true}
      if(found&&!keep.length)delete data.hooks[name]
      else data.hooks[name]=keep
    }
    const config=changed?Buffer.from(JSON.stringify(data,null,2)+'\n'):bytes
    if(config && config.length>8*1024*1024)fail('写入后的配置超过 8 MiB，已停止。')
    if(changed&&!isDeepStrictEqual(data,decode(config)))fail('无法无损保留原钩子配置。')
    const command=registered===events.length && commands.size===1 ? [...commands][0] : installCommand
    return {registered,matching,otherStop,config,command,reused,missingRuntime,missingRelay,needsRelay}
  }
  const keyPattern=/^\d{13}-[a-f0-9-]{36}$/
  const latest=()=>stat(archive) && fs.readdirSync(archive).filter(key=>keyPattern.test(key)).sort().at(-1)
  function prior(id) {
    if(!keyPattern.test(id))fail('备份编号无效。')
    const dir=path.join(archive,id)
    if(!stat(dir)?.isDirectory())fail('备份不存在。')
    const record=decode(read(path.join(dir,'record.json')))
    const saved={config:read(path.join(dir,'config.bak')),relay:read(path.join(dir,'relay.bak'))}
    if(record.version!==version||!isDeepStrictEqual(hashes(saved),record.before)||
       (saved.relay!==null&&digest(saved.relay)!==version))
      fail('备份不完整或适配器版本不同。')
    return {record,saved}
  }
  // A backup is a local file, not authority to change unrelated hooks.
  // Confirm it differs only in our six groups, even if copied or edited.
  function unrelated(bytes) {
    const data=decode(inspect(bytes,'Uninstall').config)
    if(isObject(data.hooks)) {
      for(const name of events) {
        if(Array.isArray(data.hooks[name])&&!data.hooks[name].length)delete data.hooks[name]
      }
      if(!Object.keys(data.hooks).length)delete data.hooks
    }
    return data
  }
  function reversible(record,saved,active) {
    return isDeepStrictEqual(record.after,hashes(active)) &&
      isDeepStrictEqual(unrelated(saved.config),unrelated(active.config))
  }
  function target() {
    if(action==='Rollback') {
      const {record,saved}=prior(restoreId)
      if(!reversible(record,saved,before))fail('当前配置与备份不匹配。已保留其他钩子和后续编辑。')
      return saved
    }
    const mode=action==='Preview'?'Install':action
    if(mode!=='Install'&&mode!=='Uninstall')fail('操作类型无效。')
    if(before.relay!==null && digest(before.relay)!==version)fail('已安装的脚本与内容摘要不符，未改动。')
    const patch=inspect(before.config,mode)
    if(mode==='Install'){
      if(patch.needsRelay&&!stat(ps)?.isFile())fail('未找到系统 Windows PowerShell。')
      return {config:patch.config,relay:patch.needsRelay?code:before.relay}
    }
    if(!patch.registered)return before
    const id=latest()
    if(id) {
      const {record,saved}=prior(id)
      if(reversible(record,saved,before)&&!inspect(saved.config,'Status').registered)return saved
    }
    // Without an exact snapshot match the relay may still be referenced by
    // another tool. Leave its versioned, inactive file in place.
    return {config:patch.config,relay:before.relay}
  }
  function commit(after) {
    if(isDeepStrictEqual(hashes(before),hashes(after)))return null
    ensure(profile);ensure(agent);ensure(archive)
    const key=Date.now()+'-'+randomUUID()
    const dir=path.join(archive,key)
    fs.mkdirSync(dir,{mode:0o700})
    for(const field of Object.keys(files))if(before[field]!==null)write(path.join(dir,field+'.bak'),before[field])
    write(path.join(dir,'record.json'),Buffer.from(JSON.stringify({version,before:hashes(before),after:hashes(after),action})))
    prior(key)
    const done=[]
    try {
      for(const field of after.relay===null?['config','relay']:['relay','config']) {
        if(digest(before[field])===digest(after[field]))continue
        if(digest(read(files[field]))!==digest(before[field]))fail('配置已被其他程序改动，请检查后再次尝试。')
        write(files[field],after[field])
        done.push(field)
      }
      if(!isDeepStrictEqual(hashes(snapshot()),hashes(after)))fail('写入核对失败。')
      return key
    } catch(error) {
      for(const part of done.reverse())if(digest(read(files[part]))===digest(after[part]))write(files[part],before[part])
      throw error
    }
  }
  const after=action==='Status'?before:target()
  const backupId=['Status','Preview'].includes(action)?null:commit(after)
  const now=snapshot()
  checked.clear()
  const {registered,matching,otherStop,command,reused,missingRuntime,missingRelay}=inspect(now.config,'Status')
  const latestId=latest()||null
  let canRollback=false
  if(latestId){
    try {const {record,saved}=prior(latestId);canRollback=reversible(record,saved,now)} catch {}
  }
  return {registered,matching,otherStop,command,latest:latestId,changed:!!backupId,backupId,
          profileExists:!!stat(profile),reused,missingRuntime,missingRelay,canRollback,
          willChange:action==='Preview'&&!isDeepStrictEqual(hashes(now),hashes(after))}
}
try {console.log(JSON.stringify(manage()))}
catch(error){
  console.error('UkaDesk: '+(error.safe?error.message:'请检查 hooks.json 的标准 JSON 格式、目录和文件权限。'))
  process.exitCode=1
}
