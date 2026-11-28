using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace TwinLink {
    // 4 步新手图文教程窗口：自绘二次元流程图解 + 分步操作指引 + 每步一键直达按钮。
    public class GuideForm : Form {
        readonly KawaiiButton[] tabs = new KawaiiButton[4];
        readonly GuideCanvas canvas = new GuideCanvas();
        readonly Label stepTitle = new Label(), stepBody = new Label();
        readonly KawaiiButton actionBtn = new KawaiiButton { Primary = true, AutoSize = true };
        readonly KawaiiButton prevBtn = new KawaiiButton { Text = "← 上一步", AutoSize = true };
        readonly KawaiiButton nextBtn = new KawaiiButton { Text = "下一步 →", Primary = true, AutoSize = true };
        readonly Action onInstall, onLogin;
        int current;

        public int CurrentStep { get { return current; } }

        public GuideForm(Action installAction = null, Action loginAction = null) {
            onInstall = installAction;
            onLogin = loginAction;

            Text = "TwinLink · 新手图文教程 ♡";
            Font = new Font(Theme.FontName, 10);
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            ClientSize = new Size(680, 560);
            MinimumSize = new Size(640, 530);
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Theme.AppIcon; } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14), ColumnCount = 1, RowCount = 4, BackColor = Theme.Bg };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));  // Step tabs
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 210)); // Visual diagram
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));  // Text + quick action
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));  // Prev / Next / Close
            Controls.Add(root);

            // 1. 顶部 4 步标签栏
            var tabBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Bg, Padding = new Padding(2, 4, 0, 0) };
            string[] names = new[] { "① 安装组件", "② 登录同账号", "③ 首次 PIN 配对", "④ 连接与传文件" };
            for (int i = 0; i < 4; i++) {
                int idx = i;
                var b = new KawaiiButton { Text = names[i], AutoSize = true, Padding = new Padding(12, 3, 12, 3), Margin = new Padding(0, 0, 8, 0) };
                b.Click += (s, e) => ShowStep(idx);
                tabs[i] = b;
                tabBar.Controls.Add(b);
            }
            root.Controls.Add(tabBar, 0, 0);

            // 2. 中间图文画布卡片
            var diagramCard = new KawaiiPanel { Dock = DockStyle.Fill, Padding = new Padding(10), Margin = new Padding(0, 4, 0, 8) };
            canvas.Dock = DockStyle.Fill;
            diagramCard.Controls.Add(canvas);
            root.Controls.Add(diagramCard, 0, 1);

            // 3. 文字说明 + 当前步骤快捷按钮
            var textCard = new KawaiiPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 12), Margin = new Padding(0, 0, 0, 8) };
            var actionRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, BackColor = Color.White, Padding = new Padding(0, 2, 0, 0) };
            actionBtn.Padding = new Padding(14, 3, 14, 3);
            actionBtn.Click += (s, e) => RunStepAction();
            actionRow.Controls.Add(actionBtn);

            stepBody.Dock = DockStyle.Fill;
            stepBody.Font = new Font(Theme.FontName, 9.5f);
            stepBody.ForeColor = Theme.Ink;
            stepBody.BackColor = Color.White;

            stepTitle.Dock = DockStyle.Top;
            stepTitle.Height = 30;
            stepTitle.Font = new Font(Theme.FontName, 12, FontStyle.Bold);
            stepTitle.ForeColor = Theme.Pink;
            stepTitle.BackColor = Color.White;

            textCard.Controls.Add(stepBody);
            textCard.Controls.Add(actionRow);
            textCard.Controls.Add(stepTitle);
            root.Controls.Add(textCard, 0, 2);

            // 4. 底部导航栏
            var nav = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            prevBtn.Location = new Point(2, 6);
            prevBtn.Click += (s, e) => { if (current > 0) ShowStep(current - 1); };
            nextBtn.Location = new Point(120, 6);
            nextBtn.Click += (s, e) => { if (current < 3) ShowStep(current + 1); else Close(); };
            var closeBtn = new KawaiiButton { Text = "我知道啦 ♡", AutoSize = true, Dock = DockStyle.Right };
            closeBtn.Click += (s, e) => Close();
            var rightPanel = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = Theme.Bg, Padding = new Padding(0, 6, 0, 0) };
            rightPanel.Controls.Add(closeBtn);
            var leftPanel = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Padding = new Padding(0, 6, 0, 0) };
            prevBtn.Margin = new Padding(0, 0, 8, 0);
            leftPanel.Controls.Add(prevBtn);
            leftPanel.Controls.Add(nextBtn);
            nav.Controls.Add(leftPanel);
            nav.Controls.Add(rightPanel);
            root.Controls.Add(nav, 0, 3);

            ShowStep(0);
        }

        public void ShowStep(int index) {
            current = Math.Max(0, Math.Min(3, index));
            for (int i = 0; i < 4; i++) {
                tabs[i].Primary = (i == current);
                tabs[i].Invalidate();
            }
            prevBtn.Enabled = current > 0;
            nextBtn.Text = current < 3 ? "下一步 →" : "完成教程 ♡";
            canvas.Step = current;
            canvas.Invalidate();

            if (current == 0) {
                stepTitle.Text = "第 1 步：在两台电脑安装 3 个必要组件";
                stepBody.Text =
                    "• 把 TwinLink 文件夹复制到两台电脑，分别双击打开 TwinLink.exe。\n" +
                    "• 点击「安装三个必要组件」，会自动安装 Sunshine（被控采集）、Moonlight（控制画面）和 Tailscale（异地组网）。\n" +
                    "• 建议在被控电脑勾选「开机自启（托盘静默待命）」和「保持开机不休眠」。";
                actionBtn.Text = "✦ 打开组件安装向导";
                actionBtn.Visible = true;
            } else if (current == 1) {
                stepTitle.Text = "第 2 步：两台电脑登录同一个 Tailscale 账号";
                stepBody.Text =
                    "• 点击「登录 Tailscale」，在屏幕右下角托盘找到 Tailscale 图标并登录。\n" +
                    "• 两台电脑必须登录【同一个 Tailscale 账号】，登录成功后会自动分配 100.x.x.x 地址。\n" +
                    "• 回到 TwinLink 点一下「刷新」，对方电脑就会自动出现在首页「♡ 我的电脑」列表里！";
                actionBtn.Text = "☁ 启动本机 Tailscale 登录";
                actionBtn.Visible = true;
            } else if (current == 2) {
                stepTitle.Text = "第 3 步：首次 PIN 码配对（每台电脑只需配对一次）";
                stepBody.Text =
                    "1. 先在【被控电脑】点击「输入 PIN」打开 https://localhost:47990/（若浏览器提示证书不安全，点“高级 → 继续前往”），首次进入先设置一个用户名和密码并登录。\n" +
                    "2. 在【控制端】TwinLink 首页点击对方电脑卡片上的「配对」，会弹出 4 位数字 PIN 码（例如 0625）。\n" +
                    "3. 回到【被控电脑】刚登录的 Sunshine 网页顶部点「PIN」，输入这 4 位数字点 Send 即配对成功！";
                actionBtn.Text = "🔑 打开本机 Sunshine 首页 (localhost:47990)";
                actionBtn.Visible = true;
            } else {
                stepTitle.Text = "第 4 步：点一下就连接 & 文件/剪贴板自动互通";
                stepBody.Text =
                    "• 日常使用：打开 TwinLink → 点击对方电脑卡片上的「▶ 连接」即可秒连！\n" +
                    "• 剪贴板互通：连接期间，两边复制文字、网页表格或截图（Ctrl+C），另一边直接粘贴（Ctrl+V）。\n" +
                    "• 传文件/文件夹：直接把文件或文件夹拖进远程桌面窗口，或在两边直接 Ctrl+C / Ctrl+V 复制文件。\n" +
                    "• 常用快捷键：退出远程画面【Ctrl + Alt + Shift + Q】｜开关性能数据【Ctrl + Alt + Shift + S】。";
                actionBtn.Text = "♡ 打开文件互传启用说明 (Tailscale Send Files)";
                actionBtn.Visible = true;
            }
        }

        void RunStepAction() {
            try {
                if (current == 0) {
                    if (onInstall != null) onInstall();
                    else using (var f = new InstallerForm()) f.ShowDialog(this);
                } else if (current == 1) {
                    if (onLogin != null) onLogin();
                } else if (current == 2) {
                    SystemTools.Open("https://localhost:47990/");
                } else {
                    SystemTools.Open("https://login.tailscale.com/admin/settings/general");
                }
            } catch (Exception ex) {
                MessageBox.Show(this, ex.Message, "TwinLink", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    // 自绘二次元图文画布：用粉紫卡片、电脑图标、箭头和气泡直观画出每一步怎么操作。
    public class GuideCanvas : Control {
        public int Step;
        public GuideCanvas() {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Color.White;
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.White);

            var area = new RectangleF(4, 4, Width - 8, Height - 8);
            using (var bgPath = Theme.Round(area, 14))
            using (var lg = new LinearGradientBrush(area, Color.FromArgb(255, 246, 250), Color.FromArgb(245, 239, 255), LinearGradientMode.Horizontal)) {
                g.FillPath(lg, bgPath);
            }
            Theme.Sparkle(g, area.Right - 28, 22, 6, Theme.PinkLight);
            Theme.Heart(g, 26, area.Bottom - 22, 11, Theme.PinkLight);

            if (Step == 0) DrawStep1(g, area);
            else if (Step == 1) DrawStep2(g, area);
            else if (Step == 2) DrawStep3(g, area);
            else DrawStep4(g, area);
        }

        void DrawStep1(Graphics g, RectangleF a) {
            float cy = a.Y + a.Height / 2f + 14;
            float w = 152, h = 104, gap = 26;
            float startX = a.X + (a.Width - (w * 3 + gap * 2)) / 2f;
            DrawPillBox(g, new RectangleF(startX, cy - h / 2, w, h), "☀ Sunshine", "被控端桌面采集\n硬件编码服务", Theme.Pink, Theme.PinkSoft);
            DrawArrow(g, startX + w + 4, cy, startX + w + gap - 4, "+");
            DrawPillBox(g, new RectangleF(startX + w + gap, cy - h / 2, w, h), "🌙 Moonlight", "控制端高清画面\n144FPS 硬解串流", Theme.LavenderInk, Theme.LavenderSoft);
            DrawArrow(g, startX + w * 2 + gap + 4, cy, startX + w * 2 + gap * 2 - 4, "+");
            DrawPillBox(g, new RectangleF(startX + (w + gap) * 2, cy - h / 2, w, h), "☁ Tailscale", "异地跨网直连\n加密虚拟局域网", Color.FromArgb(46, 158, 92), Color.FromArgb(234, 250, 241));
            DrawTopBanner(g, a, "两台电脑都安装这 3 个免费开源组件（点下方按钮一键安装）");
        }

        void DrawStep2(Graphics g, RectangleF a) {
            float cy = a.Y + a.Height / 2f + 10;
            DrawComputer(g, new RectangleF(a.X + 46, cy - 48, 150, 96), "💻 你的电脑 A", "100.64.0.1 · 在线", Theme.Pink);
            DrawComputer(g, new RectangleF(a.Right - 196, cy - 48, 150, 96), "💻 另一台电脑 B", "100.64.0.2 · 在线", Theme.LavenderInk);
            var cloud = new RectangleF(a.X + a.Width / 2f - 78, cy - 42, 156, 84);
            DrawPillBox(g, cloud, "☁ 同一个账号", "Tailscale 自动组网\n首页自动发现设备", Theme.Pink, Color.White);
            DrawConnectLine(g, a.X + 198, cy, cloud.Left - 6);
            DrawConnectLine(g, cloud.Right + 6, cy, a.Right - 198);
            DrawTopBanner(g, a, "两端登录同一个 Tailscale 账号 → 首页「♡ 我的电脑」自动刷出对方");
        }

        void DrawStep3(Graphics g, RectangleF a) {
            float cy = a.Y + a.Height / 2f + 10;
            DrawPillBox(g, new RectangleF(a.X + 34, cy - 50, 170, 100), "① 控制端点击「配对」", "Moonlight 弹出 4 位码\n【 PIN: 0625 】", Theme.LavenderInk, Color.White);
            DrawArrow(g, a.X + 210, cy, a.X + 248, "→");
            DrawPillBox(g, new RectangleF(a.X + 252, cy - 50, 185, 100), "② 被控端打开网页", "https://localhost:47990/\n用自设账号密码登录", Theme.Pink, Color.White);
            DrawArrow(g, a.X + 442, cy, a.X + 476, "→");
            DrawPillBox(g, new RectangleF(a.X + 480, cy - 50, 146, 100), "③ 网页点 PIN", "填入 0625 点 Send\n✓ 配对永久生效", Color.FromArgb(46, 158, 92), Color.FromArgb(236, 252, 242));
            DrawTopBanner(g, a, "注意：被控端网页先访问 https://localhost:47990/ 首页登录，再点顶部 PIN");
        }

        void DrawStep4(Graphics g, RectangleF a) {
            float cy = a.Y + a.Height / 2f + 10;
            float w = 172, h = 100, gap = 22;
            float startX = a.X + (a.Width - (w * 3 + gap * 2)) / 2f;
            DrawPillBox(g, new RectangleF(startX, cy - h / 2, w, h), "▶ 一键连接桌面", "点设备卡片「▶ 连接」\n1080p / 144FPS 秒连", Theme.Pink, Color.White);
            DrawPillBox(g, new RectangleF(startX + w + gap, cy - h / 2, w, h), "📋 剪贴板 & 拖拽", "文字 / 截图直接粘贴\n文件 / 文件夹直接拖入", Theme.LavenderInk, Color.White);
            DrawPillBox(g, new RectangleF(startX + (w + gap) * 2, cy - h / 2, w, h), "⌨ 退出与统计", "退出：Ctrl+Alt+Shift+Q\n统计：Ctrl+Alt+Shift+S", Color.FromArgb(46, 158, 92), Color.White);
            DrawTopBanner(g, a, "配对后每次只需点「▶ 连接」；连上旧版对端会自动提示一键推送升级");
        }

        static void DrawTopBanner(Graphics g, RectangleF a, string text) {
            var pill = new RectangleF(a.X + 24, a.Y + 12, a.Width - 48, 28);
            using (var path = Theme.Round(pill, 14))
            using (var b = new SolidBrush(Color.FromArgb(220, 255, 255, 255))) g.FillPath(b, path);
            using (var f = new Font(Theme.FontName, 9.5f, FontStyle.Bold))
                TextRenderer.DrawText(g, "❀  " + text, f, Rectangle.Round(pill), Theme.Pink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        static void DrawPillBox(Graphics g, RectangleF r, string title, string body, Color accent, Color fill) {
            using (var shadow = Theme.Round(new RectangleF(r.X + 2, r.Y + 3, r.Width, r.Height), 16))
            using (var sb = new SolidBrush(Color.FromArgb(24, 200, 120, 170))) g.FillPath(sb, shadow);
            using (var path = Theme.Round(r, 16)) {
                using (var fb = new SolidBrush(fill)) g.FillPath(fb, path);
                using (var pen = new Pen( Color.FromArgb(140, accent), 1.6f)) g.DrawPath(pen, path);
            }
            using (var tf = new Font(Theme.FontName, 10f, FontStyle.Bold))
            using (var bf = new Font(Theme.FontName, 8.8f)) {
                var tr = new Rectangle((int)r.X + 6, (int)r.Y + 12, (int)r.Width - 12, 24);
                var br = new Rectangle((int)r.X + 6, (int)r.Y + 40, (int)r.Width - 12, (int)r.Height - 46);
                TextRenderer.DrawText(g, title, tf, tr, accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, body, bf, br, Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak);
            }
        }

        static void DrawComputer(Graphics g, RectangleF r, string name, string ip, Color accent) {
            DrawPillBox(g, r, name, ip + "\n♡ TwinLink 运行中", accent, Color.White);
        }

        static void DrawArrow(Graphics g, float x1, float y, float x2, string symbol) {
            using (var f = new Font(Theme.FontName, 14, FontStyle.Bold)) {
                var r = new Rectangle((int)x1, (int)y - 16, (int)(x2 - x1), 32);
                TextRenderer.DrawText(g, symbol, f, r, Theme.Pink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        static void DrawConnectLine(Graphics g, float x1, float y, float x2) {
            using (var pen = new Pen(Theme.PinkLight, 2.5f) { DashStyle = DashStyle.Dot }) {
                g.DrawLine(pen, x1, y, x2, y);
            }
            Theme.Heart(g, (x1 + x2) / 2f, y, 10, Theme.Pink);
        }
    }
}
