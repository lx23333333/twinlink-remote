using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TwinLink {
    public class MainForm : Form {
        readonly Settings settings;
        readonly StringBuilder logBuffer = new StringBuilder();
        readonly Label localBadge = new Label(), status = new Label(), updateLabel = new Label();
        readonly FlowLayoutPanel peerList = new FlowLayoutPanel();
        readonly Panel manualRow = new Panel();
        readonly TextBox manualHost = new TextBox();
        readonly KawaiiPanel updateBanner = new KawaiiPanel();
        readonly KawaiiButton qualityBtn = new KawaiiButton();
        readonly KawaiiButton updateIconBtn = new KawaiiButton { Text = "⬆ 更新", Primary = true, AutoSize = true, Visible = false, Padding = new Padding(10, 2, 10, 2), Margin = new Padding(6, 1, 0, 1) };
        readonly System.Windows.Forms.Timer fileMonitor = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly NotifyIcon tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "TwinLink" };
        readonly PrivacyController privacy = new PrivacyController();
        FloatingBarForm floatingBar;
        UpdateProgressForm activeUpdateDialog;
        string availableUpdateVersion;
        bool busy, startMinimized, isPreview;
        SessionFilesForm sessionFiles;
        SettingsForm settingsForm;
        AutoFilesService automaticFiles;
        AutoFileConnection fileConnection;
        string fileSession, filePeer, readyError, localIp, lastConnectFileError, activeStreamTarget;
        bool fileController, preparingFiles, monitoringFiles, sawStream, previousLive, shuttingDown, manualStoppedFiles;
        bool permissionAttempted, allowExit;
        bool hasComponents, hasSunshinePort;
        AutoPeer[] cachedPeers = new AutoPeer[0];
        int readyTicks;
        DateTime launchedStream, lastPulse, lastAutoReconnect;

        public Settings CurrentSettings { get { return settings; } }

        public MainForm(bool preview = false, bool minimized = false) {
            isPreview = preview;
            startMinimized = minimized && !preview;
            settings = Core.Load();
            settings.Overlay = false;

            Text = "TwinLink " + Core.Build + " · 双向远程桌面 ♡";
            Font = new Font(Theme.FontName, 10);
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            try { Icon = Theme.AppIcon; tray.Icon = Theme.AppIcon; } catch { }
            ClientSize = new Size(660, 680);
            MinimumSize = new Size(640, 620);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 10), ColumnCount = 1, RowCount = 6, BackColor = Theme.Bg };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 104)); // Header
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));  // Local status pill
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));  // Device cards
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // Dynamic update banner
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));  // Bottom action bar
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));  // Status bar
            Controls.Add(root);

            // 1. 看板娘横幅
            var header = new KawaiiHeader {
                Dock = DockStyle.Fill,
                Title = "TwinLink",
                Badge = "v" + Core.Build + " ♡",
                Subtitle = "",
                Margin = new Padding(0, 0, 0, 6)
            };
            root.Controls.Add(header, 0, 0);

            // 2. 本机状态胶囊
            var localBar = new KawaiiPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 7, 10, 8), Margin = new Padding(0, 2, 0, 6), Radius = 16 };
            var localRight = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Color.White, Padding = new Padding(0, 1, 0, 0) };
            updateIconBtn.Font = new Font(Theme.FontName, 9, FontStyle.Bold);
            updateIconBtn.Click += (s, e) => StartInteractiveUpdate();
            localRight.Controls.Add(updateIconBtn);
            localRight.Controls.Add(SmallBtn("新手教程", () => OpenGuide()));
            localRight.Controls.Add(SmallBtn("刷新", async () => await RefreshState()));
            localRight.Controls.Add(SmallBtn("输入 PIN", () => OpenPinDialog(null)));
            localBadge.Dock = DockStyle.Fill;
            localBadge.Text = "● 正在检查本机状态…";
            localBadge.ForeColor = Theme.LavenderInk;
            localBadge.TextAlign = ContentAlignment.MiddleLeft;
            localBadge.Cursor = Cursors.Hand;
            localBadge.Click += (s, e) => {
                try {
                    if (!String.IsNullOrEmpty(localIp)) CopyLocalIp();
                    else OpenSettings();
                } catch (Exception ex) { Error(ex); }
            };
            localBar.Controls.Add(localBadge);
            localBar.Controls.Add(localRight);
            root.Controls.Add(localBar, 0, 1);

            // 3. 我的电脑卡片区
            var devicesCard = new KawaiiPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 12), Margin = new Padding(0, 2, 0, 6) };
            var devHeader = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.White };
            devHeader.Controls.Add(new Label {
                Text = "♡ 我的电脑",
                Dock = DockStyle.Left,
                AutoSize = true,
                Font = new Font(Theme.FontName, 11.5f, FontStyle.Bold),
                ForeColor = Theme.Pink,
                Padding = new Padding(0, 4, 0, 0)
            });
            var toggleManual = SmallBtn("手动输入 IP", () => {
                manualRow.Visible = !manualRow.Visible;
                if (manualRow.Visible) manualHost.Focus();
            });
            toggleManual.Dock = DockStyle.Right;
            devHeader.Controls.Add(toggleManual);

            manualRow.Dock = DockStyle.Top;
            manualRow.Height = 42;
            manualRow.BackColor = Color.White;
            manualRow.Visible = false;
            manualRow.Padding = new Padding(0, 4, 0, 4);
            var manualFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Color.White };
            manualHost.Width = 235;
            manualHost.Text = settings.Host;
            manualHost.BackColor = Theme.Field;
            manualHost.ForeColor = Theme.Ink;
            manualHost.BorderStyle = BorderStyle.FixedSingle;
            manualHost.Margin = new Padding(0, 4, 6, 0);
            manualFlow.Controls.Add(manualHost);
            manualFlow.Controls.Add(MakeBtn("连接", async () => await ConnectTo(manualHost.Text.Trim()), true, "▶", 10));
            manualFlow.Controls.Add(MakeBtn("配对", () => PairTo(manualHost.Text.Trim()), false, null, 10));
            manualRow.Controls.Add(manualFlow);

            peerList.Dock = DockStyle.Fill;
            peerList.FlowDirection = FlowDirection.TopDown;
            peerList.WrapContents = false;
            peerList.AutoScroll = true;
            peerList.BackColor = Color.White;
            peerList.Padding = new Padding(0, 6, 0, 0);

            devicesCard.Controls.Add(peerList);
            devicesCard.Controls.Add(manualRow);
            devicesCard.Controls.Add(devHeader);
            root.Controls.Add(devicesCard, 0, 2);

            // 4. 动态升级提醒条（默认隐藏，连上旧版对端时自动浮现）
            updateBanner.Dock = DockStyle.Top;
            updateBanner.Height = 46;
            updateBanner.Padding = new Padding(14, 6, 10, 6);
            updateBanner.Margin = new Padding(0, 0, 0, 6);
            updateBanner.BackColor = Theme.PinkSoft;
            updateBanner.Visible = false;
            var pushNowBtn = MakeBtn("一键推送升级", () => PushUpdate(), true, "✦", 10);
            pushNowBtn.Dock = DockStyle.Right;
            updateLabel.Dock = DockStyle.Fill;
            updateLabel.ForeColor = Theme.Pink;
            updateLabel.Font = new Font(Theme.FontName, 9.5f, FontStyle.Bold);
            updateLabel.TextAlign = ContentAlignment.MiddleLeft;
            updateBanner.Controls.Add(updateLabel);
            updateBanner.Controls.Add(pushNowBtn);
            root.Controls.Add(updateBanner, 0, 3);

            // 5. 底部极简工具栏
            var bottomBar = new KawaiiCard { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 10, 6), WrapContents = false, Margin = new Padding(0, 2, 0, 2), Radius = 16 };
            qualityBtn.AutoSize = true;
            qualityBtn.Padding = new Padding(10, 3, 10, 3);
            qualityBtn.Margin = new Padding(0, 0, 6, 4);
            qualityBtn.Click += (s, e) => ShowQualityMenu(qualityBtn);
            UpdateQualityButton();
            bottomBar.Controls.Add(qualityBtn);
            bottomBar.Controls.Add(MakeBtn("文件互传", () => OpenFileTransfer(settings.Host), false, "♡", 10));
            bottomBar.Controls.Add(MakeBtn("文件状态", () => OpenSessionFiles(), false, null, 10));
            bottomBar.Controls.Add(MakeBtn("设置与工具", () => OpenSettings(), false, "⚙", 10));
            root.Controls.Add(bottomBar, 0, 4);

            // 6. 颜文字状态行
            var statusRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0), BackColor = Theme.Bg };
            statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            statusRow.Controls.Add(new Label { Text = "(｡･ω･｡)ﾉ♡", AutoSize = true, ForeColor = Theme.Pink, Font = new Font(Theme.FontName, 9, FontStyle.Bold), Margin = new Padding(4, 4, 8, 0) }, 0, 0);
            status.Text = "文件与剪贴板随远程连接自动启用";
            status.Dock = DockStyle.Fill;
            status.ForeColor = Theme.Muted;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Font = new Font(Theme.FontName, 9);
            statusRow.Controls.Add(status, 1, 0);
            root.Controls.Add(statusRow, 0, 5);

            RenderDeviceCards();

            fileMonitor.Tick += async (s, e) => await MonitorFiles();
            if (!preview) Shown += async (s, e) => {
                if (startMinimized) Hide();
                if (settings.KeepAwake) HostHelpers.SetKeepAwake(true);
                int cleaned = HostHelpers.CleanCache(TimeSpan.FromHours(24));
                if (cleaned > 0) Log("启动时已自动清理 " + cleaned + " 项超过 24 小时的旧缓存。");
                automaticFiles = new AutoFilesService(System.Threading.SynchronizationContext.Current, OnFileControl);
                fileMonitor.Start();
                await ReadyFiles();
                await GuardAsync(RefreshState);
            };
            if (!preview) {
                var menu = new ContextMenuStrip();
                menu.Items.Add("打开 TwinLink", null, (s, e) => { Show(); WindowState = FormWindowState.Normal; Activate(); });
                menu.Items.Add("文件状态", null, (s, e) => OpenSessionFiles());
                menu.Items.Add("设置与工具", null, (s, e) => OpenSettings());
                menu.Items.Add("复制本机跨网 IP", null, (s, e) => { try { CopyLocalIp(); } catch (Exception ex) { Error(ex); } });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("退出 TwinLink", null, (s, e) => { allowExit = true; Close(); });
                tray.ContextMenuStrip = menu;
                tray.Visible = true;
                tray.DoubleClick += (s, e) => { Show(); WindowState = FormWindowState.Normal; Activate(); };
                FormClosing += (s, e) => {
                    if (!allowExit && e.CloseReason == CloseReason.UserClosing) {
                        e.Cancel = true;
                        Hide();
                        tray.ShowBalloonTip(3000, "TwinLink 在托盘待命中 ♡", "文件与剪贴板会随远程连接自动工作哦～右键托盘图标可完全退出。", ToolTipIcon.Info);
                    }
                };
            }
            FormClosing += (s, e) => { try { Core.Save(settings); } catch { } };
            FormClosing += (s, e) => {
                if (e.Cancel) return;
                shuttingDown = true;
                HostHelpers.SetKeepAwake(false);
                privacy.ResetAll();
                if (floatingBar != null && !floatingBar.IsDisposed) { floatingBar.Close(); floatingBar.Dispose(); floatingBar = null; }
                fileMonitor.Stop();
                if (fileConnection != null) { fileConnection.Dispose(); fileConnection = null; }
                if (automaticFiles != null) automaticFiles.Dispose();
                if (sessionFiles != null && !sessionFiles.IsDisposed) { sessionFiles.CloseAutomatic(); if (!sessionFiles.IsDisposed) e.Cancel = true; }
            };
            FormClosed += (s, e) => { fileMonitor.Dispose(); tray.Dispose(); };
        }

        Button MakeBtn(string text, Action click, bool primary, string glyph, int padX) {
            var b = new KawaiiButton { Text = text, Primary = primary, Glyph = glyph, AutoSize = true, Padding = new Padding(padX, 3, padX, 3), Margin = new Padding(0, 0, 6, 4) };
            b.Click += (s, e) => { try { click(); } catch (Exception ex) { Error(ex); } };
            return b;
        }
        Button MakeBtn(string text, Func<Task> click, bool primary, string glyph, int padX) {
            return MakeBtn(text, (Action)(async () => await GuardAsync(click)), primary, glyph, padX);
        }
        Button SmallBtn(string text, Action click) {
            var b = new KawaiiButton { Text = text, AutoSize = true, Font = new Font(Theme.FontName, 9), Padding = new Padding(9, 2, 9, 2), Margin = new Padding(6, 1, 0, 1) };
            b.Click += (s, e) => { try { click(); } catch (Exception ex) { Error(ex); } };
            return b;
        }
        Button SmallBtn(string text, Func<Task> click) {
            return SmallBtn(text, (Action)(async () => await GuardAsync(click)));
        }

        void UpdateQualityButton() {
            string name = settings.Fps >= 120 ? "高刷" : (settings.Bitrate <= 12 ? "中继" : "均衡");
            qualityBtn.Text = "画质：" + name + " " + settings.Fps + "/" + settings.Bitrate + "M ▾";
        }

        void ShowQualityMenu(Control anchor) {
            var menu = new ContextMenuStrip();
            menu.Items.Add("高刷直连（144 FPS / 50 Mbps）", null, (s, e) => ApplyPreset(144, 50, "高刷直连"));
            menu.Items.Add("跨网均衡（60 FPS / 20 Mbps）", null, (s, e) => ApplyPreset(60, 20, "跨网均衡"));
            menu.Items.Add("中继应急（60 FPS / 10 Mbps）", null, (s, e) => ApplyPreset(60, 10, "中继应急"));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("更多画质与高级参数…", null, (s, e) => OpenSettings());
            menu.Show(anchor, new Point(0, anchor.Height));
        }

        void ApplyPreset(int targetFps, int targetBitrate, string label) {
            settings.Fps = targetFps;
            settings.Bitrate = targetBitrate;
            try { Core.Save(settings); } catch { }
            UpdateQualityButton();
            status.Text = "已切换画质预设「" + label + "」：" + targetFps + " FPS / " + targetBitrate + " Mbps";
            Log(status.Text);
        }

        void RenderDeviceCards() {
            peerList.SuspendLayout();
            peerList.Controls.Clear();
            int cardWidth = Math.Max(540, peerList.ClientSize.Width - 12);

            // 若首次配置未完成（非预览模式），显示清晰 3 步引导卡
            if (!isPreview && (!hasComponents || String.IsNullOrEmpty(localIp) || !hasSunshinePort)) {
                var guide = new KawaiiCard { Width = cardWidth, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Field, Padding = new Padding(14, 10, 14, 10), Margin = new Padding(0, 0, 0, 10), Radius = 14 };
                guide.Controls.Add(new Label { Text = "✦ 首次准备（完成后自动隐藏）", Font = new Font(Theme.FontName, 10, FontStyle.Bold), ForeColor = Theme.Pink, AutoSize = true, Margin = new Padding(0, 0, 0, 6) });
                guide.Controls.Add(MakeStepRow(hasComponents, "1. 安装 Sunshine / Moonlight / Tailscale", "安装组件", () => Install(this)));
                guide.Controls.Add(MakeStepRow(!String.IsNullOrEmpty(localIp), "2. 登录 Tailscale 跨网账户", "去登录", () => Login()));
                guide.Controls.Add(MakeStepRow(hasSunshinePort, "3. 启动本机 Sunshine 并设置密码", "打开设置", () => SystemTools.Open("https://localhost:47990/")));
                peerList.Controls.Add(guide);
            }

            if (cachedPeers.Length > 0) {
                foreach (var peer in cachedPeers) {
                    peerList.Controls.Add(MakePeerRow(
                        String.IsNullOrEmpty(peer.Host) ? peer.IP : peer.Host,
                        peer.IP,
                        peer.Online,
                        peer.Online ? "在线" : "离线",
                        cardWidth));
                }
            } else if (!String.IsNullOrWhiteSpace(settings.Host)) {
                peerList.Controls.Add(MakePeerRow(
                    "上次连接的电脑",
                    settings.Host.Trim(),
                    true,
                    "点击直接连接",
                    cardWidth));
            } else {
                var empty = new Label {
                    Text = "还没有发现同账户的其他电脑。\n请确认另一台电脑也登录了同一个 Tailscale 账户，\n或点右上角「手动输入 IP」直接连接。",
                    AutoSize = true,
                    MaximumSize = new Size(cardWidth - 16, 0),
                    ForeColor = Theme.Muted,
                    Padding = new Padding(6, 14, 6, 14)
                };
                peerList.Controls.Add(empty);
            }

            peerList.ResumeLayout();
        }

        Control MakeStepRow(bool done, string text, string actionText, Action action) {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Field, Margin = new Padding(0, 2, 0, 2) };
            row.Controls.Add(new Label {
                Text = (done ? "✓  " : "○  ") + text,
                AutoSize = true,
                ForeColor = done ? Color.FromArgb(46, 158, 92) : Theme.Ink,
                Padding = new Padding(0, 5, 10, 0)
            });
            if (!done) row.Controls.Add(SmallBtn(actionText, action));
            return row;
        }

        Control MakePeerRow(string name, string ip, bool online, string badge, int width) {
            var card = new KawaiiPanel { Width = width, Height = 68, BackColor = Theme.Field, Padding = new Padding(14, 10, 12, 10), Margin = new Padding(0, 0, 0, 8), Radius = 14 };
            var actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Theme.Field, Padding = new Padding(0, 6, 0, 0) };
            actions.Controls.Add(MakeBtn("连接", async () => await ConnectTo(ip), true, "▶", 12));
            actions.Controls.Add(MakeBtn("传文件", () => OpenFileTransfer(ip), false, null, 9));
            actions.Controls.Add(MakeBtn("配对", () => PairTo(ip), false, null, 9));

            var info = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Field };
            info.Controls.Add(new Label {
                Text = ip + "  ·  " + badge,
                Dock = DockStyle.Bottom,
                Height = 20,
                Font = new Font(Theme.FontName, 9),
                ForeColor = online ? Color.FromArgb(46, 158, 92) : Theme.Muted
            });
            info.Controls.Add(new Label {
                Text = (online ? "● " : "○ ") + name,
                Dock = DockStyle.Top,
                Height = 24,
                Font = new Font(Theme.FontName, 10.5f, FontStyle.Bold),
                ForeColor = Theme.Ink
            });
            card.Controls.Add(info);
            card.Controls.Add(actions);
            return card;
        }

        void Error(Exception ex) { Log("未完成：" + ex.Message); if (!isPreview && !IsDisposed) MessageBox.Show(this, ex.Message, "TwinLink", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        async Task GuardAsync(Func<Task> action) { if (busy) return; busy = true; UseWaitCursor = true; try { await action(); } catch (Exception ex) { Error(ex); } finally { UseWaitCursor = false; busy = false; } }
        void Log(string message) {
            logBuffer.Append(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.SyncLogs();
        }
        string Require(string name) {
            string p = Core.Find(name, name == "Moonlight" ? settings.MoonlightPath : null);
            if (p == null) throw new Exception("尚未找到 " + name + "。请先在「设置与工具」安装组件；使用便携版 Moonlight 时可手动选择路径。");
            return p;
        }
        void CopyLocalIp() {
            if (String.IsNullOrEmpty(localIp)) throw new Exception("请先登录 Tailscale 账户并点击刷新。");
            Clipboard.SetText(localIp);
            status.Text = "本机跨网 IP 已复制：" + localIp;
            Log(status.Text);
        }
        void Install(IWin32Window owner = null) {
            using (var installer = new InstallerForm()) { installer.ShowDialog(owner ?? this); }
            Log("安装向导已关闭，正在刷新准备状态…");
            if (!isPreview && !IsDisposed) { var _ = GuardAsync(RefreshState); }
        }
        public GuideForm CreateGuideDialog() {
            return new GuideForm(() => Install(this), Login);
        }
        void OpenGuide() {
            using (var g = CreateGuideDialog()) g.ShowDialog(this);
        }
        void OpenFileTransfer(string targetHost) {
            using (var transfer = new FileTransferForm((targetHost ?? "").Trim())) transfer.ShowDialog(this);
        }
        public SettingsForm CreateSettingsDialog() {
            return new SettingsForm(
                settings,
                () => logBuffer.ToString(),
                updated => {
                    try { Core.Save(updated); } catch { }
                    manualHost.Text = updated.Host;
                    UpdateQualityButton();
                    RenderDeviceCards();
                },
                owner => Install(owner),
                Login,
                SelectMoonlight,
                PushUpdate,
                () => { var _ = GuardAsync(RefreshState); },
                DiagnoseHost,
                isPreview);
        }
        void OpenSettings() {
            if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Activate(); settingsForm.SyncLogs(); return; }
            using (var dlg = CreateSettingsDialog()) {
                settingsForm = dlg;
                dlg.ShowDialog(this);
                settingsForm = null;
            }
        }
        public FloatingBarForm CreateFloatingBar() {
            var bar = new FloatingBarForm();
            bar.OpenFilesRequested += () => OpenSessionFiles();
            bar.PrivacyChanged += (shield, mute) => {
                try {
                    if (sessionFiles != null && !sessionFiles.IsDisposed && sessionFiles.IsEnabled) {
                        sessionFiles.SendPrivacy(shield, mute);
                        status.Text = "已通知对方：" + (shield ? "开启隐私屏 " : "关闭隐私屏 ") + "· " + (mute ? "静音扬声器" : "恢复音量");
                        Log(status.Text);
                    }
                } catch (Exception ex) { Error(ex); }
            };
            return bar;
        }
        SessionFilesForm NewFileStatus() {
            var form = new SessionFilesForm(settings.Host, tray.Visible ? tray : null);
            form.StopRequested += () => { manualStoppedFiles = true; EndFiles(); };
            form.ProgressChanged += text => {
                if (floatingBar != null && !floatingBar.IsDisposed) floatingBar.SetTransferProgress(text);
                if (!String.IsNullOrEmpty(text)) status.Text = text;
            };
            form.PrivacyReceived += (shield, mute) => {
                if (!fileController) {
                    privacy.Apply(shield, mute);
                    status.Text = (shield || mute)
                        ? ("被控保护中：" + (shield ? "物理隐私屏已开启 " : "") + (mute ? "扬声器已静音" : ""))
                        : "对方已关闭隐私屏与静音保护";
                    Log(status.Text);
                }
            };
            form.UpdateAvailable += ver => ShowReceiveUpdateIcon(ver);
            form.UpdateDownloadProgress += (done, total) => {
                if (activeUpdateDialog != null && !activeUpdateDialog.IsDisposed) activeUpdateDialog.ReportProgress(done, total);
            };
            form.UpdateReady += ver => {
                ShowReceiveUpdateIcon(ver);
                if (activeUpdateDialog != null && !activeUpdateDialog.IsDisposed) activeUpdateDialog.ReportDownloaded(ver);
            };
            form.UpdateFailed += err => {
                if (activeUpdateDialog != null && !activeUpdateDialog.IsDisposed) activeUpdateDialog.ReportError(err);
            };
            form.FormClosed += (s, e) => { if (shuttingDown && allowExit && !IsDisposed) BeginInvoke((Action)(() => Close())); };
            return form;
        }
        public void ShowReceiveUpdateIcon(string version) {
            if (String.IsNullOrEmpty(version)) return;
            try {
                if (new Version(version).CompareTo(new Version(Core.Build)) <= 0) return;
            } catch { }
            availableUpdateVersion = version;
            updateIconBtn.Text = "⬆ 更新 " + version;
            updateIconBtn.Visible = true;
            status.Text = "发现新版 v" + version + "，点上方「⬆ 更新」一键升级并自动重启 ♡";
        }
        void StartInteractiveUpdate() {
            if (activeUpdateDialog != null && !activeUpdateDialog.IsDisposed) { activeUpdateDialog.Activate(); return; }
            bool alreadyStaged = Updater.HasPending();
            string ver = Updater.PendingVersion() ?? availableUpdateVersion ?? "";
            if (!alreadyStaged && (sessionFiles == null || sessionFiles.IsDisposed || !sessionFiles.IsEnabled)) {
                MessageBox.Show(this, "当前远程会话已断开，无法从对方拉取更新。请重新连接后再点击「⬆ 更新」。", "TwinLink 更新提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var dlg = new UpdateProgressForm(
                ver,
                alreadyStaged,
                () => { if (sessionFiles != null && !sessionFiles.IsDisposed) sessionFiles.RequestUpdate(); },
                () => RestartIntoNewVersion())) {
                activeUpdateDialog = dlg;
                dlg.ShowDialog(this);
                activeUpdateDialog = null;
            }
        }
        void RestartIntoNewVersion() {
            try {
                EndFiles();
                if (Updater.Apply()) {
                    allowExit = true;
                    shuttingDown = true;
                    try { tray.Visible = false; tray.Dispose(); } catch { }
                    Application.Exit();
                    Environment.Exit(0);
                    return;
                }
                MessageBox.Show(this, "自动替换程序文件未完成（请确认程序目录可写且未被杀毒软件拦截）。更新包已保留在程序目录，下次手动重启 TwinLink 时会再次尝试应用。", "TwinLink 更新提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            } catch (Exception ex) { Error(ex); }
        }
        void OpenSessionFiles() {
            if (sessionFiles == null || sessionFiles.IsDisposed) sessionFiles = NewFileStatus();
            if (!sessionFiles.Visible) sessionFiles.Show(this); else sessionFiles.Activate();
        }
        void PushUpdate() {
            if (sessionFiles == null || sessionFiles.IsDisposed || !sessionFiles.IsEnabled) {
                if (BridgeDesktop.HasStreamWindow()) {
                    string reason = String.IsNullOrEmpty(lastConnectFileError) ? "对方 TCP 48179 未响应" : lastConnectFileError;
                    throw new InvalidOperationException("远程画面已经连上啦，但文件 / 更新通道没有建立（原因：" + reason + "）。\n\n请检查：\n1. 两台电脑均只运行一个新版 TwinLink（避免托盘残留旧版占用 48179 端口）；\n2. 对方 Windows 防火墙已允许该 TwinLink.exe。\n\n确认后退出远程画面（Ctrl+Alt+Shift+Q）重新连接即可推送。");
                }
                throw new InvalidOperationException("请先连接远程桌面。更新包只随当前会话推送，没有会话时不会向任何设备发送程序。");
            }
            sessionFiles.PushBuild();
            status.Text = "正在向对方推送 TwinLink " + Core.Build + "…";
            Log("开始向对方推送 TwinLink " + Core.Build + "。对方会收到提示，重新打开程序后生效。");
        }
        void Login() {
            string p = Require("Tailscale");
            SystemTools.Launch(Path.Combine(Path.GetDirectoryName(p), "tailscale-ipn.exe"), "");
            status.Text = "请在右下角 Tailscale 托盘菜单中登录账户";
            Log(status.Text);
        }
        void SelectMoonlight() {
            using (var d = new OpenFileDialog { Filter = "Moonlight (Moonlight.exe)|Moonlight.exe", Title = "选择 Moonlight.exe" }) {
                if (d.ShowDialog(this) == DialogResult.OK) {
                    settings.MoonlightPath = d.FileName;
                    Core.Save(settings);
                    Log("已保存 Moonlight 路径：" + d.FileName);
                }
            }
        }
        public SunshinePinForm CreatePinDialog(string remoteHost = null) {
            return new SunshinePinForm(remoteHost, async (peer, pin, user, pass) => {
                if (automaticFiles == null) automaticFiles = new AutoFilesService(System.Threading.SynchronizationContext.Current, OnFileControl);
                return await automaticFiles.PairRemotePin(peer, pin, user, pass);
            });
        }
        void OpenPinDialog(string remoteHost) {
            using (var dlg = CreatePinDialog(remoteHost)) dlg.ShowDialog(this);
        }
        void PairTo(string targetHost) {
            string h = Core.ValidateHost(targetHost);
            settings.Host = h;
            manualHost.Text = h;
            Core.Save(settings);
            SystemTools.Launch(Require("Moonlight"), "pair " + Core.Quote(h));
            status.Text = "已弹出配对 PIN，可直接在弹窗免浏览器一键提交";
            Log("配对窗口已启动（目标 " + h + "）。可在弹窗中直接填入 4 位 PIN 与对方 Sunshine 账号密码一键完成配对。");
            OpenPinDialog(h);
        }
        async Task ConnectTo(string targetHost) {
            if (BridgeDesktop.HasStreamWindow()) throw new InvalidOperationException("请先退出当前远程画面（Ctrl+Alt+Shift+Q），再发起新的连接。");
            string activeController = (!fileController && fileSession != null) ? (filePeer ?? "对方电脑") : HostHelpers.IncomingRemotePeer();
            if (!String.IsNullOrEmpty(activeController)) {
                throw new InvalidOperationException(
                    "已拦截双向同时连接（防万花筒死锁）♡\n\n" +
                    "检测到本机当前正在被对方（" + activeController + "）远程控制中！\n" +
                    "若此时反连对方，两端会互相采集画面形成无限万花筒，且鼠标键盘会互相死锁无法操作。\n\n" +
                    "请先在控制端按 Ctrl + Alt + Shift + Q（或点顶部悬浮条「退出远控」）断开当前连接，再反过来连接。");
            }
            settings.Host = Core.ValidateHost(targetHost);
            activeStreamTarget = settings.Host;
            manualStoppedFiles = false;
            manualHost.Text = settings.Host;
            string executable = Require("Moonlight"), args = Core.StreamArgs(settings);
            if (settings.Fullscreen) args = args.Replace("--display-mode fullscreen", "--display-mode borderless");
            Core.Save(settings);
            preparingFiles = true;
            try {
                EndFiles();
                if (automaticFiles == null) automaticFiles = new AutoFilesService(System.Threading.SynchronizationContext.Current, OnFileControl);
                try {
                    lastConnectFileError = null;
                    fileConnection = await automaticFiles.Connect(settings.Host);
                    fileSession = fileConnection.Initial.Session;
                    filePeer = fileConnection.Peer;
                    fileController = true;
                    sawStream = previousLive = false;
                    launchedStream = DateTime.UtcNow;
                    lastPulse = DateTime.MinValue;
                    await ActivateFiles(fileConnection.Self, filePeer, fileConnection.Initial.Key, true, fileConnection.Initial.Build);
                    string peerVer = String.IsNullOrEmpty(fileConnection.Initial.Build) ? "未知" : fileConnection.Initial.Build;
                    status.Text = "已连接准备：对方 " + peerVer + " / 本机 " + Core.Build + "，剪贴板与文件已就绪";
                    Log(status.Text);
                    ShowUpdateBannerIfNeeded(fileConnection.Initial.Build);
                } catch (Exception ex) {
                    EndFiles();
                    lastConnectFileError = ex.Message;
                    if (HostHelpers.IsKaleidoscopeBlock(ex.Message)) {
                        string cleanMsg = ex.Message.Replace("KALEIDOSCOPE_BLOCK:", "").Trim();
                        status.Text = "已拦截双向互连（防万花筒死锁）";
                        throw new InvalidOperationException(cleanMsg);
                    }
                    status.Text = "远程画面可继续连接；文件通道未就绪（详见设置→日志）";
                    Log("文件功能未就绪：" + ex.Message);
                }
                // 启动 Moonlight 前最后一次复核本机是否刚被对方连入（防双端同时点击竞态）
                string raceController = (!fileController && fileSession != null) ? (filePeer ?? "对方电脑") : HostHelpers.IncomingRemotePeer();
                if (!String.IsNullOrEmpty(raceController)) {
                    EndFiles();
                    throw new InvalidOperationException("检测到对方（" + raceController + "）刚刚连入本机，已自动取消本次反向连接以防止万花筒死锁。");
                }
                try { SystemTools.Launch(executable, args); } catch { EndFiles(); throw; }
                Log("已请求连接 " + settings.Host + "：1080p / " + settings.Fps + " FPS / " + settings.Bitrate + " Mbps。");
            } finally { preparingFiles = false; }
        }
        void ShowUpdateBannerIfNeeded(string peerBuild) {
            if (String.IsNullOrEmpty(peerBuild) || peerBuild == Core.Build) { updateBanner.Visible = false; return; }
            try {
                var peerV = new Version(peerBuild);
                var selfV = new Version(Core.Build);
                if (selfV.CompareTo(peerV) > 0) {
                    updateLabel.Text = "✦ 发现对方为旧版 " + peerBuild + "，可一键推送升级到 " + Core.Build;
                    updateBanner.Visible = true;
                    return;
                }
                if (peerV.CompareTo(selfV) > 0) {
                    ShowReceiveUpdateIcon(peerBuild);
                }
            } catch { }
            updateBanner.Visible = false;
        }
        async Task ReadyFiles() {
            if (shuttingDown || automaticFiles == null) return;
            try {
                if (!permissionAttempted && Core.Find("Tailscale", null) != null) {
                    permissionAttempted = true;
                    if (!NetworkPermissions.IsConfigured()) {
                        Log("首次准备文件与剪贴板网络权限，请留意 Windows 管理员确认。");
                        try { if (await NetworkPermissions.InstallRule() != 0) Log("网络权限未配置成功；若文件连接失败，请允许本程序通过 Windows 防火墙。"); }
                        catch (Exception ex) { Log("网络权限未配置：" + ex.Message); }
                    }
                }
                if (shuttingDown) return;
                await automaticFiles.Ready();
                if (fileSession == null) status.Text = "文件与剪贴板已待命，点一下设备即可连接";
                readyError = null;
            } catch (Exception ex) {
                if (readyError != ex.Message) { Log("文件接收待命未就绪：" + ex.Message); readyError = ex.Message; }
            }
        }
        async Task ActivateFiles(string local, string remote, string key, bool controller, string remoteBuild = null) {
            if (sessionFiles != null && !sessionFiles.IsDisposed) {
                sessionFiles.CloseAutomatic();
                for (int i = 0; i < 100 && !sessionFiles.IsDisposed; i++) await Task.Delay(50);
                if (!sessionFiles.IsDisposed) throw new InvalidOperationException("正在结束上一项文件处理，请稍后重连。");
            }
            sessionFiles = NewFileStatus();
            await sessionFiles.StartAutomatic(local, remote, key, controller, remoteBuild);
        }
        async Task<FileControl> OnFileControl(string source, FileControl request) {
            if (shuttingDown) return new FileControl { Error = "TwinLink 正在退出。" };
            if (request.Action == "begin") {
                if (preparingFiles || fileController || BridgeDesktop.HasStreamWindow() || HostHelpers.OutgoingRemotePeer() != null) {
                    return new FileControl {
                        Accepted = false,
                        Error = "KALEIDOSCOPE_BLOCK:已拦截双向同时连接（防万花筒死锁）♡\n\n对方电脑当前正在远程控制中！为防止两端互相捕获画面形成万花筒及键鼠失控，已拒绝反向连接。\n请先在控制端按 Ctrl + Alt + Shift + Q 退出当前远控。"
                    };
                }
                if (fileSession != null) return new FileControl { Error = "KALEIDOSCOPE_BLOCK:此电脑已有远程文件会话，请结束原会话后重连。" };
                string key = BridgePacket.NewKey();
                fileSession = request.Session;
                filePeer = source;
                fileController = false;
                try {
                    await ActivateFiles(automaticFiles.LocalIP, source, key, false, request.Build);
                    status.Text = "对方已接入（" + (String.IsNullOrEmpty(request.Build) ? "未知版本" : request.Build) + "），剪贴板与文件就绪";
                    ShowUpdateBannerIfNeeded(request.Build);
                    return new FileControl { Accepted = true, Key = key };
                } catch { EndFiles(); throw; }
            }
            if (fileSession != request.Session || filePeer != source || fileController) return new FileControl { Error = "文件会话已结束。" };
            if (request.Action == "end") { EndFiles(); return new FileControl { Accepted = true }; }
            if (request.Action == "pulse" && sessionFiles != null && sessionFiles.IsEnabled) {
                sessionFiles.SetLive(request.Live);
                status.Text = request.Live ? "远程连接中：文件拖拽与双端剪贴板已自动启用" : "正在等待远程画面…";
                return new FileControl { Accepted = true };
            }
            return new FileControl { Error = "文件同步已停止，请重新连接。" };
        }
        void EndFiles() {
            fileSession = null; filePeer = null; fileController = false; sawStream = previousLive = false;
            updateBanner.Visible = false;
            privacy.ResetAll();
            if (floatingBar != null && !floatingBar.IsDisposed) { floatingBar.ResetState(); floatingBar.Hide(); }
            if (fileConnection != null) { fileConnection.Dispose(); fileConnection = null; }
            if (sessionFiles != null && !sessionFiles.IsDisposed) sessionFiles.CloseAutomatic();
            if (!shuttingDown) status.Text = "会话已结束，下次连接远程桌面时自动恢复";
        }
        async Task MonitorFiles() {
            if (monitoringFiles || preparingFiles || shuttingDown) return;
            monitoringFiles = true;
            try {
                // 实时防万花筒看门狗：如果本机当前正作为【被控端】被远控，却同时打开了本地 Moonlight 画面（例如直接从桌面启动了 Moonlight），1 秒内自动熔断关闭本地 Moonlight 自救！
                bool beingControlled = (fileSession != null && !fileController) || (!fileController && HostHelpers.IncomingRemotePeer() != null);
                if (beingControlled && BridgeDesktop.HasStreamWindow()) {
                    BridgeDesktop.TerminateMoonlightProcesses();
                    string warn = "已自动熔断双向互连 ♡：检测到本机正被远控时启动了反向画面，已自动关闭本地 Moonlight 防止万花筒死锁。";
                    status.Text = warn;
                    Log(warn);
                    if (tray.Visible) tray.ShowBalloonTip(5000, "TwinLink 防万花筒自动熔断", warn, ToolTipIcon.Warning);
                    return;
                }
                if (fileConnection != null && fileController) {
                    bool live = BridgeDesktop.HasStreamWindow();
                    if (live) sawStream = true;
                    if ((sawStream && !live) || (!sawStream && (DateTime.UtcNow - launchedStream).TotalSeconds > 45)) { EndFiles(); return; }
                    if (sessionFiles != null) sessionFiles.SetLive(live);
                    if (live) {
                        if (floatingBar == null || floatingBar.IsDisposed) floatingBar = CreateFloatingBar();
                        floatingBar.TrackMoonlight();
                    } else if (floatingBar != null && !floatingBar.IsDisposed && floatingBar.Visible) {
                        floatingBar.Hide();
                    }
                    if (live != previousLive || (DateTime.UtcNow - lastPulse).TotalSeconds >= 4) {
                        await fileConnection.Pulse(live);
                        lastPulse = DateTime.UtcNow;
                        previousLive = live;
                        if (live) status.Text = "远程连接中：顶部悬浮条可开隐私屏/静音，剪贴板与文件已自动同步";
                    }
                } else if (fileSession == null) {
                    // 自愈自动重连：如果 Moonlight 远程画面仍在运行（例如对方刚自动更新重启、网络闪断，或先开了 Moonlight 后开 TwinLink），自动重连 48179/48180 恢复剪贴板与文件通道！
                    if (!manualStoppedFiles && BridgeDesktop.HasStreamWindow() && (DateTime.UtcNow - lastAutoReconnect).TotalSeconds >= 5) {
                        string target = !String.IsNullOrEmpty(activeStreamTarget) ? activeStreamTarget : settings.Host;
                        if (!String.IsNullOrEmpty(target)) {
                            lastAutoReconnect = DateTime.UtcNow;
                            await ReconnectFilesForActiveStream(target);
                        }
                    } else if (++readyTicks % 15 == 0) {
                        await ReadyFiles();
                    }
                }
            } catch (Exception ex) { Log("文件会话已停止：" + ex.Message); EndFiles(); } finally { monitoringFiles = false; }
        }
        async Task ReconnectFilesForActiveStream(string targetHost) {
            if (preparingFiles || shuttingDown || fileSession != null) return;
            preparingFiles = true;
            try {
                if (automaticFiles == null) automaticFiles = new AutoFilesService(System.Threading.SynchronizationContext.Current, OnFileControl);
                fileConnection = await automaticFiles.Connect(targetHost);
                fileSession = fileConnection.Initial.Session;
                filePeer = fileConnection.Peer;
                fileController = true;
                sawStream = true;
                previousLive = false;
                launchedStream = DateTime.UtcNow;
                lastPulse = DateTime.MinValue;
                await ActivateFiles(fileConnection.Self, filePeer, fileConnection.Initial.Key, true, fileConnection.Initial.Build);
                if (sessionFiles != null) sessionFiles.SetLive(true);
                string peerVer = String.IsNullOrEmpty(fileConnection.Initial.Build) ? "未知" : fileConnection.Initial.Build;
                status.Text = "已自动重连剪贴板与文件通道：对方 " + peerVer + " / 本机 " + Core.Build;
                Log(status.Text);
                ShowUpdateBannerIfNeeded(fileConnection.Initial.Build);
            } catch (Exception ex) {
                EndFiles();
                lastConnectFileError = ex.Message;
            } finally { preparingFiles = false; }
        }
        async Task RefreshState() {
            bool sun = Core.Find("Sunshine", null) != null;
            bool moon = Core.Find("Moonlight", settings.MoonlightPath) != null;
            string ts = Core.Find("Tailscale", null);
            hasComponents = sun && moon && ts != null;
            foreach (string name in new[] { "Sunshine", "Moonlight", "Tailscale" })
                Log(name + "：" + (Core.Find(name, name == "Moonlight" ? settings.MoonlightPath : null) ?? "尚未安装 / 未找到"));
            hasSunshinePort = await SystemTools.Port("127.0.0.1", 47990);
            Log("本机 Sunshine 管理端口：" + (hasSunshinePort ? "正在监听" : "未启动；安装后检查 Sunshine 服务"));
            Log("本机文件/剪贴板防火墙规则（48179 / 48180）：" + (NetworkPermissions.IsConfigured() ? "已配置" : "尚未配置"));
            if (HostHelpers.IsElevated()) Log("权限提示：当前 TwinLink 以管理员权限运行；若 Moonlight 未以管理员运行，拖拽可能受 Windows UIPI 限制。");

            localIp = null;
            cachedPeers = new AutoPeer[0];
            if (ts != null) {
                try {
                    string ip = await SystemTools.Run(ts, "ip -4", 6000);
                    System.Net.IPAddress parsed;
                    if (System.Net.IPAddress.TryParse(ip.Trim(), out parsed)) {
                        localIp = ip.Trim();
                        Log("本机跨网 IP：" + localIp);
                    }
                    var net = await AutoFilesService.Network();
                    cachedPeers = net.EligiblePeers();
                    int online = 0; foreach (var p in cachedPeers) if (p.Online) online++;
                    Log("发现同账户个人设备：" + cachedPeers.Length + " 台（在线 " + online + " 台）。");
                } catch (Exception ex) { Log("跨网网络未就绪：" + ex.Message); }
            }
            if (hasComponents && !String.IsNullOrEmpty(localIp) && hasSunshinePort) {
                localBadge.Text = "● 本机已就绪 · " + localIp + "（点击复制）";
                localBadge.ForeColor = Color.FromArgb(46, 158, 92);
            } else if (!String.IsNullOrEmpty(localIp)) {
                localBadge.Text = "● 本机 IP：" + localIp + "（部分组件待检查）";
                localBadge.ForeColor = Theme.Pink;
            } else {
                localBadge.Text = "● 尚未就绪 · 点此打开设置向导";
                localBadge.ForeColor = Theme.Pink;
            }
            RenderDeviceCards();
            try {
                using (var search = new ManagementObjectSearcher("SELECT Name, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController"))
                    foreach (ManagementObject gpu in search.Get())
                        Log("显卡：" + gpu["Name"] + "；显示模式：" + gpu["CurrentHorizontalResolution"] + "×" + gpu["CurrentVerticalResolution"] + " @ " + gpu["CurrentRefreshRate"] + " Hz");
            } catch { }
        }
        async Task DiagnoseHost(string targetHost) {
            string h = Core.ValidateHost(targetHost);
            Log("正在检测 " + h + " …");
            Log("本机文件/剪贴板防火墙规则：" + (NetworkPermissions.IsConfigured() ? "已放行 48179/48180" : "未检测到完整规则"));
            Log("Sunshine TCP 47989：" + (await SystemTools.Port(h, 47989) ? "可达" : "不可达：检查地址、服务、Tailscale 访问规则与防火墙"));
            Log("TCP 可达不代表 UDP 串流（47998–48000）或 144 FPS 已通过。");
            string ts = Core.Find("Tailscale", null);
            if (ts != null) {
                try {
                    string pingOut = await SystemTools.Run(ts, "ping --c 3 --timeout 4s " + Core.Quote(h), 18000);
                    Log(pingOut);
                    if (pingOut.IndexOf("DERP", StringComparison.OrdinalIgnoreCase) >= 0 || pingOut.IndexOf("relay", StringComparison.OrdinalIgnoreCase) >= 0)
                        Log("提示：当前经由 DERP 中继，建议切换画质为「中继 60/10M」以降低卡顿。");
                } catch (Exception ex) { Log("Tailscale 检测：" + ex.Message); }
            }
        }
    }
    static class Program {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [STAThread] static void Main(string[] args) {
            if (args.Length == 1 && args[0] == "--configure-file-network") { try { NetworkPermissions.Configure(); } catch { Environment.ExitCode = 1; } return; }
            if (Updater.Apply()) return;
            Updater.Cleanup();
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool preview = args.Length == 2 && args[0] == "--render-check";
            bool minimized = args.Length == 1 && args[0] == "--minimized";
            if (!preview) HostHelpers.ReplaceOtherTwinLinkInstances();
            try {
                using (var form = new MainForm(preview, minimized)) {
                    if (preview) {
                        form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000, -20000);
                        form.Show(); Application.DoEvents();
                        using (var bmp = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height)); bmp.Save(args[1]); }
                        form.Close();
                        return;
                    }
                    Application.Run(form);
                }
            } catch (Exception ex) {
                if (preview) { Environment.ExitCode = 1; return; }
                MessageBox.Show(ex.ToString(), "TwinLink 启动失败");
            }
        }
    }
}
