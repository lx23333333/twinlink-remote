using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TwinLink {
    public class SettingsForm : Form {
        readonly Settings settings;
        readonly TextBox host = new TextBox(), app = new TextBox(), logs = new TextBox();
        readonly ComboBox fps = new ComboBox(), codec = new ComboBox();
        readonly NumericUpDown bitrate = new NumericUpDown();
        readonly CheckBox fullscreen = new CheckBox(), overlay = new CheckBox(), autoStart = new CheckBox(), keepAwake = new CheckBox();
        readonly Func<string> getLogs;
        readonly Action<Settings> onChanged;
        readonly Action<IWin32Window> onInstall;
        readonly Action onLogin, onMoonlight, onPushUpdate, onRefresh;
        readonly Func<string, Task> onDiagnose;
        readonly bool previewMode;

        public SettingsForm(
            Settings current,
            Func<string> logProvider,
            Action<Settings> changed,
            Action<IWin32Window> install,
            Action login,
            Action selectMoonlight,
            Action pushUpdate,
            Action refreshState,
            Func<string, Task> diagnose,
            bool preview = false) {
            settings = current;
            getLogs = logProvider;
            onChanged = changed;
            onInstall = install;
            onLogin = login;
            onMoonlight = selectMoonlight;
            onPushUpdate = pushUpdate;
            onRefresh = refreshState;
            onDiagnose = diagnose;
            previewMode = preview;

            Text = "TwinLink · 设置与工具 ♡";
            Font = new Font(Theme.FontName, 10);
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            ClientSize = new Size(760, 775);
            MinimumSize = new Size(700, 700);
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Theme.AppIcon; } catch { }

            foreach (var combo in new[] { fps, codec }) {
                combo.DrawMode = DrawMode.OwnerDrawFixed;
                combo.BackColor = Theme.Field;
                combo.ForeColor = Theme.Ink;
                combo.DrawItem += (sender, e) => {
                    var c = (ComboBox)sender;
                    bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                    using (var bg = new SolidBrush(sel ? Theme.PinkSoft : Theme.Field)) e.Graphics.FillRectangle(bg, e.Bounds);
                    if (e.Index >= 0) TextRenderer.DrawText(e.Graphics, c.Items[e.Index].ToString(), c.Font, e.Bounds, sel ? Theme.Pink : Theme.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                };
            }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 4, BackColor = Theme.Bg };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 198));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 250));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            Controls.Add(root);

            // 1. 环境与本机设置
            var env = MakeCard("✿ 本机与环境准备");
            var r1 = Row();
            r1.Controls.Add(Btn("安装三个必要组件", () => { if (onInstall != null) onInstall(this); SyncLogs(); }, true, "✦"));
            r1.Controls.Add(Btn("登录 Tailscale", () => { if (onLogin != null) onLogin(); SyncLogs(); }, false));
            r1.Controls.Add(Btn("打开 Sunshine 设置", () => SystemTools.Open("https://localhost:47990/"), false));
            r1.Controls.Add(Btn("刷新准备状态", () => { if (onRefresh != null) onRefresh(); SyncLogs(); }, false));
            env.Controls.Add(r1);
            var r2 = Row();
            r2.Controls.Add(Btn("新手图文教程", () => { using (var g = new GuideForm(() => { if (onInstall != null) onInstall(this); }, onLogin)) g.ShowDialog(this); }, false, "❀"));
            r2.Controls.Add(Btn("Windows 显示设置", () => SystemTools.Open("ms-settings:display-advanced"), false));
            r2.Controls.Add(Btn("选择 Moonlight 路径", () => { if (onMoonlight != null) onMoonlight(); SyncLogs(); }, false));
            r2.Controls.Add(Btn("使用说明文档", () => SystemTools.Open(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "README.md")), false));
            env.Controls.Add(r2);
            var r3 = Row();
            autoStart.Text = "开机自启（托盘静默待命）"; autoStart.AutoSize = true; autoStart.ForeColor = Theme.Ink;
            autoStart.Checked = !previewMode && HostHelpers.IsAutoStartEnabled();
            autoStart.CheckedChanged += (s, e) => {
                if (previewMode) return;
                try { HostHelpers.SetAutoStart(autoStart.Checked, Application.ExecutablePath); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "TwinLink", MessageBoxButtons.OK, MessageBoxIcon.Information); }
            };
            keepAwake.Text = "保持开机不休眠"; keepAwake.AutoSize = true; keepAwake.ForeColor = Theme.Ink;
            keepAwake.Checked = settings.KeepAwake;
            keepAwake.CheckedChanged += (s, e) => {
                if (previewMode) return;
                settings.KeepAwake = keepAwake.Checked;
                HostHelpers.SetKeepAwake(keepAwake.Checked);
                SaveBack();
            };
            r3.Controls.Add(autoStart); r3.Controls.Add(keepAwake);
            env.Controls.Add(r3);
            root.Controls.Add(env, 0, 0);

            // 2. 画质与高级连接参数
            var conn = MakeCard("♡ 画质与高级参数");
            var c1 = Row();
            c1.Controls.Add(FieldLabel("默认目标 IP"));
            host.Width = 210; host.Text = settings.Host; StyleField(host); c1.Controls.Add(host);
            c1.Controls.Add(FieldLabel("应用名称"));
            app.Width = 140; app.Text = settings.App; StyleField(app); c1.Controls.Add(app);
            conn.Controls.Add(c1);

            var c2 = Row();
            fps.FlatStyle = FlatStyle.Flat; fps.DropDownStyle = ComboBoxStyle.DropDownList; fps.Width = 75;
            fps.Items.AddRange(new object[] { 60, 120, 144 }); fps.SelectedItem = settings.Fps; if (fps.SelectedIndex < 0) fps.SelectedItem = 144;
            c2.Controls.Add(FieldLabel("1080p 帧率")); c2.Controls.Add(fps);
            bitrate.Minimum = 10; bitrate.Maximum = 150; bitrate.Value = Math.Max(10, Math.Min(150, settings.Bitrate)); bitrate.Width = 65;
            bitrate.BackColor = Theme.Field; bitrate.ForeColor = Theme.Ink; bitrate.BorderStyle = BorderStyle.FixedSingle;
            c2.Controls.Add(FieldLabel("码率 Mbps")); c2.Controls.Add(bitrate);
            codec.FlatStyle = FlatStyle.Flat; codec.DropDownStyle = ComboBoxStyle.DropDownList; codec.Width = 95;
            codec.Items.AddRange(new object[] { "auto", "H.264", "HEVC", "AV1" }); codec.SelectedItem = settings.Codec; if (codec.SelectedIndex < 0) codec.SelectedIndex = 0;
            c2.Controls.Add(FieldLabel("编码")); c2.Controls.Add(codec);
            conn.Controls.Add(c2);

            var c3 = Row();
            c3.Controls.Add(FieldLabel("快捷预设"));
            c3.Controls.Add(SmallBtn("高刷 144/50M", () => ApplyPreset(144, 50)));
            c3.Controls.Add(SmallBtn("均衡 60/20M", () => ApplyPreset(60, 20)));
            c3.Controls.Add(SmallBtn("中继 60/10M", () => ApplyPreset(60, 10)));
            fullscreen.Text = "全屏"; fullscreen.AutoSize = true; fullscreen.ForeColor = Theme.Ink; fullscreen.Margin = new Padding(10, 5, 0, 0); fullscreen.Checked = settings.Fullscreen;
            overlay.Text = "显示性能数据"; overlay.AutoSize = true; overlay.ForeColor = Theme.Ink; overlay.Margin = new Padding(8, 5, 0, 0); overlay.Checked = settings.Overlay;
            c3.Controls.Add(fullscreen); c3.Controls.Add(overlay);
            conn.Controls.Add(c3);

            var c4 = Row();
            c4.Controls.Add(Btn("检测跨网链路", async () => { SaveBack(); if (onDiagnose != null) await onDiagnose(host.Text.Trim()); SyncLogs(); }, false));
            c4.Controls.Add(Btn("推送更新到对方", () => { if (onPushUpdate != null) onPushUpdate(); SyncLogs(); }, false));
            conn.Controls.Add(c4);
            root.Controls.Add(conn, 0, 1);

            // 3. 运行日志
            var logCard = new KawaiiPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 12), Margin = new Padding(0, 6, 0, 6) };
            var logTitle = new Label { Text = "✎ 小本本 · 运行日志", Dock = DockStyle.Top, Height = 24, Font = new Font(Theme.FontName, 10, FontStyle.Bold), ForeColor = Theme.Pink };
            logs.Multiline = true; logs.ReadOnly = true; logs.ScrollBars = ScrollBars.Vertical; logs.Dock = DockStyle.Fill;
            logs.BackColor = Color.White; logs.ForeColor = Theme.Ink; logs.BorderStyle = BorderStyle.None; logs.Font = new Font(Theme.FontName, 9);
            logCard.Controls.Add(logs); logCard.Controls.Add(logTitle);
            root.Controls.Add(logCard, 0, 2);

            // 4. 底部按钮
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 4, 0, 0) };
            bottom.Controls.Add(Btn("保存并关闭", () => { SaveBack(); Close(); }, true, "♡"));
            bottom.Controls.Add(Btn("复制日志", () => { SyncLogs(); if (logs.TextLength > 0) Clipboard.SetText(logs.Text); }, false));
            root.Controls.Add(bottom, 0, 3);

            SyncLogs();
            FormClosing += (s, e) => { try { SaveBack(); } catch { } };
        }

        public void SyncLogs() {
            if (IsDisposed || getLogs == null) return;
            logs.Text = getLogs();
            logs.SelectionStart = logs.TextLength;
            logs.ScrollToCaret();
        }

        void ApplyPreset(int targetFps, int targetBitrate) {
            fps.SelectedItem = targetFps;
            bitrate.Value = Math.Max(10, Math.Min(150, targetBitrate));
            SaveBack();
        }

        void SaveBack() {
            settings.Host = host.Text.Trim();
            settings.App = String.IsNullOrWhiteSpace(app.Text) ? "Desktop" : app.Text.Trim();
            settings.Fps = (int)fps.SelectedItem;
            settings.Bitrate = (int)bitrate.Value;
            settings.Codec = (string)codec.SelectedItem;
            settings.Fullscreen = fullscreen.Checked;
            settings.Overlay = overlay.Checked;
            settings.KeepAwake = keepAwake.Checked;
            if (onChanged != null) onChanged(settings);
        }

        KawaiiCard MakeCard(string heading) {
            var p = new KawaiiCard { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16, 12, 14, 8), Margin = new Padding(0, 0, 0, 8) };
            p.Controls.Add(new Label { Text = heading, Font = new Font(Theme.FontName, 11, FontStyle.Bold), ForeColor = Theme.Pink, AutoSize = true, Margin = new Padding(0, 0, 0, 8) });
            return p;
        }
        FlowLayoutPanel Row() { return new FlowLayoutPanel { AutoSize = true, Width = 680, WrapContents = false, Margin = new Padding(0, 0, 0, 4) }; }
        Label FieldLabel(string text) { return new Label { Text = text, AutoSize = true, ForeColor = Theme.Ink, Padding = new Padding(4, 7, 4, 0) }; }
        static void StyleField(TextBox box) { box.BackColor = Theme.Field; box.ForeColor = Theme.Ink; box.BorderStyle = BorderStyle.FixedSingle; box.Margin = new Padding(2, 4, 8, 2); }
        Button Btn(string text, Action click, bool primary, string glyph = null) {
            var b = new KawaiiButton { Text = text, Primary = primary, Glyph = glyph, AutoSize = true, Padding = new Padding(11, 3, 11, 3), Margin = new Padding(0, 0, 8, 4) };
            b.Click += (s, e) => { try { click(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "TwinLink", MessageBoxButtons.OK, MessageBoxIcon.Information); } };
            return b;
        }
        Button Btn(string text, Func<Task> click, bool primary, string glyph = null) {
            var b = new KawaiiButton { Text = text, Primary = primary, Glyph = glyph, AutoSize = true, Padding = new Padding(11, 3, 11, 3), Margin = new Padding(0, 0, 8, 4) };
            b.Click += async (s, e) => { b.Enabled = false; try { await click(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "TwinLink", MessageBoxButtons.OK, MessageBoxIcon.Information); } finally { if (!b.IsDisposed) b.Enabled = true; } };
            return b;
        }
        Button SmallBtn(string text, Action click) {
            var b = new KawaiiButton { Text = text, AutoSize = true, Font = new Font(Theme.FontName, 9), Padding = new Padding(9, 2, 9, 2), Margin = new Padding(0, 2, 6, 2) };
            b.Click += (s, e) => { try { click(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "TwinLink", MessageBoxButtons.OK, MessageBoxIcon.Information); } };
            return b;
        }
    }
}
