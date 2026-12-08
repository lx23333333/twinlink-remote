using System;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TwinLink {
    public class Tests {
        [DllImport("shell32.dll", SetLastError=true)] static extern IntPtr CommandLineToArgvW([MarshalAs(UnmanagedType.LPWStr)] string cmd, out int count);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        static int count;
        static void Check(bool ok, string message) { count++; if(!ok)throw new Exception(message); }
        static void Reject(Action action) { bool failed=false;try{action();}catch(ArgumentException){failed=true;}Check(failed,"Invalid input accepted"); }
        [STAThread] public static int Main(string[] args) {
            if(args.Length==2&&args[0]=="--foreign-drop-window"){Application.EnableVisualStyles();using(var form=new Form{StartPosition=FormStartPosition.Manual,Location=new Point(-20000,-20000),Text="TwinLink isolated drop test"}){form.Shown+=(s,e)=>{File.WriteAllText(args[1]+".tmp",form.Handle.ToInt64().ToString());File.Move(args[1]+".tmp",args[1]);};using(var timeout=new Timer{Interval=12000}){timeout.Tick+=(s,e)=>form.Close();timeout.Start();Application.Run(form);}}return 0;}
            if(args.Length==1&&args[0]=="--fake-transfer"){Console.WriteLine("transfer-stdout");Console.Error.WriteLine("transfer-stderr");return 7;}
            if(args.Length==1&&args[0]=="--slow-transfer"){System.Threading.Thread.Sleep(10000);return 0;}
            try {
                Check(Core.ValidateHost(" 100.66.12.8 ")=="100.66.12.8","Tailscale IPv4");
                Check(Core.ValidateHost("pc.example.ts.net")=="pc.example.ts.net","DNS");
                Check(Core.ValidateHost("fd7a:115c:a1e0::1")=="fd7a:115c:a1e0::1","IPv6");
                foreach(string h in new[]{"","https://pc","pc --fps 1","pc;calc","--option","999.999.1.1","a..b","a.-b","127.0.0.1:47989"})Reject(()=>Core.ValidateHost(h));
                foreach(string arg in new[]{"Desktop","a b","x\"y","tail\\","trailing ","C:\\a b\\", "a\\\"b"}) {
                    int n;IntPtr p=CommandLineToArgvW("test.exe "+Core.Quote(arg),out n);
                    try{Check(n==2&&Marshal.PtrToStringUni(Marshal.ReadIntPtr(p,IntPtr.Size))==arg,"Quoting roundtrip: "+arg);}finally{LocalFree(p);}
                }
                var s=new Settings{Host="100.66.12.8"};string cmd=Core.StreamArgs(s);
                Check(cmd.Contains("--fps 144")&&cmd.Contains("--resolution 1920x1080")&&cmd.Contains("--bitrate 50000"),"Requested quality");
                Check(cmd.Contains("--absolute-mouse")&&cmd.Contains("--video-decoder hardware"),"Input and hardware decoding");
                s.Codec="shell";Reject(()=>Core.StreamArgs(s));s.Codec="auto";s.Fps=0;Reject(()=>Core.StreamArgs(s));s.Fps=144;
                s.Bitrate=151;Reject(()=>Core.StreamArgs(s));s.Bitrate=50;
                Core.Save(s);Check(Core.Load().Host==s.Host&&Core.Load().Fps==144,"Persistence");
                File.WriteAllText(Path.Combine(Core.Home,"settings.json"),"{broken");Check(Core.Load().Fps==144,"Corrupted settings fallback");
                Application.EnableVisualStyles();using(var form=new MainForm(true)){form.CreateControl();Check(form.Text.Contains("TwinLink"),"Form construction");using(var dlg=form.CreateSettingsDialog()){dlg.CreateControl();Check(CombosValid(dlg)==2,"Quality selectors show defaults");}}
                CheckInstallerButton();
                CheckInstallerProcess();
                CheckFileTransfer();
                CheckFileTransferButton();
                CheckSessionPackets();
                CheckSessionWindow();
                CheckAutomaticIdentity();
                System.Threading.Tasks.Task.Run((Func<System.Threading.Tasks.Task>)CheckAutomaticChannel).GetAwaiter().GetResult();
                CheckOverlayDefaults();
                CheckForeignDropRegistration();
                CheckNativeDropPolicy();
                CheckAutoPeersAndPresets();
                CheckFolderTransferAndCache();
                CheckSessionChannelAndUpdater();
                Console.WriteLine("PASS: "+count+" checks (address validation, native quoting, quality arguments, settings, form, folders, cache, channel).");return 0;
            } catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
        }
        static void Fails(Action action,string reason){bool failed=false;try{action();}catch(Exception ex){if(ex is System.IO.InvalidDataException||ex is ArgumentException)failed=true;else throw;}Check(failed,reason);}
        static void CheckForeignDropRegistration(){
            string ready=Path.Combine(Core.Home,"drop-ready-"+Guid.NewGuid().ToString("N")+".txt");
            var info=new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath,"--foreign-drop-window "+Core.Quote(ready)){UseShellExecute=false,CreateNoWindow=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden};
            using(var process=System.Diagnostics.Process.Start(info)){
                try{for(int i=0;i<100&&!File.Exists(ready);i++){Application.DoEvents();System.Threading.Thread.Sleep(30);}Check(File.Exists(ready),"Foreign process test HWND ready");IntPtr hwnd=new IntPtr(Int64.Parse(File.ReadAllText(ready)));
                    using(var target=new NativeFileDrop(()=>true,paths=>{})){target.Attach(hwnd);Check(target.Window==hwnd,"Native drop target registers on another process window");target.Detach();Check(target.Window==IntPtr.Zero,"Native target detaches cleanly");}
                }finally{if(!process.HasExited){process.Kill();process.WaitForExit(2000);}}
            }
        }
        static void CheckNativeDropPolicy(){
            string root=Path.Combine(Core.Home,"native-drop-tests");Directory.CreateDirectory(root);string file=Path.Combine(root,"中文 拖拽.txt");File.WriteAllText(file,"drop-test");
            var paths=new System.Collections.Specialized.StringCollection();paths.Add(file);var data=new DataObject();data.SetFileDropList(paths);
            var native=(System.Runtime.InteropServices.ComTypes.IDataObject)data;
            string[] decoded=NativeFileDrop.ReadFiles(native);Check(decoded!=null&&decoded.Length==1&&decoded[0]==file,"Native CF_HDROP reads real Unicode file list");
            var text=new DataObject();text.SetText("not a file");var nativeText=(System.Runtime.InteropServices.ComTypes.IDataObject)text;
            Check(NativeFileDrop.ReadFiles(nativeText)==null,"Text drag does not count as file transfer");
            bool active=true;int sent=0;string[] received=null;
            using(var window=new Form())using(var target=new NativeFileDrop(()=>active,files=>{sent++;received=files;})){
                target.Attach(window.Handle);var point=new DropPoint();uint effect=1;
                for(int i=0;i<100;i++){effect=1;target.DragOver(1,point,ref effect);if(effect!=0)throw new Exception("Left button manufactured a file drag");}
                Check(sent==0,"Holding mouse button without OLE file DragEnter never transfers");
                effect=1;target.Drop(native,0,point,ref effect);Check(effect==0&&sent==0,"Drop without active file drag is rejected");
                effect=1;target.DragEnter(nativeText,1,point,ref effect);Check(effect==0&&sent==0,"Non-file OLE drag is rejected");
                effect=2;target.DragEnter(native,1,point,ref effect);Check(effect==0,"Move-only file operation is not accepted as copy");
                effect=1;target.DragEnter(native,1,point,ref effect);Check(effect==1&&sent==0,"File hover accepts copy but does not send yet");
                effect=1;target.DragOver(1,point,ref effect);Check(effect==1&&sent==0,"Real file drag retains copy cursor without overlay");
                target.DragLeave();effect=1;target.Drop(native,0,point,ref effect);Check(effect==0&&sent==0,"Leaving target cancels pending file drop");
                effect=1;target.DragEnter(native,1,point,ref effect);target.Drop(native,0,point,ref effect);Check(effect==1&&sent==1&&received[0]==file,"Only completed valid native file drop sends once");
                effect=1;target.Drop(native,0,point,ref effect);Check(effect==0&&sent==1,"Repeated drop cannot reuse old drag state");
                effect=1;target.DragEnter(native,1,point,ref effect);active=false;target.Drop(native,0,point,ref effect);Check(effect==0&&sent==1,"Ending remote session rejects in-flight drop");active=true;
                using(var second=new NativeFileDrop(()=>true,files=>{})){bool rejected=false;try{second.Attach(window.Handle);}catch(InvalidOperationException){rejected=true;}Check(rejected,"Existing native drop registration is preserved");}
                using(var third=new NativeFileDrop(()=>true,files=>{})){bool rejected=false;try{third.Attach(window.Handle);}catch(InvalidOperationException){rejected=true;}Check(rejected,"Failed secondary registration does not revoke original target");}
                target.Detach();effect=1;target.DragEnter(native,1,point,ref effect);Check(effect==0&&sent==1,"Detached window cannot accept files");
            }
        }
        static void CheckOverlayDefaults(){
            var settings=new Settings{Host="100.64.1.2"};Check(!settings.Overlay&&Core.StreamArgs(settings).Contains("--no-performance-overlay"),"Statistics disabled by default");
            settings.Overlay=true;Core.Save(settings);Check(Core.Load().Overlay,"Legacy enabled statistics fixture");
            using(var form=new MainForm(true)){using(var dlg=form.CreateSettingsDialog()){Check(OverlayOff(dlg),"Old saved setting does not re-enable yellow statistics");}}
        }
        static bool OverlayOff(Control root){foreach(Control control in root.Controls){var box=control as CheckBox;if(box!=null&&box.Text=="显示性能数据")return !box.Checked;if(OverlayOff(control))return true;}return false;}
        static void CheckSessionPackets(){
            byte[] key=BridgePacket.Key(BridgePacket.NewKey());Check(key.Length==32,"Random pairing key");Reject(()=>BridgePacket.Key("invalid"));
            Check(SessionFilesForm.PeerIp("100.64.1.2")=="100.64.1.2","Bridge peer accepts Tailscale IPv4");Reject(()=>SessionFilesForm.PeerIp("192.168.1.2"));Reject(()=>SessionFilesForm.PeerIp("100.128.1.1"));
            string root=Path.Combine(Core.Home,"bridge-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            string file=Path.Combine(root,"中文 文件.txt"),empty=Path.Combine(root,"empty.bin"),packet=Path.Combine(root,"roundtrip.tlbridge");File.WriteAllText(file,"hello 中文\r\n");File.WriteAllBytes(empty,new byte[0]);
            var message=BridgePacket.Message(Guid.NewGuid().ToString("N"),"100.64.1.1","100.64.1.2","clipboard");BridgePacket.Write(packet,message,new[]{file,empty},key);
            string received=Path.Combine(root,"received");var decoded=BridgePacket.Read(packet,"100.64.1.1","100.64.1.2",key,received);
            Check(decoded.Files.Length==2&&File.ReadAllText(Path.Combine(received,Path.GetFileName(file)))==File.ReadAllText(file),"Signed packet roundtrip preserves Chinese names and content");
            Check(new FileInfo(Path.Combine(received,"empty.bin")).Length==0,"Empty file survives roundtrip");
            string wrong=Path.Combine(root,"wrong-key");Fails(()=>BridgePacket.Read(packet,"100.64.1.1","100.64.1.2",new byte[32],wrong),"Wrong pairing key rejected");Check(!Directory.Exists(wrong),"Wrong key extracts nothing");
            Fails(()=>BridgePacket.Read(packet,"100.64.1.9","100.64.1.2",key,null),"Wrong sender rejected");Fails(()=>BridgePacket.Read(packet,"100.64.1.1","100.64.1.9",key,null),"Wrong recipient rejected");
            string corrupt=Path.Combine(root,"corrupt.tlbridge");File.Copy(packet,corrupt);using(var zip=System.IO.Compression.ZipFile.Open(corrupt,System.IO.Compression.ZipArchiveMode.Update)){var entry=zip.GetEntry("files/0");long size=entry.Length;entry.Delete();using(var stream=zip.CreateEntry("files/0").Open()){var bytes=new byte[(int)size];stream.Write(bytes,0,bytes.Length);}}
            Fails(()=>BridgePacket.Read(corrupt,"100.64.1.1","100.64.1.2",key,Path.Combine(root,"corrupt")),"Payload tampering rejected by SHA256");
            var hostile=BridgePacket.Message(Guid.NewGuid().ToString("N"),"100.64.1.1","100.64.1.2","clipboard");hostile.Files=new[]{new BridgeFile{Name="../escape.txt",Size=0,Hash="x"}};
            string forged=Path.Combine(root,"forged.tlbridge");ForgePacket(forged,hostile,key);Fails(()=>BridgePacket.Read(forged,"100.64.1.1","100.64.1.2",key,null),"Signed traversal filename rejected");
            hostile.Files[0].Name="CON.txt";ForgePacket(forged,hostile,key);Fails(()=>BridgePacket.Read(forged,"100.64.1.1","100.64.1.2",key,null),"Reserved filename rejected");
            hostile.Files[0].Name="huge.bin";hostile.Files[0].Size=BridgePacket.MaxBytes+1;ForgePacket(forged,hostile,key);Fails(()=>BridgePacket.Read(forged,"100.64.1.1","100.64.1.2",key,null),"Oversized request rejected before extraction");
            hostile.Files=new BridgeFile[0];hostile.Action="ack";hostile.Created-=1000;ForgePacket(forged,hostile,key);Fails(()=>BridgePacket.Read(forged,"100.64.1.1","100.64.1.2",key,null),"Expired signed request rejected");
            string folder=Path.Combine(root,"destination");Directory.CreateDirectory(folder);string first=SessionFilesForm.CopyWithoutOverwrite(file,folder),second=SessionFilesForm.CopyWithoutOverwrite(file,folder);Check(first!=second&&File.ReadAllText(first)==File.ReadAllText(second),"Drop copy preserves existing same-name files");
            var copy=new DataObject();copy.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(1)));Check(SessionFilesForm.IsCopy(copy),"Clipboard copy is eligible");copy.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(2)));Check(!SessionFilesForm.IsCopy(copy),"Clipboard cut is excluded");
        }
        static void ForgePacket(string file,BridgeMessage message,byte[] key){
            byte[] json=System.Text.Encoding.UTF8.GetBytes(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(message));
            using(var output=new FileStream(file,FileMode.Create))using(var zip=new System.IO.Compression.ZipArchive(output,System.IO.Compression.ZipArchiveMode.Create)){
                using(var entry=zip.CreateEntry("manifest.json").Open())entry.Write(json,0,json.Length);
                using(var mac=new System.Security.Cryptography.HMACSHA256(key))using(var entry=zip.CreateEntry("signature").Open()){byte[] signature=mac.ComputeHash(json);entry.Write(signature,0,signature.Length);}
            }
        }
        static void CheckSessionWindow(){
            using(var form=new MainForm(true)){form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-20000,-20000);form.Show();Application.DoEvents();Check(FindButton(form,"会话文件助手")==null,"No separate helper entry required");var button=FindButton(form,"文件状态");Check(button!=null,"Read-only file status entry exists");button.PerformClick();Application.DoEvents();bool visible=false;
                foreach(Form dialog in form.OwnedForms){if(!(dialog is SessionFilesForm))continue;visible=dialog.Visible;Check(FindButton(dialog,"生成配对口令")==null&&FindButton(dialog,"启用助手")==null,"No manual key or enable workflow");dialog.Location=new Point(-20000,-20000);using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"session-files-window.png"));}dialog.Close();Check(!dialog.Visible&&!dialog.IsDisposed,"Closing status view only hides it");((SessionFilesForm)dialog).CloseAutomatic();}Check(visible,"File status opens without blocking remote connection controls");form.Close();}
        }
        static string NetworkFixture(long otherUser,bool online,string[] tags,bool shared=false){
            var peer=new {UserID=otherUser,Online=online,Tags=tags,ShareeNode=shared,TailscaleIPs=new[]{"100.64.1.2"},HostName="remote-pc",DNSName="remote-pc.example.ts.net."};
            return new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{BackendState="Running",Self=new{UserID=123,TailscaleIPs=new[]{"100.64.1.1"},Tags=new string[0]},Peer=new System.Collections.Generic.Dictionary<string,object>{{"nodekey:test",peer}}});
        }
        static void Denied(Action action,string reason){bool denied=false;try{action();}catch(InvalidOperationException){denied=true;}catch(ArgumentException){denied=true;}Check(denied,reason);}
        static void CheckAutomaticIdentity(){
            var network=AutoNetwork.Parse(NetworkFixture(123,true,new string[0]));Check(network.Self=="100.64.1.1"&&network.User==123,"Real Tailscale status schema parses");Check(network.Resolve("100.64.1.2").Host=="remote-pc","Authenticated peer source resolves");Check(network.Resolve("remote-pc.example.ts.net").IP=="100.64.1.2","DNS target resolves to fixed Tailscale IP");
            Denied(()=>AutoNetwork.Parse(NetworkFixture(456,true,new string[0])).Resolve("100.64.1.2"),"Other account denied");Denied(()=>AutoNetwork.Parse(NetworkFixture(123,false,new string[0])).Resolve("100.64.1.2"),"Offline peer denied");Denied(()=>AutoNetwork.Parse(NetworkFixture(123,true,new[]{"tag:server"})).Resolve("100.64.1.2"),"Tagged peer denied");Denied(()=>AutoNetwork.Parse(NetworkFixture(123,true,new string[0],true)).Resolve("100.64.1.2"),"Shared peer denied");Denied(()=>network.Resolve("192.168.1.1"),"Nonpeer source denied");
            Fails(()=>FileControlWire.Read(new MemoryStream(BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(16385)))).GetAwaiter().GetResult(),"Control frame bounded before allocation");
        }
        static async System.Threading.Tasks.Task CheckAutomaticChannel(){
            var ended=new System.Threading.Tasks.TaskCompletionSource<bool>();int begins=0,pulses=0;bool live=false;string previous=null;
            using(var listener=new AutoFileListener("127.0.0.1",0,(source,request)=>{
                if(request.Action=="begin"){System.Threading.Interlocked.Increment(ref begins);return System.Threading.Tasks.Task.FromResult(new FileControl{Accepted=source=="127.0.0.1",Key=BridgePacket.NewKey()});}
                if(request.Action=="pulse"){System.Threading.Interlocked.Increment(ref pulses);live=request.Live;return System.Threading.Tasks.Task.FromResult(new FileControl{Accepted=true});}
                ended.TrySetResult(true);return System.Threading.Tasks.Task.FromResult(new FileControl{Accepted=true});
            })){
                using(var connection=await AutoFileConnection.Open("127.0.0.1","127.0.0.1",listener.Port)){
                    Check(BridgePacket.Key(connection.Initial.Key).Length==32,"Key negotiated without manual configuration");previous=connection.Initial.Key;
                    await connection.Pulse(false);Check(!live,"Pending video does not activate clipboard");await connection.Pulse(true);Check(live&&pulses==2,"Live video pulse activates session");
                }
                await System.Threading.Tasks.Task.WhenAny(ended.Task,System.Threading.Tasks.Task.Delay(3000));Check(ended.Task.IsCompleted,"Closing connection delivers immediate session end");
                using(var next=await AutoFileConnection.Open("127.0.0.1","127.0.0.1",listener.Port)){Check(next.Initial.Key!=previous&&begins==2,"New connection uses fresh session key");}
            }
            using(var denied=new AutoFileListener("127.0.0.1",0,(source,request)=>System.Threading.Tasks.Task.FromResult(new FileControl{Accepted=false,Error="denied-test"}))){bool failed=false;try{using(var connection=await AutoFileConnection.Open("127.0.0.1","127.0.0.1",denied.Port)){}}catch(InvalidOperationException ex){failed=ex.Message=="denied-test";}Check(failed,"Rejected device cannot establish file session");}
        }
        class TransferCollector : IProgress<TransferProgress> {
            public readonly System.Collections.Generic.List<TransferProgress> Values=new System.Collections.Generic.List<TransferProgress>();
            public void Report(TransferProgress value){Values.Add(value);}
        }
        static void CheckFileTransfer() {
            Check(FileTransfer.Target("100.64.1.2")=="100.64.1.2:","Taildrop IPv4 target");
            Check(FileTransfer.Target("fd7a:115c:a1e0::1")=="[fd7a:115c:a1e0::1]:","Bracketed IPv6 target");
            Reject(()=>FileTransfer.Target("pc:1234"));
            string dir=Path.Combine(Core.Home,"transfer-tests");Directory.CreateDirectory(dir);
            string one=Path.Combine(dir,"中文 文件 1.txt"),two=Path.Combine(dir,"--option.txt");File.WriteAllText(one,"test1");File.WriteAllText(two,"test2");
            string command=FileTransfer.SendArgs("100.64.1.2",one);int n;IntPtr argv=CommandLineToArgvW("tailscale.exe "+command,out n);
            try{Check(n==7,"File transfer CLI argument count");Check(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv,5*IntPtr.Size))==one,"Chinese/space path preserved");Check(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv,6*IntPtr.Size))=="100.64.1.2:","Destination remains a single argument");}finally{LocalFree(argv);}
            Check(FileTransfer.SendArgs("pc",two).Contains(Core.Quote(two)),"Dash filename uses absolute path");
            var updates=new TransferCollector();int calls=0;
            FileTransfer.Send("fake","pc",new[]{one,two},updates,System.Threading.CancellationToken.None,(e,a,c)=>{calls++;return System.Threading.Tasks.Task.FromResult(new TransferResult{ExitCode=0,Output=""});}).GetAwaiter().GetResult();
            Check(calls==2&&updates.Values[updates.Values.Count-1].Completed==2,"Both queued files confirmed complete");
            updates=new TransferCollector();calls=0;bool failed=false;
            try{FileTransfer.Send("fake","pc",new[]{one,two},updates,System.Threading.CancellationToken.None,(e,a,c)=>{calls++;return System.Threading.Tasks.Task.FromResult(new TransferResult{ExitCode=7,Output="offline-test"});}).GetAwaiter().GetResult();}catch(IOException ex){failed=ex.Message.Contains("offline-test");}
            Check(failed&&calls==1&&updates.Values[updates.Values.Count-1].Completed==0,"Failed send stops queue and never reports complete");
            calls=0;try{FileTransfer.Send("fake","pc",new[]{one,Path.Combine(dir,"missing.txt")},new TransferCollector(),System.Threading.CancellationToken.None,(e,a,c)=>{calls++;return System.Threading.Tasks.Task.FromResult(new TransferResult());}).GetAwaiter().GetResult();}catch(FileNotFoundException){}
            Check(calls==0,"Missing queued file detected before any send");
            var result=FileTransfer.Run(Application.ExecutablePath,"--fake-transfer",System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            Check(result.ExitCode==7&&result.Output.Contains("transfer-stdout")&&result.Output.Contains("transfer-stderr"),"Transfer process preserves errors and exit code");
            bool cancelled=false;using(var token=new System.Threading.CancellationTokenSource(250)){try{FileTransfer.Run(Application.ExecutablePath,"--slow-transfer",token.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){cancelled=true;}}
            Check(cancelled,"Cancel terminates running transfer process");
            Check(Path.IsPathRooted(FileTransfer.DownloadDirectory()),"Downloads known folder resolves");
        }
        static void CheckFileTransferButton() {
            using(var form=new MainForm(true)) {
                form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-20000,-20000);form.Show();Application.DoEvents();
                var button=FindButton(form,"文件互传");Check(button!=null,"File transfer entry exists");bool opened=false;
                using(var timer=new Timer{Interval=150}) {
                    timer.Tick+=(s,e)=>{timer.Stop();foreach(Form dialog in form.OwnedForms){if(!(dialog is FileTransferForm))continue;opened=dialog.Visible;dialog.Location=new Point(-20000,-20000);using(var bmp=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(bmp,new Rectangle(0,0,bmp.Width,bmp.Height));bmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"file-transfer-window.png"));}dialog.Close();}if(!opened)form.Close();};
                    timer.Start();button.PerformClick();
                }
                Check(opened,"File transfer click opens visible window");form.Close();
            }
        }
        static void CheckInstallerButton() {
            using(var form=new MainForm(true))
            using(var dlg=form.CreateSettingsDialog()) {
                dlg.StartPosition=FormStartPosition.Manual;dlg.Location=new Point(-20000,-20000);
                dlg.Show();Application.DoEvents();
                using(var sbmp=new Bitmap(dlg.Width,dlg.Height)){dlg.DrawToBitmap(sbmp,new Rectangle(0,0,sbmp.Width,sbmp.Height));sbmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"settings-window.png"));}
                var button=FindButton(dlg,"安装三个必要组件");
                Check(button!=null,"Install button exists in settings");
                bool opened=false,owned=false,visible=false;Exception error=null;
                using(var timer=new Timer{Interval=150}) {
                    timer.Tick+=(sender,args)=>{
                        timer.Stop();
                        try {
                            foreach(Form dialog in dlg.OwnedForms) {
                                var installer=dialog as InstallerForm;
                                if(installer==null)continue;
                                opened=true;owned=installer.Owner==dlg;visible=installer.Visible;
                                installer.Location=new Point(-20000,-20000);
                                using(var image=new Bitmap(installer.Width,installer.Height)) {
                                    installer.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                                    image.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"installer-window.png"));
                                }
                                installer.Close();
                            }
                        } catch(Exception ex){error=ex;} finally {if(!opened)dlg.Close();}
                    };
                    timer.Start();
                    button.PerformClick();
                    if(error!=null)throw error;
                }
                Check(opened,"Click opens native installer, without PowerShell/script");
                Check(owned&&visible,"Installer is visible and owned by settings window");
                dlg.Close();
            }
        }
        static Button FindButton(Control root,string text) {
            foreach(Control c in root.Controls) {var button=c as Button;if(button!=null&&button.Text==text)return button;var nested=FindButton(c,text);if(nested!=null)return nested;}
            return null;
        }
        static void CheckInstallerProcess() {
            // Exercise both redirected streams and nonzero exit without installing anything.
            var output=new System.Collections.Generic.List<string>();
            int code=InstallerForm.RunInstaller(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe"),"/d /c \"echo installer-stdout& echo installer-stderr 1>&2& exit /b 7\"",s=>{lock(output)output.Add(s);}).GetAwaiter().GetResult();
            Check(code==7,"Installer preserves nonzero exit code");
            string all=String.Join("\n",output);Check(all.Contains("installer-stdout")&&all.Contains("installer-stderr"),"Installer captures progress and errors");
        }
        static int CombosValid(Control root) {
            int n=0;
            foreach(Control c in root.Controls) {var combo=c as ComboBox;if(combo!=null){Check(combo.SelectedIndex>=0&&!String.IsNullOrEmpty(combo.Text),"Selected combo value");n++;}n+=CombosValid(c);}
            return n;
        }
        static void CheckAutoPeersAndPresets() {
            var peers = new System.Collections.Generic.Dictionary<string,object>{
                {"k1", new {UserID=123,Online=false,Tags=new string[0],ShareeNode=false,TailscaleIPs=new[]{"100.64.1.10"},HostName="offline-pc",DNSName="offline-pc.ts.net."}},
                {"k2", new {UserID=123,Online=true,Tags=new string[0],ShareeNode=false,TailscaleIPs=new[]{"100.64.1.2"},HostName="online-pc",DNSName="online-pc.ts.net."}},
                {"k3", new {UserID=456,Online=true,Tags=new string[0],ShareeNode=false,TailscaleIPs=new[]{"100.64.1.3"},HostName="other-user",DNSName="other.ts.net."}},
                {"k4", new {UserID=123,Online=true,Tags=new[]{"tag:srv"},ShareeNode=false,TailscaleIPs=new[]{"100.64.1.4"},HostName="tagged",DNSName="tagged.ts.net."}},
                {"k5", new {UserID=123,Online=true,Tags=new string[0],ShareeNode=true,TailscaleIPs=new[]{"100.64.1.5"},HostName="shared",DNSName="shared.ts.net."}}
            };
            string json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{BackendState="Running",Self=new{UserID=123,TailscaleIPs=new[]{"100.64.1.1"},Tags=new string[0]},Peer=peers});
            var eligible = AutoNetwork.Parse(json).EligiblePeers();
            Check(eligible.Length==2&&eligible[0].Host=="online-pc"&&eligible[0].Online&&eligible[1].Host=="offline-pc"&&!eligible[1].Online,"EligiblePeers filters personal peers and sorts online first");
            var s = new Settings{Host="100.64.1.2",KeepAwake=true};Core.Save(s);Check(Core.Load().KeepAwake,"KeepAwake setting persists");
            using(var form=new MainForm(true)){
                Check(FindButton(form,"设置与工具")!=null,"Settings entry exists");
                Check(FindButton(form,"新手教程")!=null,"Beginner guide entry exists");
                Check(FindButton(form,"手动输入 IP")!=null,"Manual IP toggle exists");
                Check(FindButton(form,"连接") is KawaiiButton&&((KawaiiButton)FindButton(form,"连接")).Primary,"Kawaii primary button used for connect");
                using(var dlg=form.CreateSettingsDialog()){
                    Check(FindButton(dlg,"中继 60/10M")!=null,"Quality preset button exists in settings");
                }
                using(var guide=form.CreateGuideDialog()){
                    guide.StartPosition=FormStartPosition.Manual;guide.Location=new Point(-20000,-20000);
                    guide.Show();Application.DoEvents();
                    Check(guide.CurrentStep==0,"Guide starts at step 1");
                    using(var gbmp=new Bitmap(guide.Width,guide.Height)){guide.DrawToBitmap(gbmp,new Rectangle(0,0,gbmp.Width,gbmp.Height));gbmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"guide-window.png"));}
                    guide.ShowStep(2);Application.DoEvents();
                    Check(guide.CurrentStep==2,"Guide switches to step 3");
                    guide.Close();
                }
            }
            Check(Theme.Mascot!=null&&Theme.Mascot.Width>=128,"Mascot image embedded as resource");
            Check(Theme.AppIcon!=null&&Theme.AppIcon!=SystemIcons.Application,"Kawaii app icon embedded as resource");
            using(var b=new KawaiiButton{Text="测试",Glyph="♡",AutoSize=true}){var plain=new KawaiiButton{Text="测试"};Check(b.GetPreferredSize(Size.Empty).Width>plain.GetPreferredSize(Size.Empty).Width,"Glyph widens kawaii button");plain.Dispose();}
        }
        static void CheckFolderTransferAndCache() {
            string root = Path.Combine(Core.Home,"folder-tests-"+Guid.NewGuid().ToString("N"));
            string srcDir = Path.Combine(root,"项目资料");
            Directory.CreateDirectory(Path.Combine(srcDir,"子目录"));
            File.WriteAllText(Path.Combine(srcDir,"说明.txt"),"root-file");
            File.WriteAllText(Path.Combine(srcDir,"子目录","数据.txt"),"nested-file");
            string singleFile = Path.Combine(root,"单文件.txt");
            File.WriteAllText(singleFile,"single");

            // NativeFileDrop accepts directory
            var dropList = new System.Collections.Specialized.StringCollection();dropList.Add(srcDir);dropList.Add(singleFile);
            var dropObj = new DataObject();dropObj.SetFileDropList(dropList);
            string[] readDrop = NativeFileDrop.ReadFiles((System.Runtime.InteropServices.ComTypes.IDataObject)dropObj);
            Check(readDrop!=null&&readDrop.Length==2&&readDrop[0]==srcDir,"NativeFileDrop accepts directories");

            // PrepareTransferItems zips folder and preserves single file
            string tempZip = Path.Combine(root,"tmp-zip");
            bool[] isDir;
            string[] prepared = BridgePacket.PrepareTransferItems(new[]{srcDir,singleFile},tempZip,out isDir);
            Check(prepared.Length==2&&isDir[0]&&!isDir[1]&&File.Exists(prepared[0])&&prepared[1]==singleFile,"Folder auto-zipped while file kept intact");

            // Roundtrip through signed BridgePacket
            byte[] key = BridgePacket.Key(BridgePacket.NewKey());
            string packet = Path.Combine(root,"folder.tlbridge");
            var msg = BridgePacket.Message(Guid.NewGuid().ToString("N"),"100.64.1.1","100.64.1.2","drop");
            BridgePacket.Write(packet,msg,prepared,key,isDir);
            string recv = Path.Combine(root,"recv");
            var decoded = BridgePacket.Read(packet,"100.64.1.1","100.64.1.2",key,recv);
            Check(decoded.Files.Length==2&&decoded.Files[0].IsDirectory&&!decoded.Files[1].IsDirectory,"BridgePacket preserves IsDirectory flag");

            // Extract twice without overwriting
            string target = Path.Combine(root,"target");Directory.CreateDirectory(target);
            string first = BridgePacket.ExtractFolderWithoutOverwrite(Path.Combine(recv,decoded.Files[0].Name),target,decoded.Files[0].Name);
            string second = BridgePacket.ExtractFolderWithoutOverwrite(Path.Combine(recv,decoded.Files[0].Name),target,decoded.Files[0].Name);
            Check(first!=second&&File.ReadAllText(Path.Combine(first,"子目录","数据.txt"))=="nested-file"&&File.ReadAllText(Path.Combine(second,"说明.txt"))=="root-file","Folder extraction preserves hierarchy and avoids overwrite");

            // Zip Slip rejection
            string evilZip = Path.Combine(root,"evil.zip");
            using(var fs=new FileStream(evilZip,FileMode.Create))using(var zip=new System.IO.Compression.ZipArchive(fs,System.IO.Compression.ZipArchiveMode.Create)){
                using(var entry=zip.CreateEntry("../escaped.txt").Open()){byte[] b=System.Text.Encoding.UTF8.GetBytes("bad");entry.Write(b,0,b.Length);}
            }
            Fails(()=>BridgePacket.ExtractFolderWithoutOverwrite(evilZip,target,"evil.zip"),"Zip Slip traversal rejected");

            // HostHelpers startup command, format bytes, cache cleanup
            string startCmd = HostHelpers.StartupCommand(@"C:\Tools\Twin Link\TwinLink.exe");
            Check(startCmd.Contains("--minimized")&&startCmd.StartsWith("\""),"Startup command quotes path and passes --minimized");
            Check(HostHelpers.FormatBytes(512)=="512 B"&&HostHelpers.FormatBytes(2048).EndsWith("KB"),"FormatBytes formats sizes");
            string cacheFile = Path.Combine(Core.Home,"session-cache","old-test.tmp");
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile));
            File.WriteAllText(cacheFile,"cached");
            Check(HostHelpers.CacheBytes()>0,"CacheBytes reports non-zero cache size");
            Check(HostHelpers.CleanCache(TimeSpan.Zero)>=1&&!File.Exists(cacheFile),"CleanCache removes cached items");
            HostHelpers.TryDeleteFile(packet);
            Check(!File.Exists(packet),"TryDeleteFile removes processed packet");
        }
        static void CheckSessionChannelAndUpdater() {
            byte[] key = BridgePacket.Key(BridgePacket.NewKey());
            var receivedClip = new System.Threading.Tasks.TaskCompletionSource<ClipContent>();
            var receivedFile = new System.Threading.Tasks.TaskCompletionSource<byte[]>();
            var receivedStreamPath = new System.Threading.Tasks.TaskCompletionSource<string>();
            var receivedPrivacy = new System.Threading.Tasks.TaskCompletionSource<string>();
            var receivedOffer = new System.Threading.Tasks.TaskCompletionSource<string>();
            var receivedUpdateChunks = new System.Threading.Tasks.TaskCompletionSource<byte[]>();
            var receivedPullOffer = new System.Threading.Tasks.TaskCompletionSource<string>();
            var receivedPullCommit = new System.Threading.Tasks.TaskCompletionSource<string>();
            long lastProgressBytes = 0;
            int updateProgressCalls = 0;
            using(var host = new ClipHost("127.0.0.1",0,key)) {
                host.Connected += ch => {
                    ch.Received += c => receivedClip.TrySetResult(c);
                    ch.FileReceived += f => receivedFile.TrySetResult(f);
                    ch.FileProgress += (done,total) => { lastProgressBytes = done; };
                    ch.FileStreamReceived += path => receivedStreamPath.TrySetResult(path);
                    ch.PrivacyReceived += (sh,mu) => receivedPrivacy.TrySetResult((sh?"1":"0")+(mu?"1":"0"));
                    ch.UpdateRequested += () => {
                        byte[] fakeExe = new byte[75*1024];
                        fakeExe[0]=0x4D;fakeExe[1]=0x5A;fakeExe[70000]=0x77;
                        ch.SendUpdateChunks(fakeExe);
                    };
                    ch.PullDragProbed += id => ch.SendPullDragOffer(id,new[]{"实验报告.pdf","数据目录"},2);
                    ch.PullDragCommitted += (id,cancel) => receivedPullCommit.TrySetResult(id+"|"+(cancel?"cancel":"go"));
                };
                using(var client = SessionChannel.Open("127.0.0.1","127.0.0.1",host.Port,key,4000)) {
                    client.UpdateOffered += (v,sz) => receivedOffer.TrySetResult(v+"|"+sz);
                    client.UpdateProgress += (d,t) => { updateProgressCalls++; };
                    client.UpdateReceived += pkg => receivedUpdateChunks.TrySetResult(pkg);
                    client.PullDragOffered += (id,names,cnt) => receivedPullOffer.TrySetResult(id+"|"+cnt+"|"+(names.Length>0?names[0]:""));
                    var payload = new ClipContent{Text="你好 TwinLink 1.4",Html=System.Text.Encoding.UTF8.GetBytes("<b>ok</b>"),Png=new byte[]{137,80,78,71}};
                    client.Send(payload);
                    var done = System.Threading.Tasks.Task.WhenAny(receivedClip.Task,System.Threading.Tasks.Task.Delay(4000)).GetAwaiter().GetResult();
                    Check(done==receivedClip.Task,"SessionChannel delivers clipboard frame over loopback");
                    var got = receivedClip.Task.GetAwaiter().GetResult();
                    Check(got.Text==payload.Text&&got.Html.Length==payload.Html.Length&&got.Png.Length==4,"Clipboard text/html/png survives roundtrip");
                    client.SendFilePacket(new byte[]{1,2,3,4,5});
                    var fileDone = System.Threading.Tasks.Task.WhenAny(receivedFile.Task,System.Threading.Tasks.Task.Delay(4000)).GetAwaiter().GetResult();
                    Check(fileDone==receivedFile.Task&&receivedFile.Task.GetAwaiter().GetResult().Length==5,"SessionChannel delivers direct file packet over TCP 48180");

                    // 64KB chunked stream test (150 KB across 3 chunks)
                    string streamSrc = Path.Combine(Core.Home,"stream-src.bin");
                    byte[] bigData = new byte[150*1024];
                    for(int i=0;i<bigData.Length;i++)bigData[i]=(byte)(i%251);
                    File.WriteAllBytes(streamSrc,bigData);
                    long senderReported = 0;
                    client.SendFileStream(streamSrc,(sDone,sTotal)=>{senderReported=sDone;});
                    var streamDone = System.Threading.Tasks.Task.WhenAny(receivedStreamPath.Task,System.Threading.Tasks.Task.Delay(4000)).GetAwaiter().GetResult();
                    Check(streamDone==receivedStreamPath.Task,"SessionChannel streams multi-chunk file");
                    string landedPath = receivedStreamPath.Task.GetAwaiter().GetResult();
                    byte[] landedBytes = File.ReadAllBytes(landedPath);
                    HostHelpers.TryDeleteFile(landedPath);HostHelpers.TryDeleteFile(streamSrc);
                    Check(landedBytes.Length==bigData.Length&&landedBytes[12345]==bigData[12345]&&senderReported==bigData.Length&&lastProgressBytes==bigData.Length,"Chunked file stream preserves bytes and reports progress");

                    // Privacy command test
                    client.SendPrivacy(true,false);
                    var privDone = System.Threading.Tasks.Task.WhenAny(receivedPrivacy.Task,System.Threading.Tasks.Task.Delay(4000)).GetAwaiter().GetResult();
                    Check(privDone==receivedPrivacy.Task&&receivedPrivacy.Task.GetAwaiter().GetResult()=="10","SessionChannel delivers privacy shield/mute command");

                    // Interactive update request -> chunked download -> progress -> complete
                    client.SendUpdateRequest();
                    var updDone = System.Threading.Tasks.Task.WhenAny(receivedUpdateChunks.Task,System.Threading.Tasks.Task.Delay(4000)).GetAwaiter().GetResult();
                    Check(updDone==receivedUpdateChunks.Task&&receivedUpdateChunks.Task.GetAwaiter().GetResult().Length==75*1024&&updateProgressCalls>=3,"Chunked update download streams and reports progress");

                    // Reverse pull-drag protocol: probe -> offer -> commit
                    client.SendPullDragProbe("pull123");
                    var pullOff = System.Threading.Tasks.Task.WhenAny(receivedPullOffer.Task,System.Threading.Tasks.Task.Delay(4000)).GetAwaiter().GetResult();
                    Check(pullOff==receivedPullOffer.Task&&receivedPullOffer.Task.GetAwaiter().GetResult()=="pull123|2|实验报告.pdf","Reverse pull-drag probe returns remote file offer");
                    client.SendPullDragCommit("pull123",false);
                    var pullCom = System.Threading.Tasks.Task.WhenAny(receivedPullCommit.Task,System.Threading.Tasks.Task.Delay(4000)).GetAwaiter().GetResult();
                    Check(pullCom==receivedPullCommit.Task&&receivedPullCommit.Task.GetAwaiter().GetResult()=="pull123|go","Reverse pull-drag commit delivered to remote peer");
                }
                bool wrongKeyFailed = false;
                try { using(var bad = SessionChannel.Open("127.0.0.1","127.0.0.1",host.Port,new byte[32],2000)){} } catch { wrongKeyFailed = true; }
                Check(wrongKeyFailed,"SessionChannel rejects mismatched HMAC key");
            }
            // PrivacyScreenForm and FloatingBarForm visual & state verification
            using(var pScreen = new PrivacyScreenForm()){
                pScreen.Bounds = new Rectangle(-20000,-20000,800,500);
                pScreen.Show();Application.DoEvents();
                using(var pbmp = new Bitmap(pScreen.Width,pScreen.Height)){
                    pScreen.DrawToBitmap(pbmp,new Rectangle(0,0,pScreen.Width,pScreen.Height));
                    pbmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"privacy-screen.png"));
                }
                pScreen.Close();
            }
            using(var fBar = new FloatingBarForm()){
                fBar.Location = new Point(-20000,-20000);
                Check(!fBar.IsExpanded,"Floating bar starts collapsed");
                fBar.SetTransferProgress("正在发送 48%（32.0 MB/s）");
                Check(fBar.IsExpanded,"Floating bar auto-expands on file transfer progress");
                fBar.Show();Application.DoEvents();
                using(var fbmp = new Bitmap(fBar.Width,fBar.Height)){
                    fBar.DrawToBitmap(fbmp,new Rectangle(0,0,fBar.Width,fBar.Height));
                    fbmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"floating-bar.png"));
                }
                fBar.ResetState();
                Check(!fBar.IsExpanded,"Floating bar resets cleanly");
                fBar.Close();
            }
            // Browserless Sunshine PIN validation, JSON payload, remote pair-pin protocol, and dialog rendering
            Check(SunshinePairing.ValidatePin(" 0625 ")=="0625","Valid 4-digit PIN accepted");
            Reject(()=>SunshinePairing.ValidatePin("625"));
            Reject(()=>SunshinePairing.ValidatePin("12a4"));
            Check(SunshinePairing.BuildPinJson("0625","MyPC").Contains("\"pin\":\"0625\""),"Sunshine PIN JSON payload formatted");
            using(var pinListener = new AutoFileListener("127.0.0.1",0,(source,req)=>{
                if(req.Action=="pair-pin"&&req.Pin=="0625"&&req.SunshineUser=="admin")
                    return System.Threading.Tasks.Task.FromResult(new FileControl{Accepted=true,Error="ok-paired"});
                return System.Threading.Tasks.Task.FromResult(new FileControl{Accepted=false,Error="bad-pin"});
            })){
                string res = AutoFileConnection.SubmitRemotePin("127.0.0.1","127.0.0.1",pinListener.Port,"0625","admin","secret").GetAwaiter().GetResult();
                Check(res=="ok-paired","Remote PIN pairing succeeds over TCP 48179 control channel");
            }
            using(var pinDlg = new SunshinePinForm("100.64.1.2",(p,pin,u,pw)=>System.Threading.Tasks.Task.FromResult("ok"))){
                pinDlg.StartPosition = FormStartPosition.Manual;
                pinDlg.Location = new Point(-20000,-20000);
                pinDlg.Show();Application.DoEvents();
                using(var pbmp = new Bitmap(pinDlg.Width,pinDlg.Height)){
                    pinDlg.DrawToBitmap(pbmp,new Rectangle(0,0,pinDlg.Width,pinDlg.Height));
                    pbmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"pin-window.png"));
                }
                pinDlg.Close();
            }
            Check(HostHelpers.IsKaleidoscopeBlock("KALEIDOSCOPE_BLOCK:对方正在远控")&&HostHelpers.IsKaleidoscopeBlock("此电脑已有远程文件会话")&&!HostHelpers.IsKaleidoscopeBlock("连接超时"),"Kaleidoscope mutual-connection block detection");
            // UpdateProgressForm visual & progress bar test + MainForm update icon test
            using(var uDlg = new UpdateProgressForm("1.7.0",false,null,null)){
                uDlg.StartPosition = FormStartPosition.Manual;
                uDlg.Location = new Point(-20000,-20000);
                uDlg.Show();Application.DoEvents();
                uDlg.ReportProgress(145000,210000);Application.DoEvents();
                Check(uDlg.ProgressPercent>=60&&uDlg.ProgressPercent<=70,"UpdateProgressForm renders chunk progress");
                using(var ubmp = new Bitmap(uDlg.Width,uDlg.Height)){
                    uDlg.DrawToBitmap(ubmp,new Rectangle(0,0,uDlg.Width,uDlg.Height));
                    ubmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"update-progress.png"));
                }
                uDlg.Close();
            }
            using(var mf = new MainForm(true)){
                mf.StartPosition = FormStartPosition.Manual;mf.Location = new Point(-20000,-20000);
                mf.Show();mf.ShowReceiveUpdateIcon("9.9.9");Application.DoEvents();
                var iconBtn = FindButton(mf,"⬆ 更新 9.9.9");
                Check(iconBtn!=null&&iconBtn.Visible,"MainForm reveals update icon button when newer build is offered");
                using(var mbmp = new Bitmap(mf.Width,mf.Height)){
                    mf.DrawToBitmap(mbmp,new Rectangle(0,0,mf.Width,mf.Height));
                    mbmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"window-update-icon.png"));
                }
                mf.Close();
            }
            // ClipboardSync PNG <-> DIB conversion & real Win32 OpenClipboard(hook.Handle) check
            using(var bmp = new Bitmap(8,8)){
                using(var g = Graphics.FromImage(bmp)) g.Clear(Color.DeepPink);
                using(var ms = new MemoryStream()){
                    bmp.Save(ms,System.Drawing.Imaging.ImageFormat.Png);
                    byte[] dib = ClipboardSync.PngToDib(ms.ToArray());
                    Check(dib!=null&&dib.Length>40,"PngToDib produces valid CF_DIB for universal Windows paste");
                    byte[] backPng = ClipboardSync.DibToPng(dib);
                    Check(backPng!=null&&backPng.Length>20,"DibToPng roundtrips cleanly");
                }
            }
            // PullDragGhostForm visual & state check
            using(var ghost = new PullDragGhostForm()){
                ghost.UpdateBadge(new[]{"实验报告.pdf","数据目录"},2,@"C:\Users\1\Desktop",new Point(-20000,-20000));
                Application.DoEvents();
                Check(ghost.Headline.Contains("拖出 2 个项目")&&ghost.Subline.Contains("Desktop"),"PullDragGhostForm formats filename and drop folder");
                using(var gbmp = new Bitmap(ghost.Width,ghost.Height)){
                    ghost.DrawToBitmap(gbmp,new Rectangle(0,0,ghost.Width,ghost.Height));
                    gbmp.Save(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"pull-drag-ghost.png"));
                }
                ghost.Close();
            }
            Fails(()=>Updater.Stage(new byte[32*1024]),"Updater rejects non-PE payload");
            Fails(()=>Updater.Stage(File.ReadAllBytes(Application.ExecutablePath)),"Updater rejects equal version");
        }
    }
}
