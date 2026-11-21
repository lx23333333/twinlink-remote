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
        const byte Hello=1,Ok=3,Clip=4,Bye=5,Update=6;
        readonly TcpClient client;
        readonly NetworkStream stream;
        readonly object sendGate=new object();
        bool closed,disposed;
        public event Action<ClipContent> Received;
        public event Action<byte[]> UpdateReceived;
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
                    byte[] frame=ReadFrame(MaxFrame);
                    if(frame[0]==Clip){var handler=Received;if(handler!=null)handler(Decode(frame,1,frame.Length-1));}
                    else if(frame[0]==Update){byte[] package=new byte[frame.Length-1];Buffer.BlockCopy(frame,1,package,0,package.Length);var handler=UpdateReceived;if(handler!=null)handler(package);}
                    else if(frame[0]==Bye)break;
                }
            }catch(ObjectDisposedException){}catch(IOException){}catch(Exception ex){reason=ex.Message;}
            finally{Close();var handler=Closed;if(handler!=null)try{handler(reason);}catch{}}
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
        void Write(byte kind,byte[] payload){
            lock(sendGate){
                if(closed)throw new IOException("剪贴板通道已关闭。");
                int length=payload.Length+1;
                if(length>MaxFrame)throw new InvalidDataException("剪贴板内容过大。");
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
