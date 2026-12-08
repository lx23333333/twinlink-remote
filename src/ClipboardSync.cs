using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TwinLink {
    public class ClipContent {
        public const int MaxText=512*1024;
        public const int MaxHtml=4*1024*1024;
        public const int MaxImage=16*1024*1024;
        public string Text;
        public byte[] Html;
        public byte[] Png;
        public string Hash;
        public static string Digest(string text,byte[] html,byte[] png) {
            using(var sha=SHA256.Create())using(var buffer=new MemoryStream()) {
                if(text!=null){byte[] bytes=Encoding.UTF8.GetBytes(text);buffer.Write(bytes,0,bytes.Length);}
                buffer.WriteByte(0x1F);
                if(html!=null)buffer.Write(html,0,html.Length);
                buffer.WriteByte(0x1F);
                if(png!=null)buffer.Write(png,0,png.Length);
                return Convert.ToBase64String(sha.ComputeHash(buffer.ToArray()));
            }
        }
    }
    static class ClipNative {
        public const uint UnicodeText=13,Bitmap=8,FileDrop=15,Moveable=0x0002;
        public const int UpdateMessage=0x031D;
        public static readonly uint Html=RegisterClipboardFormat("HTML Format");
        public static readonly uint Png=RegisterClipboardFormat("PNG");
        public static readonly uint Exclude=RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        public static readonly uint History=RegisterClipboardFormat("CanIncludeInClipboardHistory");
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll",SetLastError=true)] public static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll",SetLastError=true)] public static extern bool CloseClipboard();
        [DllImport("user32.dll",SetLastError=true)] public static extern bool EmptyClipboard();
        [DllImport("user32.dll")] public static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll")] public static extern IntPtr SetClipboardData(uint format,IntPtr data);
        [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr window);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr window);
        [DllImport("kernel32.dll")] public static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
        [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] public static extern IntPtr GlobalFree(IntPtr memory);
        [DllImport("kernel32.dll")] public static extern UIntPtr GlobalSize(IntPtr memory);
    }
    // 读写系统剪贴板，并用隐藏窗口接收 WM_CLIPBOARDUPDATE。必须创建在 UI 线程。
    public class ClipboardSync : IDisposable {
        class Hook : NativeWindow {
            public Action Update;
            public Hook(){var create=new CreateParams();create.Caption="TwinLink Clipboard Hook";CreateHandle(create);}
            protected override void WndProc(ref Message message){if(message.Msg==ClipNative.UpdateMessage){var update=Update;if(update!=null)update();}base.WndProc(ref message);}
        }
        readonly Hook hook;
        string applied,sent;
        DateTime appliedAt;
        bool disposed;
        public bool Enabled=true;
        public Func<ClipContent,bool> CanSend;
        public event Action<ClipContent> LocalChanged;
        public ClipboardSync(){
            hook=new Hook();hook.Update=OnUpdate;
            if(!ClipNative.AddClipboardFormatListener(hook.Handle))throw new InvalidOperationException("无法监听系统剪贴板，其他程序可能正占用剪贴板链。");
        }
        void OnUpdate(){
            if(disposed||!Enabled)return;
            // 自己写入后 300ms 内的连续通知一定来自这次写入，不必再读一遍剪贴板（大图片时能省下几百毫秒）。
            if((DateTime.UtcNow-appliedAt).TotalMilliseconds<300)return;
            ClipContent content;
            try{content=Capture();}catch{return;}
            if(content==null||content.Hash==null)return;
            // 自己刚写入的内容会连发多条 WM_CLIPBOARDUPDATE（清空 + 每种格式一次），时间窗内一律当作回声丢弃。
            if(content.Hash==applied&&(DateTime.UtcNow-appliedAt).TotalSeconds<5)return;
            if(content.Hash==sent)return;
            var filter=CanSend;
            if(filter!=null&&!filter(content))return;
            sent=content.Hash;
            var handler=LocalChanged;if(handler!=null)handler(content);
        }
        public static bool Available(){return ClipNative.IsClipboardFormatAvailable(ClipNative.UnicodeText)||ClipNative.IsClipboardFormatAvailable(ClipNative.Html)||ClipNative.IsClipboardFormatAvailable(ClipNative.Png)||ClipNative.IsClipboardFormatAvailable(ClipNative.Bitmap);}
        public ClipContent Capture(){
            // 文件复制走会话内置的文件同步，这里不碰，避免两套逻辑争同一份剪贴板。
            if(ClipNative.IsClipboardFormatAvailable(ClipNative.FileDrop))return null;
            if(ClipNative.IsClipboardFormatAvailable(ClipNative.Exclude))return null;
            if(!Open(hook.Handle))return null;
            try{
                if(HistoryExcluded())return null;
                string text=ReadText();
                byte[] html=ReadBytes(ClipNative.Html,ClipContent.MaxHtml,true);
                byte[] png=ReadBytes(ClipNative.Png,ClipContent.MaxImage,false);
                if(png==null&&ClipNative.IsClipboardFormatAvailable(ClipNative.Bitmap))png=DibToPng(ReadBytes(ClipNative.Bitmap,ClipContent.MaxImage,false));
                if(text==null&&html==null&&png==null)return null;
                var content=new ClipContent{Text=text,Html=html,Png=png};
                content.Hash=ClipContent.Digest(text,html,png);
                return content;
            }finally{ClipNative.CloseClipboard();}
        }
        public void Apply(ClipContent content){
            if(content==null)return;
            // 先记账再写入：随后的 WM_CLIPBOARDUPDATE 会读到同一指纹，从而不再回推给对端。
            applied=content.Hash;appliedAt=DateTime.UtcNow;sent=null;
            // Win32 强制要求：EmptyClipboard + SetClipboardData 必须使用真实窗口句柄（hook.Handle）打开剪贴板！
            // 传 IntPtr.Zero (NULL) 会导致 EmptyClipboard 将所有者设为 NULL，随后 SetClipboardData 必然失败！
            if(!Open(hook.Handle))throw new InvalidOperationException("系统剪贴板正被其他程序占用。");
            try{
                if(!ClipNative.EmptyClipboard())throw new InvalidOperationException("无法清空系统剪贴板。");
                if(content.Text!=null)SetText(content.Text);
                if(content.Html!=null)SetBytes(ClipNative.Html,content.Html);
                if(content.Png!=null){
                    SetBytes(ClipNative.Png,content.Png);
                    byte[] dib=PngToDib(content.Png);
                    if(dib!=null)SetBytes(ClipNative.Bitmap,dib);
                }
            }finally{ClipNative.CloseClipboard();}
        }
        static bool Open(IntPtr owner){
            for(int attempt=0;attempt<15;attempt++){if(ClipNative.OpenClipboard(owner))return true;Thread.Sleep(20);}
            return false;
        }
        static bool HistoryExcluded(){
            IntPtr memory=ClipNative.GetClipboardData(ClipNative.History);if(memory==IntPtr.Zero)return false;
            IntPtr pointer=ClipNative.GlobalLock(memory);if(pointer==IntPtr.Zero)return false;
            try{return Marshal.ReadInt32(pointer)==0;}finally{ClipNative.GlobalUnlock(memory);}
        }
        static string ReadText(){
            IntPtr memory=ClipNative.GetClipboardData(ClipNative.UnicodeText);if(memory==IntPtr.Zero)return null;
            IntPtr pointer=ClipNative.GlobalLock(memory);if(pointer==IntPtr.Zero)return null;
            try{string value=Marshal.PtrToStringUni(pointer);if(value==null||value.Length==0||value.Length>ClipContent.MaxText)return null;return value;}
            finally{ClipNative.GlobalUnlock(memory);}
        }
        static byte[] ReadBytes(uint format,int limit,bool trimEnd){
            if(format==0)return null;
            IntPtr memory=ClipNative.GetClipboardData(format);if(memory==IntPtr.Zero)return null;
            ulong size=ClipNative.GlobalSize(memory).ToUInt64();if(size==0||size>=(ulong)limit)return null;
            IntPtr pointer=ClipNative.GlobalLock(memory);if(pointer==IntPtr.Zero)return null;
            try{
                byte[] data=new byte[(int)size];Marshal.Copy(pointer,data,0,data.Length);
                if(trimEnd){int length=data.Length;while(length>0&&data[length-1]==0)length--;if(length==0)return null;byte[] trimmed=new byte[length];Buffer.BlockCopy(data,0,trimmed,0,length);return trimmed;}
                return data;
            }finally{ClipNative.GlobalUnlock(memory);}
        }
        static void SetText(string value){byte[] bytes=Encoding.Unicode.GetBytes(value+"\0");Write(ClipNative.UnicodeText,bytes);}
        // 二进制格式必须原样写入：多一个字节就会让读回的指纹和发送前不一致，回声抑制失效后图片会来回推。
        static void SetBytes(uint format,byte[] data){if(format==0)return;Write(format,data);}
        static void Write(uint format,byte[] bytes){
            IntPtr memory=ClipNative.GlobalAlloc(ClipNative.Moveable,new UIntPtr((uint)bytes.Length));
            if(memory==IntPtr.Zero)throw new OutOfMemoryException("剪贴板内存分配失败。");
            IntPtr pointer=ClipNative.GlobalLock(memory);
            if(pointer==IntPtr.Zero){ClipNative.GlobalFree(memory);throw new OutOfMemoryException("剪贴板内存锁定失败。");}
            Marshal.Copy(bytes,0,pointer,bytes.Length);ClipNative.GlobalUnlock(memory);
            if(ClipNative.SetClipboardData(format,memory)==IntPtr.Zero){ClipNative.GlobalFree(memory);throw new InvalidOperationException("写入剪贴板失败。");}
        }
        // 写入 PNG 同时也生成 CF_DIB（去掉 14 字节 BMP 文件头），确保微信、画图、Word 等所有 Windows 程序都能直接 Ctrl+V 粘贴截图。
        public static byte[] PngToDib(byte[] png){
            if(png==null||png.Length<8)return null;
            try{
                using(var input=new MemoryStream(png))
                using(var img=Image.FromStream(input))
                using(var bmp=new Bitmap(img.Width,img.Height,PixelFormat.Format32bppRgb))
                using(var output=new MemoryStream()){
                    using(var g=Graphics.FromImage(bmp)){g.Clear(Color.White);g.DrawImage(img,0,0,img.Width,img.Height);}
                    bmp.Save(output,ImageFormat.Bmp);
                    byte[] raw=output.ToArray();
                    if(raw.Length<=14)return null;
                    byte[] dib=new byte[raw.Length-14];
                    Buffer.BlockCopy(raw,14,dib,0,dib.Length);
                    return dib;
                }
            }catch{return null;}
        }
        // 截图类程序常只提供 CF_DIB（没有 14 字节文件头），补头后转 PNG。
        public static byte[] DibToPng(byte[] dib){
            if(dib==null||dib.Length<40)return null;
            try{
                int size=BitConverter.ToInt32(dib,0);if(size<40||size>dib.Length)return null;
                int colors=0;
                short bits=BitConverter.ToInt16(dib,14);int used=BitConverter.ToInt32(dib,32);
                if(used==0&&bits>0&&bits<=8)used=1<<bits;
                if(used>0&&used<65536)colors=used*4;
                using(var stream=new MemoryStream()){
                    var writer=new BinaryWriter(stream);
                    writer.Write((short)0x4D42);writer.Write(14+dib.Length);writer.Write((short)0);writer.Write((short)0);writer.Write(14+size+colors);
                    writer.Write(dib);writer.Flush();stream.Position=0;
                    using(var bitmap=new Bitmap(stream))using(var png=new MemoryStream()){bitmap.Save(png,ImageFormat.Png);return png.ToArray();}
                }
            }catch{return null;}
        }
        public void Dispose(){
            if(disposed)return;disposed=true;
            try{if(hook.Handle!=IntPtr.Zero)ClipNative.RemoveClipboardFormatListener(hook.Handle);}catch{}
            try{hook.DestroyHandle();}catch{}
        }
    }
}
