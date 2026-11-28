using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TwinLink {
    // 远程画面顶部「自动隐藏迷你悬浮控制胶囊」：
    // 平时仅在 Moonlight 画面顶边中央显示一条 88x6px 的半透明粉色细条；
    // 当鼠标移到细条附近（或文件正在流式传输）时自动展开为圆角控制栏，可一键切换被控端隐私屏、静音被控端、开关性能数据、查看文件传输进度或退出远控。
    public sealed class FloatingBarForm : Form {
        const int CollapsedWidth = 88, CollapsedHeight = 7;
        const int ExpandedWidth = 510, ExpandedHeight = 38;
        readonly KawaiiButton shieldBtn = new KawaiiButton { Text = "隐私屏", AutoSize = true, Padding = new Padding(9, 2, 9, 2), Margin = new Padding(0, 0, 6, 0) };
        readonly KawaiiButton muteBtn = new KawaiiButton { Text = "静音被控", AutoSize = true, Padding = new Padding(9, 2, 9, 2), Margin = new Padding(0, 0, 6, 0) };
        readonly KawaiiButton statsBtn = new KawaiiButton { Text = "性能统计", AutoSize = true, Padding = new Padding(9, 2, 9, 2), Margin = new Padding(0, 0, 6, 0) };
        readonly KawaiiButton filesBtn = new KawaiiButton { Text = "文件状态", AutoSize = true, Padding = new Padding(9, 2, 9, 2), Margin = new Padding(0, 0, 6, 0) };
        readonly KawaiiButton quitBtn = new KawaiiButton { Text = "退出远控", Primary = true, AutoSize = true, Padding = new Padding(9, 2, 9, 2), Margin = new Padding(0) };
        readonly FlowLayoutPanel row = new FlowLayoutPanel();
        readonly Timer hoverTimer = new Timer { Interval = 120 };
        bool expanded, shieldOn, muteOn;
        string transferProgress = "";
        DateTime lastHoverUtc;

        public event Action<bool, bool> PrivacyChanged;
        public event Action OpenFilesRequested;

        public bool IsExpanded { get { return expanded; } }
        public bool IsShieldOn { get { return shieldOn; } }
        public bool IsMuteOn { get { return muteOn; } }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080 | 0x00000008 | 0x08000000; // WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE
                return cp;
            }
        }

        public FloatingBarForm() {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Theme.Bg;
            Font = new Font(Theme.FontName, 8.8f);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);

            row.Dock = DockStyle.Fill;
            row.WrapContents = false;
            row.BackColor = Theme.Bg;
            row.Padding = new Padding(12, 4, 10, 4);

            shieldBtn.Click += (s, e) => {
                shieldOn = !shieldOn;
                UpdateButtons();
                var h = PrivacyChanged; if (h != null) h(shieldOn, muteOn);
            };
            muteBtn.Click += (s, e) => {
                muteOn = !muteOn;
                UpdateButtons();
                var h = PrivacyChanged; if (h != null) h(shieldOn, muteOn);
            };
            statsBtn.Click += (s, e) => BridgeDesktop.ToggleMoonlightStats();
            filesBtn.Click += (s, e) => { var h = OpenFilesRequested; if (h != null) h(); };
            quitBtn.Click += (s, e) => BridgeDesktop.CloseMoonlightStream();

            row.Controls.AddRange(new Control[] { shieldBtn, muteBtn, statsBtn, filesBtn, quitBtn });
            Controls.Add(row);

            hoverTimer.Tick += (s, e) => CheckHover();
            SetExpanded(false);
        }

        public void ResetState() {
            shieldOn = false;
            muteOn = false;
            transferProgress = "";
            UpdateButtons();
            SetExpanded(false);
        }

        public void SetTransferProgress(string text) {
            transferProgress = text ?? "";
            UpdateButtons();
            if (!String.IsNullOrEmpty(transferProgress) && !expanded) {
                lastHoverUtc = DateTime.UtcNow;
                SetExpanded(true);
            }
        }

        int TargetExpandedWidth() {
            int pref = row.PreferredSize.Width + 16;
            return Math.Max(ExpandedWidth, pref);
        }

        void UpdateButtons() {
            shieldBtn.Primary = shieldOn;
            shieldBtn.Text = shieldOn ? "🔒 隐私屏:开" : "隐私屏";
            muteBtn.Primary = muteOn;
            muteBtn.Text = muteOn ? "🔇 静音:开" : "静音被控";
            filesBtn.Text = String.IsNullOrEmpty(transferProgress) ? "文件状态" : transferProgress;
            if (expanded) Width = TargetExpandedWidth();
        }

        public void SetExpanded(bool expand) {
            expanded = expand;
            row.Visible = expand;
            Opacity = expand ? 0.96 : 0.72;
            Width = expand ? TargetExpandedWidth() : CollapsedWidth;
            Height = expand ? ExpandedHeight : CollapsedHeight;
            Invalidate();
        }

        public void TrackMoonlight() {
            Rectangle? bounds = BridgeDesktop.MoonlightBounds();
            if (bounds == null) {
                if (Visible) { hoverTimer.Stop(); Hide(); }
                return;
            }
            PositionOn(bounds.Value);
            if (!Visible) { Show(); hoverTimer.Start(); }
        }

        void PositionOn(Rectangle bounds) {
            int w = expanded ? TargetExpandedWidth() : CollapsedWidth;
            int h = expanded ? ExpandedHeight : CollapsedHeight;
            int x = bounds.X + (bounds.Width - w) / 2;
            int y = bounds.Y + 2;
            if (Left != x || Top != y || Width != w || Height != h) {
                SetBounds(x, y, w, h);
            }
        }

        void CheckHover() {
            if (!Visible) return;
            Rectangle? bounds = BridgeDesktop.MoonlightBounds();
            if (bounds == null) { Hide(); return; }
            Point cursor = Cursor.Position;
            Rectangle trigger = new Rectangle(
                bounds.Value.X + (bounds.Value.Width - (expanded ? ExpandedWidth + 24 : CollapsedWidth + 60)) / 2,
                bounds.Value.Y,
                expanded ? ExpandedWidth + 24 : CollapsedWidth + 60,
                expanded ? ExpandedHeight + 14 : 18);

            if (trigger.Contains(cursor) || !String.IsNullOrEmpty(transferProgress)) {
                lastHoverUtc = DateTime.UtcNow;
                if (!expanded) { SetExpanded(true); PositionOn(bounds.Value); }
            } else if (expanded && (DateTime.UtcNow - lastHoverUtc).TotalMilliseconds > 450) {
                SetExpanded(false);
                PositionOn(bounds.Value);
            }
        }

        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            if (r.Width < 4 || r.Height < 2) return;
            if (!expanded) {
                using (var path = Theme.Round(r, r.Height / 2f))
                using (var lg = new LinearGradientBrush(r, Theme.PinkLight, Theme.Lavender, LinearGradientMode.Horizontal)) {
                    g.FillPath(lg, path);
                }
            } else {
                using (var path = Theme.Round(r, 14)) {
                    using (var b = new SolidBrush(Theme.Bg)) g.FillPath(b, path);
                    using (var pen = new Pen(Theme.PinkLight, 1.5f)) g.DrawPath(pen, path);
                }
            }
        }

        protected override void Dispose(bool disposing) {
            if (disposing) hoverTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
