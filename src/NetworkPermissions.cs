using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TwinLink {
    public static class NetworkPermissions {
        const string FileRule="TwinLink File Session 48179";
        const string ClipRule="TwinLink Clipboard Session 48180";
        public static bool IsConfigured(){
            object policy=null;
            try{
                policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));dynamic firewall=policy;
                return Match(firewall,FileRule,AutoFilesService.ControlPort)&&Match(firewall,ClipRule,AutoFilesService.ClipPort);
            }catch{return false;}finally{if(policy!=null&&Marshal.IsComObject(policy))Marshal.ReleaseComObject(policy);}
        }
        public static void Configure(){
            object policy=null;
            try{
                policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));dynamic firewall=policy;
                CleanStale(firewall,FileRule);
                CleanStale(firewall,ClipRule);
                Add(firewall,FileRule,"Allow this TwinLink program to negotiate file sessions with personal Tailscale devices.",AutoFilesService.ControlPort);
                Add(firewall,ClipRule,"Allow this TwinLink program to sync clipboard with personal Tailscale devices.",AutoFilesService.ClipPort);
            }finally{if(policy!=null&&Marshal.IsComObject(policy))Marshal.ReleaseComObject(policy);}
        }
        static void CleanStale(dynamic firewall,string name){
            try{
                var remove=new System.Collections.Generic.List<string>();
                foreach(dynamic rule in firewall.Rules){
                    try{
                        if((string)rule.Name==name&&!String.Equals((string)rule.ApplicationName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))
                            remove.Add((string)rule.Name);
                    }catch{}
                }
                foreach(string r in remove){try{firewall.Rules.Remove(r);}catch{}}
            }catch{}
        }
        static bool Match(dynamic firewall,string name,int port){
            try{
                foreach(dynamic rule in firewall.Rules){
                    try{
                        string remote=(string)rule.RemoteAddresses;
                        if((string)rule.Name==name&&String.Equals((string)rule.ApplicationName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase)&&(bool)rule.Enabled&&(int)rule.Action==1&&(int)rule.Direction==1&&(int)rule.Protocol==6&&(string)rule.LocalPorts==port.ToString()&&(remote=="100.64.0.0/10"||remote=="100.64.0.0/255.192.0.0"))return true;
                    }catch{}
                }
            }catch{}
            return false;
        }
        static void Add(dynamic firewall,string name,string description,int port){
            if(Match(firewall,name,port))return;
            object rule=null;
            try{
                rule=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));dynamic entry=rule;
                entry.Name=name;entry.Description=description;
                entry.ApplicationName=Application.ExecutablePath;entry.Protocol=6;entry.LocalPorts=port.ToString();entry.RemoteAddresses="100.64.0.0/10";entry.Direction=1;entry.Action=1;entry.Profiles=7;entry.Enabled=true;
                firewall.Rules.Add(entry);
            }finally{if(rule!=null&&Marshal.IsComObject(rule))Marshal.ReleaseComObject(rule);}
        }
        public static async Task<int> InstallRule(){
            var info=new ProcessStartInfo(Application.ExecutablePath,"--configure-file-network"){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
            using(var process=Process.Start(info)){await Task.Run(()=>process.WaitForExit());return process.ExitCode;}
        }
    }
}
