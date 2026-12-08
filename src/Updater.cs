using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace TwinLink {
    // 更新包随会话通道推送（HMAC 会话密钥认证），落地为程序目录下的 TwinLink.new.exe，
    // 下次启动时替换并重启。不覆盖正在运行的 exe，避免文件锁；任一步失败都回滚到原 exe。
    public static class Updater {
        public const string PendingName="TwinLink.new.exe";
        const string BackupName="TwinLink.old.exe";
        const int MinBytes=16*1024;
        public static string PendingPath{get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,PendingName);}}
        public static bool HasPending(){return File.Exists(PendingPath);}
        public static string PendingVersion(){
            if(!HasPending())return null;
            Version v=Read(PendingPath);
            return v==null?null:v.ToString(3);
        }
        public static string Running{get{return Trim(Assembly.GetExecutingAssembly().GetName().Version).ToString(3);}}
        // 版本统一裁到三段再比："1.3.2" 与 "1.3.2.0" 必须视为同一版本。
        static Version Trim(Version value){return new Version(value.Major,value.Minor,value.Build<0?0:value.Build);}
        public static Version Read(string path){
            try{
                var info=FileVersionInfo.GetVersionInfo(path);
                if(String.IsNullOrEmpty(info.FileVersion))return null;
                return Trim(new Version(info.FileVersion));
            }catch{return null;}
        }
        // 只接受比本机更新的版本，防止被推回旧版或塞入任意文件。
        public static Version Stage(byte[] package){
            if(package==null||package.Length<MinBytes||package.Length>SessionChannel.MaxFrame-1)throw new InvalidDataException("更新包大小异常。");
            if(package[0]!=0x4D||package[1]!=0x5A)throw new InvalidDataException("更新包不是 Windows 可执行文件。");
            string temp=Path.Combine(Path.GetTempPath(),"TwinLink-"+Guid.NewGuid().ToString("N")+".exe");
            try{
                File.WriteAllBytes(temp,package);
                Version incoming=Read(temp);
                if(incoming==null)throw new InvalidDataException("更新包缺少版本信息。");
                if(incoming.CompareTo(new Version(Running))<=0)throw new InvalidDataException("对方版本 "+incoming.ToString(3)+" 不高于本机 "+Running+"，无需更新。");
                if(File.Exists(PendingPath))File.Delete(PendingPath);
                File.Move(temp,PendingPath);
                return incoming;
            }finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
        }
        public static void Discard(){try{if(File.Exists(PendingPath))File.Delete(PendingPath);}catch{}}
        // 启动时调用。返回 true 表示已把控制权交给新进程，当前进程应立即退出。
        public static bool Apply(){
            try{
                if(!File.Exists(PendingPath))return false;
                string current=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TwinLink.exe");
                if(!String.Equals(Path.GetFullPath(Application.ExecutablePath),current,StringComparison.OrdinalIgnoreCase))return false;
                Version incoming=Read(PendingPath);
                if(incoming==null||incoming.CompareTo(new Version(Running))<=0){Discard();return false;}
                string backup=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,BackupName);
                try{if(File.Exists(backup))File.Delete(backup);}catch{}
                File.Move(current,backup);
                try{File.Move(PendingPath,current);}
                catch{try{File.Move(backup,current);}catch{}throw;}
                try{Process.Start(new ProcessStartInfo(current){UseShellExecute=true,WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory});}
                catch{try{File.Move(current,PendingPath);File.Move(backup,current);}catch{}return false;}
                return true;
            }catch{return false;}
        }
        // 新版本启动成功后清掉上一版备份；若旧进程刚退出尚未释放句柄，后台短延迟重试几次。
        public static void Cleanup(){
            string backup=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,BackupName);
            if(!File.Exists(backup))return;
            try{File.Delete(backup);return;}catch{}
            System.Threading.Tasks.Task.Run(()=>{
                for(int i=0;i<10;i++){
                    System.Threading.Thread.Sleep(250);
                    try{if(!File.Exists(backup))return;File.Delete(backup);return;}catch{}
                }
            });
        }
    }
}
