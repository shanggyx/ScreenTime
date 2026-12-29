using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;

// QA-only. This helper never switches desktops or sends input.
class PrivateDesktopTest {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup {
        public int cb;public string reserved,desktop,title;
        public int x,y,w,h,xChars,yChars,fill,flags;
        public short show,unused;
        public IntPtr extra,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo {public IntPtr process,thread;public int pid,tid;}
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,uint flags,uint rights,IntPtr security);
    [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool CreateProcess(string exe,StringBuilder cmd,IntPtr a,IntPtr b,bool inherit,uint flags,IntPtr env,string dir,ref Startup info,out ProcessInfo process);
    [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]static extern bool GetExitCodeProcess(IntPtr handle,out uint code);
    static string folder,deskName,version;
    static void VerifyStart(string flag){
        string exe=Path.Combine(folder,"Installed",flag=="--verify-viewer"?"ScreenTime.Stats.exe":"ScreenTime.exe");
        // The manual button scenario starts with a normal window on the
        // private desktop. Keep SW_HIDE for tray startup and restart checks.
        short initial=(short)(flag=="--exercise-buttons"?1:0);
        var si=new Startup{cb=Marshal.SizeOf(typeof(Startup)),desktop=deskName,flags=1,show=initial};
        ProcessInfo pi;
        if(!CreateProcess(exe,new StringBuilder("\""+exe+"\" --qa "+flag),IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,
            Path.GetDirectoryName(exe),ref si,out pi))throw new Exception("launch "+Marshal.GetLastWin32Error());
        try{
            if(flag=="--upgrade"){
                string temp=Path.Combine(folder,@"Sandbox\Temp");
                Directory.CreateDirectory(temp);
                File.WriteAllLines(Path.Combine(temp,"upgrade-from-013.txt"),new[]{version,pi.pid.ToString(),originalTime.ToString()});
            }
            uint code;
            if(WaitForSingleObject(pi.process,flag=="--exercise-online"?95000u:20000u)!=0||!GetExitCodeProcess(pi.process,out code)||code!=0)
                throw new Exception("private test process failed: "+flag);
        }finally{CloseHandle(pi.process);CloseHandle(pi.thread);}
    }
    static long originalTime;
    static int Main(string[] args){
        folder=args[0];version=args[1];bool legacy=args[2]=="legacy";
        deskName="ScreenTimeValidation_"+Guid.NewGuid().ToString("N");
        string testpath=Path.Combine(folder,"Sandbox");
        var desk=CreateDesktop(deskName,IntPtr.Zero,IntPtr.Zero,0,0x00ff,IntPtr.Zero);
        try{
            if(desk==IntPtr.Zero)throw new Exception("private desktop unavailable: "+Marshal.GetLastWin32Error());
            Environment.SetEnvironmentVariable("SHISHI_TEST_DESKTOP",deskName);
            Environment.SetEnvironmentVariable("SHISHI_TEST_HISTORY",args[2]=="history"?"1":null);
            originalTime=File.GetLastWriteTimeUtc(Path.Combine(folder,@"Installed\app.st")).Ticks;
            VerifyStart(legacy?"--upgrade":args[2]=="online"?"--exercise-online":"--exercise-buttons");
            string marker=Path.Combine(testpath,"visible-ok.txt");
            for(int i=0;i<220 && !File.Exists(marker)&&!File.Exists(Path.Combine(testpath,"error.txt"));i++)Thread.Sleep(80);
            if(!File.Exists(marker)||File.ReadAllText(marker)!=version)throw new Exception("update window not restored");
            string focus=File.ReadAllText(Path.Combine(testpath,"return-focus.txt"));
            if(!focus.Contains("activateOnShow=True activated=True active=True nativeActive=True topmost=False"))
                throw new Exception("return window did not activate normally");
            if(args[2]=="history" && !focus.StartsWith("page=4 state=Maximized "))
                throw new Exception("maximized release history was not restored");
            Thread.Sleep(600);
            VerifyStart("--verify-tray");
            string trayChecks=File.ReadAllText(Path.Combine(testpath,"tray-reopen.txt"));
            foreach(string mode in new[]{"return","tray"}){
                if(!trayChecks.Contains(mode+": maximized") || !trayChecks.Contains(mode+": minimized"))
                    throw new Exception("Missing tray restore tests for "+mode);
            }
            VerifyStart("--verify-viewer");
            foreach(string dir in new[]{testpath,Path.Combine(folder,"StatsValidation")}){
                if(new Version(version)>=new Version("0.1.13") &&
                    File.ReadAllLines(Path.Combine(dir,"migration-guard.txt")).Length!=(dir==testpath?2:1))
                    throw new Exception("Missing migration guard checks");
                int expected=dir==testpath?12:6;
                if(File.ReadAllLines(Path.Combine(dir,"window-hover.txt")).Length!=expected ||
                    !File.Exists(Path.Combine(dir,"hover-normal.png")) || !File.Exists(Path.Combine(dir,"hover-maximized.png")))
                    throw new Exception("Missing caption hover checks");
            }
            string caption="title=empty toolbar=61 controls=ok version="+version;
            if(File.ReadAllText(Path.Combine(testpath,"window-title.txt"))!=caption ||
                File.ReadAllText(Path.Combine(folder,@"StatsValidation\window-title.txt"))!=caption)
                throw new Exception("Unexpected title or toolbar layout");
            string[] events=File.ReadAllLines(Path.Combine(testpath,"restart-events.txt"));
            if(!events[events.Length-1].Contains("tray")||!events[events.Length-1].Contains("visible=False"))throw new Exception("tray mode not checked");
            File.WriteAllText(Path.Combine(testpath,"desktop-ok.txt"),"Isolated desktop passed. Manual update activated the return window without pinning it. Verified both toolbars, drag region, hover colors, hand cursors and window controls. Tray startup remained hidden until requested. Maximized tray restores passed.");
            return 0;
        }catch(Exception ex){
            File.WriteAllText(Path.Combine(testpath,"desktop-error.txt"),ex.ToString());return 1;
        }finally{if(desk!=IntPtr.Zero)CloseDesktop(desk);}
    }
}
