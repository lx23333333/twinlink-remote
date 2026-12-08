using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TwinLink {
    public class ClipHello { public int Version=1; public string Nonce; public string Mac; }
    // 会话内数据通道：一条 TCP 连接双向推送，帧格式 = 4 字节大端长度 + 1 字节类型 + 载荷。
    // 目前承载两类载荷：剪贴板快照（Clip）与更新包（Update）。握手用本次会话的一次性密钥做 HMAC 校验。
    public class SessionChannel : IDisposable {
        public const int MaxFrame=20*1024*1024;
        public const int MaxFileFrame=64*1024*1024;
        public const int ChunkSize=64*1024;
        const byte Hello=1,Ok=3,Clip=4,Bye=5,Update=6,FilePacket=7,FileChunkStart=8,FileChunkData=9,FileChunkEnd=10,PrivacyCommand=11,FileChunkAbort=12,UpdateOffer=13,UpdateRequest=14,UpdateChunk=15,PullDragProbe=16,PullDragOffer=17,PullDragCommit=18;
        readonly TcpClient client;
        readonly NetworkStream stream;
        readonly object sendGate=new object();
        bool closed,disposed;
        string activeStreamId,activeStreamPath;
        FileStream activeStream;
        long activeStreamTotal,activeStreamReceived;
        DateTime lastProgressReport;
        MemoryStream pendingUpdateBuffer;
        int pendingUpdateTotal;
        public event Action<ClipContent> Received;
        public event Action<byte[]> UpdateReceived;
        public event Action<string,int> UpdateOffered;
        public event Action UpdateRequested;
        public event Action<int,int> UpdateProgress;
        public event Action<byte[]> FileReceived;
        public event Action<string> FileStreamReceived;
        public event Action<long,long> FileProgress;
        public event Action<bool,bool> PrivacyReceived;
        public event Action<string> PullDragProbed;
        public event Action<string,string[],int> PullDragOffered;
        public event Action<string,bool> PullDragCommitted;
        public event Action<string> Closed;
        SessionChannel(TcpClient socket){client=socket;stream=socket.GetStream();}
        public static string Mac(byte[] key,string nonce){
            using(var mac=new HMACSHA256(key))return Convert.ToBase64String(mac.ComputeHash(Encoding.UTF8.GetBytes("twinlink-clip|"+nonce)));
        }
        public static SessionChannel Open(string self,string peer,int port,byte[] key,int timeout){
            var socket=new TcpClient(AddressFamily.InterNetwork);socket.NoDelay=true;
            try{
                socket.Client.Bind(new IPEndPoint(IPAddress.Parse(self),0));
                IAsyncResult connecting=socket.BeginConnect(peer,port,null,null);
                if(!connecting.AsyncWaitHandle.WaitOne(timeout))throw new TimeoutException("剪贴板通道连接超时。");
                socket.EndConnect(connecting);socket.ReceiveTimeout=timeout;socket.SendTimeout=timeout;
                var channel=new SessionChannel(socket);
                string nonce=Guid.NewGuid().ToString("N");
                var hello=new ClipHello{Version=1,Nonce=nonce,Mac=Mac(key,nonce)};
                channel.Write(Hello,Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(hello)));
                byte[] reply=channel.ReadFrame(1024);
                if(reply[0]!=Ok)throw new InvalidDataException("对方未接受剪贴板通道。");
                socket.ReceiveTimeout=0;socket.SendTimeout=0;channel.Start();return channel;
            }catch{socket.Close();throw;}
        }
        public static SessionChannel Accept(TcpClient socket,byte[] key,int timeout){
            socket.NoDelay=true;socket.ReceiveTimeout=timeout;socket.SendTimeout=timeout;
            var channel=new SessionChannel(socket);
            try{
                byte[] frame=channel.ReadFrame(16384);
                if(frame[0]!=Hello)throw new InvalidDataException("剪贴板通道握手无效。");
                var hello=new JavaScriptSerializer().Deserialize<ClipHello>(Encoding.UTF8.GetString(frame,1,frame.Length-1));
                if(hello==null||hello.Version!=1||String.IsNullOrEmpty(hello.Nonce)||String.IsNullOrEmpty(hello.Mac))throw new InvalidDataException("剪贴板通道握手无效。");
                if(!String.Equals(hello.Mac,Mac(key,hello.Nonce),StringComparison.Ordinal))throw new InvalidDataException("剪贴板通道校验失败。");
                channel.Write(Ok,new byte[0]);socket.ReceiveTimeout=0;socket.SendTimeout=0;channel.Start();return channel;
            }catch{channel.Dispose();throw;}
        }
        void Start(){Task.Factory.StartNew(Pump,TaskCreationOptions.LongRunning);}
        void Pump(){
            string reason="对方已停止剪贴板同步。";
            try{
                while(!closed){
                    byte[] frame=ReadFrame(MaxFileFrame);
                    if(frame[0]==Clip){var handler=Received;if(handler!=null)handler(Decode(frame,1,frame.Length-1));}
                    else if(frame[0]==Update){byte[] package=new byte[frame.Length-1];Buffer.BlockCopy(frame,1,package,0,package.Length);var handler=UpdateReceived;if(handler!=null)handler(package);}
                    else if(frame[0]==FilePacket){byte[] packet=new byte[frame.Length-1];Buffer.BlockCopy(frame,1,packet,0,packet.Length);var handler=FileReceived;if(handler!=null)handler(packet);}
                    else if(frame[0]==FileChunkStart)HandleChunkStart(frame);
                    else if(frame[0]==FileChunkData)HandleChunkData(frame);
                    else if(frame[0]==FileChunkEnd)HandleChunkEnd(frame);
                    else if(frame[0]==FileChunkAbort)AbortActiveStream();
                    else if(frame[0]==PrivacyCommand){if(frame.Length>=3){var handler=PrivacyReceived;if(handler!=null)handler(frame[1]!=0,frame[2]!=0);}}
                    else if(frame[0]==UpdateOffer)HandleUpdateOffer(frame);
                    else if(frame[0]==UpdateRequest){var handler=UpdateRequested;if(handler!=null)handler();}
                    else if(frame[0]==UpdateChunk)HandleUpdateChunk(frame);
                    else if(frame[0]==PullDragProbe)HandlePullDragProbe(frame);
                    else if(frame[0]==PullDragOffer)HandlePullDragOffer(frame);
                    else if(frame[0]==PullDragCommit)HandlePullDragCommit(frame);
                    else if(frame[0]==Bye)break;
                }
            }catch(ObjectDisposedException){}catch(IOException){}catch(Exception ex){reason=ex.Message;}
            finally{AbortActiveStream();Close();var handler=Closed;if(handler!=null)try{handler(reason);}catch{}}
        }
        public void Send(ClipContent content){
            if(content==null)return;
            Write(Clip,Encode(content));
        }
        public void SendUpdate(byte[] package){
            if(package==null||package.Length==0)throw new ArgumentException("更新包为空。");
            if(package.Length>MaxFrame-1)throw new InvalidDataException("更新包超过通道上限。");
            Write(Update,package);
        }
        public void SendUpdateOffer(string version,int totalBytes){
            byte[] json=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new{version=version??"",size=totalBytes}));
            Write(UpdateOffer,json);
        }
        public void SendUpdateRequest(){
            Write(UpdateRequest,new byte[0]);
        }
        // 分块推送更新包（32KB/块），便于被推送端实时展示平滑更新进度条。
        public void SendUpdateChunks(byte[] package){
            if(package==null||package.Length==0)throw new ArgumentException("更新包为空。");
            if(package.Length>MaxFrame-1)throw new InvalidDataException("更新包超过通道上限。");
            const int slice=32*1024;
            int total=package.Length;
            for(int offset=0;offset<total;offset+=slice){
                int count=Math.Min(slice,total-offset);
                byte[] payload=new byte[8+count];
                Buffer.BlockCopy(BitConverter.GetBytes(IPAddress.HostToNetworkOrder(offset)),0,payload,0,4);
                Buffer.BlockCopy(BitConverter.GetBytes(IPAddress.HostToNetworkOrder(total)),0,payload,4,4);
                Buffer.BlockCopy(package,offset,payload,8,count);
                Write(UpdateChunk,payload);
            }
        }
        void HandleUpdateOffer(byte[] frame){
            try{
                var data=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(Encoding.UTF8.GetString(frame,1,frame.Length-1));
                if(data==null)return;
                string ver=data.ContainsKey("version")?Convert.ToString(data["version"]):"";
                int size=data.ContainsKey("size")?Convert.ToInt32(data["size"]):0;
                var handler=UpdateOffered;if(handler!=null)handler(ver,size);
            }catch{}
        }
        void HandleUpdateChunk(byte[] frame){
            if(frame.Length<=9)return;
            int offset=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(frame,1));
            int total=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(frame,5));
            int count=frame.Length-9;
            if(total<=0||total>MaxFrame-1||offset<0||offset+count>total)return;
            if(offset==0||pendingUpdateBuffer==null||pendingUpdateTotal!=total){
                if(pendingUpdateBuffer!=null)pendingUpdateBuffer.Dispose();
                pendingUpdateBuffer=new MemoryStream(total);
                pendingUpdateTotal=total;
            }
            if(pendingUpdateBuffer.Length!=offset)return;
            pendingUpdateBuffer.Write(frame,9,count);
            int received=(int)pendingUpdateBuffer.Length;
            var prog=UpdateProgress;if(prog!=null)try{prog(received,total);}catch{}
            if(received==total){
                byte[] complete=pendingUpdateBuffer.ToArray();
                pendingUpdateBuffer.Dispose();pendingUpdateBuffer=null;pendingUpdateTotal=0;
                var handler=UpdateReceived;if(handler!=null)handler(complete);
            }
        }
        public void SendFilePacket(byte[] packet){
            if(packet==null||packet.Length==0)throw new ArgumentException("文件包为空。");
            if(packet.Length>MaxFileFrame-1)throw new InvalidDataException("文件包超过直传通道上限。");
            Write(FilePacket,packet,MaxFileFrame);
        }
        public void SendPrivacy(bool shield,bool mute){
            Write(PrivacyCommand,new byte[]{shield?(byte)1:(byte)0,mute?(byte)1:(byte)0});
        }
        public void SendPullDragProbe(string id){
            byte[] json=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new{id=id??""}));
            Write(PullDragProbe,json);
        }
        public void SendPullDragOffer(string id,string[] names,int count){
            byte[] json=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new{id=id??"",names=names??new string[0],count=count}));
            Write(PullDragOffer,json);
        }
        public void SendPullDragCommit(string id,bool cancel){
            byte[] json=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new{id=id??"",cancel=cancel}));
            Write(PullDragCommit,json);
        }
        void HandlePullDragProbe(byte[] frame){
            try{
                var data=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(Encoding.UTF8.GetString(frame,1,frame.Length-1));
                string id=(data!=null&&data.ContainsKey("id"))?Convert.ToString(data["id"]):"";
                var h=PullDragProbed;if(h!=null)h(id);
            }catch{}
        }
        void HandlePullDragOffer(byte[] frame){
            try{
                var data=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(Encoding.UTF8.GetString(frame,1,frame.Length-1));
                if(data==null)return;
                string id=data.ContainsKey("id")?Convert.ToString(data["id"]):"";
                int count=data.ContainsKey("count")?Convert.ToInt32(data["count"]):0;
                var list=new System.Collections.Generic.List<string>();
                if(data.ContainsKey("names")&&data["names"] is System.Collections.IEnumerable){
                    foreach(object item in (System.Collections.IEnumerable)data["names"])list.Add(Convert.ToString(item));
                }
                var h=PullDragOffered;if(h!=null)h(id,list.ToArray(),count);
            }catch{}
        }
        void HandlePullDragCommit(byte[] frame){
            try{
                var data=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(Encoding.UTF8.GetString(frame,1,frame.Length-1));
                if(data==null)return;
                string id=data.ContainsKey("id")?Convert.ToString(data["id"]):"";
                bool cancel=data.ContainsKey("cancel")&&data["cancel"] is bool&&(bool)data["cancel"];
                var h=PullDragCommitted;if(h!=null)h(id,cancel);
            }catch{}
        }
        // 64KB 流式分块直传：支持最大 10GB 文件包，内存占用恒定，支持随时取消与远控期间自动限速（MB/s）。
        public void SendFileStream(string filePath,Action<long,long> progress=null,int maxMegabytesPerSec=0,CancellationToken token=default(CancellationToken)){
            var info=new FileInfo(filePath);
            if(!info.Exists)throw new FileNotFoundException("待发送文件包不存在。",filePath);
            long total=info.Length;
            if(total<=0||total>BridgePacket.MaxBytes+4*1024*1024)throw new InvalidDataException("文件包大小超出范围。");
            byte[] idBytes=Guid.NewGuid().ToByteArray();
            byte[] startPayload=new byte[24];
            Buffer.BlockCopy(idBytes,0,startPayload,0,16);
            byte[] lenBytes=BitConverter.GetBytes(IPAddress.HostToNetworkOrder(total));
            Buffer.BlockCopy(lenBytes,0,startPayload,16,8);
            Write(FileChunkStart,startPayload);
            long sent=0;
            DateTime startUtc=DateTime.UtcNow,lastReport=DateTime.MinValue;
            try{
                using(var fs=File.OpenRead(filePath)){
                    byte[] buf=new byte[ChunkSize];
                    int read;
                    while((read=fs.Read(buf,0,buf.Length))>0){
                        token.ThrowIfCancellationRequested();
                        if(closed)throw new IOException("通道已关闭。");
                        byte[] chunk=new byte[16+read];
                        Buffer.BlockCopy(idBytes,0,chunk,0,16);
                        Buffer.BlockCopy(buf,0,chunk,16,read);
                        Write(FileChunkData,chunk);
                        sent+=read;
                        if(maxMegabytesPerSec>0){
                            double expectedSec=sent/(maxMegabytesPerSec*1024.0*1024.0);
                            double actualSec=(DateTime.UtcNow-startUtc).TotalSeconds;
                            if(expectedSec>actualSec){
                                int sleepMs=(int)Math.Min(100,(expectedSec-actualSec)*1000.0);
                                if(sleepMs>2)Thread.Sleep(sleepMs);
                            }
                        }
                        if(progress!=null&&(sent==total||(DateTime.UtcNow-lastReport).TotalMilliseconds>=120)){
                            lastReport=DateTime.UtcNow;
                            try{progress(sent,total);}catch{}
                        }
                    }
                }
                Write(FileChunkEnd,idBytes);
            }catch(OperationCanceledException){
                try{Write(FileChunkAbort,idBytes);}catch{}
                throw;
            }
        }
        void HandleChunkStart(byte[] frame){
            if(frame.Length!=25)throw new InvalidDataException("分块起始帧无效。");
            AbortActiveStream();
            byte[] idBytes=new byte[16];Buffer.BlockCopy(frame,1,idBytes,0,16);
            long total=IPAddress.NetworkToHostOrder(BitConverter.ToInt64(frame,17));
            if(total<=0||total>BridgePacket.MaxBytes+4*1024*1024)throw new InvalidDataException("分块文件大小无效。");
            string dir=Path.Combine(Core.Home,"session-cache");Directory.CreateDirectory(dir);
            activeStreamId=new Guid(idBytes).ToString("N");
            activeStreamPath=Path.Combine(dir,"stream-"+activeStreamId+".tlbridge");
            activeStreamTotal=total;activeStreamReceived=0;lastProgressReport=DateTime.MinValue;
            activeStream=new FileStream(activeStreamPath,FileMode.Create,FileAccess.Write,FileShare.None);
        }
        void HandleChunkData(byte[] frame){
            if(frame.Length<=17||activeStream==null)return;
            byte[] idBytes=new byte[16];Buffer.BlockCopy(frame,1,idBytes,0,16);
            if(new Guid(idBytes).ToString("N")!=activeStreamId)return;
            int count=frame.Length-17;
            if(activeStreamReceived+count>activeStreamTotal){AbortActiveStream();throw new InvalidDataException("分块数据超出声明大小。");}
            activeStream.Write(frame,17,count);
            activeStreamReceived+=count;
            var p=FileProgress;
            if(p!=null&&(activeStreamReceived==activeStreamTotal||(DateTime.UtcNow-lastProgressReport).TotalMilliseconds>=150)){
                lastProgressReport=DateTime.UtcNow;
                try{p(activeStreamReceived,activeStreamTotal);}catch{}
            }
        }
        void HandleChunkEnd(byte[] frame){
            if(frame.Length!=17||activeStream==null)return;
            byte[] idBytes=new byte[16];Buffer.BlockCopy(frame,1,idBytes,0,16);
            if(new Guid(idBytes).ToString("N")!=activeStreamId)return;
            string completedPath=activeStreamPath;
            long received=activeStreamReceived,total=activeStreamTotal;
            try{activeStream.Flush();activeStream.Dispose();}catch{}
            activeStream=null;activeStreamId=null;activeStreamPath=null;
            if(received!=total){HostHelpers.TryDeleteFile(completedPath);return;}
            var handler=FileStreamReceived;
            if(handler!=null)handler(completedPath);
            else HostHelpers.TryDeleteFile(completedPath);
        }
        void AbortActiveStream(){
            if(activeStream!=null){try{activeStream.Dispose();}catch{}activeStream=null;}
            if(!String.IsNullOrEmpty(activeStreamPath)){HostHelpers.TryDeleteFile(activeStreamPath);activeStreamPath=null;}
            activeStreamId=null;
        }
        void Write(byte kind,byte[] payload,int limit=MaxFrame){
            lock(sendGate){
                if(closed)throw new IOException("剪贴板通道已关闭。");
                int length=payload.Length+1;
                if(length>limit)throw new InvalidDataException("剪贴板内容过大。");
                byte[] header=BitConverter.GetBytes(IPAddress.HostToNetworkOrder(length));
                stream.Write(header,0,4);stream.WriteByte(kind);
                if(payload.Length>0)stream.Write(payload,0,payload.Length);
                stream.Flush();
            }
        }
        byte[] ReadFrame(int limit){
            byte[] header=ReadExact(4);
            int length=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(header,0));
            if(length<1||length>limit)throw new InvalidDataException("剪贴板消息长度无效。");
            return ReadExact(length);
        }
        byte[] ReadExact(int count){
            byte[] data=new byte[count];int offset=0;
            while(offset<count){int read=stream.Read(data,offset,count-offset);if(read<=0)throw new EndOfStreamException();offset+=read;}
            return data;
        }
        static byte[] Encode(ClipContent content){
            byte[] text=content.Text==null?null:Encoding.UTF8.GetBytes(content.Text);
            int textLength=text==null?0:text.Length,htmlLength=content.Html==null?0:content.Html.Length,imageLength=content.Png==null?0:content.Png.Length;
            using(var buffer=new MemoryStream(12+textLength+htmlLength+imageLength)){
                var writer=new BinaryWriter(buffer);
                writer.Write(IPAddress.HostToNetworkOrder(textLength));writer.Write(IPAddress.HostToNetworkOrder(htmlLength));writer.Write(IPAddress.HostToNetworkOrder(imageLength));
                if(textLength>0)writer.Write(text);
                if(htmlLength>0)writer.Write(content.Html);
                if(imageLength>0)writer.Write(content.Png);
                writer.Flush();return buffer.ToArray();
            }
        }
        static ClipContent Decode(byte[] data,int offset,int count){
            if(count<12)throw new InvalidDataException("剪贴板内容无效。");
            int textLength=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(data,offset));
            int htmlLength=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(data,offset+4));
            int imageLength=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(data,offset+8));
            if(textLength<0||htmlLength<0||imageLength<0||12L+textLength+htmlLength+imageLength!=count)throw new InvalidDataException("剪贴板内容无效。");
            int position=offset+12;
            string text=null;byte[] html=null,png=null;
            if(textLength>0){text=Encoding.UTF8.GetString(data,position,textLength);position+=textLength;}
            if(htmlLength>0){html=new byte[htmlLength];Buffer.BlockCopy(data,position,html,0,htmlLength);position+=htmlLength;}
            if(imageLength>0){png=new byte[imageLength];Buffer.BlockCopy(data,position,png,0,imageLength);}
            return new ClipContent{Text=text,Html=html,Png=png,Hash=ClipContent.Digest(text,html,png)};
        }
        void Close(){
            if(closed)return;
            try{client.SendTimeout=1000;}catch{}
            try{Write(Bye,new byte[0]);}catch{}
            closed=true;
            try{stream.Close();}catch{}
            try{client.Close();}catch{}
        }
        public void Dispose(){
            if(disposed)return;disposed=true;
            closed=true;
            try{stream.Close();}catch{}
            try{client.Close();}catch{}
        }
    }
    // 被控端：在本机 Tailscale 地址上等待控制端连入，用本次会话密钥校验。
    public class ClipHost : IDisposable {
        readonly TcpListener listener;
        readonly byte[] key;
        bool disposed;
        public event Action<SessionChannel> Connected;
        public event Action<string> Failed;
        public int Port{get{return ((IPEndPoint)listener.LocalEndpoint).Port;}}
        public ClipHost(string address,int port,byte[] key){
            this.key=key;
            listener=new TcpListener(IPAddress.Parse(address),port);
            listener.Server.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
            listener.Start(4);
            Task.Factory.StartNew(AcceptLoop,TaskCreationOptions.LongRunning);
        }
        void AcceptLoop(){
            while(!disposed){
                TcpClient socket;
                try{socket=listener.AcceptTcpClient();}catch{break;}
                if(disposed){try{socket.Close();}catch{}break;}
                try{
                    var channel=SessionChannel.Accept(socket,key,8000);
                    var handler=Connected;if(handler!=null)handler(channel);else channel.Dispose();
                }catch(Exception ex){try{socket.Close();}catch{}var handler=Failed;if(handler!=null)try{handler(ex.Message);}catch{}}
            }
        }
        public void Dispose(){
            if(disposed)return;disposed=true;
            try{listener.Stop();}catch{}
        }
    }
}
