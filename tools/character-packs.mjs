#!/usr/bin/env node
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {readPackCatalog,createPack,editPack} from '../lib/character-packs.mjs';
const root=path.dirname(path.dirname(fileURLToPath(import.meta.url)));
const [command='list',id,label,image]=process.argv.slice(2);
try {
 if(command==='create'||command==='init'){
   const data=command==='create'?JSON.parse(fs.readFileSync(0,'utf8').replace(/^\uFEFF/,'')):{id,name:label,png:image};
   const created=data.kind==='edit'?editPack(root,data.id,data.revision,data.patch,data.protect).id:createPack(root,data.id,data.name,data.png,data.protect);
   if(command==='init')console.log('已创建 characters/'+created+'。请在「换装与显示 → 角色包」重新扫描。');
 }
 if(['catalog','create','list','check'].includes(command)){
   const catalog=readPackCatalog(root);
   if(command==='catalog'||command==='create')process.stdout.write(JSON.stringify(catalog));
   else{
    for(const item of catalog.items)console.log(item.id+'  '+item.name+'  '+item.skins.length+' 套立绘  '+item.book.count+' 句  '+Object.keys(item.models).length+' 个模型');
    for(const issue of catalog.issues)console.error(issue);
    if(command==='check'&&(catalog.issues.length||!catalog.items.length))process.exitCode=1;
   }
 }else if(command!=='init')throw new Error('用法：list、check 或 init <id> <名称> [本机 PNG 文件]');
}catch(e){
 console.error(e.code?'本机文件访问失败（'+e.code+'）':String(e.message||'角色包处理失败').slice(0,250));process.exitCode=1;
}
