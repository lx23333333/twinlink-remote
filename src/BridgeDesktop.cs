using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace TwinLink {
    public static class BridgeDesktop {
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
        public static bool LeftButtonDown(){return (GetAsyncKeyState(0x01)&0x8000)!=0;}
        [DllImport("user32.dll")] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int count);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint id);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Rect rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Point point);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam);
        [DllImport("user32.dll")] static extern void keybd_event(byte bVk,byte bScan,uint dwFlags,UIntPtr dwExtraInfo);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,uint gaFlags);
        delegate bool EnumWindowProc(IntPtr window,IntPtr value);

        [ComImport,Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"),InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface IShellWindows {
            int Count { get; }
            [return: MarshalAs(UnmanagedType.IDispatch)] object Item(object index);
            [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
            void Register([MarshalAs(UnmanagedType.IDispatch)] object pid,int hwnd,int swClass,out int lCookie);
            void RegisterPending(int lThreadId,ref object pvarloc,ref object pvarlocRoot,int swClass,out int lCookie);
            void Revoke(int lCookie);
            void OnNavigate(int lCookie,ref object pvarloc);
            void OnActivated(int lCookie,bool fActive);
            [return: MarshalAs(UnmanagedType.IDispatch)] object FindWindowSW(ref object pvarloc,ref object pvarlocRoot,int swClass,out int pHWND,int swfwOptions);
        }
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowProc callback,IntPtr value);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int capacity);
        [StructLayout(LayoutKind.Sequential)] struct Rect {public int Left,Top,Right,Bottom;}
        public static bool IsMoonlight(IntPtr hwnd){uint id;GetWindowThreadProcessId(hwnd,out id);try{using(var p=Process.GetProcessById((int)id))return p.ProcessName.Equals("Moonlight",StringComparison.OrdinalIgnoreCase);}catch{return false;}}
        static IntPtr StreamWindow(){
            var ids=new System.Collections.Generic.HashSet<uint>();foreach(var process in Process.GetProcessesByName("Moonlight"))using(process)ids.Add((uint)process.Id);
            IntPtr found=IntPtr.Zero,visibleFound=IntPtr.Zero;int count=0,visibleCount=0;
            EnumWindows((window,value)=>{
                uint id;GetWindowThreadProcessId(window,out id);
                if(ids.Contains(id)){
                    var text=new StringBuilder(1024);GetWindowText(window,text,text.Capacity);
                    if(text.ToString().EndsWith(" - Moonlight",StringComparison.OrdinalIgnoreCase)){
                        found=window;count++;
                        if(IsWindowVisible(window)){visibleFound=window;visibleCount++;}
                    }
                }
                return true;
            },IntPtr.Zero);
            if(visibleCount>=1)return visibleFound;
            return count>=1?found:IntPtr.Zero;
        }
        public static bool HasStreamWindow(){return StreamWindow()!=IntPtr.Zero;}
        public static IntPtr StreamWindowHandle(){return StreamWindow();}
        public static Rectangle? MoonlightBounds(){
            IntPtr found=StreamWindow();if(found==IntPtr.Zero||!IsWindowVisible(found)||IsIconic(found))return null;Rect rect;Point point=new Point();if(!GetClientRect(found,out rect)||!ClientToScreen(found,ref point))return null;
            return new Rectangle(point.X,point.Y,rect.Right,rect.Bottom);
        }
        public static string CurrentFolderOrNull(){
            try{return CurrentFolder();}catch{return null;}
        }
        // 读取屏幕坐标下方的目标文件夹或桌面（用于控制端松手时精准落盘，即使目标文件夹不在前台也能识别）。
        public static string FolderAtPoint(Point screenPoint){
            IntPtr h=WindowFromPoint(screenPoint);
            if(h==IntPtr.Zero)return null;
            IntPtr root=GetAncestor(h,2); // GA_ROOT
            if(root==IntPtr.Zero)root=h;
            var cls=new StringBuilder(256);GetClassName(root,cls,cls.Capacity);
            string className=cls.ToString();
            if(className=="Progman"||className=="WorkerW")return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            object shell=null,windows=null;
            try{
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));dynamic app=shell;windows=app.Windows();
                foreach(dynamic window in (System.Collections.IEnumerable)windows){
                    try{
                        if(new IntPtr((long)window.HWND)!=root)continue;
                        string path=window.Document.Folder.Self.Path;
                        if(System.IO.Directory.Exists(path))return path;
                    }catch{}
                }
            }finally{
                if(windows!=null&&Marshal.IsComObject(windows))Marshal.ReleaseComObject(windows);
                if(shell!=null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);
            }
            return null;
        }
        // 在被控端读取前台资源管理器或桌面当前选中的文件/文件夹完整路径（用于反向拖出）。
        public static string[] SelectedShellItems(){
            IntPtr foreground=GetForegroundWindow();
            if(foreground==IntPtr.Zero)return new string[0];
            var cls=new StringBuilder(256);GetClassName(foreground,cls,cls.Capacity);
            string className=cls.ToString();
            if(className=="Progman"||className=="WorkerW")return ReadDesktopSelection();
            if(className!="CabinetWClass"&&className!="ExploreWClass")return new string[0];
            object shell=null,windows=null;
            try{
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));dynamic app=shell;windows=app.Windows();
                foreach(dynamic window in (System.Collections.IEnumerable)windows){
                    try{
                        if(new IntPtr((long)window.HWND)!=foreground)continue;
                        return CollectSelectedPaths(window.Document);
                    }catch{}
                }
            }finally{
                if(windows!=null&&Marshal.IsComObject(windows))Marshal.ReleaseComObject(windows);
                if(shell!=null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);
            }
            return new string[0];
        }
        static string[] ReadDesktopSelection(){
            object swObj=null,desktopObj=null;
            try{
                Type swType=Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"));
                swObj=Activator.CreateInstance(swType);
                var sw=(IShellWindows)swObj;
                object empty1=Type.Missing,empty2=Type.Missing;
                int desktopHwnd;
                // SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1
                desktopObj=sw.FindWindowSW(ref empty1,ref empty2,8,out desktopHwnd,1);
                if(desktopObj==null)return new string[0];
                dynamic desktop=desktopObj;
                return CollectSelectedPaths(desktop.Document);
            }catch{return new string[0];}
            finally{
                if(desktopObj!=null&&Marshal.IsComObject(desktopObj))Marshal.ReleaseComObject(desktopObj);
                if(swObj!=null&&Marshal.IsComObject(swObj))Marshal.ReleaseComObject(swObj);
            }
        }
        static string[] CollectSelectedPaths(dynamic document){
            var result=new System.Collections.Generic.List<string>();
            if(document==null)return new string[0];
            object itemsObj=null;
            try{
                itemsObj=document.SelectedItems();
                if(itemsObj==null)return new string[0];
                foreach(dynamic item in (System.Collections.IEnumerable)itemsObj){
                    try{
                        string path=(string)item.Path;
                        if(!String.IsNullOrEmpty(path)&&(System.IO.File.Exists(path)||System.IO.Directory.Exists(path))){
                            result.Add(path);
                            if(result.Count>=256)break;
                        }
                    }catch{}
                }
            }catch{}
            finally{if(itemsObj!=null&&Marshal.IsComObject(itemsObj))Marshal.ReleaseComObject(itemsObj);}
            return result.ToArray();
        }
        public static void CancelActiveDrag(){
            try{
                const byte vkEsc=0x1B;
                const uint keyUp=0x0002;
                keybd_event(vkEsc,0,0,UIntPtr.Zero);
                keybd_event(vkEsc,0,keyUp,UIntPtr.Zero);
            }catch{}
        }
        public static void ToggleMoonlightStats(){
            IntPtr hwnd=StreamWindow();if(hwnd==IntPtr.Zero)return;
            SetForegroundWindow(hwnd);
            // Send Ctrl + Alt + Shift + S to Moonlight stream window
            const byte vkCtrl=0x11,vkShift=0x10,vkAlt=0x12,vkS=0x53;
            const uint keyUp=0x0002;
            keybd_event(vkCtrl,0,0,UIntPtr.Zero);
            keybd_event(vkAlt,0,0,UIntPtr.Zero);
            keybd_event(vkShift,0,0,UIntPtr.Zero);
            keybd_event(vkS,0,0,UIntPtr.Zero);
            keybd_event(vkS,0,keyUp,UIntPtr.Zero);
            keybd_event(vkShift,0,keyUp,UIntPtr.Zero);
            keybd_event(vkAlt,0,keyUp,UIntPtr.Zero);
            keybd_event(vkCtrl,0,keyUp,UIntPtr.Zero);
        }
        public static void CloseMoonlightStream(){
            IntPtr hwnd=StreamWindow();if(hwnd!=IntPtr.Zero)PostMessage(hwnd,0x0010,IntPtr.Zero,IntPtr.Zero); // WM_CLOSE
        }
        public static void TerminateMoonlightProcesses(){
            CloseMoonlightStream();
            foreach(var p in Process.GetProcessesByName("Moonlight")){
                using(p){try{if(!p.WaitForExit(350))p.Kill();}catch{}}
            }
        }
        public static string CurrentFolder(){
            IntPtr foreground=GetForegroundWindow();var name=new StringBuilder(256);GetClassName(foreground,name,name.Capacity);
            if(name.ToString()=="Progman"||name.ToString()=="WorkerW")return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            object shell=null,windows=null;
            try {
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));dynamic app=shell;windows=app.Windows();
                foreach(dynamic window in (System.Collections.IEnumerable)windows)try{if(new IntPtr((long)window.HWND)!=foreground)continue;string path=window.Document.Folder.Self.Path;if(System.IO.Directory.Exists(path))return path;}catch{}
            }finally{if(windows!=null&&Marshal.IsComObject(windows))Marshal.ReleaseComObject(windows);if(shell!=null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);}
            throw new InvalidOperationException("请先在被控端打开目标文件夹，或单击桌面空白处，再拖入文件。此版本不支持拖到文件夹图标、虚拟目录或应用窗口内。");
        }
    }
}
