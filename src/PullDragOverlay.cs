using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace TwinLink {
    // 反向拖出时的可爱粉色跟随气泡（鼠标完全穿透、无焦点）：
    // 从 Moonlight 窗口把被控端文件拖出到控制端桌面/文件夹时，跟在鼠标旁显示文件名与落盘目标。
    public sealed class PullDragGhostForm : Form {
        string headline = "";
        string subline = "";

        public string Headline { get { return headline; } }
        public string Subline { get { return subline; } }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get {
                var cp = base.CreateParams;
                // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00080000 | 0x00000020 | 0x00000008 | 0x00000080 | 0x08000000;
                return cp;
            }
        }

        public PullDragGhostForm() {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Theme.Bg;
            Opacity = 0.94;
            Size = new Size(300, 56);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        public void UpdateBadge(string[] names, int count, string targetFolder, Point cursor) {
            string first = (names != null && names.Length > 0 && !String.IsNullOrEmpty(names[0])) ? names[0] : "文件";
            if (first.Length > 24) first = first.Substring(0, 22) + "…";
            headline = count > 1
                ? ("♡ 拖出 " + count + " 个项目：" + first + " 等")
                : ("♡ 拖出：" + first);
            if (!String.IsNullOrEmpty(targetFolder)) {
                string folderName = System.IO.Path.GetFileName(targetFolder.TrimEnd('\\', '/'));
                if (String.IsNullOrEmpty(folderName)) folderName = targetFolder;
                subline = "松手保存到 → " + folderName;
            } else {
                subline = "松手进入剪贴板（并存桌面「TwinLink接收」）";
            }

            using (var tf = new Font(Theme.FontName, 9.2f, FontStyle.Bold))
            using (var sf = new Font(Theme.FontName, 8.4f)) {
                int w1 = TextRenderer.MeasureText(headline, tf).Width;
                int w2 = TextRenderer.MeasureText(subline, sf).Width;
                int w = Math.Max(230, Math.Min(420, Math.Max(w1, w2) + 36));
                Size = new Size(w, 56);
            }
            Location = new Point(cursor.X + 18, cursor.Y + 18);
            if (!Visible) Show();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            if (r.Width < 10 || r.Height < 10) return;
            using (var path = Theme.Round(r, 14)) {
                using (var lg = new LinearGradientBrush(r, Color.FromArgb(255, 248, 251), Color.FromArgb(247, 240, 255), LinearGradientMode.Horizontal)) {
                    g.FillPath(lg, path);
                }
                using (var pen = new Pen(Theme.Pink, 1.8f)) g.DrawPath(pen, path);
            }
            using (var tf = new Font(Theme.FontName, 9.2f, FontStyle.Bold))
            using (var sf = new Font(Theme.FontName, 8.4f)) {
                TextRenderer.DrawText(g, headline, tf, new Rectangle(12, 7, Width - 24, 21), Theme.Pink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, subline, sf, new Rectangle(12, 29, Width - 24, 20), Theme.LavenderInk, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
