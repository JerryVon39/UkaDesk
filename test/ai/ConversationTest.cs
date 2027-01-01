using System;
using System.Linq;
using UkagakaBangumi;
static class ConversationTest
{
    static int count;
    static void Check(bool pass,string desc){if(!pass)throw new Exception(desc);count++;Console.WriteLine("PASS "+desc);}
    static int Main()
    {
        try{
            string prompt=AiConversation.Prompt("人物片段");
            Check(prompt.Contains("回复长度") && !prompt.Contains("一到三句") && prompt.EndsWith("人物片段"),"card controls reply length");
            Check(prompt.Contains("不能查看屏幕") && prompt.Contains("别照搬") && prompt.Contains("打趣"),"chat remains bounded and examples are not history");
            var c=new AiConversation();
            var v=c.Request("first",false);
            Check(v.Count==1 && v[0].Role=="user" && c.Last==null,"pending messages stay out of history");
            for(int i=0;i<9;i++)c.Commit("question"+i,"answer"+i,false);
            Check(c.Last=="question8" && c.History.Count==12 && c.History.First().Text=="question3","last six complete pairs");
            var again=c.Request(c.Last,true);
            Check(again.Count==11 && again.Last().Text=="question8" && !again.Any(m=>m.Text=="answer8"),"regeneration excludes previous answer");
            c.Commit(c.Last,"new",true);
            Check(c.History.Count==12 && c.History.Last().Text=="new","regeneration replaces pair");
            c.Commit("long",new string('x',13000),false);
            Check(c.Request("more",false).Count==1,"context drops oversized pairs intact");
            Check(AiConversation.Bound("角色",again)>again.Sum(m=>m.Text.Length),"conservative prompt overhead");
            string style;
            Check(AiConversation.Decode("[smi",false,out style)=="","partial prefix hidden");
            Check(AiConversation.Decode("[smile] 早呀",true,out style)=="早呀" && style=="smile","fixed expression vocabulary");
            Check(AiConversation.Decode("[unrecognized] 文字",true,out style)=="[unrecognized] 文字" && style=="auto","unknown directive stays plain text");
            Check(AiConversation.Decode("{{name}}",true,out style)=="{{name}}","literal templates");
            Check(AiConversation.ContainsSecret("sk-" + new string('a',20)),"likely credential rejected");
            Check(!AiConversation.Decode("sk-"+new string('b',24),true,out style).Contains("sk-"),"sensitive output filtered");
            Check(!char.IsHighSurrogate(AiConversation.Preview(new string('a',155)+"🌙星空")[155]),"no split surrogate");
            Console.WriteLine("Total "+count);return 0;
        }catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);return 1;}
    }
}
