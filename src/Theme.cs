using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace TwinLink {
    // 可爱二次元主题：樱花粉 + 薰衣草紫 + 奶油白。所有自绘控件都在这里，业务代码只需换用 KawaiiXxx。
    public static class Theme {
        public static readonly Color Bg = Color.FromArgb(255, 245, 249);
        public static readonly Color Card = Color.White;
        public static readonly Color CardBorder = Color.FromArgb(255, 214, 229);
        public static readonly Color Ink = Color.FromArgb(91, 70, 96);
        public static readonly Color Muted = Color.FromArgb(154, 127, 166);
        public static readonly Color Pink = Color.FromArgb(255, 122, 168);
        public static readonly Color PinkLight = Color.FromArgb(255, 158, 196);
        public static readonly Color PinkSoft = Color.FromArgb(255, 227, 238);
        public static readonly Color Lavender = Color.FromArgb(185, 167, 255);
        public static readonly Color LavenderSoft = Color.FromArgb(246, 238, 255);
        public static readonly Color LavenderInk = Color.FromArgb(122, 90, 200);
        public static readonly Color Field = Color.FromArgb(255, 252, 254);
        public const string FontName = "Microsoft YaHei UI";

        static Image mascot;
        static bool mascotLoaded;
        static Icon icon;

        static Stream Resource(string name) {
            try { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); } catch { return null; }
        }
        public static Image Mascot {
            get {
                if (!mascotLoaded) {
                    mascotLoaded = true;
                    try { using (var s = Resource("TwinLink.mascot.png")) if (s != null) mascot = new Bitmap(Image.FromStream(s)); } catch { mascot = null; }
                }
                return mascot;
            }
        }
        public static Icon AppIcon {
            get {
                if (icon == null) {
                    try { using (var s = Resource("TwinLink.app.ico")) if (s != null) icon = new Icon(s); } catch { icon = null; }
                    if (icon == null) icon = SystemIcons.Application;
                }
                return icon;
            }
        }

        public static GraphicsPath Round(RectangleF r, float radius) {
            var path = new GraphicsPath();
            float d = Math.Max(1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
        // 自绘圆角控件需要用父容器的底色填满四角。
        public static Color ParentColor(Control c) {
            for (Control p = c == null ? null : c.Parent; p != null; p = p.Parent)
                if (p.BackColor.A == 255) return p.BackColor;
            return Bg;
        }
        public static Color Mix(Color a, Color b, float t) {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
        public static void Sparkle(Graphics g, float cx, float cy, float r, Color color) {
            float k = r * 0.28f;
            var pts = new[] {
                new PointF(cx, cy - r), new PointF(cx + k, cy - k), new PointF(cx + r, cy), new PointF(cx + k, cy + k),
                new PointF(cx, cy + r), new PointF(cx - k, cy + k), new PointF(cx - r, cy), new PointF(cx - k, cy - k)
            };
            using (var b = new SolidBrush(color)) g.FillPolygon(b, pts);
        }
        public static void Heart(Graphics g, float cx, float cy, float size, Color color) {
            using (var path = new GraphicsPath()) {
                float s = size / 2f;
                path.AddBezier(cx, cy + s * 0.9f, cx - s * 1.4f, cy - s * 0.1f, cx - s * 0.7f, cy - s * 1.1f, cx, cy - s * 0.45f);
                path.AddBezier(cx, cy - s * 0.45f, cx + s * 0.7f, cy - s * 1.1f, cx + s * 1.4f, cy - s * 0.1f, cx, cy + s * 0.9f);
                path.CloseFigure();
                using (var b = new SolidBrush(color)) g.FillPath(b, path);
            }
        }
        public static void PaintCard(Control c, Graphics g, int radius) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(ParentColor(c));
            var face = new RectangleF(1, 1, c.Width - 6, c.Height - 6);
            if (face.Width <= 4 || face.Height <= 4) return;
            using (var shadow = Round(new RectangleF(face.X + 2, face.Y + 3, face.Width, face.Height), radius))
            using (var sb = new SolidBrush(Color.FromArgb(28, 214, 120, 170))) g.FillPath(sb, shadow);
            using (var path = Round(face, radius)) {
                using (var fb = new SolidBrush(c.BackColor)) g.FillPath(fb, path);
                using (var pen = new Pen(CardBorder, 1.5f)) g.DrawPath(pen, path);
            }
        }

        // 给对话框统一套上主题色；按钮请直接用 KawaiiButton。
        public static void Apply(Form form) {
            form.BackColor = Bg;
            form.ForeColor = Ink;
            try { form.Icon = AppIcon; } catch { }
            ApplyChildren(form);
        }
        static void ApplyChildren(Control root) {
            foreach (Control c in root.Controls) {
                if (c is KawaiiButton) { }
                else if (c is Button) {
                    var b = (Button)c;
                    b.FlatStyle = FlatStyle.Flat; b.BackColor = LavenderSoft; b.ForeColor = LavenderInk;
                    b.FlatAppearance.BorderColor = CardBorder; b.FlatAppearance.MouseOverBackColor = PinkSoft;
                }
                else if (c is LinkLabel) { var l = (LinkLabel)c; l.LinkColor = Pink; l.ActiveLinkColor = LavenderInk; l.VisitedLinkColor = Pink; }
                else if (c is TextBox) { var t = (TextBox)c; t.BackColor = Field; t.ForeColor = Ink; t.BorderStyle = BorderStyle.FixedSingle; }
                else if (c is ListBox) { var l = (ListBox)c; l.BackColor = Field; l.ForeColor = Ink; l.BorderStyle = BorderStyle.FixedSingle; }
                else if (c is Label || c is CheckBox) c.ForeColor = Ink;
                ApplyChildren(c);
            }
        }
    }

    // 圆角果冻按钮：主按钮为樱花粉渐变，次按钮为奶油白 + 薰衣草描边；可选左侧小图标字符。
    public class KawaiiButton : Button {
        bool hover, down;
        public bool Primary { get; set; }
        public string Glyph { get; set; }
        public KawaiiButton() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand; Padding = new Padding(14, 4, 14, 4); Height = 34; ForeColor = Theme.Ink;
        }
        string Caption { get { return String.IsNullOrEmpty(Glyph) ? Text : Glyph + "  " + Text; } }
        protected override bool ShowFocusCues { get { return false; } }
        public override Size GetPreferredSize(Size proposedSize) {
            var s = TextRenderer.MeasureText(Caption, Font);
            return new Size(s.Width + Padding.Horizontal + 6, Math.Max(s.Height + Padding.Vertical + 10, 30));
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.ParentColor(this));
            var r = new RectangleF(1, 1, Width - 3, Height - 5);
            if (r.Width < 4 || r.Height < 4) return;
            float radius = r.Height / 2f;
            Color top, bottom, border, fore;
            if (!Enabled) { top = bottom = Color.FromArgb(240, 232, 240); border = Color.FromArgb(232, 220, 232); fore = Color.FromArgb(184, 168, 188); }
            else if (Primary) {
                top = Theme.PinkLight; bottom = Theme.Pink; border = Color.FromArgb(255, 110, 158); fore = Color.White;
                if (hover) { top = Theme.Mix(top, Color.White, 0.18f); bottom = Theme.Mix(bottom, Color.White, 0.15f); }
                if (down) { top = Theme.Mix(top, Theme.Pink, 0.5f); bottom = Theme.Mix(bottom, Color.FromArgb(230, 90, 140), 0.5f); }
            } else {
                top = Color.White; bottom = Theme.LavenderSoft; border = Color.FromArgb(226, 212, 255); fore = Theme.LavenderInk;
                if (hover) { top = Theme.PinkSoft; bottom = Color.FromArgb(255, 214, 230); border = Theme.PinkLight; fore = Color.FromArgb(214, 80, 132); }
                if (down) { top = bottom = Color.FromArgb(255, 205, 224); }
            }
            if (Enabled) {
                using (var sp = Theme.Round(new RectangleF(r.X, r.Y + 3, r.Width, r.Height), radius))
                using (var sb = new SolidBrush(Primary ? Color.FromArgb(70, 255, 110, 160) : Color.FromArgb(40, 190, 160, 230))) g.FillPath(sb, sp);
            }
            float dy = down ? 2 : 0;
            var face = new RectangleF(r.X, r.Y + dy, r.Width, r.Height);
            using (var path = Theme.Round(face, radius)) {
                using (var lg = new LinearGradientBrush(face, top, bottom, LinearGradientMode.Vertical)) g.FillPath(lg, path);
                using (var pen = new Pen(border, 1.2f)) g.DrawPath(pen, path);
            }
            // 果冻高光
            if (Enabled && Primary) {
                var shine = new RectangleF(face.X + radius * 0.6f, face.Y + 2, face.Width - radius * 1.2f, face.Height * 0.38f);
                if (shine.Width > 4 && shine.Height > 2)
                    using (var sp = Theme.Round(shine, shine.Height / 2f))
                    using (var sb = new SolidBrush(Color.FromArgb(70, 255, 255, 255))) g.FillPath(sb, sp);
            }
            var textRect = Rectangle.Round(face);
            TextRenderer.DrawText(g, Caption, Font, textRect, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    // 圆角白色卡片（流式布局），带樱花色描边与柔和阴影。
    public class KawaiiCard : FlowLayoutPanel {
        public int Radius = 18;
        public KawaiiCard() {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
        }
        protected override void OnPaintBackground(PaintEventArgs e) { Theme.PaintCard(this, e.Graphics, Radius); }
    }
    // 同样的卡片，但使用普通 Panel，方便内部控件 Dock 填充。
    public class KawaiiPanel : Panel {
        public int Radius = 18;
        public KawaiiPanel() {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
        }
        protected override void OnPaintBackground(PaintEventArgs e) { Theme.PaintCard(this, e.Graphics, Radius); }
    }

    // 顶部横幅：粉紫渐变 + 泡泡 + 星星 + 看板娘头像。
    public class KawaiiHeader : Control {
        public string Title = "TwinLink";
        public string Subtitle = "";
        public string Badge = "";
        public KawaiiHeader() {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Theme.ParentColor(this));
            var face = new RectangleF(0, 0, Width - 4, Height - 5);
            if (face.Width < 20 || face.Height < 20) return;
            using (var shadow = Theme.Round(new RectangleF(2, 4, face.Width, face.Height), 24))
            using (var sb = new SolidBrush(Color.FromArgb(40, 230, 120, 180))) g.FillPath(sb, shadow);
            using (var path = Theme.Round(face, 24)) {
                using (var lg = new LinearGradientBrush(face, Color.FromArgb(255, 158, 196), Color.FromArgb(185, 167, 255), LinearGradientMode.Horizontal)) {
                    var blend = new ColorBlend(3);
                    blend.Colors = new[] { Color.FromArgb(255, 150, 190), Color.FromArgb(255, 182, 214), Color.FromArgb(182, 166, 255) };
                    blend.Positions = new[] { 0f, 0.45f, 1f };
                    lg.InterpolationColors = blend;
                    g.FillPath(lg, path);
                }
                var oldClip = g.Clip;
                g.SetClip(path);
                using (var bubble = new SolidBrush(Color.FromArgb(38, 255, 255, 255))) {
                    g.FillEllipse(bubble, face.Width * 0.52f, -40, 150, 150);
                    g.FillEllipse(bubble, face.Width * 0.30f, face.Height - 38, 90, 90);
                    g.FillEllipse(bubble, -30, -50, 120, 120);
                }
                g.Clip = oldClip;
            }
            Theme.Sparkle(g, face.Width * 0.46f, 24, 7, Color.FromArgb(220, 255, 255, 255));
            Theme.Sparkle(g, face.Width * 0.58f, face.Height - 26, 5, Color.FromArgb(200, 255, 255, 255));
            Theme.Sparkle(g, face.Width * 0.66f, 30, 4, Color.FromArgb(180, 255, 250, 200));
            Theme.Heart(g, face.Width * 0.53f, 46, 14, Color.FromArgb(150, 255, 255, 255));
            Theme.Heart(g, face.Width * 0.71f, face.Height - 34, 10, Color.FromArgb(130, 255, 255, 255));

            float left = 28;
            bool hasSub = !String.IsNullOrEmpty(Subtitle);
            float titleY = hasSub ? 16f : (face.Height - 40f) / 2f;
            using (var titleFont = new Font(Theme.FontName, 22, FontStyle.Bold))
            using (var subFont = new Font(Theme.FontName, 10.5f))
            using (var shadowBrush = new SolidBrush(Color.FromArgb(70, 214, 70, 130)))
            using (var white = new SolidBrush(Color.White)) {
                g.DrawString(Title, titleFont, shadowBrush, left + 1.5f, titleY + 1.5f);
                g.DrawString(Title, titleFont, white, left, titleY);
                if (hasSub) {
                    using (var sub = new SolidBrush(Color.FromArgb(245, 255, 255, 255))) g.DrawString(Subtitle, subFont, sub, left + 2, 60);
                }
                if (!String.IsNullOrEmpty(Badge)) {
                    var size = g.MeasureString(Title, titleFont);
                    using (var badgeFont = new Font(Theme.FontName, 9, FontStyle.Bold)) {
                        var bs = g.MeasureString(Badge, badgeFont);
                        var pill = new RectangleF(left + size.Width + 6, titleY + 10, bs.Width + 14, bs.Height + 4);
                        using (var pp = Theme.Round(pill, pill.Height / 2))
                        using (var pb = new SolidBrush(Color.FromArgb(235, 255, 255, 255))) g.FillPath(pb, pp);
                        using (var tb = new SolidBrush(Theme.Pink)) g.DrawString(Badge, badgeFont, tb, pill.X + 7, pill.Y + 2);
                    }
                }
            }

            // 右侧看板娘：白色描边圆形头像
            float d = face.Height - 14;
            var avatar = new RectangleF(face.Right - d - 22, 7, d, d);
            using (var ring = new SolidBrush(Color.FromArgb(255, 255, 255, 255))) g.FillEllipse(ring, avatar.X - 4, avatar.Y - 4, avatar.Width + 8, avatar.Height + 8);
            var img = Theme.Mascot;
            using (var clip = new GraphicsPath()) {
                clip.AddEllipse(avatar);
                var old = g.Clip;
                g.SetClip(clip);
                if (img != null) g.DrawImage(img, avatar);
                else {
                    using (var bg = new SolidBrush(Theme.PinkSoft)) g.FillEllipse(bg, avatar);
                    Theme.Heart(g, avatar.X + avatar.Width / 2, avatar.Y + avatar.Height / 2, avatar.Width * 0.45f, Theme.PinkLight);
                }
                g.Clip = old;
            }
            using (var pen = new Pen(Color.FromArgb(255, 214, 232), 2f)) g.DrawEllipse(pen, avatar);
            Theme.Sparkle(g, avatar.X - 6, avatar.Y + 12, 6, Color.White);
            Theme.Heart(g, avatar.Right + 4, avatar.Bottom - 10, 12, Color.FromArgb(255, 255, 122, 168));
        }
    }
}
