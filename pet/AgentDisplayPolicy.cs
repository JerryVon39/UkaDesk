using System;

namespace UkagakaBangumi
{
    // The shell may stay BUSY even with a small window in front. It is only a
    // hint. A lock, presentation or exclusive surface is a different signal.
    internal static class AgentDisplayPolicy
    {
        internal const long RetainMs = 10 * 60 * 1000;
        internal static string ShellPause(int shell)
        {
            switch(shell)
            {
                case 2: // QUNS_BUSY: inspect the foreground window below
                case 5: return null;
                case 1: return "锁屏或桌面不可用";
                case 3: return "独占全屏中";
                case 4: return "Windows 演示模式";
                case 6: return "Windows 安静时段";
                case 7: return "Windows 全屏应用";
                default: return "无法确认系统通知状态";
            }
        }

        internal static bool CoversScreen(int left,int top,int right,int bottom,
                                          int x,int y,int x2,int y2)
        {
            return x2>x && y2>y && left<=x+2 && top<=y+2 && right>=x2-2 && bottom>=y2-2;
        }

        internal static bool IsFullscreen(bool fillsMonitor,bool framedMaximized,bool clientFillsMonitor)
        {
            return fillsMonitor && (!framedMaximized || clientFillsMonitor);
        }

        internal static string ModePause(bool full,string mode,bool waiting,bool allowWait,bool allowEnd)
        {
            if(!full)return null;
            if(mode=="companion")return "全屏陪伴模式";
            if(mode!="assistant")return "全屏沉浸模式";
            if(waiting)return allowWait ? null : "已暂停全屏等待提示";
            return allowEnd ? null : "已暂停全屏结束提示";
        }

        internal static string Expiry(string priorReason)
        {
            return String.IsNullOrEmpty(priorReason) ? "结束提醒已过期，仅记录" :
                "结束提醒已过期 · 此前因“"+priorReason+"”暂缓";
        }
    }
}
