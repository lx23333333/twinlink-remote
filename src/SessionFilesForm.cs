using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TwinLink {
    public class SessionFilesForm : Form {
        readonly TextBox peer=new TextBox(),secret=new TextBox(),output=new TextBox();
        readonly Button toggle=new Button();
        readonly Label state=new Label();
        readonly CheckBox copy=new CheckBox(),drag=new CheckBox(),clipText=new CheckBox();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=250};
        readonly System.Windows.Forms.Timer dragTimer=new System.Windows.Forms.Timer{Interval=250};
        readonly NativeFileDrop dropTarget;
        string dropError;
        readonly NotifyIcon notification;
        readonly bool ownsNotification;
        readonly HashSet<string> visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase),seen=new HashSet<string>();
        readonly Dictionary<string,string> dropFolders=new Dictionary<string,string>();
        readonly Dictionary<string,int> retries=new Dictionary<string,int>();
        CancellationTokenSource lifetime;
        FileStream sessionLock;
        byte[] key;
        string self,remote,tailscale,inbox;
        uint clipboardSequence;
        bool enabled,polling,sending,starting,closing;
        bool terminating,outgoing,streamActive;
        public event Action StopRequested;
        string sessionPeer;
        ClipboardSync clipSync;
        SessionChannel clipLink;
        ClipHost clipHost;
        Task clipChain=Task.FromResult(true);
        public bool IsEnabled {get{return enabled;}}
        public void SetLive(bool live){if(live&&!streamActive)clipboardSequence=BridgeDesktop.GetClipboardSequenceNumber();streamActive=live;if(!live)dropTarget.Detach();}
        public async Task StartAutomatic(string local,string other,string sessionKey,bool controller){peer.Text=other;secret.Text=sessionKey;outgoing=controller;sessionPeer=other;await Start(local);}
        public void CloseAutomatic(){terminating=true;Stop();Close();}
        public void BindSession(string host){sessionPeer=Core.ValidateHost(host);if(enabled&&sessionPeer!=remote)Log("当前 Moonlight 连接与助手对方不同，暂停本机自动发送；接收仍然有效。");}
        public SessionFilesForm(string host,NotifyIcon sharedNotification=null) {
            ownsNotification=sharedNotification==null;notification=sharedNotification??new NotifyIcon{Icon=SystemIcons.Information,Text="TwinLink 文件同步"};
            dropTarget=new NativeFileDrop(()=>CanReceiveDrop(),paths=>{BeginInvoke((Action)(async()=>{if(CanReceiveDrop())await Send(paths,"drop");}));});
            Text="TwinLink · 文件状态";Font=new Font("Microsoft YaHei UI",10);ClientSize=new Size(900,500);MinimumSize=new Size(860,470);StartPosition=FormStartPosition.CenterParent;BackColor=Color.FromArgb(243,246,251);
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=1,RowCount=4};Controls.Add(layout);
            foreach(int h in new[]{80,46,42})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text="文件复制、剪贴板与拖拽都随远程连接自动启用，无需口令或单独开启。\nCtrl+C 复制文件或文本后，等待就绪通知即可在对方 Ctrl+V；截图可直接互粘。\n本窗口仅查看状态，关闭窗口不会停止远程会话的文件功能。"},0,0);
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill};copy.Text="文件剪贴板";copy.Checked=true;copy.AutoSize=true;clipText.Text="文本与图片";clipText.Checked=true;clipText.AutoSize=true;drag.Text="拖入远程画面";drag.Checked=true;drag.AutoSize=true;row.Controls.Add(copy);row.Controls.Add(clipText);row.Controls.Add(drag);toggle.Text="停止本次文件同步";toggle.AutoSize=true;toggle.Click+=(s,e)=>{Stop();if(StopRequested!=null)StopRequested();};row.Controls.Add(toggle);row.Controls.Add(MakeButton("清理缓存",()=>CleanCacheNow()));row.Controls.Add(MakeButton("复制日志",()=>Clipboard.SetText(output.TextLength==0?state.Text:output.Text)));layout.Controls.Add(row,0,1);
            state.Dock=DockStyle.Fill;state.Text="等待远程连接，连接后自动准备文件功能。";layout.Controls.Add(state,0,2);
            output.Multiline=true;output.ReadOnly=true;output.ScrollBars=ScrollBars.Vertical;output.Dock=DockStyle.Fill;output.BackColor=Color.White;layout.Controls.Add(output,0,3);
            timer.Tick+=async(s,e)=>await Tick();
            dragTimer.Tick+=(s,e)=>UpdateDropTarget();
            FormClosing+=(s,e)=>{if(!terminating){e.Cancel=true;Hide();return;}if(sending||polling||starting){e.Cancel=true;closing=true;Stop();state.Text="正在停止，请等待当前文件处理结束…";}else Stop();};
            FormClosed+=(s,e)=>{timer.Dispose();dragTimer.Dispose();dropTarget.Dispose();StopClip();if(clipSync!=null){clipSync.Dispose();clipSync=null;}if(ownsNotification)notification.Dispose();if(lifetime!=null)lifetime.Dispose();};
            try{clipSync=new ClipboardSync();clipSync.LocalChanged+=QueueClip;}catch(Exception ex){clipSync=null;Log("剪贴板同步未启用："+ex.Message);}
            Log("双方保持新版 TwinLink 运行即可。支持文件和文件夹（自动打包解压），每批最多 256 项 / 2 GB。");
            Log("文本、网页富文本与图片在远程画面建立后自动双向同步；已处理的临时传输包会自动清理。");
            var ensureHandle=Handle;
        }
        Button MakeButton(string text,Action action){var b=new Button{Text=text,AutoSize=true,Margin=new Padding(6,0,0,0)};b.Click+=(s,e)=>{try{action();}catch(Exception ex){Log(ex.Message);}};return b;}
        void Log(string message){if(!IsDisposed){output.AppendText(DateTime.Now.ToString("HH:mm:ss")+"  "+message+Environment.NewLine);if(notification.Visible&&(message.StartsWith("对端确认：")||message.StartsWith("剪贴板就绪：")))notification.ShowBalloonTip(5000,"TwinLink 文件操作就绪",message,ToolTipIcon.Info);}}
        public static string PeerIp(string input){IPAddress ip;if(!IPAddress.TryParse(input.Trim(),out ip)||ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork||ip.GetAddressBytes()[0]!=100||ip.GetAddressBytes()[1]<64||ip.GetAddressBytes()[1]>127)throw new ArgumentException("请填写对方的 Tailscale IPv4（100.64–100.127 开头），不要填本机地址。");return ip.ToString();}
        async Task Start(string automaticLocal){
            if(sending||polling)throw new InvalidOperationException("请等待上一批文件处理停止后再启用。");
            toggle.Enabled=false;starting=true;
            try {
                remote=PeerIp(peer.Text);key=BridgePacket.Key(secret.Text);tailscale=Core.Find("Tailscale",null);if(tailscale==null)throw new FileNotFoundException("请先安装并登录 Tailscale。");
                string detected=automaticLocal;if(String.IsNullOrEmpty(detected))detected=await SystemTools.Run(tailscale,"ip -4",6000);if(closing)return;
                self=PeerIp(detected.Trim());if(self==remote)throw new ArgumentException("对方地址不能是本机地址。");
                Directory.CreateDirectory(Core.Home);sessionLock=new FileStream(Path.Combine(Core.Home,"session-files.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                inbox=FileTransfer.DownloadDirectory();Directory.CreateDirectory(inbox);visited.Clear();seen.Clear();dropFolders.Clear();retries.Clear();
                foreach(string path in Directory.GetFiles(inbox,"TwinLink-*.tlbridge"))visited.Add(path);
                clipboardSequence=BridgeDesktop.GetClipboardSequenceNumber();if(lifetime!=null)lifetime.Dispose();lifetime=new CancellationTokenSource();enabled=true;notification.Visible=true;timer.Start();dragTimer.Start();peer.ReadOnly=secret.ReadOnly=true;toggle.Text="停止本次文件同步";StartClip();
                state.Text="已自动准备："+self+" ↔ "+remote+"；随远程会话开始和结束。";Log(state.Text);
            } finally {starting=false;toggle.Enabled=true;if(closing)BeginInvoke((Action)(()=>Close()));}
        }
        void Stop(){enabled=false;streamActive=false;timer.Stop();dragTimer.Stop();dropTarget.Detach();StopClip();if(ownsNotification)notification.Visible=false;if(lifetime!=null)lifetime.Cancel();if(sessionLock!=null){sessionLock.Dispose();sessionLock=null;}toggle.Enabled=false;state.Text="本次文件同步已停止，重新连接远程桌面后会自动恢复。";}
        async Task Tick(){
            if(!enabled||!streamActive||polling)return;polling=true;
            try {
                bool bound=!outgoing||(sessionPeer==remote&&BridgeDesktop.HasStreamWindow());
                foreach(string path in Directory.GetFiles(inbox,"TwinLink-*.tlbridge").Where(p=>!visited.Contains(p)).OrderBy(p=>Path.GetFileName(p).Contains("-begin-drop-")?0:1).Take(128)) {
                    if(!enabled)break;if(visited.Contains(path))continue;
                    try{await Receive(path);visited.Add(path);}
                    catch(OperationCanceledException){break;}
                    catch(Exception ex){int n;retries.TryGetValue(path,out n);retries[path]=++n;if(n>=4){visited.Add(path);Log("未处理文件包："+ex.Message);}}
                }
                if(enabled&&copy.Checked&&!sending&&bound) {
                    uint sequence=BridgeDesktop.GetClipboardSequenceNumber();if(sequence!=clipboardSequence){
                        var data=Clipboard.GetDataObject();
                        if(data!=null&&data.GetDataPresent(DataFormats.FileDrop)&&IsCopy(data)) {
                            string[] paths=(data.GetData(DataFormats.FileDrop) as string[])??new string[0];
                            string cache=Path.GetFullPath(Path.Combine(Core.Home,"session-cache"))+Path.DirectorySeparatorChar;
                            clipboardSequence=sequence;
                            if(paths.Length>0&&!paths.Any(p=>Path.GetFullPath(p).StartsWith(cache,StringComparison.OrdinalIgnoreCase)))await Send(paths,"clipboard");
                        }else clipboardSequence=sequence;
                    }
                }
            }catch(Exception ex){Log("助手检测："+ex.Message);}finally{polling=false;if(!enabled&&!sending)toggle.Enabled=true;if(closing&&!sending)Close();}
        }
        public static bool IsCopy(IDataObject data){if(data==null)return false;var effect=data.GetData("Preferred DropEffect") as MemoryStream;if(effect==null)return true;byte[] bytes=effect.ToArray();return bytes.Length<4||(BitConverter.ToInt32(bytes,0)&2)==0;}
        bool CanReceiveDrop(){return enabled&&streamActive&&outgoing&&drag.Checked&&!sending&&sessionPeer==remote;}
        void UpdateDropTarget(){
            try{dropTarget.Attach(CanReceiveDrop()?BridgeDesktop.StreamWindowHandle():IntPtr.Zero);dropError=null;}
            catch(Exception ex){if(dropError!=ex.Message){Log(ex.Message);dropError=ex.Message;}}
        }
        void CleanCacheNow(){
            long before=HostHelpers.CacheBytes();
            int removed=HostHelpers.CleanCache(TimeSpan.Zero);
            long after=HostHelpers.CacheBytes();
            Log("缓存清理完成：移除 "+removed+" 项，释放 "+HostHelpers.FormatBytes(Math.Max(0,before-after))+"（剩余 "+HostHelpers.FormatBytes(after)+"）。");
        }
        async Task SendPacket(BridgeMessage message,string[] paths,CancellationToken token,bool[] isDirectory=null){
            string dir=Path.Combine(Core.Home,"session-outbox");Directory.CreateDirectory(dir);
            string packet=Path.Combine(dir,"TwinLink-"+message.Id+"-"+message.Action+"-"+Guid.NewGuid().ToString("N")+".tlbridge");
            byte[] activeKey=key;string executable=tailscale,destination=remote;
            try {
                await Task.Run(()=>{token.ThrowIfCancellationRequested();BridgePacket.Write(packet,message,paths,activeKey,isDirectory);token.ThrowIfCancellationRequested();});
                var result=await FileTransfer.Run(executable,FileTransfer.SendArgs(destination,packet),token);if(result.ExitCode!=0)throw new IOException("文件请求发送失败："+result.Output);
            }finally{try{File.Delete(packet);}catch{}}
        }
        async Task Send(string[] paths,string action){
            if(sending){Log("正在传输，请等待完成后重试复制或拖拽。");return;}if(!enabled)return;sending=true;dropTarget.Detach();
            string tempZipDir=Path.Combine(Core.Home,"session-outbox","zip-"+Guid.NewGuid().ToString("N"));
            try {
                var token=lifetime.Token;string id=Guid.NewGuid().ToString("N");
                if(paths.Any(p=>!File.Exists(p)&&!Directory.Exists(p)))throw new ArgumentException("所选文件或文件夹不存在。");
                bool hasDir=paths.Any(p=>Directory.Exists(p));
                if(hasDir)Log("检测到文件夹，正在自动打包准备发送…");
                bool[] isDir=null;
                string[] prepared=await Task.Run(()=>BridgePacket.PrepareTransferItems(paths,tempZipDir,out isDir));
                token.ThrowIfCancellationRequested();
                if(action=="drop")await SendPacket(BridgePacket.Message(id,self,remote,"begin-drop"),new string[0],token);
                string notice="正在同步 "+paths.Length+" 个"+(hasDir?"项目（含文件夹）":"文件")+"，等待对端确认…";
                Log(notice);
                if(notification.Visible&&action=="clipboard")notification.ShowBalloonTip(3000,"TwinLink 正在同步文件",notice,ToolTipIcon.Info);
                await SendPacket(BridgePacket.Message(id,self,remote,action),prepared,token,isDir);
                Log("文件包已送达，等待对端准备剪贴板 / 复制结果。");
            }catch(OperationCanceledException){Log("本次文件发送已取消。");}catch(Exception ex){Log("文件发送未完成："+ex.Message);}finally{try{if(Directory.Exists(tempZipDir))Directory.Delete(tempZipDir,true);}catch{}sending=false;if(!enabled&&!polling)toggle.Enabled=true;if(closing&&!polling)Close();}
        }
        async Task Receive(string packet){
            var token=lifetime.Token;byte[] activeKey=key;string expected=remote,local=self;
            var message=await Task.Run(()=>BridgePacket.Read(packet,expected,local,activeKey,null));token.ThrowIfCancellationRequested();
            string identity=message.Id+"-"+message.Action;if(seen.Contains(identity)){HostHelpers.TryDeleteFile(packet);return;}
            if(message.Action=="ack"||message.Action=="error"){Log((message.Action=="ack"?"对端确认：":"对端未完成：")+message.Detail);seen.Add(identity);HostHelpers.TryDeleteFile(packet);return;}
            if(message.Action=="begin-drop") {
                try{dropFolders[message.Id]=BridgeDesktop.CurrentFolder();Log("已锁定拖拽目标文件夹："+dropFolders[message.Id]);}
                catch(Exception ex){dropFolders[message.Id]="";Log(ex.Message);}
                seen.Add(identity);HostHelpers.TryDeleteFile(packet);return;
            }
            string cacheRoot=Path.Combine(Core.Home,"session-cache");Directory.CreateDirectory(cacheRoot);
            string done=Path.Combine(cacheRoot,message.Id+".done");if(File.Exists(done)){HostHelpers.TryDeleteFile(packet);return;}
            var reply=BridgePacket.Message(message.Id,self,remote,"ack");
            try {
                string target=null;if(message.Action=="drop"&&(!dropFolders.TryGetValue(message.Id,out target)||String.IsNullOrEmpty(target)))throw new InvalidOperationException("没有有效的拖拽目标，请先打开对方文件夹或单击桌面，再重试。");
                string directory=Path.Combine(cacheRoot,message.Id+"-"+Guid.NewGuid().ToString("N"));
                await Task.Run(()=>BridgePacket.Read(packet,expected,local,activeKey,directory));token.ThrowIfCancellationRequested();
                if(message.Action=="clipboard") {
                    var list=new StringCollection();
                    foreach(var item in message.Files){
                        string extracted=Path.Combine(directory,item.Name);
                        if(item.IsDirectory){
                            string folderPath=await Task.Run(()=>BridgePacket.ExtractFolderWithoutOverwrite(extracted,directory,item.Name));
                            HostHelpers.TryDeleteFile(extracted);
                            list.Add(folderPath);
                        }else{
                            list.Add(extracted);
                        }
                    }
                    Clipboard.SetFileDropList(list);clipboardSequence=BridgeDesktop.GetClipboardSequenceNumber();
                    reply.Detail="剪贴板就绪："+list.Count+" 个项目，现在可以在目标文件夹按 Ctrl+V。";
                }else {
                    foreach(var item in message.Files){
                        string extracted=Path.Combine(directory,item.Name);
                        if(item.IsDirectory){
                            await Task.Run(()=>BridgePacket.ExtractFolderWithoutOverwrite(extracted,target,item.Name));
                            HostHelpers.TryDeleteFile(extracted);
                        }else{
                            CopyWithoutOverwrite(extracted,target);
                        }
                    }
                    reply.Detail="已复制 "+message.Files.Length+" 个项目到 "+target;
                }
                File.WriteAllText(done,DateTime.UtcNow.ToString("o"));seen.Add(identity);HostHelpers.TryDeleteFile(packet);Log(reply.Detail);
            }catch(Exception ex){reply.Action="error";reply.Detail=ex.Message;seen.Add(identity);Log("接收未完成："+ex.Message);}
            token.ThrowIfCancellationRequested();await SendPacket(reply,new string[0],token);
        }
        void RunOnUi(Action action){
            if(IsDisposed)return;
            try{if(InvokeRequired)BeginInvoke(action);else action();}catch(ObjectDisposedException){}catch(InvalidOperationException){}
        }
        void LogSafe(string message){
            if(IsDisposed)return;
            try{if(InvokeRequired){BeginInvoke((Action)(()=>Log(message)));return;}Log(message);}catch{}
        }
        void StartClip(){
            if(clipSync==null)return;
            try{
                if(outgoing){
                    string local=self,other=remote;byte[] activeKey=key;CancellationToken token=lifetime.Token;
                    Task.Run(()=>ConnectClip(local,other,activeKey,token));
                }else{
                    if(clipHost!=null)return;
                    clipHost=new ClipHost(self,AutoFilesService.ClipPort,key);
                    clipHost.Connected+=channel=>{if(IsDisposed){channel.Dispose();return;}RunOnUi(()=>BindClip(channel));};
                    clipHost.Failed+=message=>LogSafe("剪贴板通道："+message);
                }
            }catch(Exception ex){Log("剪贴板通道未就绪："+ex.Message);}
        }
        void ConnectClip(string local,string other,byte[] activeKey,CancellationToken token){
            for(int attempt=0;attempt<12;attempt++){
                if(token.IsCancellationRequested)return;
                try{
                    SessionChannel channel=SessionChannel.Open(local,other,AutoFilesService.ClipPort,activeKey,4000);
                    if(token.IsCancellationRequested){channel.Dispose();return;}
                    RunOnUi(()=>BindClip(channel));
                    return;
                }catch(Exception){if(token.WaitHandle.WaitOne(1000))return;}
            }
            LogSafe("剪贴板通道未建立：请确认两端都是新版、已允许防火墙，且对方 48180 未被占用。文件功能不受影响。");
        }
        void BindClip(SessionChannel channel){
            if(IsDisposed){channel.Dispose();return;}
            if(clipLink!=null){clipLink.Dispose();clipLink=null;}
            clipLink=channel;
            channel.Received+=content=>RunOnUi(()=>ApplyClip(content));
            channel.UpdateReceived+=package=>RunOnUi(()=>ApplyUpdate(package));
            channel.Closed+=reason=>RunOnUi(()=>{if(clipLink==channel)clipLink=null;Log("剪贴板通道已结束："+reason);});
            Log("剪贴板通道已就绪：对方复制的文本、网页富文本或截图，本机可直接 Ctrl+V；反向同样有效。");
        }
        void ApplyClip(ClipContent content){
            if(!enabled||!streamActive||!clipText.Checked)return;
            if(clipSync==null)return;
            try{clipSync.Apply(content);}catch(Exception ex){Log("剪贴板写入未完成："+ex.Message);}
        }
        // 更新包只落在程序目录等下次启动应用，不重启、不打断当前会话。
        void ApplyUpdate(byte[] package){
            if(!enabled)return;
            try{
                Version version=Updater.Stage(package);
                string message="对方推送了 TwinLink "+version.ToString(3)+"，关闭并重新打开本程序后生效。";
                Log(message);
                if(notification.Visible)notification.ShowBalloonTip(8000,"TwinLink 更新已就绪",message,ToolTipIcon.Info);
                if(state!=null)state.Text=message;
            }catch(Exception ex){Log("更新包未应用："+ex.Message);}
        }
        // 把本机正在运行的这个 exe 原样推给对方；对方校验版本后会等待重启应用。
        public void PushBuild(){
            SessionChannel channel=clipLink;
            if(channel==null)throw new InvalidOperationException("更新随远程会话推送，当前通道尚未就绪，请稍后重试。");
            SessionChannel link=channel;string version=Core.Build;
            Task.Run(()=>{
                try{link.SendUpdate(File.ReadAllBytes(Application.ExecutablePath));LogSafe("已向对方推送 TwinLink "+version+"，对方重启后生效。");}
                catch(Exception ex){LogSafe("推送更新未完成："+ex.Message);}
            });
        }
        void QueueClip(ClipContent content){
            if(!enabled||!streamActive||!clipText.Checked)return;
            SessionChannel channel=clipLink;if(channel==null)return;
            clipChain=clipChain.ContinueWith(previous=>{try{channel.Send(content);}catch(Exception ex){LogSafe("剪贴板发送未完成："+ex.Message);}});
        }
        void StopClip(){
            if(clipHost!=null){clipHost.Dispose();clipHost=null;}
            if(clipLink!=null){clipLink.Dispose();clipLink=null;}
        }
        public static string CopyWithoutOverwrite(string file,string target){
            if(!Directory.Exists(target))throw new DirectoryNotFoundException("目标文件夹不存在。");
            string name=Path.GetFileNameWithoutExtension(file),extension=Path.GetExtension(file);
            for(int i=0;i<10000;i++){string path=Path.Combine(target,name+(i==0?"":" ("+i+")")+extension);try{File.Copy(file,path,false);return path;}catch(IOException){if(!File.Exists(path))throw;}}
            throw new IOException("同名文件过多，无法生成新文件名。");
        }
    }
}
