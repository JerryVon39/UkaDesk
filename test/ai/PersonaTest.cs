// Standalone offline test for the local AI personality library.
// Compile with pet/AiPersonaStore.cs and System.Web.Extensions.dll.
using System;
using System.IO;
using System.Web.Script.Serialization;
using System.Linq;
using System.Text;
using UkagakaBangumi;

internal static class PersonaTest
{
    static int checks;
    static void Pass(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
        checks++;Console.WriteLine("PASS "+message);
    }
    static void Reject(Action operation,string message)
    {
        try{operation();}catch(InvalidDataException){Pass(true,message);return;}
        throw new InvalidOperationException("Unexpected acceptance: "+message);
    }
    static int Main()
    {
        try
        {
            string root=Path.Combine(Path.GetTempPath(),"ukadesk-personas-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store=AiPersonaStore.Load(root);
            string file=Path.Combine(root,"data","ai","personas.json");
            Pass(!store.ReadOnly && !File.Exists(file) && store.Selected("tiara")=="role-tiara","read-only first boot follows active role");
            string cardId=AiPersonaStore.NewId();
            var card=AiPersonaCard.NewCard("本地昵称不要上传");
            card.Text[2]="搭档";
            card.Text[8]="来吧！\r\n今晚的彩蛋留给你。";
            card.Scores[3]=92;
            store.Custom.Add(cardId,card);
            store.Select("tiara",cardId,false);
            store.Save();
            var reopened=AiPersonaStore.Load(root);
            Pass(!reopened.ReadOnly && reopened.Selected("tiara")==cardId && reopened.Selected("other")=="role-other","saved per-role default");
            Pass(reopened.Custom[cardId].Serialize()==card.Serialize(),"Unicode, line breaks and traits round trip");
            string key=AiPersonaStore.Identity("tiara",cardId,card);
            Pass(AiPersonaStore.Identity("tiara",cardId,reopened.Custom[cardId])==key &&
                AiPersonaStore.Identity("other",cardId,card)!=key,"stable role-specific context");
            var draft=card.Copy();
            draft.Text[9]="只在必要时使用比喻。";draft.Scores[4]=30;
            Pass(AiPersonaStore.Identity("tiara",cardId,draft)!=key && card.Text[9]=="","editing a copy isolates context and draft");
            Pass(card.Prompt().Contains("搭档") && !card.Prompt().Contains(card.Name) && !card.Prompt().Contains(cardId),
                "prompt limited to declared role fields");
            var enhanced=draft.Copy();
            enhanced.LengthMode=0;enhanced.Scores[2]=0;enhanced.Scores[5]=95;enhanced.Text[10]="开心时偶尔会哼一小段旋律。";
            string style=enhanced.Prompt();
            Pass(style.Contains("一句短话") && style.Contains("不调侃") && style.Contains("直率表达") && style.Contains(enhanced.Text[10]),
                "length, teasing, emotion and speaking habit in prompt");
            Pass(!style.Contains("相处语气") && !style.Contains("亲密") && !style.Contains("好感"),"adaptive voice off by default");
            Pass(Enumerable.Range(0,4).Select(i=>enhanced.Prompt(i)).Distinct().Count()==4 && !enhanced.Prompt(3).Contains("affinity") &&
                !enhanced.Prompt(3).Contains("好感") && !enhanced.Prompt(3).Contains("阶段"),"four local tones without score or diary");
            Pass(enhanced.Prompt(3)==enhanced.Prompt(93) && !enhanced.Prompt(93).Contains("93"),"unexpected high stage cannot disclose numbers");
            Pass(enhanced.Copy().Serialize()==enhanced.Serialize() && AiPersonaStore.Identity("tiara",cardId,enhanced)!=key,
                "enhancements persist and isolate context");
            enhanced.LengthMode=2;enhanced.Scores[2]=89;enhanced.Scores[5]=8;
            Pass(enhanced.Prompt().Contains("三到五句") && enhanced.Prompt().Contains("犀利") && enhanced.Prompt().Contains("克制"),
                "expanded, acerbic and restrained replies");
            reopened.UseAffinity=true;
            reopened.Select("other","studio",true);reopened.Save();
            var locked=AiPersonaStore.Load(root);
            Pass(locked.Selected("tiara")=="studio" && locked.Selected("other")=="studio","pin persists across roles");
            Pass(locked.UseAffinity && locked.Clone().UseAffinity,"setting persists locally");
            locked.Select("other","role-other",false);
            Pass(locked.Selected("tiara")==cardId && locked.Selected("other")=="role-other","unpin restores other bindings");
            locked.Select("tiara",cardId,true);
            var removed=locked.Clone();
            removed.Delete(cardId);removed.Save();
            Pass(removed.Selected("tiara")=="role-tiara" && removed.Fixed=="" && removed.Bindings.Count==0 && locked.Custom.ContainsKey(cardId),
                "deleting a card releases references without mutating a previous snapshot");
            Reject(()=>removed.Delete("studio"),"built-in cannot be deleted");
            Reject(()=>locked.Save(),"concurrent edits are preserved");
            Reject(()=>removed.Select("tiara","not-a-card",true),"reject unknown selection");
            string portable=Path.Combine(root,"人格卡 (示例).json");
            AiPersonaStore.Export(portable,card);
            var exported=File.ReadAllText(portable);
            Pass(exported==card.Serialize() && !exported.Contains("bindings") && !exported.Contains(cardId) &&
                !exported.Contains("fixed"),"export excludes local records");
            Pass(AiPersonaStore.Import(portable).Serialize()==card.Serialize(),"portable card imports");
            string extended=Path.Combine(root,"v2.json");
            AiPersonaStore.Export(extended,enhanced);
            Pass(!File.ReadAllText(extended).Contains("useAffinity") && AiPersonaStore.Import(extended).Serialize()==enhanced.Serialize(),
                "exported v2 cards include style but no local opt-in");
            var legacy=card.Fields();legacy["schema"]="ukadesk.persona/1";
            legacy.Remove("length");legacy.Remove("emotion");legacy.Remove("habits");
            var js=new JavaScriptSerializer();
            string oldPath=Path.Combine(root,"v1.json"),legacyJson=js.Serialize(legacy);
            File.WriteAllText(oldPath,legacyJson);
            Pass(AiPersonaStore.Import(oldPath).Serialize()==card.Serialize(),"v1 card upgrades with neutral defaults");
            File.WriteAllText(oldPath,legacyJson.Replace("\"name\":","\"name\":\"shadow\",\"name\":"));
            Reject(()=>AiPersonaStore.Import(oldPath),"reject duplicate keys in v1");
            string oldRoot=Path.Combine(root,"old");
            string oldFolder=Path.Combine(oldRoot,"data","ai");
            Directory.CreateDirectory(oldFolder);
            string oldFile=Path.Combine(oldFolder,"personas.json");
            string snapshot=js.Serialize(new {version=1, @fixed=cardId, cards=new System.Collections.Generic.Dictionary<string,object>{{cardId,legacy}},
                bindings=new {tiara=cardId}});
            File.WriteAllText(oldFile,snapshot);
            var prior=AiPersonaStore.Load(oldRoot);
            Pass(!prior.ReadOnly && !prior.UseAffinity && prior.Selected("other")==cardId && prior.Custom[cardId].Serialize()==card.Serialize()
                && File.ReadAllText(oldFile)==snapshot,"v1 profile opens without writes or enabling affinity");
            prior.Save();var migrated=AiPersonaStore.Load(oldRoot);
            Pass(migrated.Fixed==cardId && migrated.Bindings["tiara"]==cardId && migrated.Custom[cardId].Serialize()==card.Serialize()
                && !migrated.UseAffinity,"v1 bindings and pin survive first save");
            Reject(()=>AiPersonaStore.Export(portable,draft),"existing export destination is protected");
            Reject(()=>AiPersonaStore.Export(Path.Combine(root,"text.txt"),draft),"only JSON files allowed");
            foreach(string text in new[]{"sk-"+new string('a',34),"api_key=secret","<script>doSomething()</script>","https://example.org","javascript:alert()",new string('字',800),"\u202Eabc"})
            {
                var unsafeCard=card.Copy();unsafeCard.Text[9]=text;
                Reject(()=>unsafeCard.Prompt(),"blocked unsupported input");
            }
            string bad=Path.Combine(root,"invalid.json");
            foreach(string text in new[]{exported.Replace("\"length\":1","\"length\":3"),
                exported.Replace("\"length\":1","\"length\":false"),
                exported.Replace("\"emotion\":45","\"emotion\":-1"),
                exported.Replace("\"habits\":\"\"","\"habits\":\"<script>\""),
                exported.Replace("\"schema\":","\"useAffinity\":true,\"schema\":"),
                exported.Replace("ukadesk.persona/2","ukadesk.persona/1"),
                "{}",exported.Replace("\"name\":","\"name\":\"shadow\",\"name\":"),exported.Replace("\"schema\"","\"api_key\""),
                exported.Replace("\"humor\":55","\"humor\":101"),exported.Replace("\"warmth\":65","\"warmth\":true"),
                exported.Replace("\"name\":","\"secrets\":{},\"name\":"),exported.Replace("\"self\":","\"history\":[],\"self\":"),
                exported.Replace("\"name\":","\"permissions\":[\"screen\"],\"name\":"),new string('a',34000)})
            {
                File.WriteAllText(bad,text);
                Reject(()=>AiPersonaStore.Import(bad),"invalid sharing payload rejected");
            }
            string damaged="{ invalid";
            File.WriteAllText(file,damaged,new UTF8Encoding(false));
            var broken=AiPersonaStore.Load(root);
            Pass(broken.ReadOnly && broken.Selected("tiara")=="role-tiara","damaged store falls back safely");
            Reject(()=>broken.Save(),"cannot overwrite a damaged store");
            Pass(File.ReadAllText(file)==damaged && !Directory.GetFiles(Path.GetDirectoryName(file),"*.tmp").Any(),"no overwritten archive or leftover transaction");
            Console.WriteLine("PASS "+checks+" personality checks");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
