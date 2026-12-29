using System;
using System.IO;
using System.Management;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace ScreenTime {
public partial class Desk {
    const string ReturnKey="SHISHI_INTERACTIVE_UPDATE_V1";
    bool returning,returnMaximized;
    // Only a confirmed install in a visible window should bring the new
    // process forward. A background check, logon or hidden update stays silent.
    static string ReturnMessage(string target,DateTime now,int origin,bool maximized){
        return target+"|"+now.Ticks+"|"+(origin==4?"history":"settings")+"|"+(maximized?"max":"normal");
    }
    void RequestReturn(string target,int origin){
        if(win==null || !win.IsVisible || win.WindowState==WindowState.Minimized)return;
        var message=ReturnMessage(target,DateTime.UtcNow,origin,win.WindowState==WindowState.Maximized);
        Environment.SetEnvironmentVariable(ReturnKey,message,EnvironmentVariableTarget.Process);
    }
    static bool Recent(long ticks,DateTime now){
        long age=now.Ticks-ticks;return age>=0 && age<TimeSpan.FromSeconds(30).Ticks;
    }
    static bool MatchReturn(string value,string target,DateTime now,out int origin,out bool maximized){
        origin=3;maximized=false;
        var parts=(value??"").Split('|');long stamp;
        if((parts.Length!=2 && parts.Length!=4) || parts[0]!=target ||
            !long.TryParse(parts[1],out stamp) || !Recent(stamp,now))return false;
        // Through 0.1.10 only the target version and timestamp were passed.
        if(parts.Length==2)return true;
        if((parts[2]!="settings" && parts[2]!="history") || (parts[3]!="max" && parts[3]!="normal"))return false;
        origin=parts[2]=="history"?4:3;
        maximized=parts[3]=="max";
        return true;
    }
    bool FromEarlierInstaller(){
        // Compatibility for this machine's already-running 0.1.3 installer:
        // it predates ReturnKey. Ordinary logon, a full setup, and an app
        // copied for a future start must all remain silent.
        try{
            string ticket=Path.Combine(home,"Temp","upgrade-from-013.txt");
            if(!File.Exists(ticket))return false;
            var fields=File.ReadAllLines(ticket);
            int parent;long original;
            if(fields.Length!=3 || fields[0]!=version || !int.TryParse(fields[1],out parent) ||
                !long.TryParse(fields[2],out original))return false;
            var written=File.GetLastWriteTimeUtc(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"app.st"));
            if(written.Ticks<=original || !Recent(written.Ticks,DateTime.UtcNow))return false;
            using(var self=Process.GetCurrentProcess())
            using(var record=new ManagementObject("Win32_Process.Handle='"+self.Id+"'")){
                if(Convert.ToInt32(record["ParentProcessId"])!=parent)return false;
            }
            try{File.Delete(ticket);}catch{}
            return true;
        }catch{return false;}
    }
    void ReadReturn(bool fromTray){
        string intent=Environment.GetEnvironmentVariable(ReturnKey);
        if(intent!=null)Environment.SetEnvironmentVariable(ReturnKey,null,EnvironmentVariableTarget.Process);
        if(!fromTray)return;
        int origin;
        returning=MatchReturn(intent,version,DateTime.UtcNow,out origin,out returnMaximized) || FromEarlierInstaller();
        if(!returning)return;
        page=origin;
        update="已更新至 v"+version+"，已重新启动。";
    }
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int cmd);
    void ShowRequestedWindow(){
        if(returnMaximized)win.WindowState=WindowState.Maximized;
        Open();
    }
}
}
