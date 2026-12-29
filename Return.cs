using System;
using System.IO;
using System.Management;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ScreenTime {
public partial class Desk {
    const string ReturnKey="SHISHI_INTERACTIVE_UPDATE_V1";
    bool returning;
    // The stable launcher starts its replacement in tray mode. Only the process
    // created by the user's Install button inherits this short-lived instruction.
    static void RequestReturn(string target){
        Environment.SetEnvironmentVariable(ReturnKey,target+"|"+DateTime.UtcNow.Ticks,EnvironmentVariableTarget.Process);
    }
    static bool Recent(long ticks,DateTime now){
        long age=now.Ticks-ticks;return age>=0 && age<TimeSpan.FromSeconds(30).Ticks;
    }
    static bool MatchReturn(string value,string target,DateTime now){
        var parts=(value??"").Split('|');long stamp;
        return parts.Length==2 && parts[0]==target && long.TryParse(parts[1],out stamp) && Recent(stamp,now);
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
        returning=fromTray&&(MatchReturn(intent,version,DateTime.UtcNow) || FromEarlierInstaller());
        if(!returning)return;
        page=3;
        update="已更新至 v"+version+"，已重新启动。";
    }
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int cmd);
    void ShowRequestedWindow(){
        Refresh();
        if(!returning){win.Show();return;}
        // Only the first display after an interactive update is passive.
        // Close-to-tray reuses this Window, including its maximized state.
        win.ShowActivated=false;
        try{
            win.Show();
            // STARTF_USESHOWWINDOW=SW_HIDE on legacy launchers may swallow
            // the first Show. Do not call Activate or force the foreground.
            var handle=new WindowInteropHelper(win).Handle;
            if(handle!=IntPtr.Zero && !IsWindowVisible(handle))ShowWindow(handle,4);
        }finally{win.ShowActivated=true;}
    }
}
}
