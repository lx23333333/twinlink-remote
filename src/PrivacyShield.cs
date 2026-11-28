using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TwinLink {
    // 被控端隐私保护与静音控制器：
    // 1. 隐私屏使用 SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE = 0x11)：
    //    物理显示器上全屏呈现二次元看板娘锁屏画面，但 Sunshine 桌面采集会自动穿透该窗口，控制端仍能正常看到并操作远程桌面！
    //    同时窗口设置 WS_EX_TRANSPARENT | WS_EX_LAYERED，远程鼠标点击与键盘输入直接穿透到底层真实桌面。
    // 2. 自动静音通过 Windows Core Audio IAudioEndpointVolume COM 接口控制被控端扬声器静音，并在关闭隐私模式或断开会话时自动恢复原状态。
    public sealed class PrivacyController : IDisposable {
        PrivacyScreenForm screen;
        bool mutedByUs, previousMuteState;
        public bool IsShieldActive { get { return screen != null && !screen.IsDisposed && screen.Visible; } }
        public bool IsMuteActive { get { return mutedByUs; } }

        public void Apply(bool shield, bool mute) {
            SetShield(shield);
            SetMute(mute);
        }

        public void SetShield(bool enable) {
            if (enable) {
                if (screen == null || screen.IsDisposed) screen = new PrivacyScreenForm();
                screen.Bounds = SystemInformation.VirtualScreen;
                if (!screen.Visible) screen.Show();
                screen.ApplyCaptureExclusion();
            } else {
                if (screen != null && !screen.IsDisposed) {
                    screen.Close();
                    screen.Dispose();
                }
                screen = null;
            }
        }

        public void SetMute(bool enable) {
            if (enable) {
                if (!mutedByUs) {
                    bool current;
                    if (CoreAudioMute.TryGetMute(out current)) {
                        previousMuteState = current;
                        if (!current && CoreAudioMute.TrySetMute(true)) mutedByUs = true;
                        else if (current) mutedByUs = true;
                    }
                }
            } else {
                if (mutedByUs) {
                    mutedByUs = false;
                    if (!previousMuteState) CoreAudioMute.TrySetMute(false);
                }
            }
        }

        public void ResetAll() {
            try { SetShield(false); } catch { }
            try { SetMute(false); } catch { }
        }

        public void Dispose() {
            ResetAll();
        }
    }

    public sealed class PrivacyScreenForm : Form {
        const uint WdaMonitor = 0x00000001;
        const uint WdaExcludeFromCapture = 0x00000011;

        [DllImport("user32.dll")]
        static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        public bool ExclusionApplied { get; private set; }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams {
            get {
                var cp = base.CreateParams;
                // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00080000 | 0x00000020 | 0x00000008 | 0x00000080 | 0x08000000;
                return cp;
            }
        }

        public PrivacyScreenForm() {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.FromArgb(34, 24, 48);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        public void ApplyCaptureExclusion() {
            try {
                if (SetWindowDisplayAffinity(Handle, WdaExcludeFromCapture)) { ExclusionApplied = true; return; }
                if (SetWindowDisplayAffinity(Handle, WdaMonitor)) { ExclusionApplied = true; return; }
            } catch { }
            ExclusionApplied = false;
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            ApplyCaptureExclusion();
        }

        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            var rect = new RectangleF(0, 0, Width, Height);
            if (rect.Width < 10 || rect.Height < 10) return;
            using (var lg = new LinearGradientBrush(rect, Color.FromArgb(42, 26, 58), Color.FromArgb(68, 42, 96), LinearGradientMode.ForwardDiagonal)) {
                g.FillRectangle(lg, rect);
            }

            // 居中绘制主显示器的看板娘隐私卡片
            Rectangle primary = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.Bounds : new Rectangle(0, 0, Width, Height);
            Rectangle virtualBounds = SystemInformation.VirtualScreen;
            float cx = (primary.X - virtualBounds.X) + primary.Width / 2f;
            float cy = (primary.Y - virtualBounds.Y) + primary.Height / 2f;
            if (cx <= 0 || cx > Width) cx = Width / 2f;
            if (cy <= 0 || cy > Height) cy = Height / 2f;

            // 柔和星光与爱心背景装饰
            using (var glow = new SolidBrush(Color.FromArgb(24, 255, 150, 200))) {
                g.FillEllipse(glow, cx - 260, cy - 260, 520, 520);
                g.FillEllipse(glow, cx - 190, cy - 190, 380, 380);
            }
            Theme.Sparkle(g, cx - 220, cy - 140, 10, Color.FromArgb(180, 255, 182, 214));
            Theme.Sparkle(g, cx + 230, cy - 110, 8, Color.FromArgb(180, 198, 182, 255));
            Theme.Sparkle(g, cx - 180, cy + 150, 7, Color.FromArgb(160, 255, 240, 190));
            Theme.Heart(g, cx + 200, cy + 130, 18, Color.FromArgb(150, 255, 122, 168));
            Theme.Heart(g, cx - 210, cy + 40, 14, Color.FromArgb(140, 255, 158, 196));

            var card = new RectangleF(cx - 230, cy - 175, 460, 350);
            using (var path = Theme.Round(card, 28)) {
                using (var cb = new SolidBrush(Color.FromArgb(230, 54, 36, 74))) g.FillPath(cb, path);
                using (var pen = new Pen(Color.FromArgb(160, 255, 158, 196), 2f)) g.DrawPath(pen, path);
            }

            // 看板娘圆形头像
            var avatar = new RectangleF(cx - 64, card.Y + 28, 128, 128);
            using (var ring = new SolidBrush(Color.White)) g.FillEllipse(ring, avatar.X - 4, avatar.Y - 4, avatar.Width + 8, avatar.Height + 8);
            var img = Theme.Mascot;
            using (var clip = new GraphicsPath()) {
                clip.AddEllipse(avatar);
                var old = g.Clip;
                g.SetClip(clip);
                if (img != null) g.DrawImage(img, avatar);
                else {
                    using (var bg = new SolidBrush(Theme.PinkSoft)) g.FillEllipse(bg, avatar);
                    Theme.Heart(g, cx, avatar.Y + 64, 48, Theme.Pink);
                }
                g.Clip = old;
            }

            using (var tf = new Font(Theme.FontName, 16, FontStyle.Bold))
            using (var sf = new Font(Theme.FontName, 10.5f))
            using (var hf = new Font(Theme.FontName, 9f)) {
                var r1 = new Rectangle((int)card.X + 20, (int)card.Y + 174, (int)card.Width - 40, 34);
                var r2 = new Rectangle((int)card.X + 20, (int)card.Y + 214, (int)card.Width - 40, 56);
                var r3 = new Rectangle((int)card.X + 20, (int)card.Y + 286, (int)card.Width - 40, 36);
                TextRenderer.DrawText(g, "TwinLink 远程连接中 ♡", tf, r1, Color.FromArgb(255, 182, 214), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, "物理显示器已开启隐私保护防偷窥\n远程控制端画面与键鼠操作不受影响", sf, r2, Color.FromArgb(236, 226, 248), TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
                TextRenderer.DrawText(g, "(｡･ω･｡)ﾉ♡  远程会话结束后自动恢复显示", hf, r3, Color.FromArgb(182, 162, 206), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    // Windows Core Audio API 主音量静音控制（无需第三方 DLL）。
    public static class CoreAudioMute {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out uint pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        static IAudioEndpointVolume GetEndpointVolume() {
            var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
            IMMDevice device;
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return null; // eRender=0, eMultimedia=1
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object obj;
            if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0) return null; // CLSCTX_ALL=23
            return obj as IAudioEndpointVolume;
        }

        public static bool TryGetMute(out bool muted) {
            muted = false;
            object volObj = null;
            try {
                var vol = GetEndpointVolume();
                volObj = vol;
                if (vol == null) return false;
                return vol.GetMute(out muted) == 0;
            } catch { return false; } finally { if (volObj != null && Marshal.IsComObject(volObj)) Marshal.ReleaseComObject(volObj); }
        }

        public static bool TrySetMute(bool mute) {
            object volObj = null;
            try {
                var vol = GetEndpointVolume();
                volObj = vol;
                if (vol == null) return false;
                Guid ctx = Guid.Empty;
                return vol.SetMute(mute, ref ctx) == 0;
            } catch { return false; } finally { if (volObj != null && Marshal.IsComObject(volObj)) Marshal.ReleaseComObject(volObj); }
        }
    }
}
