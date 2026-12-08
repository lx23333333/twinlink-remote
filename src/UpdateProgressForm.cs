using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TwinLink {
    // 樱花粉渐变圆角进度条，带居中百分比文字。
    public sealed class KawaiiProgressBar : Control {
        int percent;
        public int Percent {
            get { return percent; }
            set {
                int clamped = Math.Max(0, Math.Min(100, value));
                if (percent != clamped) { percent = clamped; Invalidate(); }
            }
        }
        public KawaiiProgressBar() {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Height = 26;
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Theme.ParentColor(this));
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            if (r.Width < 10 || r.Height < 6) return;
            float radius = r.Height / 2f;
            using (var track = Theme.Round(r, radius)) {
                using (var bg = new SolidBrush(Theme.LavenderSoft)) g.FillPath(bg, track);
                using (var pen = new Pen(Theme.CardBorder, 1.4f)) g.DrawPath(pen, track);
                if (percent > 0) {
                    float fillW = Math.Max(r.Height, r.Width * (percent / 100f));
                    var fillRect = new RectangleF(r.X, r.Y, Math.Min(r.Width, fillW), r.Height);
                    var oldClip = g.Clip;
                    g.SetClip(track);
                    using (var fp = Theme.Round(fillRect, radius))
                    using (var lg = new LinearGradientBrush(r, Theme.PinkLight, Theme.Pink, LinearGradientMode.Horizontal)) {
                        g.FillPath(lg, fp);
                    }
                    g.Clip = oldClip;
                }
            }
            using (var f = new Font(Theme.FontName, 9f, FontStyle.Bold)) {
                Color tc = percent >= 52 ? Color.White : Theme.LavenderInk;
                TextRenderer.DrawText(g, percent + "%", f, Rectangle.Round(r), tc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    // 被推送端点击更新图标后弹出的进度与自动重启窗口：
    // 显示下载进度条 → 校验新版 EXE → 替换并自动重启软件进入新版本。
    public sealed class UpdateProgressForm : Form {
        readonly Label titleLabel = new Label();
        readonly Label detailLabel = new Label();
        readonly KawaiiProgressBar bar = new KawaiiProgressBar();
        readonly KawaiiButton closeBtn = new KawaiiButton { Text = "取消", AutoSize = true };
        readonly Action requestDownload;
        readonly Action onReadyToRestart;
        bool finished, failed;

        public int ProgressPercent { get { return bar.Percent; } }

        public UpdateProgressForm(string targetVersion, bool alreadyDownloaded, Action onRequestDownload, Action onRestartNow) {
            requestDownload = onRequestDownload;
            onReadyToRestart = onRestartNow;

            Text = "TwinLink · 自动更新 ♡";
            Font = new Font(Theme.FontName, 10);
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            ClientSize = new Size(470, 230);
            MinimumSize = new Size(450, 220);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Theme.AppIcon; } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14), ColumnCount = 1, RowCount = 3, BackColor = Theme.Bg };
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 8));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            Controls.Add(root);

            var card = new KawaiiPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14) };
            titleLabel.Dock = DockStyle.Top;
            titleLabel.Height = 30;
            titleLabel.Font = new Font(Theme.FontName, 11.5f, FontStyle.Bold);
            titleLabel.ForeColor = Theme.Pink;
            titleLabel.BackColor = Color.White;
            titleLabel.Text = "⬆ 正在更新至 TwinLink " + (String.IsNullOrEmpty(targetVersion) ? "最新版本" : ("v" + targetVersion)) + " ♡";

            bar.Dock = DockStyle.Top;
            bar.Margin = new Padding(0, 8, 0, 8);

            var spacer = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.White };
            detailLabel.Dock = DockStyle.Fill;
            detailLabel.Font = new Font(Theme.FontName, 9f);
            detailLabel.ForeColor = Theme.Muted;
            detailLabel.BackColor = Color.White;
            detailLabel.TextAlign = ContentAlignment.MiddleLeft;
            detailLabel.Text = alreadyDownloaded ? "更新包已下载完毕，正在校验并准备自动重启…" : "正在向对方请求新版安装包，请稍候…";

            card.Controls.Add(detailLabel);
            card.Controls.Add(bar);
            card.Controls.Add(spacer);
            card.Controls.Add(titleLabel);
            root.Controls.Add(card, 0, 0);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 2, 0, 0) };
            closeBtn.Click += (s, e) => Close();
            bottom.Controls.Add(closeBtn);
            root.Controls.Add(bottom, 0, 2);

            Shown += async (s, e) => {
                if (alreadyDownloaded) {
                    await FinishAndRestart(targetVersion);
                } else if (requestDownload != null) {
                    try {
                        bar.Percent = 5;
                        requestDownload();
                    } catch (Exception ex) {
                        ReportError(ex.Message);
                    }
                }
            };
        }

        public void ReportProgress(int received, int total) {
            if (IsDisposed || finished || failed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => ReportProgress(received, total))); } catch { } return; }
            int pct = total > 0 ? Math.Max(5, Math.Min(92, (int)((received * 90L) / total))) : 50;
            bar.Percent = pct;
            detailLabel.Text = "正在接收新版程序：" + HostHelpers.FormatBytes(received) + " / " + HostHelpers.FormatBytes(total) + " …";
        }

        public void ReportDownloaded(string version) {
            if (IsDisposed || finished || failed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => ReportDownloaded(version))); } catch { } return; }
            var _ = FinishAndRestart(version);
        }

        public void ReportError(string message) {
            if (IsDisposed || finished) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => ReportError(message))); } catch { } return; }
            failed = true;
            titleLabel.Text = "更新未能完成";
            detailLabel.ForeColor = Theme.Pink;
            detailLabel.Text = message;
            closeBtn.Text = "关闭";
            closeBtn.Enabled = true;
        }

        async Task FinishAndRestart(string version) {
            if (finished || failed || IsDisposed) return;
            finished = true;
            closeBtn.Enabled = false;
            bar.Percent = 95;
            detailLabel.Text = "下载完成！正在校验并替换为 TwinLink " + (String.IsNullOrEmpty(version) ? "新版" : ("v" + version)) + "…";
            await Task.Delay(350);
            if (IsDisposed) return;
            bar.Percent = 100;
            detailLabel.Text = "更新完成！正在自动重启为新版 TwinLink ♡";
            await Task.Delay(450);
            if (IsDisposed) return;
            if (onReadyToRestart != null) onReadyToRestart();
            else Close();
        }
    }
}
