using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TwinLink {
    // 免开浏览器的 Sunshine PIN 配对工具：
    // 1. 本机模式：直接向本机 https://127.0.0.1:47990/api/pin 提交 Basic Auth + {"pin":"xxxx","name":"TwinLink"}，
    //    自动处理本机回环自签名证书，彻底告别浏览器证书警告与 /pin 401 报错。
    // 2. 跨机远程代填模式：控制端发起 Moonlight 配对看到 4 位 PIN 后，直接在控制端填入 PIN 与被控端 Sunshine 账号密码，
    //    经由已验证同账户身份的 Tailscale TCP 48179 通道发给被控端 TwinLink 代为向本机 Sunshine 提交，无需切到被控电脑操作！
    public static class SunshinePairing {
        static bool callbackRegistered;
        static readonly object gate = new object();

        static void EnsureLoopbackTls() {
            lock (gate) {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                if (callbackRegistered) return;
                callbackRegistered = true;
                ServicePointManager.ServerCertificateValidationCallback += (sender, cert, chain, errors) => {
                    if (errors == System.Net.Security.SslPolicyErrors.None) return true;
                    var req = sender as HttpWebRequest;
                    if (req != null && req.RequestUri != null && req.RequestUri.IsLoopback && req.RequestUri.Port == 47990)
                        return true;
                    return false;
                };
            }
        }

        public static string ValidatePin(string pin) {
            string trimmed = (pin ?? "").Trim();
            if (!Regex.IsMatch(trimmed, @"^\d{4}$"))
                throw new ArgumentException("请输入 Moonlight 窗口显示的 4 位数字 PIN 码（例如 0625）。");
            return trimmed;
        }

        public static string BuildPinJson(string pin, string deviceName = "TwinLink") {
            string validPin = ValidatePin(pin);
            string name = String.IsNullOrWhiteSpace(deviceName) ? "TwinLink" : deviceName.Trim();
            return new JavaScriptSerializer().Serialize(new { pin = validPin, name = name });
        }

        public static async Task<string> SubmitLocalPin(string pin, string username, string password, int port = 47990) {
            string validPin = ValidatePin(pin);
            string user = (username ?? "").Trim();
            string pass = password ?? "";
            if (String.IsNullOrEmpty(user) || String.IsNullOrEmpty(pass))
                throw new ArgumentException("请填写 Sunshine 的用户名和密码（首次使用若尚未创建账号，请点下方「打开 Sunshine 网页」设置初始账号密码）。");

            EnsureLoopbackTls();
            string url = "https://127.0.0.1:" + port + "/api/pin";
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Timeout = 8000;
            request.ReadWriteTimeout = 8000;
            string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + pass));
            request.Headers["Authorization"] = "Basic " + basic;

            byte[] payload = Encoding.UTF8.GetBytes(BuildPinJson(validPin, Environment.MachineName));
            try {
                using (var reqStream = await request.GetRequestStreamAsync().ConfigureAwait(false)) {
                    await reqStream.WriteAsync(payload, 0, payload.Length).ConfigureAwait(false);
                }
                using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) {
                    string body = await reader.ReadToEndAsync().ConfigureAwait(false);
                    if (body.IndexOf("\"false\"", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        body.IndexOf(":false", StringComparison.OrdinalIgnoreCase) >= 0) {
                        throw new InvalidOperationException("Sunshine 未接受该 PIN 码（可能 PIN 已过期或配对窗口已关闭），请重新点击配对获取新 PIN。");
                    }
                    return "PIN " + validPin + " 配对成功！现在可以直接点击「▶ 连接」进入远程桌面啦 ♡";
                }
            } catch (WebException ex) {
                var http = ex.Response as HttpWebResponse;
                if (http != null && http.StatusCode == HttpStatusCode.Unauthorized)
                    throw new InvalidOperationException("Sunshine 用户名或密码不正确（401）。若尚未创建过 Sunshine 账号，请先点「打开 Sunshine 网页」设置初始账号密码。");
                throw new InvalidOperationException("无法连接本机 Sunshine 服务（" + ex.Message + "）。请确认已安装并启动 Sunshine。");
            }
        }
    }

    public class SunshinePinForm : Form {
        readonly TextBox pinBox = new TextBox(), userBox = new TextBox(), passBox = new TextBox();
        readonly RadioButton remoteMode = new RadioButton(), localMode = new RadioButton();
        readonly Label state = new Label();
        readonly KawaiiButton submitBtn = new KawaiiButton { Text = "一键提交 PIN 配对", Primary = true, Glyph = "✦", AutoSize = true };
        readonly string targetPeer;
        readonly Func<string, string, string, string, Task<string>> remoteSubmitter;
        bool busy;

        public SunshinePinForm(string peerHost = null, Func<string, string, string, string, Task<string>> onRemoteSubmit = null) {
            targetPeer = (peerHost ?? "").Trim();
            remoteSubmitter = onRemoteSubmit;
            bool hasRemote = !String.IsNullOrEmpty(targetPeer) && remoteSubmitter != null;

            Text = "TwinLink · 免浏览器一键 PIN 配对 ♡";
            Font = new Font(Theme.FontName, 10);
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            ClientSize = new Size(600, 485);
            MinimumSize = new Size(580, 465);
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Theme.AppIcon; } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14), ColumnCount = 1, RowCount = 4, BackColor = Theme.Bg };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            Controls.Add(root);

            root.Controls.Add(new Label {
                Dock = DockStyle.Fill,
                Text = "无需打开浏览器或处理证书警告 / 401 报错 ♡\n填入 Moonlight 弹出的 4 位 PIN 码与被控端 Sunshine 账号密码即可一键完成配对。",
                ForeColor = Theme.Ink
            }, 0, 0);

            var card = new KawaiiCard { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(18, 14, 16, 12) };

            var modeRow = new FlowLayoutPanel { AutoSize = true, Width = 520, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 0, 0, 8) };
            remoteMode.Text = hasRemote ? ("配对远程电脑 (" + targetPeer + ")") : "配对远程电脑";
            remoteMode.AutoSize = true;
            remoteMode.Enabled = hasRemote;
            remoteMode.Checked = hasRemote;
            remoteMode.Margin = new Padding(0, 2, 16, 2);
            localMode.Text = "配对当前这台电脑 (本机 47990)";
            localMode.AutoSize = true;
            localMode.Checked = !hasRemote;
            localMode.Margin = new Padding(0, 2, 0, 2);
            modeRow.Controls.Add(remoteMode);
            modeRow.Controls.Add(localMode);
            card.Controls.Add(modeRow);

            pinBox.Width = 140;
            pinBox.MaxLength = 4;
            pinBox.Font = new Font(Theme.FontName, 13, FontStyle.Bold);
            pinBox.TextAlign = HorizontalAlignment.Center;
            card.Controls.Add(FieldRow("4 位配对 PIN 码", pinBox, "（Moonlight 弹出的 4 位数字）"));

            userBox.Width = 210;
            userBox.Text = "admin";
            card.Controls.Add(FieldRow("Sunshine 用户名", userBox, ""));

            passBox.Width = 210;
            passBox.UseSystemPasswordChar = true;
            card.Controls.Add(FieldRow("Sunshine 密码", passBox, ""));

            card.Controls.Add(new Label {
                Text = "♪ 提示：密码仅用于本次向 Sunshine 验证配对，TwinLink 不会保存你的密码。\n♪ 若被控端刚装好 Sunshine 还没设过密码，请先在被控端打开网页设置初始密码。",
                AutoSize = true,
                MaximumSize = new Size(520, 0),
                Font = new Font(Theme.FontName, 8.8f),
                ForeColor = Theme.Muted,
                Margin = new Padding(0, 8, 0, 0)
            });
            root.Controls.Add(card, 0, 1);

            state.Dock = DockStyle.Fill;
            state.Text = hasRemote ? ("准备向远程电脑 " + targetPeer + " 提交配对 PIN…") : "准备向本机 Sunshine 提交配对 PIN…";
            state.ForeColor = Theme.Pink;
            state.TextAlign = ContentAlignment.MiddleLeft;
            root.Controls.Add(state, 0, 2);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Bg, Padding = new Padding(0, 4, 0, 0) };
            submitBtn.Click += async (s, e) => await Submit();
            var webBtn = new KawaiiButton { Text = "打开本机 Sunshine 网页", AutoSize = true, Margin = new Padding(8, 0, 8, 0) };
            webBtn.Click += (s, e) => SystemTools.Open("https://localhost:47990/");
            var closeBtn = new KawaiiButton { Text = "关闭", AutoSize = true };
            closeBtn.Click += (s, e) => Close();
            bottom.Controls.Add(submitBtn);
            bottom.Controls.Add(webBtn);
            bottom.Controls.Add(closeBtn);
            root.Controls.Add(bottom, 0, 3);

            Shown += (s, e) => pinBox.Focus();
        }

        Control FieldRow(string labelText, TextBox box, string hint) {
            var r = new FlowLayoutPanel { AutoSize = true, Width = 520, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 4, 0, 4) };
            r.Controls.Add(new Label { Text = labelText, Width = 135, ForeColor = Theme.Ink, Padding = new Padding(0, 6, 0, 0) });
            box.BackColor = Theme.Field;
            box.ForeColor = Theme.Ink;
            box.BorderStyle = BorderStyle.FixedSingle;
            r.Controls.Add(box);
            if (!String.IsNullOrEmpty(hint)) {
                r.Controls.Add(new Label { Text = hint, AutoSize = true, Font = new Font(Theme.FontName, 8.8f), ForeColor = Theme.Muted, Padding = new Padding(4, 7, 0, 0) });
            }
            return r;
        }

        async Task Submit() {
            if (busy) return;
            busy = true;
            submitBtn.Enabled = false;
            try {
                string pin = SunshinePairing.ValidatePin(pinBox.Text);
                string user = userBox.Text.Trim();
                string pass = passBox.Text;
                if (remoteMode.Checked && remoteSubmitter != null) {
                    state.Text = "正在通过加密通道向对方电脑提交 PIN " + pin + "…";
                    string msg = await remoteSubmitter(targetPeer, pin, user, pass);
                    state.Text = msg;
                    MessageBox.Show(this, msg, "TwinLink 配对成功 ♡", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Close();
                } else {
                    state.Text = "正在向本机 Sunshine 提交 PIN " + pin + "…";
                    string msg = await SunshinePairing.SubmitLocalPin(pin, user, pass);
                    state.Text = msg;
                    MessageBox.Show(this, msg, "TwinLink 配对成功 ♡", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Close();
                }
            } catch (Exception ex) {
                state.Text = ex.Message;
                MessageBox.Show(this, ex.Message, "TwinLink 配对提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            } finally {
                busy = false;
                if (!IsDisposed) submitBtn.Enabled = true;
            }
        }
    }
}
