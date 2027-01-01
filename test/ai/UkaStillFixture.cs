using System;
using System.Drawing;
using System.Windows.Forms;

// This local-only target contains no user data. Only its own client area
// is authorized in the isolated screenshot test. It closes automatically.
static class UkaStillFixture
{
    [STAThread] static void Main(){
        if(String.IsNullOrEmpty(Environment.GetEnvironmentVariable("QA_OUT")))return;
        Application.EnableVisualStyles();
        using(var frame=new Form{Text="UkaDesk · 离线截图测试",StartPosition=FormStartPosition.CenterScreen,
            ClientSize=new Size(390,202),BackColor=Color.FromArgb(38,34,44),MaximizeBox=false}){
            var label=new Label{Text="离线测试  ·  模拟任务\n\n✓  编译完成         ✓  检查通过",
                ForeColor=Color.FromArgb(255,174,207),Location=new Point(22,27),
                Font=new Font("Microsoft YaHei UI",14),AutoSize=true};
            var confirm=new Button{Text="保持测试窗口在前台",Width=218,Height=38,Left=22,Top=134,UseVisualStyleBackColor=true};
            frame.Controls.Add(label);frame.Controls.Add(confirm);
            var timer=new Timer{Interval=38000};
            timer.Tick+=delegate{frame.Close();};
            frame.Shown+=delegate{frame.Activate();timer.Start();};
            Application.Run(frame);timer.Dispose();
        }
    }
}
