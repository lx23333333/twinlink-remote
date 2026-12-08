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
        readonly Button toggle=new KawaiiButton(),cancelBtn=new KawaiiButton{Text="取消传输",Enabled=false,AutoSize=true,Margin=new Padding(6,0,0,0)};
        readonly Label state=new Label();
        readonly CheckBox copy=new CheckBox(),drag=new CheckBox(),clipText=new CheckBox(),limitSpeed=new CheckBox();
        CancellationTokenSource sendCancellation;
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=250};
        readonly System.Windows.Forms.Timer dragTimer=new System.Windows.Forms.Timer{Interval=60};
        readonly NativeFileDrop dropTarget;
        readonly DropCatcherForm catcher=new DropCatcherForm();
        readonly PullDragGhostForm pullGhost=new PullDragGhostForm();
        bool wasLeftDown,dragStartedOutside,dragStartedInsideMoonlight,dragBlockedForClick;
        string pullProbeId;
        string[] pullOfferNames;
        int pullOfferCount;
        readonly Dictionary<string,string[]> pendingPullPaths=new Dictionary<string,string[]>();
        DateTime catcherShownAt;
        string dropError,peerBuild;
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
        public event Action<string> ProgressChanged;
        public event Action<bool,bool> PrivacyReceived;
        public event Action<string> UpdateAvailable;
        public event Action<int,int> UpdateDownloadProgress;
        public event Action<string> UpdateReady;
        public event Action<string> UpdateFailed;
        DateTime streamStartUtc;
        string sessionPeer;
        ClipboardSync clipSync;
        SessionChannel clipLink;
        ClipHost clipHost;
        Task clipChain=Task.FromResult(true);
        public bool IsEnabled {get{return enabled;}}
        public void SetLive(bool live){if(live&&!streamActive)clipboardSequence=BridgeDesktop.GetClipboardSequenceNumber();streamActive=live;if(!live)HideCatcher();}
        public async Task StartAutomatic(string local,string other,string sessionKey,bool controller,string remoteBuild=null){peer.Text=other;secret.Text=sessionKey;outgoing=controller;sessionPeer=other;peerBuild=remoteBuild;await Start(local);}
        public void CloseAutomatic(){terminating=true;Stop();Close();}
        public void BindSession(string host){sessionPeer=Core.ValidateHost(host);if(enabled&&sessionPeer!=remote)Log("当前 Moonlight 连接与助手对方不同，暂停本机自动发送；接收仍然有效。");}
        public SessionFilesForm(string host,NotifyIcon sharedNotification=null) {
            ownsNotification=sharedNotification==null;notification=sharedNotification??new NotifyIcon{Icon=SystemIcons.Information,Text="TwinLink 文件同步"};
            dropTarget=new NativeFileDrop(()=>CanReceiveDrop(),paths=>{HideCatcher();BeginInvoke((Action)(async()=>{if(CanReceiveDrop())await Send(paths,"drop");}));});
            dropTarget.DragExited+=()=>RunOnUi(()=>HideCatcher());
            Text="TwinLink · 文件状态";Font=new Font("Microsoft YaHei UI",10);ClientSize=new Size(1065,520);MinimumSize=new Size(1040,480);StartPosition=FormStartPosition.CenterParent;BackColor=Color.FromArgb(243,246,251);
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=1,RowCount=4};Controls.Add(layout);
            foreach(int h in new[]{76,50,40})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text="文件复制、剪贴板与拖拽都随远程连接自动启用，无需口令或单独开启。\nCtrl+C 复制文件或文本后，等待就绪通知即可在对方 Ctrl+V；截图可直接互粘。\n本窗口仅查看状态，关闭窗口不会停止远程会话的文件功能。"},0,0);
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};copy.Text="文件剪贴板";copy.Checked=true;copy.AutoSize=true;clipText.Text="文本与图片";clipText.Checked=true;clipText.AutoSize=true;drag.Text="拖入远程画面";drag.Checked=true;drag.AutoSize=true;limitSpeed.Text="远控限速保流畅";limitSpeed.Checked=true;limitSpeed.AutoSize=true;row.Controls.Add(copy);row.Controls.Add(clipText);row.Controls.Add(drag);row.Controls.Add(limitSpeed);toggle.Text="停止本次文件同步";toggle.AutoSize=true;toggle.Padding=new Padding(10,3,10,3);toggle.Click+=(s,e)=>{Stop();if(StopRequested!=null)StopRequested();};row.Controls.Add(toggle);cancelBtn.Padding=new Padding(10,3,10,3);cancelBtn.Click+=(s,e)=>{if(sendCancellation!=null)try{sendCancellation.Cancel();}catch{}};row.Controls.Add(cancelBtn);row.Controls.Add(MakeButton("清理缓存",()=>CleanCacheNow()));row.Controls.Add(MakeButton("复制日志",()=>Clipboard.SetText(output.TextLength==0?state.Text:output.Text)));layout.Controls.Add(row,0,1);
            state.Dock=DockStyle.Fill;state.Text="等待远程连接，连接后自动准备文件功能。";layout.Controls.Add(state,0,2);
            output.Multiline=true;output.ReadOnly=true;output.ScrollBars=ScrollBars.Vertical;output.Dock=DockStyle.Fill;output.BackColor=Color.White;layout.Controls.Add(output,0,3);
            timer.Tick+=async(s,e)=>await Tick();
            dragTimer.Tick+=(s,e)=>UpdateDropTarget();
            FormClosing+=(s,e)=>{if(!terminating){e.Cancel=true;Hide();return;}if(sending||polling||starting){e.Cancel=true;closing=true;Stop();state.Text="正在停止，请等待当前文件处理结束…";}else Stop();};
            FormClosed+=(s,e)=>{timer.Dispose();dragTimer.Dispose();HideCatcher();HidePullGhost();dropTarget.Dispose();catcher.Dispose();pullGhost.Dispose();StopClip();if(clipSync!=null){clipSync.Dispose();clipSync=null;}if(ownsNotification)notification.Dispose();if(lifetime!=null)lifetime.Dispose();};
            try{clipSync=new ClipboardSync();clipSync.CanSend=_=>enabled&&streamActive&&clipText.Checked&&clipLink!=null;clipSync.LocalChanged+=QueueClip;}catch(Exception ex){clipSync=null;Log("剪贴板同步未启用："+ex.Message);}
            Log("双方保持新版 TwinLink 运行即可。支持文件和文件夹（自动打包解压），每批最多 256 项 / 10 GB。");
            Log("文本、网页富文本与图片在远程画面建立后自动双向同步；已处理的临时传输包会自动清理。");
            var ensureHandle=Handle;
            Theme.Apply(this);output.BorderStyle=BorderStyle.None;output.BackColor=Color.White;state.ForeColor=Theme.Pink;
        }
        Button MakeButton(string text,Action action){var b=new KawaiiButton{Text=text,AutoSize=true,Padding=new Padding(10,3,10,3),Margin=new Padding(6,0,0,0)};b.Click+=(s,e)=>{try{action();}catch(Exception ex){Log(ex.Message);}};return b;}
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
                foreach(string path in Directory.GetFiles(inbox,"TwinLink-*.tlbridge")){
                    visited.Add(path);
                    try{if(DateTime.UtcNow-File.GetLastWriteTimeUtc(path)>TimeSpan.FromMinutes(15))HostHelpers.TryDeleteFile(path);}catch{}
                }
                clipboardSequence=BridgeDesktop.GetClipboardSequenceNumber();if(lifetime!=null)lifetime.Dispose();lifetime=new CancellationTokenSource();enabled=true;notification.Visible=true;timer.Start();dragTimer.Start();peer.ReadOnly=secret.ReadOnly=true;toggle.Text="停止本次文件同步";StartClip();
                state.Text="已自动准备："+self+" ↔ "+remote+"；随远程会话开始和结束。";Log(state.Text);
            } finally {starting=false;toggle.Enabled=true;if(closing)BeginInvoke((Action)(()=>Close()));}
        }
        void Stop(){enabled=false;streamActive=false;timer.Stop();dragTimer.Stop();HideCatcher();HidePullGhost();pendingPullPaths.Clear();dropTarget.Detach();StopClip();if(ownsNotification)notification.Visible=false;if(lifetime!=null)lifetime.Cancel();if(sessionLock!=null){sessionLock.Dispose();sessionLock=null;}toggle.Enabled=false;state.Text="本次文件同步已停止，重新连接远程桌面后会自动恢复。";}
        async Task Tick(){
            if(!enabled||!streamActive||polling)return;polling=true;
            try {
                bool bound=!outgoing||(sessionPeer==remote&&BridgeDesktop.HasStreamWindow());
                foreach(string path in Directory.GetFiles(inbox,"TwinLink-*.tlbridge").Where(p=>!visited.Contains(p)).OrderBy(p=>Path.GetFileName(p).Contains("-begin-drop-")?0:1).Take(128)) {
                    if(!enabled)break;if(visited.Contains(path))continue;
                    try{await Receive(path);visited.Add(path);}
                    catch(OperationCanceledException){break;}
                    catch(Exception ex){int n;retries.TryGetValue(path,out n);retries[path]=++n;if(n>=160){visited.Add(path);Log("未处理文件包："+ex.Message);}}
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
        void HideCatcher(){if(catcher!=null&&!catcher.IsDisposed&&catcher.Visible)catcher.Hide();}
        void HidePullGhost(){if(pullGhost!=null&&!pullGhost.IsDisposed&&pullGhost.Visible)pullGhost.Hide();}
        void ResetPullState(bool notifyCancel){
            string id=pullProbeId;
            pullProbeId=null;pullOfferNames=null;pullOfferCount=0;
            HidePullGhost();
            if(notifyCancel&&!String.IsNullOrEmpty(id)){
                SessionChannel link=clipLink;
                if(link!=null)Task.Run(()=>{try{link.SendPullDragCommit(id,true);}catch{}});
            }
        }
        void UpdateDropTarget(){
            try{
                if(!CanReceiveDrop()){HideCatcher();ResetPullState(true);wasLeftDown=false;dragStartedOutside=false;dragStartedInsideMoonlight=false;return;}
                if(dropTarget.Window!=catcher.Handle)dropTarget.Attach(catcher.Handle);
                bool leftDown=BridgeDesktop.LeftButtonDown();
                Rectangle? bounds=BridgeDesktop.MoonlightBounds();
                Point cursor=Cursor.Position;
                bool insideMoonlight=bounds!=null&&bounds.Value.Contains(cursor);

                if(leftDown&&!wasLeftDown){
                    IntPtr fg=BridgeDesktop.GetForegroundWindow();
                    bool fgIsMoonlight=BridgeDesktop.IsMoonlight(fg);
                    dragStartedOutside=fg!=catcher.Handle&&!fgIsMoonlight&&!insideMoonlight;
                    dragStartedInsideMoonlight=fgIsMoonlight&&insideMoonlight&&SupportsPullDrag();
                    dragBlockedForClick=false;
                    ResetPullState(false);
                }
                if(!leftDown&&wasLeftDown){
                    // 松手瞬间：如果正在从被控端拖出文件且松手在 Moonlight 外部，锁定控制端落点目录并提交拉取！
                    if(dragStartedInsideMoonlight&&!String.IsNullOrEmpty(pullProbeId)&&pullOfferCount>0&&!insideMoonlight){
                        string commitId=pullProbeId;
                        string targetFolder=BridgeDesktop.FolderAtPoint(cursor)??"";
                        dropFolders[commitId]=targetFolder;
                        Log(String.IsNullOrEmpty(targetFolder)
                            ?"已松手拉取对方文件（"+pullOfferCount+" 项）：收到后将自动放入本机剪贴板并存桌面「TwinLink接收」。"
                            :"已松手拉取对方文件（"+pullOfferCount+" 项），目标目录："+targetFolder);
                        pullProbeId=null;pullOfferNames=null;pullOfferCount=0;
                        HidePullGhost();
                        SessionChannel link=clipLink;
                        if(link!=null)Task.Run(()=>{try{link.SendPullDragCommit(commitId,false);}catch(Exception ex){LogSafe("拉取文件指令未送达："+ex.Message);}});
                    }else if(!String.IsNullOrEmpty(pullProbeId)){
                        ResetPullState(true);
                    }
                    dragStartedOutside=false;dragStartedInsideMoonlight=false;dragBlockedForClick=false;
                    if(!dropTarget.HasActiveDrag)HideCatcher();
                    wasLeftDown=false;
                    return;
                }
                wasLeftDown=leftDown;

                // 方向 1：被控端 → 控制端（窗口模式拖出 Moonlight 边界）
                if(leftDown&&dragStartedInsideMoonlight){
                    HideCatcher();
                    if(bounds!=null&&!insideMoonlight){
                        if(pullProbeId==null){
                            pullProbeId=Guid.NewGuid().ToString("N");
                            pullOfferCount=0;pullOfferNames=null;
                            string probeId=pullProbeId;
                            SessionChannel link=clipLink;
                            if(link!=null)Task.Run(()=>{try{link.SendPullDragProbe(probeId);}catch{}});
                        }else if(pullOfferCount>0){
                            string hoverFolder=BridgeDesktop.FolderAtPoint(cursor);
                            pullGhost.UpdateBadge(pullOfferNames,pullOfferCount,hoverFolder,cursor);
                        }
                    }else{
                        HidePullGhost();
                    }
                    return;
                }

                // 方向 2：控制端 → 被控端（从控制端文件夹/桌面拖入 Moonlight）
                HidePullGhost();
                if(!leftDown||!dragStartedOutside||dragBlockedForClick){HideCatcher();return;}
                if(bounds==null||!insideMoonlight){
                    if(!dropTarget.HasActiveDrag)HideCatcher();
                    return;
                }
                catcher.Bounds=bounds.Value;
                if(!catcher.Visible){catcher.Show();catcherShownAt=DateTime.UtcNow;}
                else if(!dropTarget.HasActiveDrag&&(DateTime.UtcNow-catcherShownAt).TotalMilliseconds>280){
                    HideCatcher();dragBlockedForClick=true;
                }
                dropError=null;
            }catch(Exception ex){if(dropError!=ex.Message){Log(ex.Message);dropError=ex.Message;}}
        }
        bool SupportsPullDrag(){
            if(clipLink==null||String.IsNullOrEmpty(peerBuild))return false;
            try{return new Version(peerBuild).CompareTo(new Version(1,7,0))>=0;}catch{return false;}
        }
        bool SupportsDirectFileChannel(){
            if(clipLink==null||String.IsNullOrEmpty(peerBuild))return false;
            try{return new Version(peerBuild).CompareTo(new Version(1,5,3))>=0;}catch{return false;}
        }
        bool SupportsChunkedStream(){
            if(clipLink==null||String.IsNullOrEmpty(peerBuild))return false;
            try{return new Version(peerBuild).CompareTo(new Version(1,6,0))>=0;}catch{return false;}
        }
        bool SupportsInteractiveUpdate(){
            if(clipLink==null||String.IsNullOrEmpty(peerBuild))return false;
            try{return new Version(peerBuild).CompareTo(new Version(1,6,3))>=0;}catch{return false;}
        }
        void ReportTransferProgress(string label,long done,long total){
            if(total<=0)return;
            int pct=(int)Math.Min(100,Math.Max(0,(done*100L)/total));
            double sec=Math.Max(0.1,(DateTime.UtcNow-streamStartUtc).TotalSeconds);
            double mbps=(done/(1024.0*1024.0))/sec;
            string text=label+" "+pct+"%（"+HostHelpers.FormatBytes(done)+" / "+HostHelpers.FormatBytes(total)+" · "+mbps.ToString("0.0")+" MB/s）";
            RunOnUi(()=>{
                state.Text=text;
                var h=ProgressChanged;if(h!=null)try{h(done>=total?"":text);}catch{}
            });
        }
        public void SendPrivacy(bool shield,bool mute){
            SessionChannel link=clipLink;
            if(link==null)throw new InvalidOperationException("当前会话通道尚未就绪，请确认两端均已运行新版 TwinLink。");
            Task.Run(()=>{try{link.SendPrivacy(shield,mute);}catch(Exception ex){LogSafe("隐私模式指令未送达："+ex.Message);}});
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
                SessionChannel link=clipLink;
                long len=new FileInfo(packet).Length;
                if(link!=null&&SupportsChunkedStream()){
                    try{
                        streamStartUtc=DateTime.UtcNow;
                        int cap=(streamActive&&limitSpeed.Checked)?25:0;
                        await Task.Run(()=>link.SendFileStream(packet,(done,total)=>ReportTransferProgress("正在发送",done,total),cap,token));
                        return;
                    }catch(OperationCanceledException){throw;}catch{}
                }
                if(link!=null&&SupportsDirectFileChannel()&&len<SessionChannel.MaxFileFrame-1024){
                    try{
                        await Task.Run(()=>link.SendFilePacket(File.ReadAllBytes(packet)));
                        return;
                    }catch{}
                }
                var result=await FileTransfer.Run(executable,FileTransfer.SendArgs(destination,packet),token);if(result.ExitCode!=0)throw new IOException("文件请求发送失败："+result.Output);
            }finally{try{File.Delete(packet);}catch{}}
        }
        async Task Send(string[] paths,string action,string explicitId=null){
            if(sending){Log("正在传输，请等待完成后重试复制或拖拽。");return;}if(!enabled)return;sending=true;cancelBtn.Enabled=true;HideCatcher();
            if(sendCancellation!=null)sendCancellation.Dispose();
            sendCancellation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            string tempZipDir=Path.Combine(Core.Home,"session-outbox","zip-"+Guid.NewGuid().ToString("N"));
            try {
                var token=sendCancellation.Token;string id=String.IsNullOrEmpty(explicitId)?Guid.NewGuid().ToString("N"):explicitId;
                if(paths.Any(p=>!File.Exists(p)&&!Directory.Exists(p)))throw new ArgumentException("所选文件或文件夹不存在。");
                bool hasDir=paths.Any(p=>Directory.Exists(p));
                if(hasDir)Log("检测到文件夹，正在自动打包准备发送…");
                bool[] isDir=null;
                string[] prepared=await Task.Run(()=>BridgePacket.PrepareTransferItems(paths,tempZipDir,out isDir));
                token.ThrowIfCancellationRequested();
                if(action=="drop"&&String.IsNullOrEmpty(explicitId))await SendPacket(BridgePacket.Message(id,self,remote,"begin-drop"),new string[0],token);
                string notice="正在同步 "+paths.Length+" 个"+(hasDir?"项目（含文件夹）":"文件")+"，等待对端确认…";
                Log(notice);
                if(notification.Visible&&action=="clipboard")notification.ShowBalloonTip(3000,"TwinLink 正在同步文件",notice,ToolTipIcon.Info);
                await SendPacket(BridgePacket.Message(id,self,remote,action),prepared,token,isDir);
                Log("文件包已送达，等待对端准备剪贴板 / 复制结果。");
            }catch(OperationCanceledException){state.Text="本次文件传输已取消。";Log(state.Text);var h=ProgressChanged;if(h!=null)try{h("");}catch{};}catch(Exception ex){Log("文件发送未完成："+ex.Message);}finally{cancelBtn.Enabled=false;try{if(Directory.Exists(tempZipDir))Directory.Delete(tempZipDir,true);}catch{}sending=false;if(!enabled&&!polling)toggle.Enabled=true;if(closing&&!polling)Close();}
        }
        async Task Receive(string packet){
            var token=lifetime.Token;byte[] activeKey=key;string expected=remote,local=self;
            var message=await Task.Run(()=>BridgePacket.Read(packet,expected,local,activeKey,null));token.ThrowIfCancellationRequested();
            string identity=message.Id+"-"+message.Action;if(seen.Contains(identity)){HostHelpers.TryDeleteFile(packet);return;}
            if(message.Action=="ack"||message.Action=="error"){Log((message.Action=="ack"?"对端确认：":"对端未完成：")+message.Detail);seen.Add(identity);HostHelpers.TryDeleteFile(packet);return;}
            if(message.Action=="begin-drop") {
                string folder=BridgeDesktop.CurrentFolderOrNull()??"";
                dropFolders[message.Id]=folder;
                Log(String.IsNullOrEmpty(folder)?"拖拽目标：当前前台非文件夹，收到后将自动放入剪贴板供直接 Ctrl+V。":"已锁定拖拽目标文件夹："+folder);
                seen.Add(identity);HostHelpers.TryDeleteFile(packet);return;
            }
            string cacheRoot=Path.Combine(Core.Home,"session-cache");Directory.CreateDirectory(cacheRoot);
            string done=Path.Combine(cacheRoot,message.Id+".done");if(File.Exists(done)){HostHelpers.TryDeleteFile(packet);return;}
            var reply=BridgePacket.Message(message.Id,self,remote,"ack");
            try {
                string target=null;
                if(message.Action=="drop"){
                    bool hadPreset=dropFolders.TryGetValue(message.Id,out target);
                    if(!hadPreset&&String.IsNullOrEmpty(target))target=BridgeDesktop.CurrentFolderOrNull();
                }
                string directory=Path.Combine(cacheRoot,message.Id+"-"+Guid.NewGuid().ToString("N"));
                await Task.Run(()=>BridgePacket.Read(packet,expected,local,activeKey,directory));token.ThrowIfCancellationRequested();
                var clipList=new StringCollection();
                bool hasValidTarget=message.Action=="drop"&&!String.IsNullOrEmpty(target)&&Directory.Exists(target);
                string saveDir=target;
                if(message.Action=="drop"&&!hasValidTarget){
                    try{
                        saveDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"TwinLink接收");
                        Directory.CreateDirectory(saveDir);
                    }catch{saveDir=null;}
                }
                foreach(var item in message.Files){
                    string extracted=Path.Combine(directory,item.Name);
                    if(item.IsDirectory){
                        if(!String.IsNullOrEmpty(saveDir)&&Directory.Exists(saveDir)){
                            string copiedDir=await Task.Run(()=>BridgePacket.ExtractFolderWithoutOverwrite(extracted,saveDir,item.Name));
                            HostHelpers.TryDeleteFile(extracted);
                            clipList.Add(copiedDir);
                        }else{
                            string folderPath=await Task.Run(()=>BridgePacket.ExtractFolderWithoutOverwrite(extracted,directory,item.Name));
                            HostHelpers.TryDeleteFile(extracted);
                            clipList.Add(folderPath);
                        }
                    }else{
                        if(!String.IsNullOrEmpty(saveDir)&&Directory.Exists(saveDir)){
                            string copiedFile=CopyWithoutOverwrite(extracted,saveDir);
                            clipList.Add(copiedFile);
                        }else{
                            clipList.Add(extracted);
                        }
                    }
                }
                Clipboard.SetFileDropList(clipList);clipboardSequence=BridgeDesktop.GetClipboardSequenceNumber();
                if(message.Action=="clipboard") {
                    reply.Detail="剪贴板就绪："+clipList.Count+" 个项目，现在可以在目标文件夹或聊天窗口按 Ctrl+V。";
                }else if(hasValidTarget) {
                    reply.Detail="已复制 "+clipList.Count+" 个项目到 "+target+"（同时已放入剪贴板，可直接 Ctrl+V）。";
                }else {
                    reply.Detail="剪贴板就绪：已将拖入的 "+clipList.Count+" 个项目放入对方剪贴板并存入桌面「TwinLink接收」，可在微信/聊天框直接 Ctrl+V！";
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
            channel.UpdateOffered+=(ver,size)=>RunOnUi(()=>{
                string msg="对方推送了新版 TwinLink "+ver+"（"+HostHelpers.FormatBytes(size)+"），点击主界面「⬆ 更新」图标即可一键更新并自动重启！";
                Log(msg);
                if(notification.Visible)notification.ShowBalloonTip(8000,"TwinLink 有新版本可更新 ♡",msg,ToolTipIcon.Info);
                var h=UpdateAvailable;if(h!=null)h(ver);
            });
            channel.UpdateRequested+=()=>{
                Task.Run(()=>{
                    try{
                        channel.SendUpdateChunks(File.ReadAllBytes(Application.ExecutablePath));
                        LogSafe("已响应对方更新请求，已发送 TwinLink "+Core.Build+" 更新包。");
                    }catch(Exception ex){LogSafe("响应更新请求未完成："+ex.Message);}
                });
            };
            channel.UpdateProgress+=(done,total)=>RunOnUi(()=>{var h=UpdateDownloadProgress;if(h!=null)h(done,total);});
            channel.FileReceived+=packet=>RunOnUi(()=>{var _=ReceiveDirectPacket(packet);});
            channel.FileProgress+=(done,total)=>{if(streamStartUtc==DateTime.MinValue)streamStartUtc=DateTime.UtcNow;ReportTransferProgress("正在接收",done,total);if(done>=total)streamStartUtc=DateTime.MinValue;};
            channel.FileStreamReceived+=streamPath=>RunOnUi(()=>{var _=ReceiveStreamedFile(streamPath);});
            channel.PrivacyReceived+=(shield,mute)=>RunOnUi(()=>{var h=PrivacyReceived;if(h!=null)h(shield,mute);});
            channel.PullDragProbed+=probeId=>RunOnUi(()=>HandleRemotePullProbe(channel,probeId));
            channel.PullDragOffered+=(probeId,names,count)=>RunOnUi(()=>{
                if(probeId!=pullProbeId)return;
                pullOfferNames=names;pullOfferCount=count;
                if(count>0&&dragStartedInsideMoonlight&&BridgeDesktop.LeftButtonDown()){
                    Rectangle? b=BridgeDesktop.MoonlightBounds();
                    Point c=Cursor.Position;
                    if(b!=null&&!b.Value.Contains(c))pullGhost.UpdateBadge(names,count,BridgeDesktop.FolderAtPoint(c),c);
                }
            });
            channel.PullDragCommitted+=(probeId,cancel)=>RunOnUi(()=>HandleRemotePullCommit(probeId,cancel));
            channel.Closed+=reason=>RunOnUi(()=>{if(clipLink==channel)clipLink=null;Log("剪贴板通道已结束："+reason);});
            Log("剪贴板与流式文件通道已就绪：文本、截图、文件与文件夹均可自动双向直传与双向互拖。");
        }
        void HandleRemotePullProbe(SessionChannel channel,string probeId){
            if(!enabled||!streamActive||outgoing||!drag.Checked||sending||String.IsNullOrEmpty(probeId))return;
            string[] selected=BridgeDesktop.SelectedShellItems();
            if(selected.Length>0){
                pendingPullPaths[probeId]=selected;
                string[] names=selected.Take(3).Select(p=>Path.GetFileName(p.TrimEnd('\\','/'))).ToArray();
                Task.Run(()=>{try{channel.SendPullDragOffer(probeId,names,selected.Length);}catch{}});
            }else{
                Task.Run(()=>{try{channel.SendPullDragOffer(probeId,new string[0],0);}catch{}});
            }
        }
        void HandleRemotePullCommit(string probeId,bool cancel){
            string[] paths;
            if(String.IsNullOrEmpty(probeId)||!pendingPullPaths.TryGetValue(probeId,out paths))return;
            pendingPullPaths.Remove(probeId);
            if(cancel||!enabled||!streamActive||sending||paths.Length==0)return;
            BridgeDesktop.CancelActiveDrag();
            Log("响应对方反向拖出请求：准备发送 "+paths.Length+" 个项目…");
            var _=Send(paths,"drop",probeId);
        }
        async Task ReceiveStreamedFile(string streamPath){
            if(!enabled||String.IsNullOrEmpty(streamPath)||!File.Exists(streamPath))return;
            try{await Receive(streamPath);}
            catch(Exception ex){Log("流式文件包处理未完成："+ex.Message);}
            finally{HostHelpers.TryDeleteFile(streamPath);}
        }
        async Task ReceiveDirectPacket(byte[] packetBytes){
            if(!enabled||packetBytes==null||packetBytes.Length==0)return;
            string dir=Path.Combine(Core.Home,"session-cache");Directory.CreateDirectory(dir);
            string tempPacket=Path.Combine(dir,"direct-"+Guid.NewGuid().ToString("N")+".tlbridge");
            try{
                await Task.Run(()=>File.WriteAllBytes(tempPacket,packetBytes));
                await Receive(tempPacket);
            }catch(Exception ex){Log("直传文件包处理未完成："+ex.Message);}
            finally{HostHelpers.TryDeleteFile(tempPacket);}
        }
        void ApplyClip(ClipContent content){
            if(!enabled||!streamActive||!clipText.Checked)return;
            if(clipSync==null)return;
            try{clipSync.Apply(content);}catch(Exception ex){Log("剪贴板写入未完成："+ex.Message);}
        }
        // 更新包落地校验后，通知主界面显示更新图标或在进度窗口中自动重启切换为新版。
        void ApplyUpdate(byte[] package){
            if(!enabled)return;
            try{
                Version version=Updater.Stage(package);
                string verText=version.ToString(3);
                string message="TwinLink "+verText+" 已下载校验完毕，点击「⬆ 更新」图标即可自动重启切换为新版！";
                Log(message);
                if(notification.Visible)notification.ShowBalloonTip(8000,"TwinLink 更新已就绪 ♡",message,ToolTipIcon.Info);
                if(state!=null)state.Text=message;
                var h=UpdateReady;if(h!=null)h(verText);
            }catch(Exception ex){
                Log("更新包未应用："+ex.Message);
                var fh=UpdateFailed;if(fh!=null)fh(ex.Message);
            }
        }
        // 被推送端点击更新图标后主动拉取分块更新包，实时驱动进度条。
        public void RequestUpdate(){
            SessionChannel channel=clipLink;
            if(channel==null)throw new InvalidOperationException("当前会话通道未连接，无法拉取更新包。");
            Task.Run(()=>{
                try{channel.SendUpdateRequest();}
                catch(Exception ex){RunOnUi(()=>{var fh=UpdateFailed;if(fh!=null)fh("请求更新失败："+ex.Message);});}
            });
        }
        // 把本机新版推送给对方：对方 >= 1.6.3 时先发更新通知点亮对方更新图标，由对方点击后显示进度条并自动重启；旧版直接发整包。
        public void PushBuild(){
            SessionChannel channel=clipLink;
            if(channel==null)throw new InvalidOperationException("更新随远程会话推送，当前通道尚未就绪，请稍后重试。");
            SessionChannel link=channel;string version=Core.Build;bool interactive=SupportsInteractiveUpdate();
            Task.Run(()=>{
                try{
                    if(interactive){
                        int bytes=(int)new FileInfo(Application.ExecutablePath).Length;
                        link.SendUpdateOffer(version,bytes);
                        LogSafe("已通知对方有新版 TwinLink "+version+"，对方主界面已亮起「⬆ 更新」图标，点击后即可看进度条并自动重启升级。");
                    }else{
                        link.SendUpdate(File.ReadAllBytes(Application.ExecutablePath));
                        LogSafe("已向对方推送 TwinLink "+version+"，对方重启后生效。");
                    }
                }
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
