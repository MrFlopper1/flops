using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace Flops
{
    public class Settings
    {
        public const int Grid = 33;          // odd, so there is a true centre pixel
        public int Mode = 0;                 // 0 = shape, 1 = drawn, 2 = image
        public int Color = unchecked((int)0xFF22D3EE);
        public int OutlineColor = unchecked((int)0xFF000000);
        public int Opacity = 100;
        public bool Lines = true, TStyle = false, Dot = false, RoundDot = false, Circle = false;
        public int Length = 6, Thickness = 2, Gap = 4, Outline = 1, Rotation = 0;
        public int DotSize = 2, Radius = 12, CircleWidth = 2;
        public int[] Pixels = new int[Grid * Grid];
        public int PixelScale = 1;
        public string Image = "";            // PNG stored as base64 so presets are self-contained
        public int ImageScale = 100;
        public bool Rainbow = false;
        public int Monitor = 0, OffsetX = 0, OffsetY = 0;

        public void Save(string path)
        {
            using (FileStream f = File.Create(path))
                new XmlSerializer(typeof(Settings)).Serialize(f, this);
        }

        public static Settings Load(string path)
        {
            using (FileStream f = File.OpenRead(path))
            {
                Settings s = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(f);
                if (s.Pixels == null || s.Pixels.Length != Grid * Grid) s.Pixels = new int[Grid * Grid];
                return s;
            }
        }
    }

    static class Renderer
    {
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();

        public static Bitmap ImageFrom(string base64)
        {
            if (string.IsNullOrEmpty(base64)) return null;
            Bitmap found;
            if (cache.TryGetValue(base64, out found)) return found;
            try
            {
                using (MemoryStream m = new MemoryStream(Convert.FromBase64String(base64)))
                using (Image i = Image.FromStream(m))
                    found = new Bitmap(i);
            }
            catch (Exception) { found = null; }
            if (cache.Count > 40) cache.Clear();
            cache[base64] = found;
            return found;
        }

        // Draws the crosshair centred on (c, c).
        public static void Draw(Graphics g, Settings s, int c)
        {
            if (s.Mode == 1) DrawPixels(g, s, c);
            else if (s.Mode == 2) DrawImage(g, s, c);
            else DrawShape(g, s, c);
        }

        static void DrawPixels(Graphics g, Settings s, int c)
        {
            int n = Settings.Grid, k = s.PixelScale;
            int start = c - (n * k) / 2;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int argb = s.Pixels[y * n + x];
                    if (argb == 0) continue;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(argb)))
                        g.FillRectangle(b, start + x * k, start + y * k, k, k);
                }
        }

        static void DrawImage(Graphics g, Settings s, int c)
        {
            Bitmap img = ImageFrom(s.Image);
            if (img == null) return;
            int w = Math.Max(1, img.Width * s.ImageScale / 100);
            int h = Math.Max(1, img.Height * s.ImageScale / 100);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, new Rectangle(c - w / 2, c - h / 2, w, h));
        }

        static void DrawShape(Graphics g, Settings s, int c)
        {
            GraphicsState state = g.Save();
            int t = s.Thickness, o = s.Outline;
            int a = c - t / 2;
            float mid = a + t / 2f;
            Color main = Color.FromArgb(s.Color), edge = Color.FromArgb(s.OutlineColor);

            if (s.Rotation != 0)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(mid, mid);
                g.RotateTransform(s.Rotation);
                g.TranslateTransform(-mid, -mid);
            }

            List<Rectangle> rects = new List<Rectangle>();
            if (s.Lines && s.Length > 0)
            {
                rects.Add(new Rectangle(a + t + s.Gap, a, s.Length, t));
                rects.Add(new Rectangle(a - s.Gap - s.Length, a, s.Length, t));
                rects.Add(new Rectangle(a, a + t + s.Gap, t, s.Length));
                if (!s.TStyle) rects.Add(new Rectangle(a, a - s.Gap - s.Length, t, s.Length));
            }

            using (SolidBrush fill = new SolidBrush(main))
            using (SolidBrush back = new SolidBrush(edge))
            {
                if (o > 0)
                    foreach (Rectangle r in rects)
                    {
                        Rectangle big = r;
                        big.Inflate(o, o);
                        g.FillRectangle(back, big);
                    }
                foreach (Rectangle r in rects) g.FillRectangle(fill, r);

                if (s.Circle)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float d = s.Radius * 2;
                    if (o > 0)
                        using (Pen p = new Pen(edge, s.CircleWidth + o * 2))
                            g.DrawEllipse(p, mid - s.Radius, mid - s.Radius, d, d);
                    using (Pen p = new Pen(main, s.CircleWidth))
                        g.DrawEllipse(p, mid - s.Radius, mid - s.Radius, d, d);
                }

                if (s.Dot)
                {
                    int ds = s.DotSize;
                    Rectangle r = new Rectangle(c - ds / 2, c - ds / 2, ds, ds);
                    Rectangle big = r;
                    big.Inflate(o, o);
                    if (s.RoundDot)
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        if (o > 0) g.FillEllipse(back, big);
                        g.FillEllipse(fill, r);
                    }
                    else
                    {
                        if (o > 0) g.FillRectangle(back, big);
                        g.FillRectangle(fill, r);
                    }
                }
            }
            g.Restore(state);
        }
    }

    class Overlay : Form
    {
        const int Canvas = 800;

        [StructLayout(LayoutKind.Sequential)]
        struct Pt { public int X, Y; public Pt(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)]
        struct Sz { public int W, H; public Sz(int w, int h) { W = w; H = h; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Blend { public byte Op, Flags, Alpha, Format; }

        [DllImport("user32.dll")]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dst, ref Pt pos, ref Sz size,
            IntPtr src, ref Pt srcPos, int key, ref Blend blend, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

        public Overlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(Canvas, Canvas);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                // layered, click-through, hidden from Alt+Tab, never takes focus, topmost
                p.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8;
                return p;
            }
        }

        public void KeepOnTop()
        {
            // no move, no size, no activate
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
        }

        public void Push(Bitmap bmp, int x, int y, int alpha)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(screen);
            IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(mem, hbmp);

            Pt pos = new Pt(x, y);
            Sz size = new Sz(bmp.Width, bmp.Height);
            Pt zero = new Pt(0, 0);
            Blend blend = new Blend();
            blend.Alpha = (byte)alpha;
            blend.Format = 1;
            UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref zero, 0, ref blend, 2);

            SelectObject(mem, old);
            DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }

        public void Render(Settings s)
        {
            Screen[] all = Screen.AllScreens;
            Rectangle b = all[Math.Min(s.Monitor, all.Length - 1)].Bounds;
            Pt pos = new Pt(b.X + b.Width / 2 - Canvas / 2 + s.OffsetX,
                            b.Y + b.Height / 2 - Canvas / 2 + s.OffsetY);

            using (Bitmap bmp = new Bitmap(Canvas, Canvas, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp)) Renderer.Draw(g, s, Canvas / 2);

                Push(bmp, pos.X, pos.Y, s.Opacity * 255 / 100);
            }
        }
    }

    static class Theme
    {
        public static Color Back = Color.FromArgb(9, 10, 15);
        public static Color Panel = Color.FromArgb(17, 19, 28);
        public static Color Raised = Color.FromArgb(28, 31, 44);
        public static Color Hover = Color.FromArgb(40, 44, 62);
        public static Color Line = Color.FromArgb(44, 48, 67);
        public static readonly Color Text = Color.FromArgb(244, 245, 250);
        public static readonly Color Muted = Color.FromArgb(134, 140, 164);
        public static Color Violet = Color.FromArgb(139, 92, 246);
        public static Color Cyan = Color.FromArgb(56, 160, 255);

        public static void Stroke(Graphics g, RectangleF r, float radius, Color c)
        {
            using (GraphicsPath p = Round(r, radius))
            using (Pen pen = new Pen(c, 1)) g.DrawPath(pen, p);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Max(1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color c)
        {
            using (GraphicsPath p = Round(r, radius))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void Gradient(Graphics g, RectangleF r, float radius)
        {
            using (GraphicsPath p = Round(r, radius))
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Violet, Cyan, 0f))
                g.FillPath(b, p);
        }

        public static void Write(Graphics g, string text, Font f, Color c, RectangleF r, StringAlignment align)
        {
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, f, b, r, sf);
            }
        }

        public static void DrawLogo(Graphics g, float x, float y, float size)
        {
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(x, y);
            g.ScaleTransform(size / 256f, size / 256f);
            using (GraphicsPath p = Round(new RectangleF(0, 0, 256, 256), 60))
            using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(0, 0, 256, 256), Violet, Cyan, 45f))
                g.FillPath(b, p);
            int[,] bars = { {90,68,30,120}, {90,68,82,28}, {90,116,62,26},
                            {122,20,12,28}, {122,208,12,28}, {20,122,28,12}, {208,122,28,12} };
            for (int i = 0; i < bars.GetLength(0); i++)
                g.FillRectangle(Brushes.White, bars[i, 0], bars[i, 1], bars[i, 2], bars[i, 3]);
            g.Restore(state);
        }
    }

    // One shared timer drives every animation and stops when nothing is moving
    static class Animator
    {
        static readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        static readonly Dictionary<object, Func<bool>> jobs = new Dictionary<object, Func<bool>>();

        static Animator()
        {
            timer.Interval = 15;
            timer.Tick += delegate
            {
                foreach (object key in new List<object>(jobs.Keys))
                {
                    Func<bool> step;
                    if (jobs.TryGetValue(key, out step) && step()) jobs.Remove(key);
                }
                if (jobs.Count == 0) timer.Stop();
            };
        }

        public static bool Instant;   // performance mode: skip straight to the end

        // step returns true when it has finished
        public static void Run(object key, Func<bool> step)
        {
            if (Instant)
            {
                jobs.Remove(key);
                for (int i = 0; i < 300 && !step(); i++) { }
                return;
            }
            jobs[key] = step;
            timer.Start();
        }

        public static float Toward(float value, float target, float speed)
        {
            value += (target - value) * speed;
            return Math.Abs(target - value) < 0.01f ? target : value;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }

    // Base class for the custom-drawn controls
    class Widget : Control
    {
        protected bool Hot;
        protected float Glow;    // 0 = idle, 1 = hovered, animated

        public void Animate() { Animator.Run(this, Step); }

        protected virtual bool Step()
        {
            float target = Hot || Focused ? 1f : 0f;
            Glow = Animator.Toward(Glow, target, 0.22f);
            Invalidate();
            return Glow == target;
        }

        public Widget()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { Hot = true; Animate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hot = false; Animate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Animate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Animate(); base.OnLostFocus(e); }

        protected Graphics Begin(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            return g;
        }
    }

    class FButton : Widget
    {
        public bool Accent, Selected;

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            RectangleF r = new RectangleF(1, 1, Width - 2, Height - 2);
            if (Accent || Selected)
            {
                Theme.Gradient(g, r, 10);
                using (LinearGradientBrush sheen = new LinearGradientBrush(new RectangleF(0, 0, Width, Height / 2f + 1),
                    Color.FromArgb(55, Color.White), Color.FromArgb(0, Color.White), 90f))
                using (GraphicsPath top = Theme.Round(new RectangleF(1, 1, Width - 2, Height / 2f), 10))
                    g.FillPath(sheen, top);
                if (Glow > 0) Theme.Fill(g, r, 10, Color.FromArgb((int)(40 * Glow), Color.White));
            }
            else
            {
                Theme.Fill(g, r, 10, Animator.Mix(Theme.Raised, Theme.Hover, Glow));
                Theme.Stroke(g, r, 10, Animator.Mix(Theme.Line, Theme.Violet, Glow));
            }
            if (Hot) Fx.Shine(g, r, 10, Glow);
            Theme.Write(g, Text, Font, Color.White, r, StringAlignment.Center);
        }
    }

    class Toggle : Widget
    {
        bool on;
        float slide;
        public event EventHandler CheckedChanged;

        protected override bool Step()
        {
            bool done = base.Step();
            float target = on ? 1f : 0f;
            slide = Animator.Toward(slide, target, 0.25f);
            return done && slide == target;
        }

        public bool Checked
        {
            get { return on; }
            set
            {
                if (on == value) return;
                on = value;
                Animate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) Checked = !Checked;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            float h = Height * 0.72f, w = h * 1.8f, y = (Height - h) / 2;
            RectangleF track = new RectangleF(1, y, w, h);
            Theme.Fill(g, track, h / 2, Animator.Mix(Animator.Mix(Theme.Raised, Theme.Hover, Glow), Theme.Violet, slide));
            float k = h - 6;
            g.FillEllipse(Brushes.White, 4 + (w - k - 6) * slide, y + 3, k, k);
            Theme.Write(g, Text, Font, Theme.Text, new RectangleF(w + 8, 0, Width - w - 8, Height), StringAlignment.Near);
        }
    }

    class Slider : Widget
    {
        public int Minimum, Maximum = 100;
        int current;
        float shown = float.NaN;
        public event EventHandler ValueChanged;

        protected override bool Step()
        {
            bool done = base.Step();
            if (float.IsNaN(shown)) shown = current;
            float target = current;
            shown = Animator.Toward(shown, target, 0.3f);
            return done && shown == target;
        }

        public int Value
        {
            get { return current; }
            set
            {
                int v = Math.Max(Minimum, Math.Min(Maximum, value));
                if (v == current) return;
                if (float.IsNaN(shown)) shown = current;
                current = v;
                Animate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        float Knob { get { return Height * 0.34f; } }

        void Seek(int x)
        {
            float k = Knob;
            float t = (x - k / 2) / Math.Max(1f, Width - k);
            Value = Minimum + (int)Math.Round(t * (Maximum - Minimum));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left) Seek(e.X);
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Seek(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e) { Value += Math.Sign(e.Delta); base.OnMouseWheel(e); }

        protected override bool IsInputKey(Keys key)
        {
            return key == Keys.Left || key == Keys.Right || base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Value--;
            if (e.KeyCode == Keys.Right) Value++;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            RectangleF top = new RectangleF(0, 0, Width, Height * 0.56f);
            Theme.Write(g, Text, Font, Theme.Muted, top, StringAlignment.Near);
            Theme.Write(g, current.ToString(), Font, Theme.Text, top, StringAlignment.Far);

            float k = Knob, y = Height * 0.76f, bar = Math.Max(4f, Height * 0.11f);
            float x = (Width - k) * ((float.IsNaN(shown) ? current : shown) - Minimum) / Math.Max(1, Maximum - Minimum);
            Theme.Fill(g, new RectangleF(0, y - bar / 2, Width, bar), bar / 2, Theme.Raised);
            if (x > 1) Theme.Gradient(g, new RectangleF(0, y - bar / 2, x + k / 2, bar), bar / 2);
            if (Glow > 0)
                using (SolidBrush halo = new SolidBrush(Color.FromArgb((int)(80 * Glow), Theme.Cyan)))
                    g.FillEllipse(halo, x - 4 * Glow, y - k / 2 - 4 * Glow, k + 8 * Glow, k + 8 * Glow);
            g.FillEllipse(Brushes.White, x, y - k / 2, k, k);
            using (SolidBrush dot = new SolidBrush(Theme.Violet))
                g.FillEllipse(dot, x + k * 0.3f, y - k * 0.2f, k * 0.4f, k * 0.4f);
        }
    }

    class Swatch : Widget
    {
        public Color Fill;
        public Func<bool> IsOn;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            float d = Math.Min(Width, Height) - 2;
            if (IsOn() || Hot)
                using (Pen p = new Pen(IsOn() ? Color.White : Theme.Muted, 2))
                    g.DrawEllipse(p, 1, 1, d - 1, d - 1);
            using (SolidBrush b = new SolidBrush(Fill)) g.FillEllipse(b, 5, 5, d - 9, d - 9);
        }
    }

    class Card : Widget
    {
        public string Title, Kind;
        public Settings Preset;
        public Func<bool> IsActive;
        float appear = 1f;

        public void Appear(int order)
        {
            appear = -0.12f * order;
            Invalidate();
            Animate();
        }

        protected override bool Step()
        {
            bool done = base.Step();
            appear = Math.Min(1f, appear + 0.08f);
            return done && appear >= 1f;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            float t = Math.Max(0f, Math.Min(1f, appear));
            float drop = (1 - t) * (1 - t) * 18;
            RectangleF r = new RectangleF(3, 5 - 3 * Glow + drop, Width - 6, Height - 9);
            bool live = IsActive != null && IsActive();
            if (Glow > 0 || live)
            {
                float power = live ? 1f : Glow;
                Theme.Stroke(g, new RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), 15, Color.FromArgb((int)(45 * power), Theme.Violet));
                Theme.Stroke(g, new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), 14, Color.FromArgb((int)(100 * power), Theme.Violet));
            }
            using (GraphicsPath shape = Theme.Round(r, 12))
            using (LinearGradientBrush face = new LinearGradientBrush(new RectangleF(0, r.Y - 1, Width, r.Height + 2),
                Animator.Mix(Theme.Raised, Theme.Hover, Glow), Color.FromArgb(14, 16, 24), 90f))
                g.FillPath(face, shape);
            Theme.Stroke(g, r, 12, live ? Theme.Violet : Animator.Mix(Theme.Line, Theme.Cyan, Glow));
            if (Hot) Fx.Shine(g, r, 12, Glow);
            RectangleF stage = new RectangleF(r.X + 7, r.Y + 7, r.Width - 14, r.Height * 0.55f);
            Theme.Fill(g, stage, 8, Color.FromArgb(10, 11, 17));

            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.None;
            g.SetClip(stage);
            g.TranslateTransform(Width / 2, (int)(stage.Y + stage.Height / 2));
            Renderer.Draw(g, Preset, 0);
            g.Restore(state);

            if (live)
            {
                float d = Math.Max(8f, Width * 0.075f);
                using (SolidBrush b2 = new SolidBrush(Theme.Cyan))
                    g.FillEllipse(b2, r.Right - d - 12, r.Y + 12, d, d);
            }

            Theme.Write(g, Title, Font, Theme.Text, new RectangleF(r.X, r.Y + r.Height * 0.62f, r.Width, r.Height * 0.2f), StringAlignment.Center);
            using (Font tiny = new Font("Segoe UI", 7.5f))
                Theme.Write(g, Kind, tiny, Theme.Muted, new RectangleF(r.X, r.Y + r.Height * 0.81f, r.Width, r.Height * 0.17f), StringAlignment.Center);
            if (t < 1)
                using (SolidBrush veil = new SolidBrush(Color.FromArgb((int)(255 * (1 - t)), Parent.BackColor)))
                    g.FillRectangle(veil, 0, 0, Width, Height);
        }
    }

    static class Library
    {
        static Card Make(string title, string tag, Color color, Action<Settings> setup)
        {
            Settings p = new Settings();
            p.Color = color.ToArgb();
            setup(p);
            Card c = new Card();
            c.Title = title;
            c.Kind = tag;
            c.Preset = p;
            return c;
        }

        static void Put(Settings p, int x, int y)
        {
            p.Pixels[y * Settings.Grid + x] = p.Color;
        }

        // draws a small picture, centred on the grid
        static void Art(Settings p, params string[] rows)
        {
            p.Mode = 1;
            int left = Settings.Grid / 2 - rows[0].Length / 2, top = Settings.Grid / 2 - rows.Length / 2;
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows[y].Length; x++)
                    if (rows[y][x] == '#') Put(p, left + x, top + y);
        }

        public static List<Card> All()
        {
            List<Card> list = new List<Card>();
            list.Add(Make("Micro Cross", "Tactical shooters", Color.FromArgb(34, 211, 238), delegate(Settings p) { p.Length = 4; p.Gap = 2; }));
            list.Add(Make("Classic", "All-round", Color.Lime, delegate(Settings p) { p.Length = 7; p.Gap = 3; }));
            list.Add(Make("Pin Dot", "Precision aim", Color.Red, delegate(Settings p) { p.Lines = false; p.Dot = true; p.DotSize = 3; }));
            list.Add(Make("T-Aim", "Clear view above", Color.Lime, delegate(Settings p) { p.TStyle = true; p.Length = 6; p.Gap = 3; }));
            list.Add(Make("Tight Plus", "Headshot focus", Color.White, delegate(Settings p) { p.Length = 4; p.Gap = 0; }));
            list.Add(Make("Open Cross", "Tracking", Color.Yellow, delegate(Settings p) { p.Length = 6; p.Gap = 8; p.Dot = true; }));
            list.Add(Make("Ring Dot", "Battle royale", Color.FromArgb(34, 211, 238), delegate(Settings p) { p.Lines = false; p.Dot = true; p.Circle = true; p.Radius = 10; p.CircleWidth = 1; }));
            list.Add(Make("Spread Ring", "Shotguns", Color.Yellow, delegate(Settings p) { p.Lines = false; p.Dot = true; p.Circle = true; p.Radius = 18; }));
            list.Add(Make("X-Hair", "Arena shooters", Color.Magenta, delegate(Settings p) { p.Rotation = 45; p.Length = 6; p.Gap = 3; }));
            list.Add(Make("Chevron", "Holds below aim", Color.Red, delegate(Settings p)
            {
                p.Mode = 1;
                for (int i = 0; i <= 6; i++)
                    for (int j = 0; j < 2; j++) { Put(p, 16 - i, 16 + i + j); Put(p, 16 + i, 16 + i + j); }
            }));
            list.Add(Make("Diamond", "Battle royale", Color.FromArgb(34, 211, 238), delegate(Settings p)
            {
                p.Mode = 1;
                Put(p, 16, 16);
                for (int i = 0; i <= 6; i++)
                {
                    Put(p, 10 + i, 16 - i); Put(p, 22 - i, 16 - i);
                    Put(p, 10 + i, 16 + i); Put(p, 22 - i, 16 + i);
                }
            }));
            list.Add(Make("Bold", "Bright maps", Color.Magenta, delegate(Settings p) { p.Length = 8; p.Thickness = 4; p.Gap = 4; p.Outline = 2; }));
            list.Add(Make("Needle", "Long range", Color.White, delegate(Settings p) { p.Thickness = 1; p.Length = 8; p.Gap = 3; }));
            list.Add(Make("Stubby", "Close range", Color.Lime, delegate(Settings p) { p.Thickness = 3; p.Length = 3; p.Gap = 3; }));
            list.Add(Make("Wide Gap", "Tracking", Color.FromArgb(34, 211, 238), delegate(Settings p) { p.Length = 5; p.Gap = 12; }));
            list.Add(Make("Long Cross", "Easy to find", Color.Yellow, delegate(Settings p) { p.Length = 14; p.Gap = 5; }));
            list.Add(Make("Clean", "No outline", Color.White, delegate(Settings p) { p.Outline = 0; p.Length = 5; p.Gap = 3; }));
            list.Add(Make("Dot Cross", "All-round", Color.Lime, delegate(Settings p) { p.Length = 5; p.Dot = true; }));
            list.Add(Make("Big Dot", "Arena shooters", Color.Magenta, delegate(Settings p) { p.Lines = false; p.Dot = true; p.RoundDot = true; p.DotSize = 7; }));
            list.Add(Make("Square Dot", "Precision aim", Color.FromArgb(34, 211, 238), delegate(Settings p) { p.Lines = false; p.Dot = true; p.DotSize = 4; }));
            list.Add(Make("Halo", "Minimal", Color.White, delegate(Settings p) { p.Lines = false; p.Circle = true; p.Radius = 8; p.CircleWidth = 2; }));
            list.Add(Make("Scope Ring", "Battle royale", Color.Red, delegate(Settings p) { p.Circle = true; p.Radius = 10; p.CircleWidth = 1; p.Gap = 12; p.Length = 6; p.Dot = true; }));
            list.Add(Make("T-Dot", "Clear view above", Color.Yellow, delegate(Settings p) { p.TStyle = true; p.Dot = true; p.Length = 5; }));
            list.Add(Make("Tilted Dot", "Arena shooters", Color.FromArgb(34, 211, 238), delegate(Settings p) { p.Rotation = 45; p.Length = 5; p.Gap = 5; p.Dot = true; }));
            list.Add(Make("Twin Chevron", "Holds below aim", Color.Lime, delegate(Settings p) { Art(p, "....#....", "...#.#...", "..#...#..", ".#..#..#.", "#..#.#..#", "..#...#..", ".#.....#."); }));
            list.Add(Make("Triangle", "Stands out", Color.Yellow, delegate(Settings p) { Art(p, "......#......", ".....#.#.....", "....#...#....", "...#.....#...", "..#...#...#..", ".#.........#.", "#############"); }));
            list.Add(Make("Box", "Framing", Color.FromArgb(34, 211, 238), delegate(Settings p) { Art(p, "###########", "#.........#", "#.........#", "#.........#", "#.........#", "#....#....#", "#.........#", "#.........#", "#.........#", "#.........#", "###########"); }));
            list.Add(Make("Corners", "Battle royale", Color.White, delegate(Settings p) { Art(p, "####.....####", "#...........#", "#...........#", "#...........#", ".............", ".............", "......#......", ".............", ".............", "#...........#", "#...........#", "#...........#", "####.....####"); }));
            list.Add(Make("Brackets", "Tracking", Color.Lime, delegate(Settings p) { Art(p, "###.......###", "#...........#", "#...........#", "#.....#.....#", "#...........#", "#...........#", "###.......###"); }));
            list.Add(Make("Quad Dots", "Spread weapons", Color.Red, delegate(Settings p) { Art(p, "......##.....", ".............", ".............", ".............", ".............", "#............", "#.....#.....#", "............#", ".............", ".............", ".............", ".............", ".....##......"); }));
            list.Add(Make("Arrows In", "Focus", Color.Magenta, delegate(Settings p) { Art(p, "......#......", "......#......", "....#####....", ".....###.....", "..#...#...#..", "..##.....##..", "#####...#####", "..##.....##..", "..#...#...#..", ".....###.....", "....#####....", "......#......", "......#......"); }));
            list.Add(Make("Heart", "Just for fun", Color.Red, delegate(Settings p) { Art(p, ".##...##.", "####.####", "#########", "#########", ".#######.", "..#####..", "...###...", "....#...."); }));
            list.Add(Make("Star", "Just for fun", Color.Yellow, delegate(Settings p) { Art(p, "....#....", "....#....", "...###...", "#########", ".#######.", "..#####..", ".###.###.", ".##...##.", "#.......#"); }));
            list.Add(Make("Smiley", "Just for fun", Color.Yellow, delegate(Settings p) { Art(p, "...#####...", ".##.....##.", ".#.......#.", "#..#...#..#", "#.........#", "#.........#", "#..#...#..#", "#...###...#", ".#.......#.", ".##.....##.", "...#####..."); }));
            list.Add(Make("Crown", "Winner", Color.Yellow, delegate(Settings p) { Art(p, "#....#....#", "##..###..##", "###.###.###", "###########", "###########", "...........", "###########"); }));
            list.Add(Make("Bolt", "Fast aim", Color.FromArgb(34, 211, 238), delegate(Settings p) { Art(p, "....###", "...###.", "..###..", ".######", "######.", "..###..", ".###...", "###....", "#......"); }));
            return list;
        }
    }

    // Share codes: compressed preset XML as text
    static class Share
    {
        const string Prefix = "FLOPS1:";

        public static void Clean(Settings s)
        {
            s.Mode = Clamp(s.Mode, 0, 2);
            s.Opacity = Clamp(s.Opacity, 10, 100);
            s.Length = Clamp(s.Length, 0, 100);
            s.Thickness = Clamp(s.Thickness, 1, 20);
            s.Gap = Clamp(s.Gap, 0, 60);
            s.Outline = Clamp(s.Outline, 0, 6);
            s.Rotation = Clamp(s.Rotation, 0, 359);
            s.DotSize = Clamp(s.DotSize, 1, 30);
            s.Radius = Clamp(s.Radius, 2, 200);
            s.CircleWidth = Clamp(s.CircleWidth, 1, 20);
            s.PixelScale = Clamp(s.PixelScale, 1, 8);
            s.ImageScale = Clamp(s.ImageScale, 5, 400);
            s.Monitor = Clamp(s.Monitor, 0, 16);
            s.OffsetX = Clamp(s.OffsetX, -300, 300);
            s.OffsetY = Clamp(s.OffsetY, -300, 300);
            if (s.Image == null || s.Image.Length > 2000000) s.Image = "";
            Bitmap img = Renderer.ImageFrom(s.Image);
            if (img != null && (img.Width > 512 || img.Height > 512)) s.Image = "";
        }

        static int Clamp(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }

        public static string Encode(Settings s)
        {
            using (MemoryStream packed = new MemoryStream())
            {
                using (DeflateStream z = new DeflateStream(packed, CompressionMode.Compress, true))
                    new XmlSerializer(typeof(Settings)).Serialize(z, s);
                return Prefix + Convert.ToBase64String(packed.ToArray());
            }
        }

        public static Settings Decode(string code)
        {
            code = code.Trim();
            if (!code.StartsWith(Prefix) || code.Length > 3000000) throw new FormatException();
            using (MemoryStream packed = new MemoryStream(Convert.FromBase64String(code.Substring(Prefix.Length))))
            using (DeflateStream z = new DeflateStream(packed, CompressionMode.Decompress))
            using (MemoryStream plain = new MemoryStream())
            {
                byte[] block = new byte[8192];
                int n;
                while ((n = z.Read(block, 0, block.Length)) > 0)
                {
                    plain.Write(block, 0, n);
                    if (plain.Length > 4000000) throw new FormatException();
                }
                plain.Position = 0;
                Settings s = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(plain);
                if (s.Pixels == null || s.Pixels.Length != Settings.Grid * Settings.Grid) s.Pixels = new int[Settings.Grid * Settings.Grid];
                Clean(s);
                return s;
            }
        }
    }

    public class ColorSettings
    {
        public bool On = false;
        public int Saturation = 100, Contrast = 100, Brightness = 0, Gamma = 100;
        public int Warmth = 0, Hue = 0, Red = 100, Green = 100, Blue = 100;
        public int TintHue = 0, TintAmount = 0;

        static int Limit(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }

        // limits stop a bad file from making the screen unreadable
        public void Clean()
        {
            Saturation = Limit(Saturation, 0, 250);
            Contrast = Limit(Contrast, 60, 150);
            Brightness = Limit(Brightness, -30, 30);
            Gamma = Limit(Gamma, 70, 180);
            Warmth = Limit(Warmth, -100, 100);
            Hue = Limit(Hue, -180, 180);
            Red = Limit(Red, 50, 150);
            Green = Limit(Green, 50, 150);
            Blue = Limit(Blue, 50, 150);
            TintHue = Limit(TintHue, 0, 359);
            TintAmount = Limit(TintAmount, 0, 60);
        }
    }

    // Color changes go through the Windows Magnification color matrix, which Windows drops
    // by itself when the process ends. Gamma uses the display's gamma ramp, so the original
    // ramp is saved to disk and put back on exit (or on the next launch after a crash).
    static class ScreenColors
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Effect
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)]
            public float[] M;
        }

        [DllImport("Magnification.dll")] static extern bool MagInitialize();
        [DllImport("Magnification.dll")] static extern bool MagUninitialize();
        [DllImport("Magnification.dll")] static extern bool MagSetFullscreenColorEffect(ref Effect effect);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateDC(string driver, string device, string output, IntPtr mode);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr dc, [In, Out] ushort[] ramp);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, [In] ushort[] ramp);

        static bool started, tinted;
        static readonly Dictionary<string, ushort[]> originals = new Dictionary<string, ushort[]>();
        public static string BackupFile;

        static bool SetMatrix(float[] m)
        {
            try
            {
                if (!started) started = MagInitialize();
                if (!started) return false;
                Effect e = new Effect();
                e.M = m;
                return MagSetFullscreenColorEffect(ref e);
            }
            catch (Exception) { return false; }
        }

        static float[] Identity()
        {
            float[] m = new float[25];
            for (int i = 0; i < 5; i++) m[i * 6] = 1f;
            return m;
        }

        static float[] Multiply(float[] a, float[] b)
        {
            float[] r = new float[25];
            for (int row = 0; row < 5; row++)
                for (int col = 0; col < 5; col++)
                    for (int k = 0; k < 5; k++)
                        r[row * 5 + col] += a[row * 5 + k] * b[k * 5 + col];
            return r;
        }

        static float[] Matrix(ColorSettings c)
        {
            // rows are input R, G, B; columns are output R, G, B; row 4 is an offset
            float[] luma = { 0.2126f, 0.7152f, 0.0722f };
            float sat = c.Saturation / 100f;
            float[] s = Identity();
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    s[i * 5 + j] = (1 - sat) * luma[i] + (i == j ? sat : 0);

            double a = c.Hue * Math.PI / 180;
            float cos = (float)Math.Cos(a), sin = (float)Math.Sin(a);
            float[] h = Identity();
            float[] edgeSin = { -0.213f, 0.143f, -0.787f, -0.715f, 0.140f, 0.715f, 0.928f, -0.283f, 0.072f };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    h[i * 5 + j] = luma[i] + cos * ((i == j ? 1 : 0) - luma[i]) + sin * edgeSin[i * 3 + j];

            float[] m = Multiply(s, h);
            float contrast = c.Contrast / 100f;
            float offset = 0.5f * (1 - contrast) + c.Brightness / 100f;
            float warm = c.Warmth / 500f;
            float[] gain = { c.Red / 100f * (1 + warm), c.Green / 100f, c.Blue / 100f * (1 - warm) };
            Color tint = Hsv.From(c.TintHue, 1, 1);
            float amount = c.TintAmount / 100f;
            float[] shade = { tint.R / 255f, tint.G / 255f, tint.B / 255f };
            for (int j = 0; j < 3; j++) gain[j] *= 1 - amount * (1 - shade[j]);
            for (int j = 0; j < 3; j++)
            {
                for (int i = 0; i < 3; i++) m[i * 5 + j] *= contrast * gain[j];
                m[20 + j] = offset * gain[j];
            }
            return m;
        }

        public static bool Apply(ColorSettings c)
        {
            if (!c.On) { Restore(); return true; }
            bool ok = SetMatrix(Matrix(c));
            tinted = tinted || ok;
            if (c.Gamma == 100) RestoreGamma();
            else ok = SetGamma(c.Gamma / 100.0) && ok;
            return ok;
        }

        static bool SetGamma(double gamma)
        {
            bool ok = true;
            foreach (Screen screen in Screen.AllScreens)
            {
                IntPtr dc = CreateDC(null, screen.DeviceName, null, IntPtr.Zero);
                if (dc == IntPtr.Zero) { ok = false; continue; }
                ushort[] start;
                if (!originals.TryGetValue(screen.DeviceName, out start))
                {
                    start = new ushort[768];
                    if (!GetDeviceGammaRamp(dc, start)) { DeleteDC(dc); ok = false; continue; }
                    originals[screen.DeviceName] = start;
                    SaveBackup();
                }
                ushort[] ramp = new ushort[768];
                for (int i = 0; i < 768; i++)
                    ramp[i] = (ushort)Math.Round(65535 * Math.Pow(start[i] / 65535.0, 1 / gamma));
                if (!SetDeviceGammaRamp(dc, ramp)) ok = false;
                DeleteDC(dc);
            }
            return ok;
        }

        static void RestoreGamma()
        {
            if (originals.Count == 0) return;
            foreach (KeyValuePair<string, ushort[]> pair in originals)
            {
                IntPtr dc = CreateDC(null, pair.Key, null, IntPtr.Zero);
                if (dc == IntPtr.Zero) continue;
                SetDeviceGammaRamp(dc, pair.Value);
                DeleteDC(dc);
            }
            originals.Clear();
            try { File.Delete(BackupFile); } catch (Exception) { }
        }

        static void SaveBackup()
        {
            try
            {
                using (BinaryWriter w = new BinaryWriter(File.Create(BackupFile)))
                    foreach (KeyValuePair<string, ushort[]> pair in originals)
                    {
                        w.Write(pair.Key);
                        foreach (ushort v in pair.Value) w.Write(v);
                    }
            }
            catch (Exception) { }
        }

        // if Flops was force-closed while gamma was changed, put it back now
        public static void Recover()
        {
            if (!File.Exists(BackupFile)) return;
            try
            {
                using (BinaryReader r = new BinaryReader(File.OpenRead(BackupFile)))
                    while (r.BaseStream.Position < r.BaseStream.Length)
                    {
                        string name = r.ReadString();
                        ushort[] ramp = new ushort[768];
                        for (int i = 0; i < 768; i++) ramp[i] = r.ReadUInt16();
                        originals[name] = ramp;
                    }
            }
            catch (Exception) { }
            RestoreGamma();
        }

        public static void Restore()
        {
            if (tinted) { SetMatrix(Identity()); tinted = false; }
            RestoreGamma();
        }

        public static void Shutdown()
        {
            Restore();
            if (started) { MagUninitialize(); started = false; }
        }
    }

    class Buffered : Panel
    {
        public Buffered() { DoubleBuffered = true; ResizeRedraw = true; }
    }

    // The controller pictures, drawn ahead of time and stored as text
    static class Art
    {
        public static readonly byte[] PsPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAu4AAAH0CAYAAABiuKiqAAEAAElEQVR42uy9d7xkx10lfr5V93Z6+c28yZpRzsFWspVsBSviAMaSMRiwDbaxYc2ysGb5ESTDAiYs2GaxMRgWs+Ag4YjNOo9l2ZKV0yiPRpNnXn6v8w1V398fVTd0T79JepOkOvq0pvv27ep+3XWrTn3rfM8XcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHAAADAzMTPdeuutgpnpRbbzotpwcHBwcDg654gXO77n2nFzhIODg8NBDKCSmb2Fzrn11lvFAw884G/YwAXmPW8bNmwoPPDAA/6tt94qerW/ntljZuG+bQcHB4djco7Y6xhu5xC/1/zAzIUHmP3169d7e3mtdCTe4WiB64gOR+1gDMADoIlIJf11R7W6ZEmhMFIsFithqM5nVucD/EpmcYoQYqhQkHv06WYr0ADmBeF5QP6QSN1VLBaf3bRpfP6kk1aM597Tu+MO8C23pO/n4ODg4HB0zhESgCSiMDn2yK5dfWuLxSUjIyPldjteS6QuJhLnKcWvIEErfd8vyC56H8cKQRi1icSEIH4A0vuBhL6v0WjMPN9sjl+4enUzOfeBB9i/4ALERMTuF3BwcHDIEeh89GRybu4CjvmWIIg+1my3H+VFQr3ReiaM4z+o1+s3PLd9+3G59+8ZnXdwcHBwOLK49dZbBW/YUEgeb98+v6QdRTfGMf96Kwi/0g7CucWYH9pBGDZbwRfiOH77rqmpi2EDncws1q9feAfYwcHB4WUni0kez87W36mU+t9hGE10jamKmWP7r2JmrfXeB2F7gs69Ns4/HwTR/bVW9Cc7d06dkfs8jrw7ODg4HD1zRDomT0/Xzm61otuCIPxujyE/zs0R2t72Bd01R2Qkvh3ORkr968xM7e1ufnBwcHCDcZd2sFqv/5JSar1SHWNtwMyRHVQXC4qZQ9suMzNHUbyxVmt/fOvW8ZMX+nwODg4ODkdmjti5c+e6KIr+MY7VptxYHtmxPN5Pks77SeRjO/ck8wOHsfre+PjML7r5wcHB4eWIrgh77Wql1EOxUlGeWKsuBr/YsNH4jgE6jOLd47Pz73TRFQcHB4cjF2EnMrz42WefHWy1go8opXbmg+HMHO1zy/XFRnjMHBQm7xLHKpicmv1/U1NTq/MuNO4Xc3BweFnIYnburI7Nzdc+1RVNX8zIyX4jjFgFkfkcSjPXas1/eOihZ8dyyVAODg4ODocn+RQAUGu1rqnXm9Nd84M63PNDrFgHEUexSvKkgi2Tu2be4Mi7g4PDy8K+CwB2Tc68IQyjx7o0hoedsKcDs2ZuBopbgdKNVqSZmeerjQ0bt2y5MEmcdb+gg4ODw6En7Y8//txxrVbwFz106EcEmpnboZkfWm2lwpi5HWresXPiz5NdWWds4ODg8FIk7QIA5mut27r05kdsMFaWtLdDxY1WxI12xPO1Fs/NNyPNzLVaa+sL27ZdBQC3Mgu4yIqDg4PDIUtAnZqqntlstR9MYyr6iPF144KgmSPF3GrH3GhFXG+GPDvf0LVGoJiZd+ya+LutW7eWne7dwcHhJZlgFATRnyXqFKXUESPtadKRYm4FiputmBvNiOuNgOeqTZ6ZrfPMbCNqBTHP19qTO3ZPvM0NzA4ODg6Hbo7YPTNzbhyr53M69iMKpZmDUHOzbeaIejPkar3NM3MNnpmt62q9HYQR88Tk3L/v3r17OQDcfvvtTlrpcEjgtnQcDtuATET8yfd80q83g08UCt4HAYRaa08IccT7oVYMpRiaNbTWiGIFpTWUVtBaedVqXQkhlnrC+6cdO8YvJyJ2CasODg4Oi4PbmSUR8cRM9YolQ0PfkVKcCCAGUDzyExigNJv5gDVUrKCUhtYKSilqtwO/WquFS5YO/TRD/tntt98ub775Zu0CPA5wlVMdjlHWTgwIIlKNVvvTlVLxF+yALI90H2QAGoCKgSiKwawRKwUdawAMpWIABGaGZq3L5YqoN2pbUJBXrFmyZJt1PdDuR3ZwcHA4eE07EanNm3ddvea4Zf8uhRgBoOwccUShAWgNRJGGUgpaG+LOrME20AMQlFIsPRlXyhV/anrq1uPXrvrD22+/Xd5yyy2uEreDI+4Ox+agvG3H1O+sWbXkT+xYeFREq7UtXB2ECqwZcRwjiiIQAZoT4g5D3LUGkVCVSlnOzM7+SEftN2/btm3myiuv1I68Ozg4OBz8/PDwM1tXn7J6bH1fX+kUrbUSQsijINAOMBBrRhRpsFYIwxBaM0CwEXcNIYA41gDARCApJZr11s+ecMLqzya7ze6XdoCTyjjgGClPTUTq+c07f3rZ2LAh7Xx09DsGQAQIAliziaDAyGWY2ZJ1RhybKItmDaWUrNfranRkyWXklX7jqquuit0C2MHBweGgE1F5/fr1w6tG+z7b11c6BcBRQdrzcwSBoeJcEAc6nR+UUiYCrxlaa9KaWWtmkvTxbdu2rXG/soMj7g7HDG6//Xb5oQ99SD/25HOXLB8b/vuCLzUAOlpUf2QH5lgBQhBABKW1jcSb6LvRMdqbMoN0FCuq12txuVR6zwsvbHs1ESmnd3dwcHA48ETUW+64g8465xX/c9nS0Su0RgxmyUeRJEExoDVBSmkDOAwwIVYKcRxDs0acBXYQK0WtdhvFYnE4jPAXNh+KXIDHwRF3h6N+UL755pv1a2+91Vu3Zu0f9VXKo2EMjjWIky3IoySkojWDyQzEWmuAyBB3pYxcRpvEVaU0YqWhlRbNZksIKUdB9GfPPvvsoPmTXSKSg4ODw/7gtttARKT/6srX3bBkZPB9GohiDamJcDQRd9YAM8BgREqB2cpklILSDK2tuYFmxMro37XSaLcDLaS8ZfPmHT9HRLx+/XrnMuPgiLvD0YsHH3zQu+222+hT73jPHwwOFK6JYkRELGNlBzo+WhYYxi3ASGXYOsxoaKUBBlhrcOImoM1xo3UnUavWVKWv/zXSr7ydiNjpGB0cHBz2m7jzzp07x3zg00xCxAo+gymOzRxxtAymWiduY2wmDMAmp1qJpTZBHa0MYVdKgxkURzEXiiURK/07zz/2/PIrr7xSOYtIB0fcHXC0RtsvvPDC6N3v/sCrVi5b8qtBpHSstBfHjDhSUIoRq6NjYE4iKcwMQcI4BmiVJqNqrcFaQ0WxcRRQCiqOkwFa1OsNhGH0288+++ygi7g7ODg47J+2nYiYReFvliwZWRIEMbNmRKGCijWUApQ6OjTu2pJ3IQSIhM15Ynsz7mPa6ty1VtBxDKViKFaiVq3qYql4VlwWbyciHhsbc3OEgyPuDkcfaRck+K677hrxiuKvi8XCaKMRMIgojCIboSBDfI8CHxaTnEpGp6jMgMyMlLBn5B1ptJ2RknoKw4ALheLaGOI3nLe7g4ODw96xfv16j4j0009v/uWR4aGfbjTaOjEBiOMYDDKmAHYsPtKBHSEJIBhNu1KGzFtNO2ttPnM+0ANjdKCVJq01R1HEKtbvf+6554676qqrYjdHODji7nBUgYiYwVi17sQ3L1ky/KrZ+YYiIhmGIZQd7DRMgk8U8xGNusdsE484Hz0ByE4cOl9wgxUUx9BgKK0R6xialU1gjRmKfumZh59Z7bTuDg4ODljQZezKK6/UDz307Fj/0MBvkJBeFCuOlSKTU2TnCJtbFOsjaxUcs9Gv69SkgEFWg89amzlNayjWiBM5JVutu5k7ZL1e14NDQycqRW/Lm9W43uDg" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "/v4fsGPHDgwN9gPExvKVazB33iIUi0W4qTRS6Qwsy4LnNeB7HmrVCq5evYyXDu7D5z77D/gcCJYsXY53vvPt+PCHPoRp06aiUqmM6uZyztHe3o57770XDz/8MIaGhjBz5gy8773vxvef+AH27d2NC+fPYd/enbjjrnuxdNkKUEqQz2VRLLbDth1tp6lSm6mcBQVBhJGhYVQqNUSM48jhl/Dc09/H0cMHMDzYj3XrN+Ceu7ehu7sL5XIFHR0duPfee5HNZtFsu6g+d1tbGy5cuICP/+Ef4Zvf+BaOHj0MgKO7dxq23fdWTJ40BZlcHm4qhVRKAEleow7Pa2BkeAinXz6Bxx97HI8/9ig6u3qwefNmfPhDP4M3v/l+LSK+XsdbmRGYSD1Bkxe7nCtyAlgWASEWwjCIqVyEglJBPRJACwUhkTEhjh1nwEH8wGeFfCG9dt3a9/nwn/E8L+W6bmikqbKmwCXSFMo0kaY6Ubi/YdF22kJJ3Yoio/5vZzIZp1KpDL3j7W97qLe3a/rwSCm0LMumCU5a7KAgLlTJXSO33k0GN0HL+GEX7ip1b/369dixYwdGRkbg2Dba8wTDgwM4ePgYVi5fDMuyRLCGTgZio+8ZmifDEu/hBwEOvHQUw4MD6MhTwcUOQnR0dGD9+vXIZDK6cP9R7IMbPY43U7irYI7LV65iz979YFEE4jjaqz1hgk0M1DyBuhNDHcrjhNNEqinRlBZqWfDqFfgScQfjsJwUMsUe8LMvgTiu5u2XSsOgwjdS08Q449JKUmY20dgNJE7hQcL2kemiXYXvSCqNXKbdm+TjxDK5L1qup/jJZIzXTmzv1mxPIYOsmYqi7CFJwi5UUyUISYpZmViXMR77eivBMxO0ipHSMELpxEIIwKMI2WKPoHIxwYMPaiUEjRpS2Twgw26Uu4wufoz0VEhrSS7zD4jhQW/qQxJ8eXm++2GIz3/hS/jgBz9ww/eBMAyv2yFkjMGyLLiui7379uOP//gTePrpZ1AaGcSCxSvxzvd+ELPnzEM6k8XkSb2YMnkSCvkc8vkMbNtBrV5DpVLH0NAIXjl/AW9689swONSPl17ch2efegwf/99/iK9+5Wv48Ic/hA9+8CeQz+dQr9cT1JAgCDBlyhRs27YNjz76KCqVCorFIt760EOYP28+nn32Obyw/WkcP/ISps2chYULl2LFqnXo6elFxATg4DoObMdB4IcIQsWv57h29QoOHzqAE8eO4OKFsxgeGsSk3l7c/2M/hiWLFyGdSqFarSKdTuPuu+/GlClTRnWdoyhCJpNBuVzBZz7zp/j7f/h7vPzyaaRSGbz5wXdjxeq16OjoRqGQx8wZ01HsaEchn0Euk4EfhqhU6qhUqrh85SquXL2Ger2Gs2dexnNP/wDfeeTbeO657bjnnm349V/7NaxevQq+77fsULSalJn7kRvAhKLN0CbvGcVxj8XfRF9bZrZB3OWSVCNCEYQBby92rP/DP/zUpt/4jY/u6ejocGThnsh/auICkAlEfaJwf6Pz29GCItPKElKh7dbIyIj3/h9//8IFCxduiyJOwTlXynPLorqlqNBMQggsSm65ooNzPianrxXyQC0LVE4qfhgoskLeoihCZ2cnNm3ahO3bt6NarcFxLLTnCK5du4qjxx0sWTxf2xZq9ILHbihEPVbIHo+ZpseOnUJf/1V05CgsKlCbXC6HTZs2obOzU9uqKd7ka40hv3HLS6795q+HxtysTiGKBKf/299+BFeuXoGbSiW91wkxHFsIaJMNGTdQRa4KFem9ThLb0E1sQT8IPATVcjx5sFPItvWAM0GFUsjS8PAwKCVgkSyyuUDPGePam1jxhykhADNyVQ3+OpEFP4jiP8ti0rC55HIbqlhUFoRyswIpZYpLb6wnlxMCjb62XG9ie69ie6qwjpdBFd40KVhlals6OpUYQnRxDnGqRMjJAka8h7gnDEuOO6WWvFdEyBR6QG1Xn8dBrQwWinum/m6EyUkIMZBLlc6bMIvURVacQUDiXgJJOqrato3zFy7gmWe34847ttwQL1qNI2PdBxTtw7FtfObv/gG/+zu/i2q9jpkzZuMDP/EhrFm/EXNmTMHcuTPR29OFbNo1qHCCmhIpgER2rgZHKrh48QrWrVmHrXe/Cd/77jdxYP8e/Jf/8mv43vcewyc+8UdYtGgBSqVyjBYbfPeHHnoITz31FPr7+5FOp7F69UosXrwQhw4dwQs7d+LMyeM4fuQQvvHVL2DylKno7Z2MtmIRHR1dyOXzqFYqGBocwMjIMK5du4yrly/Dsigcx0ZboQ3vfMfbsWLFcqRSKTDGUK3V0N3djW3btmHu3Lkti/a2tgKOHz+J//yffx1PPPEYih3duHPr/bj/gbdjzuxZWDBvJqZPm4xie15QDCXViUq+CmNMU3nqDQ9Xrg3i9JlXsGnz7di3eyce+9638e1vP4If/OBJ/P7v/R4+9KGf1kYDYxXvitaEFsTyZodRFsUFuhizhOUvIcIdiEsnHEqpDhxMOMuIpGDqeV5YbC/23H3PvfcVCt27OQ+bbSFZC4ZB2ALcZBPF/ETh/kbktmOcgl0HLnHOLd/3vQ+894Pri+3F5eVyObJsm3LDk5jKyoQSCmpRCKcZKgoU3HpR6vietEAq5cL3fXj1ur65vD68b6IpDYVCAel0WiPdQRCgu7sb69evx86dO+F5PiyLoj0DXLxwAa5jY97c2drmL3Yc4XpQJ8ZzwiWC4OSpM7hw8SLaswQWBcKQIZ1OYf369eju7k4U7ZZlodFooFwuS/eB16cLSCkVg6vjwHVdOK4L3/O1pdeNciDH3dOUoNFo4AdPPo1KuYqOjqJuFRPEYs7YFZ2MglSgXTRksq/qsjJolN0gE4jXWRRebQShJzZiWRYy7V2icJfoUBgEGB4eFhMB7QMpxYaqsCExJUGMmUwLEGPKjsGCNwJ54lmHIcYCH2VDGNvZG24kifWa7AzHXG9ieze/veQyE3GHyWM3zkN1/AlPHlfl4S6oMUwL+TiPpJc74sI9CJBK23J5hEx7FyxbOFiFHuDVR0AsK2HiCMPeQ+k/lGNMDEeagUxx0iWJpxxChM1jG0rHcTDQP4Bvffs7uOvO23G9Zh9jbFyHKXUP8/0Av//7/w8++ck/wdTps/HWd/073H7nViyYNxtrli9Cd3c7gpDFGQq6EcDAEpoVca/q6WzH5O4i1qxcjMPHT2HevHnY/+J+PPPkY/j+9x/Hj33g3+HPP/1nuP32LSiXk8V7EASYO3cu2tra8NRTT+HkyZNIpVJIpVLYsGEdVq9ehVfOv4KXT72MCxcuYXh4CCeOH4bve/A9T7M13FQKrptCJpPG3DmzMG3aVMydNxezZ82GLY9fEATwfR/z58/Htm3b0N3d3bJoz+XyePa57fjIL/8Kjh07itvvuh933n0/1qxeicULZmPpogUgxAjtYwoUAiLEDlnqXpVOpTB31jQsnDcdff0jmDdnJlatWYfnnnsaz/zgUXz0ox/F2XPn8Fu/+THROY4iLX4e1VEJArBUalRxz3XHBYmsF0H7Yto5S7jLQCSHk1iHQQlFxCKD3iUmfxGLaLVWQ29v970f/vB//Maf/MkfHWvBdaeGYNUs1K83QE4U8hOF+w8NbSctXJloCz776PAl17Wq1SqbNWtW95p1a99KCOGMMxBGiGlDFaM2gEUIiEMMTuetLdzHu8nblgXLtvDKuXM4e+4VNDwPvufD97ybSBblN7TI5CtGUYSuri6sX78ehUJBczaDIMC0adOwdu1a7Nq1C4wxODZFWwY4feYsLMvG7FnTwSI+Bpc2TtK0LIozZy/gzNlzaM8QOLZqIVOsXbsW06ZNSxTttm2jXC5jz549GBgY0NqDMfsg5NU7YFFCxECUcpFOpTB79kzMnDkLURghHIdrf6OFu7J72757L44cOSa821mUdMggSCiOSMJtOpmTGvNzGTgsE1tMNm05QIgtBH5eBGpboBaQyncJLjuE" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "KhY7rIH+vpCA2txw2ND2flGEiBDYjq35bkEYIZWyRs2obvSMZeN42baiIzqWBUoEb9wMv4jCCIsXzgGlFDt2HsCR46cwY9pU9HR3opDPJjyyk37LMRqm7mgMTYUUM1IqDe9mxc88duI0Aq+C9iwFJYDn+Sh2FLFp40Z09fQIfqC8uTiOg2NHjuLo4cOwqOgMNDygHlAsXrwAvT3dUrRKdZorYww9PV1YvGgBjh47AVAg64p57NHDh+HaDhYvXQI/CMC5QFSmT58Ox3W1vaTrOihmCcp1MclYtHAubDkhoyrAgiivXSJ52NIpSCXKqmWSkkJ1V4Nqu07RDhXc9Wv9Azh/4RI457hn20bMnztDCjUJ/uLP/wr79u1He7EdURjFtnamZ3qzEEo9p72TDdGwIueQmIVv1hxMBjJx2ZAWNo/c8OaP+yiEU+kmw6Tglps5sILjXulPOIzkipOSCYqEYKQ0EiPk0iGEal6x+bkJGJgUnTIpMYj9oZXLiOJLEy7Ex4rTGTEm0SiScNNW+yd+j+Zl0Htj9HqmKLHVaye2p+kYMIAEqWdQHGku1alMOwopag3VE0vGWSxOTVLOtSUkBzQXnjGGkdLIqPMtV5yUYPXVR/oELW7UvbU5UEFNUNno9SSlhnCOiBApqzal0833aZ64PhPBZmNc0wkNEQdsx8ahw0fR1dWBlStWYKB/EN999FE8/PUvoL29E65tobe3S9s+qv1iioVNPVMsJMa462mLVUJQKtdw6vQ5PPPko9j+zA8wZ+483HPPNtiOgxkzZmDmrFnwPU/y7dHSm9z0X48pGzyhnVC2hSJ5nI4KKBq1PUIQBAFmzpqF6TNm4OVTp3DPPXdjcHAIzzz1fXR19SKTzWL+3JnIZDO6a8MTOpj4HahJLzLF0zym5pn7j3MGSxowXLk6gIMHDuKRb3wJ5VIJDz74ABYsmI+IMSxfsQKu6yKQybLN3XLzuzFAOyGZjjgRE7/UEoU8Y/F+iaJIa8UoERQ1YVUde7gTSmSnMzKyPWLiEhc1BOGch+1tbe5dd961JJvN7qzVauQmxakT9JiJwv01F+10DIFqcxoYdRzHCoIgWrZyZW93d8/d1WoVHISq2bny6o65yrZ2mVGIbBQBYQi49o0h62QcZIEZnEhCko/VYCZQc0vM5JtER2EYYdmSeejuase+F4/h7LkzOHz4MECpsK6kBOMy8cnYllzjTUlchyKfFUNUww/R2dWJ2zZvRrFY1C4pjHG4jo2TJ07gwIEDsvgl8HyOSoNiyaJ5mDp5smhBqvhmEt9UOeOYOmWymCgcPwXKGdIpgogBBw4cgGVbWLBwAQI/ACBQmd6eHmzZsgU7d+7E4OAgHNtGPs1R9Sp48cUDuF6PpCVpbxwmn6JRMc4AxpDP5zB9xlSsXbUEPd2dqNcbyOXz+NpXv44vfvEraGtrA5OIDBL2lEnxG9FlVSyGIE1FPjEI+NqWnRPd3leDu0r5BXgyNVJb1lFDIkjiAlu2WtWLwkYdfj0SSX4cyBZ748AyGfQ1MjKMiEUtRIzK1k9NBllsracHLgbGCQhhOshGqlTjJFge03+49qqBwc1Gwp8GWucxOtMgucygMRjaEI6J7ZnbY2auGOcJG0+T/67qdM5ifjXAEloNzriwMuVUhoYZxRYzJ3sAixhGhkdifq88b3MdvVIjYcGvRYiCINancDn14EYRbQj1iLrWNErOkkISUdqOyrMwJ7XEDFcyrs/rXdO8ycSXEmER+8ILu9Dd3YU77rwdg0ND2PH8c/jGV/4JHAwrlq/A5EndSKfTCKNQFr9ci84JJwlbR0J4fD2T+Hip9Thn2pN9eHgEZ86ex7NPPY7vfPur6O7uxgMPPoCOzg4wzrFx0yZZNBpFtuGio+lPTFBubNtBNp+DY9mglnBwUeRowdWOEIUh6vU6fJn9IKyWYeRYIJGLEYYhNm7ahNOnT6OzswNvfsv9+OIXv4xHvvVlpDJpBMF9mDNnJopteRBCpU1kq/1i2u6Ovf/UFeDYFur1Bq5cHcBLLx3EN77yzzh35iS2brsHm7dsQrVSxdp16zBl6lQEvp8Y8W3LTpqjGxIky4qHlZCZdsHiN4wUpZZI4SmRttRiIhMGUeK6o8QCjyI9KaZaeCzv8Tw2WeAArVSr6Ozqumv+/PnfPnjwYH+Tu4z5sekYpcEEv32icL9pTvt4/u2mBylt8cve8qaHutvai0sbjYb0BxHzYAKaCCsCIaAWkSE9BI5tgVrCW3o8X1pcj9/X1FVtZjzwRIgQ4Ng2fD8YtUFKCOp1Dx3FIh64/w6cO3cO586eQ93zEDR8eL4nkJYbMdTlhgqyxXo8kS0inohYhKlTp2D9+vXIFwrCAUEidY7r4OzZs3hx/35NP/ICoFwHFsyfgxnTp+ougjZyIU0hL4xh5vSpYBHDiVOnAALhWsMZXty/H7btYPac2QiDAOCieC92dOD222/Hnj17MDAwAMey4Dhxa5nckMkwuc5+knc/SpByU3DSLjKpFObMmY0ZM2fC90PUGx5S6TROnDiBT37q03AcW3cuKKFN2BsxmPbJomvs5wz8jidyw+JjRKgeKWKmDGua6zJwFZinBxaibSDBLRBqgUUBGpVB5Np7wDmQLU4SsFAUCUScEpTLJdmajq31GCEirEQeXAoOJlMuxeDC9fUlUHiBchFpsU10qcR0QZToO/DY9ogTHtv9ESKoEZKjT6R9H1EIsUoJJVw/pylDJo8Zxmv+b92eOpZQy0jMUzeWMT0BUKI4I4uUE/0enBFJE1Cm2OJpZig6leMMkX6R5dJwjDBygFiS4y6vw1ppACzyoW/Oul8QM9lNpYrpnqMuaiK7P9Dpviqowgix42Ncg9pxSnHox7luiSmgFLaHbsrF0HAZzzyzHW97+4N40/33wfN87Nu7C5VKCQ+9/cew5Y470dFeQLHYJpM/eUJcrj6f2T2OLT1jAbLwB6do1OsYLlXw8ukzeOw738AT3/8OCvkC3vrWBzFz5gwMDw/jjjvuQFdXlwRYYp140pVKfJlMJoN8Loer165h546dGBoexsjwMAaHhlCr1pDNZQVfvVhEZ2cnli1bikmTJqFaraLRaMQJuIYhinovxhi6urqwes0aPL99O+bMmYW3ve0hfOub38aX//Vz6O/rwwMPvRNz5sxGsb2AdDqFKGKxIxWBsV9MQba6fST3lTKFGBgYwuBIGTueewaPfOtLOHfmJNZv2Ix77tkGr+6ho7MTK1euEmCVjPcQ56QFy7YS34OY/gEyjIkjaQsJAH4o6H8WjZ0FqEU1SKTBEgg7ZkDkpajASMqgbVljS+eEEw1tNBo8nyuseNvb3t1z8ODBviags7mWilpQt1nT6MgnCvqJwv1mgpbGKt5HCS6CIAAA561ve8fGdDpt+b7HiMwNJhIRVr6tJj+NQNA3gpDBdakyWRg3A7j5LDadEyySoBePnQEtL3LbcUBQH4UCc9kei6IItXqIadNnord3MvzARxgECIIwTgh8HQ4BYwxtbQWk0mlEQSg8nTmHYzu4dPEi9u3bhygSrUY/5CjXgLlz5mD2rBnaWSK2XETiscnFnDVrOoIwwJmz50AI4NoUEWPYt28fXNfB1GnTJD1HIDO5fB6bNm9GuVSWFJzXp7tHCIXj2LAdB67jwnFd1OoNEIjOTRQE+Pj//mNcungJ+XxOoECmf6RuefOEZztP+EAbzirGetxID41Dk5rQeIOuQMxuBmAgTjENhcs2dmwCT/VMk4U+/NIQ8h0iqTLXMUkHaqlhZGRkWIq6jIkHF+WcCK0RqC1VlAliuvSY+8Hw3pauNKqTQLjAQeOiUhYrYKCMGAWMLN04ics4Hv/lRiHGNMcfEM5SJFGksf/Lt8eNrgaDjrnVZSnT1opxF0ecAyZCoah7sVMM4RyMkJhOk3gvkrAGHSmV4lJYBqBl23vBmCiWGuUhsDCI0XVu3Hm5KqqZnAAqJFw5y6gJrNKy8kT/gfKmNGoOqKl3Mjk1" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "mdFZG5lZE53an9410ckq2aWaOOdHkmiYe35WXtnuoBM1VYVrI3bDkWqXug70fja3XfJeb38ShALPP38QQjibGrLKiijli2uXs5oS7TBRSlAoFhCGXYca38lRSKkLDDcAvHgZcbxRHFkhr9TzIEAUdVAoKK53weNkrr6EY0jRPrYRxzHOOXARiqUSjh4+aHGjpVI5DRdxjLCUaVl1E4SQWSdC/18qlawoytFDB1EqVbD/wMWIowiddht2h/5SXa+eB7FW6SyUyuh2Ow5EOZm7cmN+fIvmR2yF/RLQioJORGEHgTs/kONVvozrLucxjh8/rmqyCU7bdkiXz71vO0MTSdI2TqbbIdufAwXK9kcySI6++9012vJ0piLtV8A9Zww+Z4uD1wryhHnwPA+e76savjBEqGFswkEsJEEFPX81fMkiGgi0+nPm+53Alj43SRnD97zp+y4B4Ds492ztIs6AM7/huL+MzjkyDy2rVJAtYjAVyX61MnQt5xyQkkopbfSHKmUHEEoVZ7BQ7DJ2dykVBpDHMQSX4LFQkXOePqHABwpFAk+nj3gsIWJppYMTbYTEKScuTZT5JYniWvIenM9klCH60T/JAaJsMj3hbXxAyjTBrvle9J5fDxGvOZZ9z3094HrR53oH9qezHSdOnICQPNlY9Fwr6bknMu+9nnvXp788wTsQiFggKJQAAUTd0GKYTdRFEsUeYsbexs/LCAcQQtELEmI52oWmHgy7ISQIgkIBQmsAvJRjiBAgjiN0ww6Ghkewd/8BHDt6SNGY6vi5EFxv/KUNHCTFXQmMzgLICEk5YvazgIaoqIEb8wjHjx7C3n3nYmhoGN1uB3EYJUVjL9mcUfOjWCyBUoao07Xzw+hFEEIRxxGEpnPd+HkZ54cUmjWG2GXWVA+GkVrLzPxIWdxBz/wlGEPQQlEzJ04ooUIhB9gHMvi9hMJmQLuc/qQr9NCnP/TvT2ZZDMka7PWg9xzoXN45pxTVB56zRh1QT5F1QILHsfrlHIwx+L6v4MKawUMprTJ4zLMZTUIIGKFayMvsPGgS3Xdq+yw0S1MO8SjG6PjE1QCCHAc9D1WRpYvEAKrwDcf9W1ygKrPMMRln3hSmEgC4447XlyrV6nmGS9viwlNJc5UOUr+ebcM8Jf8rhN4bUmK5oM2aQalilOExwAw7GyUgLHGzDWVS36pxkmDfU9A1OPWguZXs69j6DKpWT0ULnO91+FltJIHkXAfJY5Uhg683g4fvud5V+hP6uZ2cndXOMGw1uwUAWXykTFX+J+2k0w6ZdrJPf73HJASkjFEslSGk0BF3kroeQgiE4BB8AwbwssMBhFIXJWkuJxACBbMSAqVyBVwIOPGpl2YMgSCKI8RRiP3nnI+w00F9eQmEKXxpFMeo1evJ90oJCQHOOTpaNKpr/3bRDTvo6NcmsyCFsI5+rV5HzGNIKUApQ622hCgMsXf/AcRxaIWcbMT1JZgzZn6Uy1VIIRBGHWd+JAuNYu7amB/fmvnBrZKpecaEEIRdpR1g5oeUco3r5Jled6UWuRM4efJkSsUaeTZigO3o+15Pu5z+iFPjhTQDXOozMr+/lI6SC3tdi/3OiS/3fC7nnEnOOWd56y1sTXLEIk7x7BsiCCPORSm1SAWjqioJAaUMHmMgWnSQ2Ho96TD4Obz+RM9/9UtiwVEsFa+49NJLgwE+Xh6jIDYEmL7NMnlr2Enl7cbsDuzf/tsfv9xjXtFwk0o9CC0kxrIxcFAiQamiEDXZHsZU4J5CQWVMGktyFZRwBVE8zUJDiYLOqKi+FmHK4tuz2DiSEMP2tOtJKztYuHUKsGXx7cRQP+Z8r8zi4DIYdHt+cjD2Pfd6X3Q79YBnZ2eUM+wlWQnD526K2t1jSQY//xgGtMvrDyaiLqRSboVEHIc62pBapRHHEbjciCi+3BFFriOKvh/0ECnHvAsJiSAoAFLoSPxLN4Z4zBFHMSil2Lx1Bxbm55Qb4wiZ1GsrgJQYHh4GZRRCcIyOjuPKK69RWRspe4TMCKGYm5vFM08/qfGqHItLy6ivrNgxCqi09sL8HLZs24FHH34AMVcRNUoonCXozM4ZnTlgnq+gGWGo1lmZDiPEcaQ2Txvz4+WdHzojlZof+m8cdyFlMj9cGfv1rJNnYt2Fpk89eXIWSgJAWuw0+mG3c2zH6bST6+mvjy1PCzTJ3Pq09YqputAlmz+Xfa6N9J6zzNbPmYg5IdY5Z/ozPE4cekqcYlYosSZuakbd+4F09WgW6mdw7pRSCCVYOPpT/+E/nvvvf+LHH8owy2QhMyJHeImsQdBmw3H/FhSk5lUZ56ZUPM9jURRFU5s338A8Bh4KFQ6XSliAUaZlfRWDDNWFqcTg280N9BQpO6UEppaLUYB4eqNIlcGLORBHCWWhEEoyWGb0D4gT90uoqOAwxvS+h552OQJsa9wF5YrBybV+b287ZF6v7zpOv51ZSE+dmtfcs7CYeburh6PSZ/okOeqYSOoZVmuX4D/TdGISUnPJq42gUpiDoxKojssNqrtvAY5XaHEQpKg5TbE5pATzPOtgqsgQzugYspE6IRB2W5jetAWe76NWX7JpbpNqBgSWl2tot9sYHhoGocDYrjG84U3fi1aziUqlCs/37BwQUomk3P+l+/D4Nx5FNwzRWFlBtxs67A9JCK5WW8KmzVsxNb0FC6dOolAoggVMZyXO/Jwx81XVFsmk3iBTziME35gf3yKce/JMpM38KmYZZbxS84OmnzNejnWXJHP51Px8xo69NDamX7us3VtXf9LQRb5Etnwd59JbLqsJK0kiNigEB2V6baAUHmOK753zVI2A4NwyqCmon6ay1pF6F6OvwqCKm9+ck9Brmc987Nq571oAD2ofjmn6R6whcCtfKSqq3iuIBhKrKGj1RN03b97sjQwPX8w8DzIM7Yqkhw0oSbBXJg3EKNPwGGEjVESq7R2lJA3XBqBqriSkSBYXtePUaW7uFig6FefOawM3S5efypzd9OlP9PR2VGZGdu/3Smf37r6HnPPr3VTkX8eZbvf/Z++/g3RLrvtA8Hcy897PlH3ed/dzbdHdABoEPUGAnhI9JZEUtZREkaIoUhKlmdkZhnZnNmZnIzZifWzEKjY2NnYjNkSNZuRmqNHQiQYEQRIA4dEAGm3QjfbPl/nMvZln/0hzM/Pe76t671XVq9eoQjxU9f3yy+sy85w853d+PwC4detWigMGRUW1Da9tygFPd9wuPeZ8Ie0dExWgBwlUvyUZd/Cz13k7jpRrEUmuM2yqVwoVYCZQYnfGEAGaDaqqwvFTZzEdj1FXlR3Vhlrp88lkijcnb8PUNU6dOgN2G8JPf+qTuHb1inPe7XojC4UvPfsFvP766y5qLRLWCzbuyshGvMeTCU6cPIM3XnslYajZ2TmTzo9CFY7JJp4fB3NiH3juCQ0kxQWQDkojhXIMaQaWUHln1tPbaecjtmtra8E+iJa9SG1Hp729g3bz7F7LZnEjYNjVX7vCjO7IlnPmscZueNe9eWHFxqZzBptvmKks5aZyUBgbsSyKolFK9c66gyBaak4OdTlE8RbHFqgSk6XjpaYWJyLGBjOzlJKWV5bf44SYcnFNgW7u9tt5ZAeO+x7i2reCxCQVyMPhUG5ubtb/xT/9Lx8ZLg4P11GKx/4WrXQhmELaR0mJmq2kb11VkFJBMMG4oL0xDMMEbewMMAaQkqGkcwS0xW5RXL2dO965uEI2+QgxPi0+Rnc0amMiGaLZda2xUEJXu/aWNhJr6kiNbdVfux2n3Liz+iNCpeE401M2BCRc18h4r2lGuzx70N0u30YEHTiGFahwYyhQXVHDd2uMaQQxDn72OOIevysKdIQEWI0GpdCW69y5MUROkdK4tWhxYQlVXUHXTh+CuKnXjpwnIQiVNhiPp47isY9//v/7/+A//sffwcrKqo18uZqPXtnDcLjgqGw5kp5HqMux2icauppicWkZDKDWtcssYsfnTKSTGCJ3+fwwJspIHcyP" +
            "ezQ/DGLqWooMj58fJlpnkcRwd3/djSPwa2trnWo7FLHKELawrZzyos+0SRG7G+aEdUUijjT7vF2ONzqwHtv2RLlxmhNsO2/n3tBZK0BCQBi7RkrHwAdhs5PT6dT9p42mS8csI5hhiEC1zayRL6yvrQy9IEoEvPL7Fi5zaNigPxic+7m//Ytn/r//7//nm8NhoTY3KzPD9/Nl1F1kJfd11F28g6Lt+U5rFkE/DQYDBWDy8OVHniHQcl1Vdo567nZBDQbZ4avKwsEc2LIwSClQlCWIRPhOLJ3ABigkod8j9ErbX10ztHbpJXLqqdzGmuVYtxhzixm87ImiU+s7W4DiYv5Wajfj1lc5Kk5NMXGt+wi6ztk95hhA6jjW2Y5ax7r6E0JgbWOCWhvr+ERRvhSryw1cIePJp0jJLcVSzmqX9oOIY5iZIZRqCrgyCj+OsPAHjsles2YgOIwcYa7JOS02uiTCZ0CO1b37MWQjl2xpEQEURRGKRhEiVZ5WzQQVYPbOLDXjaXF5EUePHsXhw4dx6MgRHD58BEcPH8Xi4mLYpBjDoe+kPza2pkc7zD8bmFq7SBrt+JwJ88NYKJnpmB9208JhfuBgfuyh0Y3nRxRk8u+IOMwPe3x76+ROr7u+nTEGa7duWccmYkRBDIHbwnZ04b27cOtxf+lnHXaMMnvMKZ864l+dZrvDfs4DuIfr4+QcXVzwrWcQORicY96djySFDP+ttYae1qjrKjDJCCEaHRwfbHNrbHPcCzRRAkPs8k3cekx1VUEIWvzOD37gvQCmRTGcFaTN/UYxZ1904Ljvg2JV6ti8Jmqp0m4T60Orh59cXFoSOpTM2+hOQllFZDFbxrIuEImw1CiloKSyDDKmmQ1SAqqw0fdaO4YZg6hq2i+GThyFGqqkmA4rUUALnO151Xt0jD3/afqduQyaMcUWUcoRm69rFO3gOVJJbX23OYaOY7zLx/xCPp1MXBoPnSwFwWxQVslPmPudrT7rZE8AQ0kF1hrdtXUcGcMDh2FvFw0OjokjMEiw7kabBn/dyY5x92PIT0mta6iih6LohWyRMRxS0I1jayJn1iRz1WhGXdeoa0tV60WX6lpHfZiO/oxzog0mkwmKsoRSPbuBiPnUd3jO+Pkhi/b84Ajbz4ZDPcjBz96Fy2Y6VW7dTeeH2cbY2KUx5I5vbGykCtuZbdjtY9iqnd8AJ3Zstr3Nz5EY/1n2PfgQzicIEJQZulaZr8FIqTkpu/ZaV6i1TtYigkBZljY7F9nlEDX3zDEQDaSmoaWBELLxeZA9P9dPrTX3+8PekcPH3wWg7vf7aovA7awHdV+LMb0TilOpY1fVRQNJAERRDOmtt96qv/u7v//MiVOnTutag40FoIfdHziogQkhrFqqh786q2GMQV3V6PVKxxlOQSUVALS2C5pxiRqlLKbUGIYgQEhXlGU44kluqrE45jONK7QoG2EdOb7QXwsp1/EFitJ98TnyxaQrh5ZxzzOl+OCYD5YjSeOZ90vd95v0l323u79GuKnNJ4nt5St38hhn1Foxy060uTpw2u/ddp/iTWaUdg9DONS7AC3c106NF4NGvyBEmU1Y1ozhhC4tidazxbePRiP87N/4W/jRH/sJi8t3G8Je2ce/+3f/Pf7oD38/pLe9ZkDTX+NUsdEdkcJdmkdxtlC050dTo3IwP+51kapfpxJtAD8/4oDtbsyPbWBMmBmj0SgaUpntQIft6LCzHBjb2mKHW/aX2cW8XW57KcfExnCWFnZ2llgTxZrPiCrOo+uLTp/ASjvO4aidW8/Ac81HDr2UKlBpG20wrSZJETPFdJcOEmqc4BqBgrAlkgwkt2y/g1gZKUgePXbs4tmzZxffeOMNFEUhq6rSGVxGRDAZut8x7e+UiPt2SfRbVEHDYaEAVB/6nu95RAg6O5lMLOYqVzVz9GsBE+eqnwWsMy+kQFVVqKYVpKSAZWfHIEMAej2BohQO22yPax1VaZvImeZ0tgZ6R6JESCF1AgFkO+NZiDVqoeip87xRyLo7pRYtAonYk59WgaKrY8HiBqHYul/ONwQUUWZR+tlW/QEgbmoItgQPbgn2m6EWgNswKDZaAJKiUY5NoDLsKPfooER1r1N0RAESkECYXNWmIAHj+cyxBWLyDscQO+ebiFC7daUsem4NMi5C5Rz5KMrVFA4isOCcPXcOjz/+JB559DE8+ujjeOTRx/DYE0/g8JEjTWR9Rn923WMUZQ9VNQ3pbzYMxi7NGT8/qtptkObND3EwP+7V/DBd84PT+dFVyLRX666zQlrXGE05XPdc2xFHpuLPcluUQOS6+0vA4/PaZSxtOXVrm865iaJxuHbufDA5ep9a99vhLWXpe+9EE7ruzdpqJSWkkqG+wLCB0SaQLwgpQcKhFXwxKjdQXhLCBUcbCBIDDe1sKEFONytgpvFkin6vf/pnf+5vP1LX9bQohnKGWuqsqPudlAEeRNx3WUFVdEThRQaTWT956vTlxaXllfX1W8bVNDucelP8aI0ZBWUwISWYbMpHqMIqgjnsunSCSo4FCUT2b0QiS1aG2eEEDTsxkXgiIotA57hsijjbI3xfKyqW0lCltelxtXZUshJ205Egahe9VLTrDjR10fU1YhpRu6hv71SH60syDNvoL2vX2Z8xMMLi3OEjQYyEYmymoaCOdl3sr7TN/vwTZ4B1HZiKEh78aKWmWRHOg59dY8xoZ6iQlHkLYbnSg2M/qxL7DsZQNIgdBtQ2rKopirLnsnJ+BnNj9Nm6sOyLNh2+t9fv4d/8q3+JL3/xi+gPBw76x5BK4rnnvuSccCt6FNaU0J+VK2cAUkhMpuNmQ8Am8DXv+JwBgzy1nBDBceIOYG6C2T342aP54S1q+ty9hkiYHxGULNmU7tG66zOWxhiMR9OGElXEti2zHYFSMreBmS3K4HNbtSPaoj909UddCVowU+REd5XrprY8tvPI9UJy3yESNidwcp/ArGfgfZ06uNdW4wIgKVDKwkH2LL0xsa3RgQBEFCtmbkQv4e16Ag9CK7tIRKKaTrjs94+dPffAJQCf6Pf7i5ubN6cz1FNpRqjlvo68v1OgMrP+TrDtRVGIW7du4ejRo4sXL164UBQFBAnNgDDGQLL0LrwVGZACRVFYyIs2kErBaFuMIZWlhSSRbrSltKOgqjhwm0pBENJemgaBRBzl4yD/y+yomKhZJzkqoGszyHhHj1LISicHfJvXtsGucWtBTZSTY75xplYCIMcE+/5yysOudjGdZN4fdfWH+eel6KSFUrZa3eEu4+fNcXouZiaI30V0DOjiDt66v5A9IYY2tlDWm7c4VdsshwdYgHuSegxjKcJUOxVIIQRqXUfqu0g3lHcxhhJj6wa3IIGN9TUcO7HoOIydDoFpNv5EbLlYvOPtsOpFWeJjH/sz/P7v/TaWV1dhtHE0bEC/30ehCjCZQAGZ9+dttipLXLv6thOh4+CkpeIodz9nYq5nXdcQsmN+MB/Mj3tsZkW01jLHwa1ofkSOZzyut7NO7sS62/TbiCfmdqplO7jDFnW0I+6ybXP6A7fs96yNQm4rY7QqOHIEOC2oZ0rtfJdeCqc7gFaALqGvZgp7s9Y5Itsa6k5AAUIohHJ1QnYeW5Vjx9BHDNa142c3Ydz4gnjypJpkg3AxdDGGMjaEAayHw6F66MELDwGg0egWFUVBjh5SzGAZZLQ5l+9buIx4B4guYbtsMkVRyLquqw99x4fOLS+vPjwajWCYJSLpXS/tzVHksyiKsBAISQHfPplOUFW1G4DN8DAaUAVBFbayGmSpjOpah4UuTnFTzpMcym24xTzRylZzRyU50iK6Vn9oKs45ryTnGdlL5oRHmhLmDU4KLBFzvHPXfXTc7w6288ZFFQWE29h4sp3YeUe0ADWqqnxX7dJjPnJIThWztkVcnONG7bgLbEYHP3vOLBMcyGSc2VcjpbTRo1Z67+7HUDC4jJCNUUrhrTdfw2C4YIW6Iin5AHFxhZrg5m9LT1tjMBhg" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "RUU4YRPc9QCydFsy+WbAZXIoSV4U7utS8nZtaE4U/Y8c8zxVaGacd1ZK8V60IyJorXH+/AW875n34cMf/iOUbnNGjSh1xGMbQ4As5rdRj5vRLisGvp3vGmYopcC6wLSuIKXCxuYaPvvJP8O73/dtePD8I3jxK8+GPJl32OPIe6/XhxAC4/FmVID7ThWPUej3PaUdJ5GnkC526sUXLj+OhcVlfPLjH8F4cwNKFdBsUBQ9KCnd7rR5nrf1zu+qXVPQNZmMoHVtsboAjhw9gRMnT2O4sARttBWNImp+B1aY9jEfmTJRIdpW37WqhwLr6+t4641XcfPGNRDZtWw8GWM4XHAqifl4343nQmjk7igI2QilIE2BuraO5cZoA5//9Mfw9Pu+FQ9deBgvPPdsClWkdJ58vc4PH+lsnqa3iQxtDC5cfgyLi8v45Mf/GKPRBgo3P8qyB6Fk2Ojs2Dp5N+0EoZpU+K7v+h4cOXLU3RvtCxszrx07GFzeLgR8qMP2NlQWHdHudr1v7je0fIOZ8FrKqKmjtTD5KPEQOm1/KEYMauvkgqPNNz1cJjaXJARIW0FClhIkXDsSjVAmuTWLKNBtJ8/brU9SSqyuHnocgCmKoqjrWnSQmOg7wLLvC0de7POI+jwO99Z9FEUhRqMRf/d3f/+RxYWlk8ZSM7KPuHuaRu3FO6JjCd86CVuAqnUomtZaQzuqRx2qsRm1rlHVlfu86d+YmHsbrYILf/4AreHuaLanVULcNnYNI+y+78ffL+c7+fi8HElKR5/56/bHw7m5fe2+CKb9GVqsNPF5gRn9YXf78++biPDXfuqnMR6NQqTVpxQpcnQoqvxpiC62aHcX3/W8tarsQQkBw4xClVi/dROf+/Sf4+jxEzj30MUwZj2m0c6UZuyoosDCwhJ6vd47siiPmdEre1hYWLJOCZsoVuKei0uxa6Nx7vxlHD56HJ/91J9hY+1mwO0q6XDtfhrd6Tu/i3Z+81xNJ5iM7Xis6xpLS6s4feYBqKLEeLSBejLBtJqink4wndrfVfT3tJqimk5QTyfYnExxdW2Cq2tTbI4myXd8H1VHf/V0gtHmCGVR4vTZB7G8vIq6riGEwGQ8QjWZZqxUu/dckFTSN88KLgIs3fwoVYG1WzfxuU/9OY4cO4lzD12ybGDcPR5sxK/8upgfQzc/goNEEfMOsZsfBg+cv4yjR0+G+VFE80PJIlKX5z155/PaWWMvMK0q/OhP/LiFqmoTbFW69ptt2A7chi3awf54Rn9RX/4zY9p9UCCF4TTjndv5iPGm01+I3y1n2i0c+SIzsuocqczmfoUVpBTBKRdCQgqJuq5R1XXkU9kAqjHaMYGl/khzHsoi7G32OxtAZRZEGAyGjwCgqqrIwWW6gsDzeN737Y/cp3h2zHi45K45RNdd1kACUIuLi+VkMtG//Cv/8L0XLl3+QQClNhrkwirCDx7pZc2ljba5z6SLqhNZDLuUnoZIhqItG5WyhavW6UvRmAJN8YhAhsUOGDZKMe0Z5izBtkfYuJxtPWddbzD1FBW8pOw04VhUlR0wcz6ikuDcI3q6qHp8Js69hffL+6PQH+X90e725/8uigLD4QJ+57d/C+tra43znlOcBU72hg2okwotaXc3341whVJabCAbG1ncWMP6rZs4f+lxlL0+bl2/mlT/p5y2DBKW2lAIl/15h/wQCcdBPQjZsXRmuOyVY8146OKjOH7yDD7/yT/HtWtXrKCPy7QVZemisxk/8V28t9tu50RKNjbXQiFqr9fDidNnLAxP1y5y7o25cVkEz+1hwt+CDNbGjA+dJ/zXH5T4iScI1zcNvnDFoCcZ2rWDMXP7M9pS2xaFwubGOrSjJNXGWDgW8e4/F87XxegdEYOEnx82ura5sY71tRthftxM5gd7kszomRMKVbj5od8xfO/N/BiG9TI3r7bWxzp/D4b58WdufpTN/OiVDVRhL+bCNtoJITAdT/HU00/j7/zCL2FhYWgVXUVWmxXKv7aufdqO7dip/hDVjiUigNFY93+KiHc9xsZz1q55RwjYdEr6o9RHQFu5pYnQZ9fifQdfvErBTWlh+ON6PN+/9pzsjoabjQ2mWPIP5eaiyzgbjmjgOWjlMNvvISnGjSHA6TsCAUJKAgEDVf7Rn/75R2/0+31UVaWdKFP+LyHV7FgM+IAOcmed/YTGRykliqKoTp469agUYujSg5TuVk1rR+qrnQURSo+/Mjo5kU81SrfQN6IBDOkcex+Fp1ChnaW/IlhMShLTGCfK6JjAGd1ix+iKJ2Fewe4VxijaiTdQmazqPRSnpotPwohDbSoszKmwb2BAs9hebq9ifyf6m06nOHnyOH7gB34Qa7duWYGtBLZESeSngUgh/SzhG0YnL3zXd7dzDi8A5q9dqQJX334Tn/3kR3Hs2Emcf/hxlxnSyeYlodxnqw66uLiCwqkd3o8RRn/NRVlicXEZZdmLOJDjSKAd9zarInDh4Sdw7PhJfPYvPoorV99CURTBcBZFCSnkDr3z23+/iDe+WgfmBGMMBsNFlEVpuY+NRu2Ku4xjXDBaw7DNCPq/jalR1wY9qfE3nxb4xosC33hB4G++h9CXGrWlxbWcytvoT9dTqKKHwWAYrZnGCtjdxf3e9vObcQ47P3ph7VFFgatvv4XPfvJPcfTYSZy//JgthmMTNnicaEPY4WLnx7JVKr7f50cRzY8QhYxhG3adsBsxgYsPP4Gjx07iM5/4U1ztmB+C5I6M8Z2cM1JIrG+s4S/95R/CsWNHMJlUnWt9EnDaJivMPNuxU/0hYnvhLjaaOaxuud1rkC/sNSTTurj4+mZILLZ0U6mbZcZvpiirw4vhwzGIhqOi14ZG0qnSS4lCFcn7NYg3GewY/KTbtzUU28jqFbueN9gyJAkSC08988zjAGql1HbUU7sQHbwfo+9in/O3z4LPiC5uTmYWVVXpQ4ePXOz1+2SM0cmkiX7LoLDWOPHapXCklMEBCIPX/XdVVajryqaZXRoZhOBACSmT4o+82CNN68QiCnlRyAzVzI7fLZ7zHCbj06MRXVO3U4ykkHduUU3XOe6DYx5ft7jYx3d+8EMYLljOb6ZYmS+iS+tSqcyOYZvHUvW/+efwqpFlrxcMnyoKXL92BZ/6xEewvHwIDz/2NFRROiXYlMO+GUcGJAjD4SKGw0WoorhvHJTGISnC9ZOIac6y+yVA1xWkKvDIE09jaXkFf/GxP8b1KNIOIovb9dRxO/jO76Q/D+eJZ7gtCrTGx1Ig1tC1TStrn2Ku3XH3N2uN6bTGkb7BqSUCtP13ckHgcMmYTmuwd8y30Z/WdSi+j6NcWtcpp/QePb/8mJ0fAr1e6rxfv/Y2Pvnxj2B5xc6PQlk8vF3v0j58kEQIwmC4gOHC/Tk/VDQ/hMiwyfH9ElDrCoUq8cgTT2NxaQWf/Pgf48a1t6E65sdOjfGdmjNEhKqucOr0aXzTN38rej0ZAmz3pS2aYZ9a3wV3Uh6nhaMc6TDOOccMH6K7EjXzSWLILdAJU8l9BCElhEMyKCkhCkvuoY3GdFoF6GoOIfAMNGxTD41T3jEHOnwYquuay7LsLa8sPwag6vf7cgtWmftCMfV+oYOcVQWcK6bScDiU16+vmScfe/LI4UNHTyeYN+ekempH5nR3F9LtrnjRFy0pKUFuAfPf94ZVRFGcGNNuHLxhHot/Z0EU7VxuhrfdjrfVB2+zT97x69uddkIIbG7UeOrp9+ADH/hO3Lx5w0VfI4UJztUmKF3pZra7m++2+xFCJtFApQrcvHkdn/r4R1CWPTz+5DMYLixiWk0jpV52Y9bhAN08KIoSC8NFDAaWoSRmCdhv6o7MNoI4GAwxHC6iUIWNSnMavYnTxXVdYbiwhCee+gYoVeBTH/8I1m7egFJFcNTKsoSQ6s7ex063c/CN2MASbBbFKjf7KLgJTnVzrIbRzd+V1pBk8JUrFf7FZ8YYTRijCeM3Pj3Bc1cqSDIBV7plf6aGdowPxuiE" +
            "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" +
            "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" +
            "BWEr6wMXO0CGoZQI4ktMBEnCSvRyFRg9fBS+dgImQgrUTijAO+3NWkXRQh1XYjuYRl6F7o9xIwYVfYSooDv5ji+g4lzq3u+eOWY8iZRWubk+BruhS5GT1ERcfQGsZemhoGqYFqfk/VHUX/wstm63l/0RETY3xviWb/k2fM/3fj/+7b/9Vzhy5Ciqqmo2WuAoTd6od1Iagmgd41zRjinpJx4D2znHdvpTqrBMElqi1rWN2LpnUJYD6KrC61/7Kl5/9WUsLC5jefkQlg8dxuqRozh5+hyIBNbXb2C0uYnJeOwgNWNMJmNU00mEW+yQlcsyUUXRQ9kfoFcOUPb66PX6GCwsYLiwDBiDyWSMzc11fOWNV7F28zo21m/ZLFdRoNcfWGc/sBUIFEolLCtJIewOPb97319UvBioHU2S3k4jZTGtnkl4LhDlTbratfuLBVbu7fPb8WfqnoFyyqh1LZ0mQDM/er0BdF3hta75cfgYTp55wM6PtZsYba5jMp7Y+VGNMRmPUU+nTU6TWhTWEdsMuflRhnlR9Proh/mxBBjunh9O4bXXH4AjBW8Stl6rNT+wH8f4jP7YMrxdu3YNP/MzfwPv+4Z3Y+3Whst4R7YIzfoesqmJTdjf7dg5oTAUfdY4yklhqHOYfTtkaqqt9AcQFaTGDoMvhKZOGZmWzxG9t/jZx9Dbtv/hz9HAiYJWhSNH8M46GJhOK8vLLgBdI5B9sNGhn4BpN2z3oI4Z0K9RcY4gLvgGQFVVoSjLi2cfPLnwwgvP3nA+YxwI1jPg2NhvDvt+p4OkjpRF/KBD4JvtaKLv+4G/dGIwHJS3bt20YyNOUxoDUiJQX4mIqi6czBUpMlPgfQazLX4gu1uUUtrUpbZY9gBP8bu/2PRRTLUUaZFSfHPc3h2D2xpNHU/BL5CchRvjCDsoNVZxSi5mTaCYVcR/HsFtyGPiCBFNZdZf1G/CgkBpYi+wJVB2Lfe6PyJUVYVDh5fxYz/+k/jwh//QcqA7TmgKtHBNjUCjwRnnN3n2sWjBs1Re0bHw2W2cY05/VlzF0b5JBaNrKx7mxrSVOO8BAEabG1hfu4U333gFRdFDUZYYDhexvHoY/cECVlePoNcfOCNrmhQ+O0YL1lbW2injeTVhzwMfF/dNxiOMx5vYXF/HG1/7KjY2NlBVE1RTK2ojpbQ0jr6+wkFEBDmFY6lS1hHszvPbd/1F7dLf1FJCpI6qv/y7c/vbj89vh8/h53ShCigpYbQO88NTlJZbzo9D6A8Xsbp6dM780IFms5kfEkLQNubHy9jYWG/Nj6IoAxxg9vzg9nq038c4e1pMwmhzhEsXL+JHf/zHIWQBxhSCZGMrEzuWwj9mrfX+s07bey/7izfVlIV68/4i4bTkvMn1oQWLafwBDlspcEfBeZyTC+VznMBnEnX4vB0hYgRKdZhqo2FqW3xq6bgt7AXkCk61p2kmG2xiE/VHYVxTqI2K0AROXLP1joiorivTHw7OHFo+uhjdregICMvbYM+9p8682sf4dnRg2nMKH9R1TQDkhcuXH6vrCgKUOKlh92sYpGSTkQuRV6syByJIorCrE2Rlln3xkFLKFgnBsssk4qtZsTXNwHm1ktPdNayxqGEnVoa54yNufxZj1RPcOmbg4Di/Ls5Szc3vHLvfLjpqftN2j93j/qQUuHlzDX/ph34I/+bf/Gv85v/wb7C0vAzWWWS3SygmoqyaeywYLAQ6raS/2z3HNvuTSkEoFeAzMByidB7TDmZUdYXpdIKN9Vu48vYbgT2JhES/P8DC4hLK3tA5Cc75IPs3w0KODNcwWsNohtE1xuNNrK+vYzLeBBsN4xxyz7nunXylVNAXCPUfJKBk4eAilKrB7+HzO+hvH/S3W+cgAakIQimYunYZKraFgoCjCd7+/Oj1h5By6/nB2hbsjZyjPt7G/IAr6vN2iVzhqVSqXbB3H75zb8O0qfFDP/Jj+PZv/0a8+eZNlGUxfw3f5lq/3WN70V8uGUCJnXcQE5HV0SHzKzL7nRfnJ0Xlac1q+7Nc7JXb7kd+by3uxFk+R+bRMdjaCGNpIcuehK5tnWFda8AFULU2EELDMEURfF+cGuniRBwwuW/FzFBCih/8wR958N/9u//uy5bSuzPCzh1+Jx3wuN/9T1eBKimlioXh0iNGG9TGkIjlAd27Ncx2O8WweHSwY5oREA5W4AgcYFjDMCDZph4FgKqqrLPquHuFFNCGAZLWoY9oqmLsXk7LmE/uvPyBU0KYtrgpt4tUo+AKIsX4jgKpDA7sC6W4PTFb7bl9zTyj/f16zGdLdFXj137tH+MvPvHnuPL2lYZZg1Lp+JhZIIl6tI5RBlNoqvqRQRi2d447648AG4FXBdjoUPjmsbXwdKhSJZkcYwxgDDbWp1hfu5E+xyR7E9sGStWDKdKUdXh5EdhoHaTLicNY0TMZMd1EtHn38Pkd9Lf3/e3VNfsfqUpIpQKDi6eg80xIggjwuPF43BqDdTc/0vWUZ1QUpPh9EdGhIlDgtecHJfNDQimZCenc5++cBKbTKS5cuIRf+MW/hxs3xsk93u82ZqZtpdv4blZSSq123DCtZL4GJXCYph3ldI/cUTbU5ddwl5Bb9314Ub9GgMop1wvR6MgENkCC1o1jJEjAQLtsLlC7TBNn/vQsn0RrjZOnjj8K4A8sUbyNWUUwGZoTNN53OHe1T/Ht3MHlPgvfjppZKlVcstX37Jxzke2V2P3zhXoq8LMTx1XbLrruBgvDQgt0rS3LjHCYeIdvJxI2AhLnmyhWM40KSVwRSUwLmeiPZ+Mib8fJ3x3FJf4zbrdDXFiSK6DFE6BVdIKk+MW3C+wu2fVRct77r50UAqPxGO9931P48R//K/hn/4//e6B+y3Twtq2c2tWestr9LiM3+xy331/cjphBwhp+G93T0MZWBGk2DkYQgSdi9gxCS5J7Lk9WF6dvsyWAJQegIBsvhLROvaNyjdV9cQ+f30F/96a/vbxmx3PgaDlnzw9k8wMUwZV2YH40btnW88Mwv0PeuSd1sBumX/zFX8bp06dwa20NUsjUnlFTv5XQK+f28T5oFwvExe2sSrpzeEXWLs5lOJhoMwypZfMtmUBMGZ1CeS3cpVElb/kmoQ3CORP/hputGxFbHbyYGtS/ZSLL1c7s1OgJ5LRHplXlmGAQfC4SZEX1AnuO08vRpgkGhfofjqjxkEKEANJaY7iwcFEpVdRWglt0MBjGQkyB+GS/RrDv9Q/PYY6Zd1ygKAgAfehDHxr0++WJujYgEhSKPdnBAIRwTJzNPl+SCBLTgixzhsW2k02TGnbcoRwo8oiE/Ux7aWvnSujIweCmeCQUoHKk4hmrqDJ1Rq7BmdojR0U/TM345Gh+dbRLuNgNJZjDdruIj9UXyfhzub8t3L8pJmpfH5L+7td2QgjcuL6JX/jFX8KDD553UuJNbjMuummwnEhydekxSlIjCf/vjHbzz3H7/YHbhpbZQsKUUg6720NZ9lGUfUhZOOqthj60uUOORGVcJX/2O/zLv+vS/Db9X6Is+/Zf0UNR9CwExysJchS9D+P13jy/g/7uTX97ec05c4+dHxTNj76bHz0IWe7O/EA8PwqUbk6Wbn6258c75Z3bjMZkMsG3fOu34id+8q9gY33DBs84t1No2dH2Wn9/tAsqpMazu7XbMXOqvh4Y3zipJ2BDLT8k90liuGvk11qnPfdNEsrS6HsJ1JgSeCOHugdkivG2Vs6YZuwb7dROTeR6a69ILGC0pWqO2XEC1IrIKehSEHViJsB0XitpY1CU5XkppZhBB5kHhjEj8r6jela4z5RTuwpRu/6JGWqpEoBUQhTGGPz9X/m1dz340MW/zGzIFjSIhI9KCgESjQKXL40JRRTC8xbbAlabupRBUKlQlnqO/I4xqgKJsXmJmllENBKD0+YqnWXBeszAuXOr9ozjOZgWl3POZpDyPaUc5ykNHM8oit3q+jqPbZdnej/05+5+ZXUVR44cwb/9N/8avX4/" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "c4sqYFsA9EVWkLxF5U5uAUgf20dvsTG2D/d72g6Y32768NAYMATob+SPY+bOGDO7cuXi+lNP/uA7999/33f33Xtf47zn4rC2fJxcZTxl77GxsYGfPf0znD97FsbYAL457K569hm8sZpvhVIqOrIRgTXRJjLu1Ke5N4UuitS0VSycK6Wal/tzG4bmSlp2vOVz5arHm5sr1WdRHpO5z3seS0jpnzAV9axTpO4H7cOubfs1RUUqyFwHNPUvhJiiCgn0V58WL1Q+OGupuPlRpF1RpNL2vqO+7UvtBULw7GEM7XjgoUd297IUVg1a+9Cr781dYJcmAx9AJnZNJhMCwM10Y7exdtp1XSyAchS5KJEkB+EijBZjBgqfoQLAUyXWG8bENAHYsajAhSKgyTSOVDknqirsEF33T+dCtWp6cITinPDF8wg1bisWmyeJiJyVaFXzA0VzBZWNU1bFi3apUYKgXiiBKLqLKO6hrNBv5eMlbr6mz9DA8dSVzHkVXtTAwoB3Lq7Mm+DU4gM9xpApVJdYieG47eY58tu7Dp4DsOfO46UDB3Ht2lVsrG9kX1hRFljSE5jm6ovqh4H72Hu5557dZmPXzm8/9eSPvjubdRsANnse7W5B5bxbwGd3SzjtsoQCsygBdRUB6shx/mTbPo7f/62f95Y9dyilkVfwgaeBHbM+j90soew02CIhOXi9G5w/f379qZ/+4Nu/9g/+CTHzf3vx4gfSKMHqonFy1fHUGoML58/j1Vdfxb333R/eqGeIBOBuvUVjG9hJE47ZMdgwmqbQWyaTBgaUM1rYczak0DRTVokoxVBiYG5T/ebn29XmwNvRjziCYtWP+raOasWQ3iETYsJqFHmyKmKylAR4Cp8VEbTEdB4ZK6wj2nKz4g8XnKSDE01Mrfc5BVeZcQjBC0dKvYGID31FIN4HrMccMwEIagOhphkLleKqCDnvAEvr99yza3fIL2jsApfDfoLqHUtPNbh7ApjQs7xKXxoB4I21tXvW19dDeoAIVUlYlbhFr0wpWEOZkJCVKBDWGkymUzTGBEpFvJAT/70qDSveXT3EaV8kqu+rIlGHDMD6ItIeFYTUk6nur18/Wy31RT9zUay9kr3+rO7kffqxXj8N2mVIT5AoMCKwTQNrAmjv2hCkxN6j69rg+RqDHHznsiiVmYOHvw9bb207w1M/exLTyTRsvRLV25V9X9p0Hr1+/fvYe79z1z20b+++77383NPfnV27Nl3AV19Ej3Fb0GK0gHWrPzwQvIQl1cDtVGPHSu7IdR+//1tzPSy6Dvsgm3uuMH5BEJtfooNZhT6z4HaovF+8eLF54bknvvXoow9/f8/u3eS88xTnxUXj5KrjKYtgMpngJz/5CTY3r5fYe+8hnPjuLhZhfBYtpkA9kZCQzYpa0kXKTPIsrPVX87SY+fJ33a+a2+7kfTIXC9u7jxSg7pfne9gFve+j+lyo7r8AtNf4Q2qsNCdIDo8ZQ/2afFWpNzCg6NsfqK9xIZUMSkjBJ5ov5VdW3HGbX1hgQBs7dm3sDgZ+ssqim+5kgcLg7qtQ9GywGgIg0x0buybTKSSYeKrQorJNkgSZHC9o7+OWmucQjWtDOgMZk7dXBCFCt5k0aCYNrFGJatTjbVX4vAg8RO3LSF90UQnn1eo1mTTKfFiTiIBFVfz1YKbT1lIlner7krWWZP9xmRMHzQ+U6gLtHa8/oC5+7orHI6o+0ywOIrXNJcVnJj2WKDJCgq5z6GK1nQA49uhcl39Mne+iYIVDVd05OO/iZ5vEyzGVzRD2738RFy9ejLZS6nvJ4VG973hBP30fe/brGxv2oQcf/NHrR1769sUrFxtjzBBgH6LFuC2EqMsClvwCCsxQoBIvAQnbASZjG9vYtg/oV+2LBdesDNi5Sk+wuowXv4wPv0gsn8clZm6NMd3Zs2ftK6/s/9ZnPvuZv9u5c5d13rsC1G58PE2g7L13z+DIkSPRPczHsTvQXqy1IGOCoUQM5mFhJAc6IIT6pLGeYp4HR/2UoMwtGVNAenPW/NwrC+a28lwM3LdkLh/st/rxCmVW3TeHDbQWTc/R5fF0HwvVQmPdT7vckD4/1O+tSmRFPb/37ObT3Nx5F3UGfYc+yYJVnQqfqTLKbS5RcLMIt1qEkPYCCVQZ0PqO6c5dABiB5UELeO74JLrKYIXEOLUkaujKlQ+4aZqNhx96ZJfrHIJdOVfKasnq5+hZaoJA1TQ2gnTFsRLAdR3atgUEaGKVvWsd2llYtVNyn+kNm1mpDKkFphpgoubL6f6k6B7SE6SmBYBU7jW944m+qPJGV8UBhxaJqiKw9n8fOp5+bP54PUGteu6NHE+yWwsqxbdo0Wn//UZ6E4AYquQAIjQ2bJGy93HqouwFG2ykoiKdgm2oJAGyc9EG0sE5xnPPPBN3ZJSwRYuW+uJhJSTqfSjhPmY/aRr76U996pmTbx/5s1MnTogxpouc9m5JpWur6vpWIUx+C8EbbwHYt1sNHNvYxnbzQP5GqvC8hXh8FbC+qAK/FQ++rTjvk4l/6+hRPnb08J997vOfe346mTQSBvqbGk8pFWacw5NPPAFIqaZ7z5A4F3AcuyMLFRR1TJQ40BI9wmO2CgB4H7ADwdf8auZceE5OMivPbZWDCiqHtBuaK7dxvJz9ssXxEghn6bns9F5DC2Azr713XvOOMTLnFCN9EWsfO/XPU+Gj1DfksphYdPNFZJuoPdF1RqKLEGnzkh7eKm46kdEh4qcba2jW7D0AuBGhJQFoN+qO+JEF7ove9EKeXtOAnHPy4IOP7pw0zZ4gIqQa8InAWOUZGvnYFLjF+bDee3jnq22gRIkwxpQKbLIVYikRuXMRpzKvpuiPrlIZr8fdgD7Na976sB82L9ITdsxZMKkHWeYAN/rWlcDScx96TGRgXrnVx+stOObenxpg2DMMEZooOm6dQ+tc5EZytIiKNJhYufHOo3MOrnNR4MTBu90Qjhx5A6fPnI4esMVzVguE5zglejdmvowtXsR+9rOff/X0O8f/6LXXDrUxEbVdVQC2wLd9mTPMIsu4RW9hO9t8Y2V9bGP78Crx2+HGL7NoHbKKHNqZcwNamlUBfAeg466bGWP8wf37ZyePH/2jL33pS296z0YIMjhO0hJ+VX/cjXP+W8eP4Z2TJyFEaLsuWPtyGM/brkPbdqGSHqPsvQtp2AnopUp9NsRnHyv0SiemwJ0MOJnNfQl9q8Vl894NzJXbOV5daOs9m6V+/sL3UyjI9XHU/TeBdVhWye+T7BJjiNBYW8I1I7ZrrIGNDApJSexKl5gXX4o+jd57obJQk2kzxc4du3cuCD7DCmmqH+uKu1kQ/7wMwMsjjzy2TrbZGbzbmSqedxQmFJEwVR6nwTmEy/ZS/EKZY2JmVKinwYRiBd7HsJ78GtX2Fi2orNcV8bRmFVb+8hjYcusBeM7pr/2VdxDksl61a+pNekzdly8WovmVfMVDHPBlHfTdxeL7buZ4c+uMch9zsQl2LlBk0njuXAvnHAgGPtJlXKTFJBvQrmvh4gDfuQ7sHbyESk3TTPHcs8/g8uXLaJqmqvqQspXqW3lRCvLq258Bws7R577w+RMnTxz9dwcO7L9sjJFtgPahytYy55hlnuxD1Tds0+FiBOtjG9vdRacZepyXXPdDgH5I+3JTjjORNsMvvPDMBydOHvu9n/+FX3jfd44IJDRnE1lX20nZAM6Nu8xomgaXL1/GM888g/W1tTC+Z4tHn3NbnHPoZjO4to2OYaFg4+O873xxo0Gs5Dvnq7kyV337AHVgbpP+3Abc2rlym8djmfNtCe9JvxYVum+mCFW74EU/xwO7DXNYR+XHZKzTq+gvfj/UWxgklpQJtGUAXgRtFxZlgS5jA73Jc86qMZH+nFPiiYLD4Bza7CeqSsR7jN17d+8CsLa5uSnRhnxRaqq50+D9TtlBLot7VjGoEwNAdu7eudYY2mDvKy90ycFLZduF1ZdBFFJQDRGaxuYVWrg/UCyM" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "uXDU2KXCqs+fU0pY71wX/T8outvZ7OrD7OG4gPiwKCoYiYWVc53PibTQuEwSayDQgzc3Ny/87Ikfvm+tNbPZTJYUl2WBhfmyirt81Cvui5w6+h/QIG3BWivwoM3N6yeZOeoyIxUkfY6UFNpStlBy9beE//hYIeaoPvYiQKTQOHYxJbQN4QhkItUjKJ4FVMC+qCo3kDXX5T7J7jI6dkAHOqSwBX07g+3qWVTdLqFTOsCg0HNYBJy5ZomeEsB458PFQSZ42UMIruvQdW1QcnuPtpvlSGcRCYuduO1XPkvOfvfeM1giVSZvHbqa65d58Fy9p3QtEAUxsDEWRw6/xidOvE1f+NKXjr935p3/uLm5aSJo7wboMH6JMNUt8G2XFVbTYxvb2MY2tjsL5pfxjRdV3RfRZLphOqXp3j75dnfm1Mk//OrXfuXC66+9SkeOvCGTyQSGKFM4iUi5mxRgrJ3SvKKLsvhYIXcxpLALwDPOyz47rjnMuhbed+D4/M53cc7mYBbBPu6oE8ikIEQGx8Ida2tElHTQChvkoEMpzi698KMSVrQ1Tuk/Lx0v4I2eU03WqKY02kAdQgTowRXGBxtq5SbD4hA5BgWYx6KiZEwX7alTFV58Pn99lhWOIhCzR9tuvg2ArLWygrvckKEKPmmuMlig3J370Lz3DICuXbtyrPh/Jp8iLpG2moYRZddZGOk5+qOGRNDkz+6cg2sjf5sDSE0qbHY+iRji8ZTNU7Yc0tlMRWFd3Ii4uKVU7zqTu4uSe6C+ULnWVMdLXjNSKbbzKjruDqQVM0fBi+9cUKsbG0B7FO6mwIm0iq0ClqLHatgSLANVWiWzd5EOo/1mFWDPtJ3iLw+RypqJCJhO1nD50kX+2c+eMo899qnZubPv/cGRI4fPGmNkgQh1iMe+qPIiA3+P1o9jG9vYxvbRAfOLnMBkC/77Ek0UO2OMOXjwhbc+uMC/87nPf6F9+skncOXKVWmaJrJPTaFySKLNcM50ybRQVXlP3uPiuXjAc6KX+uj/LrBk0VgbBKxc+rrO5d3yRLmBlHMIok5f4Q8ol7rgglOwBqXN5YwXCoaZwyaK3lteoMYplQONOl55TuHWiMZtEZN5lS+TmAbJjS5ThaJ3fXLaYVaWmqk4qRgXiYUA7gVnRTyoz11YcOXy5eMAKGLMod8Z3W3OcuYuughlhahjnDt77vVU/e6vcyReSCngh5T5fg5NiPaEiZ9GRCHoAIF75mOQApGJlKvwY2vbDsJe2RKpUIZEtdGBRuBi+Ri5XzmeWAq/vqLRVNSadFsB33y8eAGQr4IEMgeeFf8r8uGFBa7z6Fwbk8hM5JCFSntaRbu4aAlWTFEUkoS10fKqJMTFwUd85RpT0lN9/tzTYop7ApYM2k2ouJvGyAvPPy/eu459+7uvv/byS8aYtQGKzDK/dreA384LflsjSB/b2MY2to+GywwPVEBvJFG1P5/MjDHrR44+8fz9DzzwH69eu+IPvfwSW9uIIYtMw1Yc8CyEVLzrlBTunY870q4IWH3YzXedg4uBTD7ugPsowEz0mQT+nevgpRQVU9gTRcGqZOcaZH65gKuk1wRcRRXyNJYoNJPIYpB5ek3CM3PUG5Vaqqk3CQOJdnOJWAkAugjOjTUxsb047EA56PloP52q/KFmGjBcLipGq8eQDRMWSkkcK7rYKjkWN+OyM6fPHFa/q0U6CmyjyIePagBTPzhBByTQgn9b9W/bD2MyxlgRaa5cvTr71f/s1/9bIjRhpVm80POPiihv0AyNBiwchCYxnTP8UAQwBtaGwINgF8kwxsBYm49NJtBlkpKa1GtJrB4LpAQk9D3KQT2aCKktJRXclDeXVFoZSrJoruar55dVNvLWkgTVKXxUZufoZaKg1u5cPs/OFdeXQH0JCxvmuFWXlPFxAHLp38mpJlpeSbS9ShdgtRJOPEFKA0/gmVlj0NiJXLx4EX/zv3/PPPjQQ399+p3j39vc3NyIHMQh4O5V6JIWILkFAUuLHGN4xcljbGMb29jGhjsSzJTGYrOkHw0UJ2nJn/x45D2T23RrTP7457/w84++fvjVT/3C3/tFTKdrlN3UUPuXJ9vIoNei4kLTO2sd3hScYkxJBY1UDwIhrBBC8RDp2OnQcT4mRd9J83Yofil8oqat4kwX8UJ0pdH1z4IxqApYqqm6/dWU4sLr0nQ01xBRx1ChTC7iBUpp9t6HHB4TC4ie4Vxb7KMj5dZ7nynQKT+mUKIlV+NZ0Y21Q71JImMimKaBsL/++7/7b3/3gw8udCIyFLo0FNqILfCEfFwr7ltxh+YoDdHLXQ699OK1rp0dM8bkjZzKL1S0ZZDkrStovlYMTuC8xSLRN9XBdQ4EoJlMMJ1MICJo2/gD8pK3aLLwMtNj4tZM3MpKkcRISWipn76NUkEn7TklWjVSHuMYPyYSFwvxyhBmwEsWpoaqPoWwKJEoKHUl5MBEekzr8nO6zuWVq0/vg4NdZNuWoCUXBTOsE1CdTkYNK2RW1pMhe0lK6rAaJsrCiDBdX8dzzzxN+/bde+TUiePfev/9920E7X1R0aKI60W2j8sEqhhB+9jGNrax3dVC1WUC1VWtIocq7W3P393BwB07csSfePvYH+699973nn/uWZqur0lKMk2hTIXvXjAHK6FqDlXiAszZFx6685ELn0IhRdA5n+kxiU6SCnVpXk7ztc+MARvNJVxOfA1zP5VwxywkTbvfscgohBzkmuis6TV7+COnvCsKTPZmV7c5rVCYMmUlv4gEtoJrAz/fEIqxhQSarrDAROGoxOp6Au8+7y4UCnT6PH1kPWRTkSrTBpWnvABiyKBt26PHj7/ZLtBZDlFsMVCB/9Bbc4cuSFoQwLQI1OftCmutv3j54oEdO3f+vVJdVsHEXMjkDICMwFD6MUWbQ4QfCMWVrDEmn5LzoQJtRcDGhMetLTQXF/4NhBQvKwCsCVwtip6s6cWMepuKIkI9qlgfq/fp7pJ3jtR2l1rGp+p/4dqX7S3vPFrnYIjQxPfRtUG1nqrpaaAQFZCULqKQguqKX2xc4aagCGZfg3hOIhlUC6jy3iiK9MvKFxCsra3j1Dsn6Oz771099ubhf3vhwrlNY4zEdFS3AjWmD+JlgQ3k0G9rBO1jG9vYxnZ3gXdacB+romOf8ki959LA7X7F3el/MzOMMetHDr96/pd/edf//B7e/f+cOX1q+sADD2I2m4U5ywTKrInmyog2iGlH3kg4NJMHPGCq4mFwr7PGFHBpDQwzqAmYupsJvGU01qJjhjGEppnAE2ApVOq7tgUmE5ho6hCKjA6TCWBsLNwBEFMKZhLtICXaLyf3FsmUdKk9U6hXR6R5nCLKsrra7y+gq4BnSkCcYawN7judz2FJgdvvc4p9up0LknEBkPR1CcBLTGYvNpB1uCOMZjEkgoXBlcuXDlhrXSwMD9FieEB7SZ8kH3fZouq+9R9r4b1vX33p0P4UwpQ1nknlTSiK6KSnjtVgnxM8kzDCo3MebTuL3u0+XnjIfLSkZPaJI59+YAC8MBy7zNnKSm7S7jFcHGLy+QG5MF/o7Flzmx4THfzQS2pDUmbH18rPkcQu4xKuhMAjEwo2UrOuKz9+5kwtSqrxwHtPim7NX0+OPBG8s3osA/8C2lnKgildtGFrLpAFs4sMjBhr5dVXXmnffe/U/3ThwrnT0TN/mYPMooo79yKxlwUqjWLUsY1tbGP7aIYzyRLB6ipBTX1ryDynMHNrjGkOHnz2uAj/zuHDr3ljLQfXMwOiMJ9mamuyi2RRXuacK8acA4WkFLtiFbntgk+540AZ8b4EFrrIj3feo3MuVKyFAzAmZJcaiYnjRBILbpHjnTJgFL6QVABEjSlS+JHUGtL6uTKPU3QQU3LLyVbdlBzuQvPORUc7E3JxhOFicJJnydgs5cQkDYH3ib7rQ9Jq/gx1ZozEz4YzZuJIW054MPvOE4TI4OVDB/d77ztYS9jaSWYrjrt8HDnuWMIvMwO3TZ/n" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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");
        public static readonly byte[] XboxPng = Convert.FromBase64String(
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "YYk3vOkt+NZv/TZ83dd/I86euwk7V3ewv9hHjHE82JjgUuwxxxgRU0ZKsVqAiujBuOt6nH/mKfzyL/0CfvEXPoBPPPYxzHq13SsN5ZkzZ3D6zNma+Eugeh1NPezHtnsSWjW9/CbNcPUCp/WcBqVAaXNWaCTB6XtNDP0u0zTyRSQdTFRpoWxZqibAewfXBRWqel8tBwFg1ikqW2g3hX9dQpVms7kKwmNSlNa7Sg/LzNVmskx54jCYha2z2+i0qXC/NRXY3FyEkWxCNb6Z7JDCIxdGpy+hHj6uPZizpSBPNAgvaD0YeTXqhtOtXaeZ1ZLWyYjsc+bKjy9rinq6d+acZIdEc8EqQU6uhmIxnAsVDKkWl0YHWi0XVYMQY8SwXKoDjNGmBhP4LlcLZDuwOxfqVJPI1fdtEZVubx/BbD7HxnwD28eOYWM+x8bGNo4eO6phcpYkvb9Y6H4QdIpXDtXR6JF932O5XFYf+ZSSUrvsumPWA7OmfycL01N7XCHL7DB3KCJY7oAgOJ8zkR9Wy7hcLf7Wo7/2S3/9iSeeuDKfz2cHmnc5kLR6GPrO13GdaQ18a9xbfZHw2Z+PGnMw/XQax7z8ju/4fQ+cu+WWP7t99OidKcUUY/LeB+p8sKbE1YQ/b+P9wvEk4wY7r3ZbBFcFPKOAkUZe89hb2hh89HkWEQxxwOWLz+LixQu4cuUKFvv7aoG3XGCxv1A7R2sSvfe6UFqTW+0IAcxmG9g+cgTz+SY2NzfVK7nvMevncN6j73vM+hmyoeXJeO3egntSSuq+UcKcahImKufUO7X2E7OIy4khTg2C2UJgysi2hM2QjdVLg57i6NlcNackdgCQazdiTJ/A6yzNk32dSCckZjiybgHoCZ0Pa1h+5Fy5ucXZgYXh4DBNWg8hILgR6SbWjzO40kAKEuzJI/QekpVPClLRWnDB0PhstJMA56HjfNiBwnv4CXYImxCoNZw27jElDWAyH3qYxdsqppEWZMiYRqwrJSLZdECYJwJErocZrk2XGI1ErFnhSp+YcrFFuDZzVFxBbJrErNMD7wP29nbxicc+hp2dq4riEmG1XOKOO16B7/ne34+vue9duO3WO3D1yhUsVgsQfO3VAMJiscCVK5dx9eoOru5cBWfGxuamNSobIB+QYtSGaIhVC9J1PZ5++kn85gd/DT/7gffj2Yvn0ZmIkIVxZPso7r77Ndjc3tLwqQm9p1JCrAF3dlir17RTOlARLjsT/NaGndbRb6ejJbsvj/lsppQJEhOZWuCRTYB630GlNa4iwNka5s7Eq5n1/aQe4wHB/P5jVP2KTtA6pGFAinrfYpMj7xxyoeMZ9cZ5jxx1ogGvgAAZVa+4N6n0YsTIlVrCFU4pU8iiC9JL2o3vp4nIPqW8/v50qMFvxcaS5Dl2B5mGLxy4nUwTp2ltLSEHDcezx8jCSDymr+r6pjaPRZNC5tzTWSpxllwP/Fn07wgUkEmve3UGUgE6MyPFjK7z6Ga9aRiyWkymjOVqqa+DCOIQMazUIGCx2MdypSYCy8X+RJTtjOPOSDnXRO2+6zCbbWBzaxObm9vY3t7G0aNH0c03MOt6dF2vqHyO8C7oFCCrPoLY0mbBGKKmtZL3iEOsxgTeeQV0RLM6YlTUnWG0mYkYPnGEE4BFsrONa7VY/MoTFz713/3az/7sLwKYTRr2fB30XQ6h0eA63PfGe2+Ne6uXOJ+dns/aEesCVLdYLNLR289sfct93/6Xjp869R2z0M1SzhGEzpl4yHsPThkuqOhPva4V5ShOH8UBpTiCFI9yH8IErZNKQfFebexUSKauDnt7+7hw/mk88/STuHTpIuIwYLVaIsesoq8SF282ZMU6rqBVm5tb2No6gs3tbXUumG+in/XG6zQPYqPiFCtImYhQNakxmNhIbcCq44olO44Jk+a6AEY0y8YS2UGWWujI6+i5eD0W2gcE2XzcpwKwa4SpE2eIulMLpmbYxd5kPSXJujuZ3g5Ttdz6OH30gzbSg/k0912oVIkkGpSkFoejnd3091Lw6CjogUMEnmgc0JOGGmUTHjo4dH0H54Ah6oicHEys7BXBihFw3qhYxVvauPMxaSKWnaKcDyCnzR7B+KjCGgtPDl0f4ODMDnAUkQrB/g5UR4oqrqsJtxNdRIl2F03K5Kn3PgtkkiUw+rmjev8zZ4TQ4WMf/Qh++Rd/FsvlEiGMAVH3f9M340/8yT+FM2fOIqWEnd1dfX9ZVPz5Z57Bb/7Gb+BDjz6KixcvgbO5HKVUaWtF/Hf02DG86lV34o47Xomt7S1FE2PCMCzhfQ8B49lnL+DHf/Rf40Mf/DU7NHkwJ2xsbOHtX/FVeMUr7xqfHwu6KocHR24UBVq4WNVp2HVCa97tUhNUxVDdSlGCwENpLDXZVUbLzKnlaxqGcbJnepGCvKYclapu2o7ZbAbA6XTGklKLXSMBtVHLNuHxwcEHpfuVULKi0SgWgUXIPY0kyNCpm0xSy7ylCIN06uJMf1EOwzEn1YnYNKtSgybv4fUVf+3JHLMsDnnv46DP/sHbgQ5Zb0arzrIuKDUo1H4wl4RrcwWTkiJb/frLVM6baxdGilp9+Pq6MusBVhNSM3JUNLvrAxxp8rF32uhnVg2C0jOBaNSaNAzY29/Fzs4O9vd2sbe7q/aO9nckQ+Od+f4rTVP3LB8Cjh49huMnTmJjY0v3j80tpKzIfpnGqDGBebqX/SpnhK7DarWs0+KYYxUdq+NQrrac6geMmiFSXwEWcS64Ia8uL/eWf/3Hf+Rf/B0AeT6fh+VyGZ+neT8Y4nQ96sz1mvTWuLfGvdWLzGd/PpvH6zXsbmNjo5vP5/7SpUvLr/qqb/jSu7/k1X/l+KmTrxcVIDKRc87SCHXcHWzk6TCb9fA+IOeozdd8puIuc1mp3FQIOh8sPInWOKirYUBK6qt76eKzOH/+GTzz9JPY2921ZNHR15hN9ASCeguHgL7vcGTrqLkPbGK+sYnZbI6uC9UxIedoFABBitEWbtt0HdVxKYUAyak6w9AhT75MHBbKY6oILFBdTlzwShcpVmrWKJcUxAOOjGvQuCsrLx3+Yh/2c/Qcq7ObuE1cewEd9KWgSRKrpedMHoig8O1tjC+KqIOAAG/0kzRSeqz59T5UC7oMhsl66wGMiVT4aMK9kmoaY0TMSlmYdR3Irj8pyZSiyKinMXgHxl8NRlFIJlasHGEZm0cRqQ2X2DSj64KiocZfJ9tki4d5DespZyX7+4VHBYImftJEtLjuh8622V+8+Cx+7Ef+NXZ3dzCbzax57/BH/uh78Yf/8B8BvMPe7i4IDqHr8Oyzz+JDH/pNvP/978dnnnhC7R1LCm6xXzTXnRq6Y9eVd3p4Pn3qNF77+tfjlltvw3y2oWhmTPX5/sBP/zh+/t//tHlyB8RhwNb2EXzD/d+CkydPY4hxEoKFKvTUwygONJFUDywl4ImqF6SbJKeW5n1sNNWaMVumw8QCsRwazS7VOxUjljNpyhk55jqpKuLRbCLoMvlTrbnqJDizvmd9ML2Fimhr421Un2y5DzJpixiiUynmUUcRNLTIF96/BfvAXLNSMhrXoe/pkWp17Zt2fJ6mTkYyOeCTXCc5FXTd7sxNoVmZrisH2fWY6IuUllRSi91ER6K0xDQeyiDW+HuzP9XGPJBZMgqjc0qVG/IAsNhewlguVohxqCLhaCLRYL8752xUTZ3DeTfy8lMcqv5puVgixsEOYuXxAS54SLZ0Vzss9l2P4yeOY/vIMZw8edp0Tb1ZSBLiakBOSR8LBLO+x3I1qBDaRNCRk3lrKkUmrtKob5EC23DVOyhwhEwOHiSI+/FHf/PD/+HPf/Ljv/Gp+Xy+Yc17mlBmnos6w4333hr3Vi/tpv0wq0f3HE27LxZUALBYLFbf+q0P/JFbbrvtv5lvbx3jGBlErtgvhjIWFwJ1yuvsg0ffz8yZ2FxWnDpsBG8jcvPhZfPeLSKv1WKJvb1d7C/2cOHCeVx69lk8++wFJPNg" +
            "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" +
            "2trEcNCvQvqYod3COwytPW6nO4v5hUUsLC4gDGLX9dHQipFrG+qkM9vJ0WzARoGNQM45BLt7XCFktVa5hkAchFIOktHnr12/8hcvvvilF1utViux1Jm8gcKb+7CMvJ/ifVq4Twv36ePrwGkXBxTsvs2jcCh7lCSJabfb+B3f+3v/64WFlb9kucFsRCBF4TschAFCh5gbl35aiIDCyPrxBiJA1IoQRrHlEDOj3+/h7vo61u+uYdDruwRDV+wSIY5ihFGMufk5LC0dwcLiIjoz3ZJyoYyBzpVrX1NpwVekE7I2rhgnaGfbV0x0Nk2USt4zvJZ9ldBpC32L2KMUwwWBKAVk7CHJBrBJeeaw1vHb7Kx1oGD1Pt6NJ9Bmmp+Z/QCWw/bDuD8Z67j7zZgjjof6NrehxpsLKWzirDcLyWb5Ye3TnN2jqRZkRaue4CWlWu/vAtFHo3CH78NeoKU+R9hPdzVVbDs3KUbeOTZ2DLnOS2YCPvdrv4ytzQ0EQYDhcIjv+12/F3/lv/9r0MZ600dhhJ/5mZ/BP//n/xxEVmRbRMv7ItfieUVT4dK95c1uVzhmAMCFJ5/BI49egNE5gjAAkcS/++n/H1556QXEcQylFJZXjuCDH/xYae9a0IJ868HS3r4kYDj0l8nLZ6JaUWqbGFWhTbVtPATeo56UjjQuzl47AXvB46bCO9/9nZTSOl41zJnY8eapOI/YURd8xyRgDFGvuT55JzrR+FU2ydufDiycyUPlJ90VqNHdQ41ON2FXb3r6oTdRKVQyDlHmCAz6+6XbSlOgfdC7y0CW2QFCCgQiQO5Epvt7e9jZ2UaS2LC9JEmQZRnCMES700YUtdHpdLC0vGw93OOWA4SsUJYcxU4U56Xzpbf6CGtnqzSDWZd2xUIIdDoz6M7OIY5j5HmOjbvr2NneRK/fR5Zmrrvjh+dZa+Du7BxWjhzD3OwcgiCyacRGIVeWO2+UgWbHbWdrgVvYARdWsq6741oHUuZZurlxt/ffffE3f+HftFroJAlUg/d+P7aRmIDET1H3aeE+fbzNRfskBxnR+Fd6PPegEaikz5w5M//Bj37nX15aWvxD2hgmJgghSEhRdJIhnR97KAOLogsgDEMQO5/tUIIgkWcphqMRtrc3cXd9DTs7O9b72AW4aGMQSIFudw5z8wtYXjmCo6vH0J6ZQZ5lpc92nmsbpsEACwGwFXLaFrTjlQoX/uFuijaFzuWWOO6idWlQzl/YOMcQh5gq4zyFRem6EThxU2G5JqR1AtDO6gtcJ3/ca8Jp1mlvV2HP9/M/NLlAP8hD4vAC/c0V6X7YzmGF+oQX6nx6YOzvCg5xadfoOOTG2MIvcKmVaBTh5E4ObQzyXDsuLFfMmOLbUYVs+d+4cAfy7fqAKtGz2B6+9xpzvXtBDYs9th2G27dv4itf+s2Svzs3N49/8uM/gVOnTqPf66HVaeNzn/sc/uGP/iiUUiXK/U49LJ2A8P5v+yhOnzmLXOVot9vY2drCP/tf/zFGo2GZIvrMc+/HseOnLIrqU0OK797golPNKpzKxVWxGCroNdViwHNJEeSV7AWtmkrufpGwGoaBh147Vxmuo9+MwsGojoDrwlGKKlmnoHHTLpq0KL5HIU8HXauOSnL/xfzhBX3NC4YOuwbpXk/fxHRVdG4EtFJIs9Qi7ElSam7vZ8/cuM+EYYhRmmB/dxfbW5u4e+c2+r09hGGMuNVCEESI4giBDKG0DWlSKkeaJMjzFN3ZeRw9dhwLi0tYWTmCme4s0iQpuzQFUFXQHAs/egsWeb06dy8gIszMzFjdVdxCFEUYjYbY3tnB7s4WBoOeDQBMEgTSWg4rbSlbcdzC0tIyOjOzmJ3tIorbYALSUWoRe0flIRCyPPUocS5sSxeCd2YSgtgo7A/7f/NXf/HffwpA6G5D6oDCfZJ1JE+L92nhPn18/akx7AUk+Yj7QSmoEgC5BLb03LlHjn7wYx/9O4tLR79bZZkGIIUTcQahtIEgsOFBUhCiuAUYduJSaWkxJLG3v42tjU3s7e5iZ2cLWZoiCEOLFCgF1gaz83NYWTmCpeUjWFhcQne2C50b5NoGGLE2YEEuOc8iNNpoKJ0XtGI7mTsEXRkDoxUCl4TI2oaBpGnmeJKVG0lxw8uNdv7ojjvNBmEQIgpDSJeCippXMpdteyFFKbAsLAwnF62HHDSavCEfctkxT5h+D4bbPLT5AJNI34XmwNNu/DfkTRrjgrbKmMV37Ki537CH6qJywfGp9eSLRFE45DR6t8weMu67v7j0VyFcMV6h7qYUYrq/FC5xs+DfMuriUfIm5pr1XRWsBTKlILh40SLWxm1XaR8q8S6XlIHSfYMZv/KZT2NnewNRFKPf28Of+bN/AX/4h/4ohoMBojjGpYuX8Pd+5H/C7t6e87Q2ZSFMPtpbLGRq1PXmdr44lWopmwfvz6KP7XYHH/n4t2PlyKotPKIYn/3V/4if/9mfwkx3FnmeY3nlCD78kU82PL9NZfNYUmY8ibVHJ+EiFbl2flVC1Xqx7H5nUPGRSmtJKo+J0gowXH6m0rPTE7UWPGpG3a0GxdJ+QiHLVE/GrbHLCaXDky92r1XP/vMyb8IXNU9A5onu/5qtWUUe0DGjBlWHDur6jVs/HnbTKsY6GQ4xHA6RJklJgZnYRaSDJ0FmO+dopbB55w7W76xhfX0NoYxw5NgxLC8fweLyCjozFk2XzpbWilMVstQ6lm1vbWB7cwN3N9agco3jx0/g2PETOHr0BMI4hFEK0nWWlVaOvsll4nfxIa3lrW9aZWmYcauF2e4s5hcXXbaCQb8/wP7+Hvb3tjBwz0fJqAw001qDjcLsvHVDm+l2MdOdg5QSea7Azis+N8rmAIBL8bLRtrPMTvQNgKUg2tvZ/ke/8suf+ZtAQkDbAKN7Ie+H+b1POe/Twn36eBuLdhwSqjSJHhMAEHEcR2maDi88feHR557+yN9pz89+CIoVCIEQoqQMhK0Igl3rWRDCIHLcY5sWGEURttbXcePWdfRduAU5Jxgigs5zhHGMY8dPYnX1KLqzc5idm0MU2pjoNE1gNFc2fi510kaSw4kStUvjrIRhhWi1sB5L0hx5ppBleYmOJ6MR+v19jEYDjIZDpMkQKs9LrnURYV8gJsIVcUJKF1ATIohCdDpdzMzMojs7hzAMq9ARQTbNLwgr17Q3AZXzWHP7zaLsfF+nEB9yTz0QLffegyegh9ycdQtKBE/Gypgn399r6D+PNw7KcKha4VDQX8b9pLnkojOoVtBTRXcp3tOl07LH+S8LWK72aBcZNXltTRrAvjDVQ9NL6o3TUvi2O8WfG2YEYYgbV9/Ayy+9ACEIaTLCI4+ex9/+H38Ex44dQ5Kk6PX7+NH/5VP46le/ina7XYa++ILH8eLbt/drbmeL1rpe9d77I0HI8wzHjp/CRz/+PFpxC2EUYnd7G//f/8+PYWPjji1WmPHEE8/g1LmHnA1rw1DcC/qxda/whKiVowwmiTlrd8ACUmgkfFJdoGmA0pKzOC5U+r2Tx6P3uPONo96k1dQEtzwBnaam47lfW3vffRLdjjxbyxqYTmPXPt2jgp5Ewbl/BH9y54DuY1sCkOUKg94ekiRxnv7y4BTnezyklNjf28Mbly9he/MuIAiPPfYkzjzwMNqtDmRgswZGoxHyLIVyVpJS2JyDMIrRbrURhCGM0hgmQ1y/cgkXX30JYMbKkVU89Mh5zC8slHSUQjBaaFB8uost5snx1F13xFFipJTotDuYnZtHGIRQxiAOQ2jWGAyGyJMUO7vbuHNnDYPBwDnpVmYMMgjRbrdw/PgpdOcXoLLMZgUYhSwv8gJMOU+r3Pj3JiaQNszBYNj/Zy984Vf/6v7+ftpqtUQjrEnfh2h1Klh9Fz2C6RC8a4p6us9ApQJpF3E8H6fpXu897/nQex85//inunPzD6d5qiQoEG6yMLD8WWEIRrgYehkikEXCHyBhrfmiVgsbd++CyPLeyYWYLK8cwakT" +
            "p7GwvIwwitCKY2hjkGUZsjQtkzelcP612nLXDTSyNLNiJFNNLgaW16e0gjFArnMMB6kTNhmMkhH2draxs7OJ/v6uC0/RpbjIGF3xkZs0Fy8IqeDAVrZugaPPSLTa1uar253H3MIi2u0OhEgRRSHiMHABH/fHex+TkPKbvQceXpSXBeoh1Bc+pDjHODW3gpon0l0qYjCPcerHKTrMY5kulQd0QxxbFOvFqFW8dL8DUBXGoimZJR6znmZYf+XSKdNUlBv2VmLN5Fo/ZKmkv9S+iy/85TEbbP94FIm+6+trUCpHFMVgEH7n9/1unDlzFltbm2i3O/jiFz6Pr3zly+h2Z8skWj89s1wseAdL2DheNDwZvf8XYwsOY8yB+7O8WkIYRrh14xrWbl7H+QtPIs8yHDtxAt/2wY/i3/3bn7TIYJ7j9voajp08bYXAhsaKurrHu6kV2xWaXTnRUE2jgtITnagpgXZ7ED6fnio/8+K8Jg/N5kqMXC3Z6naVdavUw3pVNHYtc8P1ldE8HxoFP3MZ0DNhT4fDO42i/l53iDKb4V7FPfN93J3IdWYYw1Efw0Gv1B9ZMa950+UdOVvX9du3cPnSa0iSBGfPPYILTz2DVquD3v4ubt++iSzPYJy+xbjgLyroLIWg2AWNRWGE2bl5XHjyOTzw8Hm8/OKXcePq6+j19vHIYxdw7NgxmzNCLpRLkBXI+wtaQdDOElhIazcsnZ+80gqDQR9pmmB2dg5Rq41hoiGJ0IpizM10MTc/jyNHj2I0GGD99m1sb29Yy2IAxij09vdx4pTt7MrQ5kxYa2M7zmWOABOEAJyLMUAgo7U0bNTc3NwPvufbPtH5you/8d/v3LmzC7QiIMkmAID+yWYOsCPi+z6tpo9vyENOh+C3NNpOh/zcC2lvpemg9/TT7//g40889WNziwtnR8nIhDKQmo0NQhLWC12GoUvBs24qgXOKMcZACokwsqFJM7Oz2N3ehMoVFhaX8MADD+PpZ9+DM+cexMLCIsIwgNK6FOpkSYYssyl1SinkifPqNTYyugiqYJtJ7hAjRpplSJMMozTH9u4etrd3sL21gRtXL+ON11/GtcsXsblxG739XaRZYtF6F4BhhXyBtaV0HQEhbPBO4QscBIGHtstSmGdc0l+eZxgOB+jt72Jz4zZu37qGrc27yLIUzIQ0y5Fry+X3A5Xun4fctH47hOzpnyD32v8EqokvFDzYbfKAmMWJBTrXbue+98zEnbOf7MgTbSOJx5FKJp7snGEaHH2q+7GXQUe1qccXNFappoWVY1MJQB5Sj2ZAApGnNnFWl2XRWfhoVC4oBQoaSIne/j5u3rwGYzRGoyGefuY5/Kn/5k9DKRsatLW1if/1J34Cw8HA8r7vwxNGG4PBYIhRMkKapEizFEmaIk2qf9PUPU9TjJLEhaGFdarMhPcoHoPBAGceeBDtdhvGGBw9dgLXrl7G5sYdBI4CsLi4bH/PdSvPwrGmyXEvU1LdQAlMoMTUqGI0HsJETcZ7JWgFN7j0Yy5P/vngo+qN8458B8YGjQoTUPIJ4fI0aZnOByDzOER7MhY80PjozQVb7f3vDyDwc+AOewgiZFmK3Z1tjEYDsCt2vxZAtrAqZWNw/doVXHrtFQRhiPd/6ON4/Mln0e/tY23tBvb3dm3Rrq1hQUFlLKgy5P6/eHetNbI8w7Dfw/7+LqIoxiOPPYG5+UWsr93E+tpNMAjz84suWM91ppyWwrpCwdk5OhMEwyVlSuXKzR1AmmYYDAZIhkPEcYxWuwVlbJ5EIW5ttzuYX1jEkSPH0Grb4CadK8wtLODoyVNgp+ECE7QLBJOOpmO8RWHxearLgEhnysRxfOHY0eOPqMH+Z/f6u/txHMfaRnrTAX5nkyYlmjI1poj79PHWivamMFXcy+7RFe3tNE33Pvrt3/X88WOn/lHUai1prZgYglm7yHC2wkwpSqRDuhtvICRkIKAzBSHIogyaIZnx2PknoY3GkSNH4TJvoJSCct7bxiWECml92rVRSFPrUWsYyPKsVM5qYwWDhgjM2gqKshxpprC9s41Bv4f93W1sba5jf3en9AIvWsZlKmJDDFhHDychiuOvwU9ZbEyQbBj7ezvY29nCG/QSZucXsbR0BPPzy1hYXsZstwuGQiiki85mjOWYk4dxiIKmwfdlIel3CLhpnc5UeBgeML9zoTgERGmR3XifqtjhsSquTm8h4qrZShMMLExRC7P3fVG2ocu0Rq44ytYznyuXOjdG8AqhWiHvO0p7jYbCZ5vJF4oSoAESjg5jimLfbljrzHjuL2wqyk3lM9+sibx0VOEoK2Z8zMAMKQPs7W5jOOi7UCDg0UfPY/XoUayvryMKI3zu1z6Lq1euYGZmxlrYFdQOHu+KFFzbTqeNZ595ClEUOVHl4QVSFIXYuLuB1y5dQhRFpVe07y7K5RjY0JyNO+u4euUynnrqWWijsLS8glOnzuDKldchhMRw0Mfe3jYWFpegVQp2HudlaBdba0b2kkDrybMFQl50V6ogMKrB1VSzX62CxbzsMV+jUSLwbr/CW/zJCQvW4lQQpUq3tBUt+f/CK86pnl9Qs6b3B5X866V+XdSvrQk1e7M4Z27cS7xz0r9mMMEB0s8T4HpLoKYJ8W12GtoSQQIwjP6oh8Gg54wDyHVvJt3rDsZzqUhxJgGjNS5efBVrt65j5chRvO+DH0enPYPLl16xfHmnaQgCiSAIbTJ3kc7t0lqti5lxIVhW15TnyuqqVI712zexu7OFs+cewsef/234/K//Mi5dfAWjwQCPPX4BMpA2vMt1QISUrjMFmy3hugysNTRg5zghkDtrUJKETOcWUdcKMo7K3A+lGELa+34URThx4jROnjqL3e1t5M4eU0gBGECTdW1TxtI9SQpQxk5bZCrNhvsbrTQxQyqVmyCMvuuhC89FHMz9tzduvHYrRtxKkaaeOZeeECpiDijeD/MJnaLx08J9WrAf8Lo4xP5RNOwePaQ93f3Ix7/ze06feuBH2632/Gg4ZCFjEtIWK4GwnseyaM3516DztJUiQCCNaz0KsLB2VUsrK8hUhjRPbTFYtN+1Db4xbKCUASkbflS4Euc6BzQDhqFYlXaMGowszZAkKfKcsbFxBxvra9jr7WB3axNa5ZBhgCAM3UQ+PkGO310qm7uyrV6icD7lYHy7an9UmwOlJbuDQRj09rC7vYUgCLGyegwrqyewsnoUnVYblOeIo9AWKuz5onO9WWlKX8Ma4OZN8DQRva7CZLx7rhnnmJcFT0mdYLAhsEcXsdu5N3RCvVoB40mW2Ksb2CvK2fsefoKm34mA4ZJWVKRSlkfNK2hsQCWVz+1OfcqL+8xF1habMinUkHMYYSeILOzqYd2FDFMtWZa5/qWqc4hL+08CO02qX+xwLeCoWsxURSX8+slxxpXKsbe/W3LW5+YX8d73vA/9/gACAkma4pd+6RcRxVHlalRy032+PJVoY57nOHniBH70U38PKyvLUEp76ajjF4bSGjMzHfzbf/uz+MN/5I/j+Ilj1prOT1hlX+xKLoAowKsvvYCnnnoWgQyhlcKDjzyGL37xN5BnGbTW2NuzlLXieJcOMF5XpOTWFwW5tyAtCnagvlAqrnlqJsH6dBrnx22Fwex0EVRbmLLTZohSdFBtU1BjyiEz1b7J3zcA1n5ZY0pnHDIElNcSNTpGqFmUltaXxuscMNeysZrdJPZdaoyxtpVUXiLuM3A9Pdlfl2hfe1GfapgnNxyq+4ejGAmBXOXo9/ZLZyF7vA9R2JtDTLDcOUYCuHH9Gm7duIYTp87gQx/9DiTJCJcvvQJtbGBRFEVotWLEUYQobiEMZHmfqehJXCXuEkEpjTRNkGa501mlSJIRXr/0Ck6cOouPPf/b8eu/+ku4eeMa4nYbDz74MKQQjtZmw/0kWeCKjV0IGq4QC0lAlqUACGEYQittbYpzYGPrLuKwheUjqwAJaE4hEQCBtJkPxsAYxtzCAtIsg8ozBEEE" +
            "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" +
            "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" +
            "pJRQKrdOGXkOZRxtRllf5GGSIksVtne2cPm1ryJNhghkWI+5L3h6jguojUaepciyrCxk3i0HUakcWitEUYwwjGyxbryUUKqK0TAIkaYjvPbSl/HAIxewsnoUWtvQplr5wGbyOs8rKHns/sljU3j9fsuNQriW+dg0iC+IC3W3jZKXayrqCI8vKkxNpOerO8ctL6jiqHgFuScWraF5fpuKUWHOfn+AJyDlje/roYOTaSNNdxRT57YfgMI3z9uCmhJFUa0o3t7aQqczA6VytDodyGLRx8ILX3JFmalSdqrnPJYSDNhrU0p56Dkbx7ETwnK5Py4pWxPelwjG2DZ/tztTigt7vb0SVWdmRFFcirPLY0UVhYcOWoD7QUbNsW80okoUvghZIr/jYGpBTlWBX/f0b3aHar0cghfgxLWchzLArVYUe6FjGKeMidp1amqBaLUi1+eYN3tuPFZjo+GLOiGytH5N8oTUYWp8j35/D8OhK9q5IaCt6ToYB5nL0phCvbrO2DBkKDEaDrGzs43TZx4ACYn9vb2JNqTFv71e31oFixb+6c9FeO5BwqmThAvnFL77PSP861/pYKEbYLdv8Ps+MsITD1rEemON8E//XY4ba0MIM4I2fv5Hs+NH6O3v4PiJUzh+8gzWblzDaDhCK24j59y5tTCMtpoXO1PbFFmTK6ctIIjATuHsUozZ6CqV2p27JftQCPT7+wAxFhaWYXJjF8PCGh2wc2MjISEluxAogiCCpKpTq4yyGiwGWBtnRFGMvCi7CjbjwgR5pnmm3f6Tz733Q1tf+sJnPxVF0UyWZeaAerC5Ep06zUwL928ptJ0mJKLiAIR9kpNMAERRmqbDj3zyu/9Gtzv7PVmWMAHCMLsL1TbW4FxQWBsYYS0epZC19nUgLU1GCILWCobIRkiDbKuNGTpTUK7YyFUOoyyaoNlxzg1bTjujtNsajhIkmcHG+hquvvEKlMohHTWGPOcH9tIQ8zxDlqdlquS78cHMSBJrhWkL+LAUKfk4BYMhhIQ2GpcvfRVGK6weP4UkTcvinQ+YhGmCQ45BnV/aFNBNEsb5RW1pA+gmcd+D2jQdtrlpGkIe6sgTXjcl1appVVcGMzE1jFhckTzWE0CJePOYLR5PQHPrx6ZuR1dw7AueusEBePyBVJlJ1JWDTl0igTAMy8WJMQY7O9s4cfI0lFJotzoQgQtFE3DCZy811AnqqCxcHe/V73i4xfD2zg7u3LmLQMpqfOpxnNjY2IBweQ6l9z0ThGi8L1XWrMzW0aI7M2tF7EGAXm/fnuOu+A6jqKJXYEIno6aFaKLHXA/mIpoc3ONrYorFC9UTPpue5TzBWLyyMq1fbZgQKkRMMDVejfG6hDyu2vOE49wchNL3v15AUikebZiysm/56C3VfR498eSztylYr3hG5QRUdHyG/T4Gg/5YYTt+7vNkuc2B7eT69oYN0mSEPEuxevQE0iSF1rm34G6MgTt3tWFIHuA3X+zjn/5sjP/bH28hIMIf+OgIP/vZFGt3gJU54Ps/ZlNlDTH+6c+m+OwLCeZnCLr0GzUeza1I1bb/p1SOLBlh9egJXL18EVmW2AVncVd2nHFo5yAWuPukcvcSQ4ASYKGdVgKQ0qLj7Gp7FqbMUyEGAimQpSmGwz7a7a6lteYWeddGedazBHZcfyMAaZyjvLC01PLeLAChLVigWLuGh3DZCqaMUdBGm/bM7F987rkPbH7pS7/+z+I4nk3TNPFqE55A0GxSZ6Zi1Wnh/i2RjnoQLQaHIO8CQBhFUZxl2e7Hnv9tf35hfu4H8iyx/LSyECZH1bATbhgGpZ86RODd4AkykFYFD+s3q8laURnjRKgEmFxD69wJTrl0cVFaQ6U5RCicaEeAlRXtDEcJ0sxgbe0ably5ZC2rZFCizyXi6DzdjdFlsVujobxbDzrZaHtjDIzWiOK4QnOp0WVwr1+5/CqU1jhx8mxZvFvd2LgWiHlyy4ab7WvTROj8UpjH4s79+7LBeIBLzdFigouMzw8p9lcXyPlC1ObnNzgg/sYv7yfQWgwOyH8apwL5tBFuJsPyAWntB883XLOspHsu6KQUCKPYZdWQK9x3YJyFYrvdLr2mJYwryithW5XhWxUdgux2RVpt8fgP/+GX8Lf+1t/B7OwcjNHeQq6aW3d2dtFpd6C1qo6XC+OsvS+XpAIYY2PYZ+fmADBCKdDb369SJNllQAgBpSYvwP3XCgrNeAGPsdChsUXRJL2DV+/X/PdBY8j7eEEP77P4hXzTmJLH6ld/rVouJzwqTMnsoWYXrX4hGB5zSq01nshj6I/5zXvHtlZRmcnMmZqDIxESlyhKEzJ3Dq283iyFkSzfO8kSAECr04HWuQM4RNV9qYIE3JBZAMAwYX5G4F/8UobveX+AD7w3xNGjwA98coj/6u8O8WN/bgZHj7ZAIePLX1b4Z/97im7HFrhsTF347txxKo2WncOU0Wh32gCAUTK0Hemx9YftVLGyomeS0u7L2OvECknd3c05TgnPp7E0NLCEdMAY7O5sA0xod2ZgTAo2gKQABnYuIarCE8kZQsAYEIuqmi5sidyigNi5vDPXQQ47wQiQ5rDT/hvnn33v1qtf/sLPx3E84znNiAPEqjQNZ5oW7t/K1o9NhN0v1n2/9iCKoijLsv1Pfvt3/tDcwvyf1QRNMJLJFuCW72bsTqRD0iAQhjGouGnA2tJFUQQhCEprCGaQUC5GWleOHK5IUKyRKwV27UGGAFhDRNYBgfMc5JxmBoMhDARu37qG61cu2uK0XEhQZdXlKDd5nmM0Gjh0jr55Dr7zvE6zBEortNsdF+iE2hhQ+Zxx/cpFAMCJU2cxGI7QabWcVzIDBzrKNDJaMAH1PiAakQ+MTiz45gfdaov4+eYuaQydNjzp5OdGkU5jlJQKVwcmJ01OKtQxhjzXspP48HljcsF/yHa+D/q9OjGuAxaFYa1o3dvbARubRxDFMRYWFrG5uVFaSxaLt3Jh5gl8C0OQSXSg3d09vPraRczN2cK9EDZSWUUyZBAgDOyCmksraK65OcF/X2OpI0uLy+h02kiSFFJK9Hr75baCyN5vBN3fLO1V4qbm337AOcues8ohOQ0VEk311GFuYOsTwpPAfADNpk5N80lZdaR+HK2eiJA3nzLGtSxoBhZNYCZQ/e8Bgj4I8aZJyBEhzzN3HPWYDe1B1dk98PWa5qRW5RFBK4VkZDM/giC0eRzaQEjPa8gV2YVPZxEupAmQwqA3BD71UymeeEhiZlHg29/bwl/7Y4TveH8MCgnDfYN/+L8l2OsDsx2G1jxxf+Vq1X1vYwyUVggCm9SajBLrBBMEtcVieU0aC4gIFq6D5dHCNBxlzc7H2nH3ZcmzAQyx5fRrwGjG7u4WQAwRRAiIIAOCyQtHLgbDBUGxdqe4dbsJpIQy2opVte3cKK/9Y6AhjICBthag7EAYwyxE0JnvzP/VB848fuvK9VcuOre6DHXB6qTTQUwIapoW6u/QQ0yH4B0t5A9ykTmQIhPHcZBlWfLUU+99vju7/N8DRMgUMVujLlFw3oQEs4aAQCBcyho7flwhRC1X5QXvzdFUshxsHEcdxt5csxxpkrmWH7kiI4Mytk3PSgHOhmowGiI3wJ3bt3Dj6iUIKV3SHDzrxurfNEkwHA0wHnn+zfVQKsdg0LNevx5vv/DHL2gUQgjcvH4Zd9fXQDJCmqWOMFLxaU3Dhq0GlLNt2VMTFSo40L59YKFhcOi5z9klL2SmRtQpTWIc7YWtZ3RJfXBoVUlhd1aMwu3TeICMKaWt9S/Avj7D7Zvgf76ao5x9j9JVxS1OSyPsgsLANZ4+NcFHrnY4aTug6YBnKWliwnYHXdzF30sZIAzCcmK/duVKSZtRSuGBhx4GkXDiPJSt9lL3YPzn7BW09TkyCAK022102i20Wm202i102m204hZabfsTBoETl3PtveCe89j7Gkghcf7CE/YeIgWCMMT1a1fK0KggCJ17Et/3uJDP4CiKa278" +
            "rva39pibpmXppO3c+U+FrZ7rcgnf8cjtpx5+65035fWDstjBRI47eUU9O+Tb/sD7e/aumfIcL7933drUeAGn7H2n8vMRVxSO4vNx9b1KlLUmL2GXq2E3M4bRH/RsOmetL1bdc8jvebnPW7jSEBsQuzwN7/XqngTvmna/MowsTRFGEYIgsHSU8lw21Xlfhoexo2HauUZrYLYNfPoLOf7tZzKQZpxcIfzFH4hxbIlAhvGzv5rh3/+6wmyLodTh+ytRfjdmWZIgCCKEYYSsTDZm6PI7V5KEctyVhs50df65hYBSunSUKRbdprA4znNAabByJCxJUEphv7cLY3I3N2t3PYkSUZcui4UIgCyc4SQC17axwJ13TTMgnP0uObaYURa1ZxJC50aJQD6wcnz1L8+Ei3NpmrIDdP2Of/PnIFe8r4WBMH1MC/ff8hSZN5OMGgAI0zTlkyfPnjx59uxfkqGcM4a1YRbWDaJo8dlYZhHYRMOSbmGM8xqX1guXCiGZ5b5p50tryEAbBZXnSEYpRskIRmWQQriobgPNCipXYK1g8tx5NzN6oz6UAna2NnDtykUb/9wUgVGFciWjAUbJ8BDxIL7J0HfGaNhHlqVjdpZEVLMyuXblNezubsKIEEmaOfoEQ3PltW48H2/jfuzzCoXlxgTMYwVyNQHpyvYc2pvUdZFi68K0jLcQKO2fqyoaonBMKEtpW6T7CFVR+BhvH/7iAuU+Kkby2HZFMUHkOMHuvRr74DH6TbU/1MZpfLvaUqGkOVVIPh/g21H3VPF6zEYjbrUw0+2WTjKXXn8Nu7s7YABZluHBBx+2UebGeEJZUxV8TnhpGl7u4wwT21rXuvhXudAym7FQ2LmO72/8fU0R8mQs3eeJJ54Cs41f7/f7uHTxVRi2++vMzCByotf7GZfm+BVaEPKsTfnQv62KauY6239sO1TFbLlwdJUMe0W+4SrBtb4/t8jhCdtxdV7755Mpz3/yJNRcCj3ZK6KNV2gbVAW9dtch3L/a+1zsXYP+/idd+8XnNV5xz8zoD3tIksQi4bVrrSpOTXkvgMuZLmTpxX2hotFxbRzYCxOrvpNxOQOChAsm0o1cAh7LK6inCVsEvRUDf+9fJri7biwTlAgkga0Ng//pXyRoRXZ+u5/9+e+rtbJJ2dK6sRVUNPLuQxUQYrx7jqXKEMjNuY6iaEy50LTaFLvQMc4Rxq1myvtMMkow6PeRa4Xc5GDWnu2rzVsxZEDS0myoyCggwLB2HvqOjukUqiTsc3YnkxACWlm6DwUcKJXrMIo/8djTj/95ABpx7DR11n76HgX85DX2tHifFu7fZH7tYgKXvVm8lwV8DOCxx578G1HcekLnuSFAsrs5FKKdYvKVJC1Nxnk5k7spBVJAkLStNYd3CrICNGbAZAZ5rl1IhEEQRmi1rdNFUbQZwxCBcCEZFinuDfrIMkZvfw9XX3+lspBzwtOSsuCKntFohDRL3/VcdnwtwtXREGmSVMUJqEwyJGf5xWxw5fKr6Pd7YBDSZFQmU1Zlu2mUNFwLRUFDs1i8atj7MRaVMQYgwy5YyZUaJYJmGoh+HfUrpumiQDE+Yuj2wR6SxV61USss2A8U4npwj68H9BB1LoKPmMf92BtUaGauTbg4wCavPiHzfXPY73nsHae90+1ibn4BSikErvB96aUXIWWAPM+xuLSMhcVFW2Q1ig2DqoAvOavOQ9uikNpLFTauuDSeO4e55/4mbVdizEZjeXkZK0eOgBlotdp4+asvoNfbL+kO8/MLmOl2oY15y2NGjcAe/9w4WDDZOM8OJVj5+6MyfIE8gKHebWl8hlqBWX9v9oo6W9iZ8rQzTF5Bj5ognJwuhLzLmcrr0P4U1ycMFy/Za9m7tht5ZF73rH6PSJIRRsNKjEoeea15b/Gved/stXZNewW/8Rc/3LhrMUNIQp6l0FohjOJ65oN3zOEV1/5rDIYkxp1tg//nvxgBAUFpACHhR/7FCGubGtKlMN/P/vzzJAwjKJUjzzNId0/mBgBSXJ/sXTPlQkZrS//hKgaXnZEDwYYoaV1ZwTIzdG6gc1WaGQyHfSTJ0DnZGAeMSChtHEVdVA5Wjteo2VrqBsL+FEJmYjcPO895kkG5oCGyKzECyVxlJohbP/TEU8/8MRs6gfAA1J3ugcBjWrxPC/dvhkL+MNvHSWJUCUBGURQDGLznI9/+f+nMzX5nluWaGcK4IIdCzENkOW5M1eST5xkIEjIMyqarDKynuzLaCc2Ei2NXDolTMFpDCgGd59jb20Gvvw/N2to+pplVvycjaNIYDPeRJApKKbxx6WWHolDNBaSgMBAThoMB8jQFfQtfu+loiNFwCDBVdl3FcYONzdZK4cqll6G0FQWnqQtCMWS5xobqaF+JJFqtgTYOOXLPXaVuJ/6iEHDLMSpwMkOuVU/g0pEY5aKtoLto1BE5dmiRndxMuZ1pIKp+AW24ojsYJ6Qmh56XhXlRwFOFRHKt/c91JLeBhhX79jn9PPEzVX/nfwbhnvMExPgw1HjSdkUBKmWI2fkFm61AAv1eD6+8/CKCIESe5yACnnvufVBZVtorVqhegTCb+rgbS1tZWJgvbSA77Y4XWjS5oJy0v8mFp6O2pSk++vFPIghCMBu0Ox28+OKX0dvfK993bn4BUoblwute43Jf4+cdkwIIMB7ly6fVcEPBUZ5ftaJ7POfMR9MN19F59tJyi89iz41CE+B3vbxFIur+eSg7UVUR7n8P7Tpf7CHZqIlRXWeJ3fUPu/gy3mK7LO6NW8yZKulaGwu8mJKqoTAc9Dx6jnf9NzoOPPF41alllUdOHfmvF/v2udYaJGzIX55mkO65MT4a7XUUjd/lMNVrsCGBn3spB5QrQg3jV1/My+N4//uzaDmYEcgAWZZaQwUpoLSp7ife/baO1nsLFve5uMhoEMLex2CcaUHJGbJZDmysw5qwXvDF5+j3e8i1o7Ay2y45AGHFAPZ+KwhC2vt0AIkgiCDI6sqEQ9pBqB8Jo0FkrNsN1xZ4gtlwp7Pw584+8sRHAeQeZUZMCIOcZKyBRiE/fWAqTn23u8hMKuabKHtZtGdZNnr/hz/6vXMLC/+V0azJQGgBhJJc0U6ld7SUEqEQkJAgSe7moexNUVvBTVGM5ZmlYAghoLT1iYW2/rQilDBaYTAYQakMYRTB5BpZrpyIzFkZZjnSVEOGMS6//CWkaWI7AAXizlxzZRgNB8iy5FsOaZ8kyEudo0KnPWNvrD7CTARBEsloiCuXX8Uj559Gng4hZO51U4CGY17p4uK5vUE09aK+s0rhylnszxFpmRopoqV7HXtBOAd7CZgJf1MTsAqbBMiNFPSmyK9EPDVAE74vm3raJBtMHpeiyBVU8rVJTLgamcb2Twfsr+ZNfr/bMWC0wsL8ImY6MxiOhmBm3Lh+FRsbdyxqrQ0eeuQ8jp/4PO7eWYcMgqoI9oKviufGMIJA4tLrr+Pjn/xOZ/9o0ybb7XYZrNTMzjlofzXrUO/QpWmKcw88iGff8z4IYQWoW1ubuPLG5bL13+nMYH5u0dIMvg7j578mSktFRwlohpQWqzLvmNe9D32At6LnHP5ZPCd2LtxnqPwb8vdJjJrtOerXXd2Zkav3nfA3VtjM9bGqWV7W912cFxDO7tFtR57LDAlCfzCAVmY8K6n5vDEWprRRpZJ7z4XbLVfjZ7jSuQqui6uNUhDCosZJmmAuiqrAJW66ZE2K6Kyfu6Gsr5QCWRTn/uG+9/7K30uJtJ/YghuiLJhL/VB576y+b3X+2Y2spTJX5zA5v3ftFjxU0SPtnFqZNwAEoxlsNEaDPma783Zh4exLa9C2O1jGzbuCXYdAc9nBFQW9TwjAKEjI0l9eQEBzvT0rpGyvLC/93++OTv3A6ObNDVQBTXRAu2tSiipNLSKniPu7mSIjDuG3T2w/xXEcZVmWPvTQYw8tLqz+BSmDyLC2XTav7Vms+oNAVNZkZC/wILRhLzIgBIGwccpCIHDFdZqnyPLU" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "PvIT74F69NsBYgilIb74/8Zg/XWk1EEy7CNNM8jC4IBNxRPXDCEker09HDlyHOQh3mWmn0cJLJ8fNBZeSBl8NxzCAdtx3W0nT5GMLIf8yOox3L29BpuPyLbrzZ741wBbm1tAFKE9MwO10gJCW0b9tM7wMypF7NxaOgDOyhB/IIzxFAVgAL9dRPhXm5sYphnSZASj2SadFraRxlHDBJUhaitHjuLWzatIkhGiKERFXwXgFjqMKv21kM4K5yrDALI8rbZhBXb6OnaptEJatkvOxv7eOJt3Abto8y0h2XV1BIF0FdZmy33WEAiizsz3LnRXfmG3v3nH1USmUTPxBIcZ4WW/4QC3mSkiPy3c78vD/aDWziTFtMyyjNvtuaXZ2aXfJyTFRkExQJaewgAbMNmYaOG8Z0k6wUggIQJpW/QysBeGsKIhkysbdiEEZBCDCdBZjkzn5UoaxnLaWFi1uzEGxl1kgmS5kidLiKutcZVWjgdXtbJLBxNHyyBmdwOePt7xFrgTjtnjgJotJLt4ciIBlaeltqE24xQWXlQa/NvJu1YsNLbDfW73LtkfO3rGzvYWXr/4KnZ3t3Hs2Ek8ev5JLK0chRACg1Efu7vbMFq7c10gCCVa7S4ePv8kHnj4PHY27+K1V7+KG9evodfv4ZGHH8PC4iKU1pX845tw/N7K/pgZgZDY3trG5UsHjX3Pjb0Bu45iGEeY6c7i6NETMGywcWcdX33hN3Hz+lX0ez088shjmF9ctBSL6TleCU1dR5UZ6PX2EEYhFheXreVvniEIQq8YQ51+x0C/3wcLgRAG4X/4B2gvnkO4+gDMuY+gf+l9wOXPAE9+P9CZBWkg+fK/w+jXfwoZhTBq04FA5OgbXNJDS3BWEPb2dnHy1DnMzS2g39/HaDRAtztnAauCBl36l3sLm3KRYypL4q9hO2aGlAL9QQ9pmmBubgFxFGN/f8/Ne8ZR0QuhZ5VWnqQp9rSGml8BYjtHb/d6uJH00XZ2jQbAr2UpslYX/8PqCbAxmGPGzs4OMmYEJEHCCXiLY+AoRQQgT1OMRkPMLy4jCCLs7+9hdnbeLW7YCX6ppPOAKuNLQdKi5M5oAgT7fmS78VmeuY66DXLyFzIEAgcC0AytbGeGDJdp7NUiyW7r7DSK+SnQSuk4Cp5aPr7ykd1Lm/8yy7IYlhF/WCiTn6R6GGVmWrxPC/d7WkD6VBk0/l8c4ONuzpw581grbn27UrkBKBDuRsXKWC46EZTKbYy0C1MpoIZQBmBjRSRhEECSgAlssqm1+rPJbMrYNpcoxagusc3Y10QgofLc+YBb3rzSCkAhOq2QHYZLVSsjsn2IgSsf3JJfPX3gndedle3v4gZdou7OXsyeV3rctsv/f64f22+l7YQQuHvnNi699gqS0QiPnn8KTz/7fmRZivX1WxgNB+DCas0TolrruU2QkOh0ujhy9Cg+9snvwVe++Ou4/PoreOmrX8Ejj5zHyrFjNnq8uWiaHg8IIXDn7jouXXwVqT/2uRv7wcDa2pWNeSqt87aFgCCB9swMjh8/hU98x+/EF37z13D9yiV81Y396rFjMNOxd3Ar12as0WiEKG5BBiGG/b41ACkAmoqKXRjLAMQlQJCTRHbjZfB//HHM/d6/Dgol8qf/ELJoFTPnngYUoHfXsfuLfw8mN5CBdh7jVIUylfVzVbwTCGmaIM8zzHRnsbu7jTxXbj1SLTzgI/AlNush7m9lO5eJkqscSinMzM4hSVJkWQIpg9LLnqj67OSSzOEsnP1yoTcaYW17G20nuJYAUmPQWorBJCCIcSPLHI+cSg46ewuoqiq1tpPDQR+tdhtRHGM0GtXmbTfh2/JdCICkdw3ZYCjD2unfbLhSIAGtnYW0EBbY88ZHEmAN8Nz54ZJTpSSY3HXgydXY9mQpyTLsVf/MLDrt7vd3u91f7vf7W6420g3EXTRQdzrE131aeUwL968JeRcTApiadpAEIJpdXPyjJEiyKXpywlJWHO+cJFyRbFX9giWEqE5PEQRgZVw6qk09BBOEYBgmh5qbyrZLW06jAEMZAxISRuVg1pBCWG9WpcC6QB7qrUJiS6chaT9AFfzkLkviaiKd4FowfbwDMUxFol2NU1gV88z25s1FHHUxmTcRurHVQOP1cvY+5G/eZftjWCF4b38fly9dRJKMcOHJZ3H+iWdx9+5tbG9tIAwCdNotdGY6VnciqIxGN4ahtcJgMEQy6uON13exvLSKZ97zAYRRhFdf/gquXrmMdqeDmdlZcIH+fpOM31vanzEQMkCv38cbr19CetDYdyaMvWEoo5FnOUZpgmQ4wMXXXsKR1eN437d9FK1WCxdf+SquXrmMTjH2TXH2t8g5Xrxefn+uuB0qzxCEIWQgkasqnA/g0ma8eMuCqmIYLqEbEK1ZDL/4rxA++AF03v99CI8+jPDow4BiQBrs//zfAe/fhQhbZbFOxBP2V1BBUAYCqlwhbrVhjLbGB8UvBR1QgDdLOfYSPevfu1r0NHrnpU+9fdGCYhpxqwVt8pq95KRxEa6QZza1avJoFOHxuI1Y2K7FgpR4fnYeP7R8BGQ0RobxY1vrSLRB5Drek8alRN4Z0EpBCmltmvOsMmZxn9+6MJJbWGjrl+9qAxA7ga3lq0tpE1Y1K0gpSmGqBEO7RQSk/X/lflfi4EKM0dKZCHpyB14ao42M28+unjz7vv5rl34ByISXqDqJwYAD0Heeou7Twv3NOskQJocFjNk/Fq+ff+TJh6UMvktrBXLqHyFFuTtyqLhi2NTUogXqbibKaAQFN03bQAZryWQss5kEGC7CmKmMTzbaKsDtezGUMo4SE0ApBaOVRf1hqTI1cMapyuFFpFs0gUokt7hmrXhoeqK802el7xZDZavSQ4U9W8/SH9iz0hvTs5Xx5Q0NXC22e8J278L9AUCmcly+fBGDQQ8PP3IBjzz+FK5fewPDYQ+LCwuY7XatABwef9ghckICgZRotVow2mC/18fW1h0k6QiPPf4M0jTBG6+/itdfv4jHn3wKoQjKTtY3w/i9lf0JIZDrHJcvvTp57OcXMDvrxr6Efm0xRoIQCYEoDNHtzpRjf/fOGkaDAR5/4jnkWXb/Y/9NfI6zV8iXYw9GlmfI8xyz7S6CIHSuYCgDgZprgUlAPkODwhZ6v/A/Ijz7XoRHToBTBdEOMPj8zyK7+MtAKeTke++vWKuw1XF1OjNgZmR5brNGqFmPUwXC1xhCdqNyO098Xo7RpO08Oo3RBnmaghlod2ag3cKm9EyZ8D38cKpyfcqMHz56Ej987NTYwtUwYz1P8ddvXcfP7O1gXkrP337yWBUPpXIEYYgwijHo7yHPMoRxu+Sr29uV5bNzCWK7utclYjEZSGm7VkXAVgH0BDKAypUF7xwyb7sDAJNBICKwVK47w7CafgaMpc4GENAw41U0EbHR6LQ7fxTI/hOAzKuZjIe4Sz+G4BCkfYq6YxrA9GYClrhRwIsJPxSGYQgg6cwv/slAiolBGEQ26IBgbRaVykDsklOFAImg9OeGU4ZTeZMjGG2gtPVaVcYW6qwNjDJVOISBS0MFZBhZy0knQgG7pLci7IHZFvNc+cdWUcbshS/VPaynYu9vRJR5cS5QKRKiMtjEIWMuTIWL41x4YpcwThVVXRxLqrXLeexnbLt32f7YGARCYu3mDWxtbmBl9RguPP0eG2W+t4vlpWXMzc25zpZyScTaagqYy+cWEbS89/m5LpaXlrG3u4X19Zt44un3YuXIUWxt3sWdtVuQgY0X/2YYv7eyP0uRCXBr0tjv27FfWJj3xIs82TLFQz8XFmaxsryM3d1NrN9ujv3Nw8f+m/UcL7ZzHVqCKR0/lLP8K5xiCgDA0mV4YoDRmKc+E1glELOroCAGG4u2sgFEdwUg6TQ497e/8gdWWF84NxmlbOe30FWVgUJcFo5FspPlW7tvWRgoFIueRnppbbvS3sg4pxSDXNvCNApjGMPlPfSg78GuUK/OWftIlEIvy9DP" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "Mz3fff0BzKGMam0TqlxxUajKKikvQDD8zp+/qNde5OMVOF+xHrNqBhOxst55PLz3Hcxmc1SzxZizF5WRvPcoqwrvvPc+lDYJjnZ87PmKvYcuDD737vsoinIEMZJML7+aLVFVM9y/++3URmuDajY7Xt+X7lO5z4FExtLxqSIvB2IGDPPpqKdBO7Jtazx6+Ai73RbO93AYDdbBGZ6VQlGWqGZVMs5rmhZN3cBHmVbFjNVyifl8AVIqJE29g+sCVKbrOjw+P8fmcg0hgSkMyqqALkxQ2YtIha5pYcWBGChnBW7fvoXlagkwUCiNQheRj0qobYDPrNebNLa10ahmFXOY13+8KOarJE6/J1F8TUyKlwmX0a+IFOQ0SD+knclx1/leZ92M4D2YuJpVOF2tsN5cYL3ZQbMG6dBcs8Zuu8Hd1sKJg+ZgMkCKUWoDSJBR2tU7eOewWq2gTLgsulBBq1ZrqPkiYLQolHaaukEtgS2NmKUoI8O+aRp01ke1GwYrDe8InQsKN+I8WHEgY8QijBePznbY7jaYzWYoi1kmlZfvoCUV+GUSeFPCvGfvCq7s0CWzTj1i219O1qQsS7RVhd12G7RqxaNtayhtIilMrsoUZgtqjwMfyxnKpF1OMrvaHzIs68jynLPsDg0ReD+elFZZ6ZUGMHs/mDPZPvFhgj7cn+TSw9lx04SL8cnP99D1g0fkp0jUB5dAlioqOC/5IY/3u2O38efbTvabvU4u6UFT2E/c7gWfbw8HXCxWaJsGrBQuzh/h4vQhbt15C3e/+83k7AkZjLOc9zg9vYXu3c/jO9/68DjZHFp8mfDO5z6P5clpgLswZxjpMBCYNW7feROPzx/i4vEjaB3caRfL5avgQfNarx9JQjgmKUK2fFAly13VSWg0zcsUyxjVpzlXCYhQwa5r0TRNEPqgOBd64PxxcCvu/RNIqRBbSbgHxXvUu6CeVs3nIA7wKqUddvUOTAqz2QzeRRQBE+qmgY/KfNY5MDGqeQXXtdjudvDeoetagDW0LuCcoGu6pFrDSoMJIPFJ98xZG9X+CCDGYjHHyfKEHpw/9N7J21qr2wC++QRFGbxqRkz6FTBf2ndB1DUBfVmdLH5xu7tEURQoVAUvNpZ8QolPGwNNBgChcxYFCtTtLmC5igqFNlgsVigrHeAsbQwsyKNzHcCE7a5G2wXXVAigOATxzAwWhhOLtm6CXGRRgRRjuVgEq/SuA7NCWVTwFDKsXjwuzi8GnWwJ5WCtw+D3rYd1HertFl3b4uSEURQmw+dGaHAGV8/Ru6MgXjLYzAgLP92nHyfel/mYz5cBKhXZ+M62sG2DoqxGgRUNnhspwrn6Wi/BOH0tU6qZvoZp7J5h0XNXnOy39x4XD85TikKutUEKkoonJydxobnaX+9MOvIBy6XZn+X57umPOZSBrW3BIHgBtNZYzBfBcZyHzwvFc5ZB6zhKHye00XNvhz3tBi4amJ5Bu1fgfCm6QpZFidlsgc1uDaUUPvrONzCbL3F2+008fPBRWBRovHnz3uONt96Bsxbf++63jnCOPYHf5959H2+++XYIarLrJ5l08K3bb6JtW3z03W8GbXfvMZsvUFWzI3zslci4j1g6YY3PYICST+kjgemcz4TcBiN3tgBJkF8MQVeZ5msRD3GA7eoAnVIMrRiL5QoEwWazQdPYJLggEgLoi8tLePEpQcJsAB3kgMV7dJ0NkFEK5NSiUjg9OcF2t8WuaaGURlnN4L1AKULbtbh3/wG8b9NxGa1RGIO6aWBtF/mHLYwpoLWCdzGR5IOr/GKx/MnLy/P/OQ55hUBWpWucVF8JOUj9kkyWDhFUc73MKUEg/GitKl39mCeBUoYZGrttjbvdA4iT5PBb6ODo5mzMZjcNrDgsWMMoDaUY89kcu10DIo/FfB7Kh8bA6FDuqbc1RByIFZgIs2oGbRR2dQPXeDixkI5QmGAnvKt30fY3yiIVBjoGECICiTtGRmBFK21wenqCpunw2J2DLMNEt7CmaaJVrxnKXR5DFj5qaLtY0urJqh4CIoH4QZt7yKjRlQz88fFyDU/m8yUuLx6n4KKuN1BaBwhVng2dZC1HGcyP2Q7J4KgvkfcLASe33f61nghYVhX+0L/5h1EUJsh/JazkQBQMCmACpQPb/+//V38Hza6OMn45hKUfz1nU1qPbiaKu97M733G7AaK0224GyVQRzGYLsFLwIiAPeBpgRZIlpWTiBP7S22VB8TNp9zLPt69EApgvVmiaBtZZONvh29/8Gr74lR/CYrHCZnMBVhoUYRsp++gc3n738/De4Xvf/XbKFh9x7Q5vv/Me3nr73QBjiCaA1JMYieG9xXJxirKq8PXf/pewtgVRSDItl6tj0P6KBO6jDHsmJxxgJVF7iYN7KstA1ffEUBJd2WM2kDwFs8Y4A7e2C5rp0SgJIJjCxOSNg3OBo8cc1IVEPJRiMFNSHSpnVYBihl042qaB8y7O7wLFGtVsFlT7dlu4zqJtOyglKGcaxIT1+hJNE4Q/lDIoqxBfWecg4uG9he1ijMaE5WKJ5XKBxxePcXFxAdYGhiIGH4LNZhuIsd4RgcCsfzeAvwSgmeDc+x+7J0bNTZloUrt8IUG9foVgMnxAs32ccbe2ZKU+UGrI6pEwmroF4GGMBmvGfD7H2eoU5xdrNM0OrAhGFFgA7xwuLh6jbmo458EUMFuKCSSCznbwEDR1A6Z+IWfMF3NoVmibDooVynIWhjkTvAjWm21GeJOwQywMnHdo27D7q+saWikUSoGtQ9d2sLaDdwKtNLjiBIlpmxriHYqyhLhMCiZqt/fBu8cgM0ORICJZtn3Avee2C3Isd74SkJkZ2rJB09Qp6Kh3a8wXp9FZN1f9kZGyQN++V2EZAuebtosyiIm/LNFCWrJ2uatpUMB5+5138L/6t/4ImqYBT6E22agqigL/+V//FbRtk8jRlPWbxjJJBl/Jsq+EZ3y+w3vMDO896t16cDkWj7KYoaxmCULWZ7Akw5NQ0jmmyfNju2fVjmiQxVKKsFgt8fj8ERQztusLfO8738DnPv9FdF2Hrq3BrAbzr5g5Fu/xuXffh+0s7t//6LUO3okI1nZ48+3P4XPvvR8hcZwVtSJPwDmU5Qwnt9/A9771NWzjxgjisVyujhugV0gTaAQW7CGyNLirSixnUcCPpA0zx6CdZBKOxZJY09boug7OWoAJhTHQymCxWEIrxsXlJZzzQWK7r/eL4OLiAhThar2eez/GvLdwzqLe1VBawRQGSmvM5xV2IqAmQGk4qkEppdBZi912GzchgIgNcBvigLd3HtZ5dLYJsRNrdK1F07ZB1jeaPQlVg1gHHLpO4L0jZoJS+ocncpC8J+70k+eHAvbPLFRGJuox10lEJqfU7ELKu++++5PMmCmloJVOwvvetehsB1YzKCiACC4O5N6NTysdTTo0hIB6twErE6QiCVjM52BSWG+3cF0H8Q4OFPBWIKzXa2g26KwNagdsognToHta73ZQyqAoC2hWWCzmEBE8fPgIpBTKsoojgGCtw/njwLzuFTiYGMoEFnXnW1xeXkDvDFYnp5AQoo+ALklhTyaQmSQGP4EiX8G9Hx8ve0FdLJZh8xYnPOcs6nqN+fwkwTqmpWzaU97+OK+lwZEFTZLBWPrn/W9nHf7sn/5TeOONN/D93/+DaOo6kmyHrrwLJMHf/M1fx5/5038KztlIwsaV/hLPYiQRSePzfobnK9n57rabcC9HRQRWGvPFEiwEF9PSnFPER9AOShbkQgKWY7vn1U4EqMoZmrLGtt5CKYVH9z9CNZvjzptv4/7d70Q9aMaY0RAe73/hi1Ba4/7d717hdLwu2VnvBe+883l87r33k6PxVApYovTj7TfewcMHH+Hh/Y/ChshFiMzsCJF5lcyYaMJPGXNXhpJa2gz3Vc69rukB/OitwFobpBXrGkKBWKpYDUF6oBYGiDAC3t6LwHctxAlIEwjBuXSxXMA5FxVpLAQCL+FvWdvi4vFl" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "hCGMA2JMaNqmEGG0UJcpXKNE/R5HhnnujE+jys1aTbG7x8c5eXVaVFky7h7uYGARQlSDEDkYwjwqY2EMneq66rqGMQbXV1fInPH6dYC1Fs1qVZrASg64ffPmROJiC56SWSVBKQaVz9Q1mqadkZKTZs55D+c9hAVD36FtVz/6kSRBL9JlB+skLXCRQiryNlb79Dg55u8sRpipsPoJAuuMGmuIC0c/aDT6tHCXBTpzLnKYUoArn0316fk05VHpc+qzKMlJR526XRbYNHfxiAgJaS4E3tJr54VkRt6hLZfvInmQJzhwWAjC0wUR9VJMcCmU7sd+3BJWcOl9oRe+f5/yOP6B3hf5gT6jvNB/veu9wsuQDc/lGEzRwtPTS1pdi9GudWZNhjzaXlRSIySz5+RIsxHAMiJbncS5oxjfo6TYGlP+jUBSLsmWBokzrNXU8Zy4YCK12w7RrmbgDOcsKm8AUXmGiCBz1Knh3BhSwywYMIbLOnvUvU/a9TMvf/ldjv+9OP7kOJYSIPjjLNhzVvKbcJ7fB+2oVwAKwSUrMMI6V7TpMjfciDT0qGnaYhpWTnuMKrGxJdStqWusN2v0/YBD182uhOkedzgc5iAlLaQJ1lQzGx1QcEVKCU27gqkqVL7CZrPB48MDQoyoqkbpReWz6noNUzpOUlR/b61DCEHTYEsTslmtYMQUGmpW75chRVxPZDaBktdShjGEmBnOGWw3V4gp4vFxB9hUpjS66RvjiLvbWwwh6DlMFmxUt5pL7SXCiGGELThw7zy++vqGHh52CMPw88a7V4fj1blUjeCHmh3aT6hrN0903M2Fzrsvrl1arTf/Sbte/8eb7SZ75+2hO4BEte3eFlOGIQ0QSgnOqXmi8Q7bqy2cr4qTOiKO09jJz1jGoR9m86g1yryd/i5nlaAQ6Y5stVqV8IKMGCZdsu4cyRjEoMSXEOPcldVuttVQCwbGrkMII4xzMKQXWNM26LtuvrCsPTqbY2SMcZxXM2ssVqsV6rrS3XAI88Xl3JH4Mo4jxrGEN1k30wBQfAKhsL/JGLSrFl9//TUAzHIhAsE63RHHlDAMA4YhzFr3icaTcwZnnXz82AyrUjpZJNPUQ4tvU4gIQuXvypiZiuTqreOgo0KUhFGS441EG+EZISSlApTPY0pzCzEipjB3LQxolr5kzougTZlDMGQRrKLa+ZKCR1N7n/Vmnc66cGU0PnXtpu66nELkj4VD+pCeAV1IJaILglU+q1jOi0E6S7hcuh/tWVzpT+24594Xs2js/FDH/RDvi/kMPqOn3is586ctNWj83e7jl/p2fHadLkoGIYGFVamAZi3Pa5t+nJNjVgArJ6bzyS9Dk/BPb4zquRFCogwDc2x0ECBEit0rAbnChXs0G1Uxpy0zZxhrTgyqZkYPTyqdae09W4dpsQ5PJlehOWDwdL1ewAV+ZA2kYehn0skkb62qCl9//TWc8+iHfpZiGqsEOGYlyIQwzs01W/JnUEyqMUV03eHYOZ/oMzmj6/sigfFz7aHFa0TmVCRZBm3TYL3RJmBKCSEpzlEDurThmXNGPwxFJlqkMMbOeOkQIlLOMFaf483NNdq2xRDG0rQkWEtlUkCqDBhG5EJZM4bgrC18eCCnEcPQa9p9UTZs1ms4Y7E/dPp4RqcVqqEGxjAipVgCiQXeW2y3G1hjMZbkVylyHTIGQgDnTIeuSwzxfez+i9APf1Tk3OdUGT6bZ1+Sx8jHdvTYTyiTwYVEVLvAEp/JZZgssL169ep/K2T+QRhG6rqOctZCw3lXdvVTQcKFjqJFUdM2+Pqrb2aGubVOQyXIlC44ly72dJKoRn21asFyxACNo5o+pxGRsxZDGJFzUk2VdQVHVHaAhU1qoAzR9XqNVduqpjlqgc0g7VYUjFLfdaq9nzcQriC5FNk3dD1SjrOk5dXNK1jnz0ZObkZEDYPijaYF0TmL9brRbgezIqT6HkSAr7y+J97rRRLCPC6z1hUJiCCV56+bGINV2+Lq6gpEhK7rdNPk/Y9K8y6FATvRCiY5pSwoKkKnI96J4vjWcaVTQTTHCwDMMw0GBvBWcZpk1TicciqJd6bclKmw1ks/fOrci5JlKAmSaNqpEZXDJDASqdeBuCQ35lMSzBS8tETUzcU6L2qOfGHJ+c5LSr4g+r3053MHGp3pCJ5yqv3UjzN4y3xwUSz9OR33fbwv8pl8RpfO3XNt2FPn/kdAofDCCJtOi/qMDDZc1rXTICkzVfkzRKgkRkJNqwYoQU9legyBZIZIAlnVQ6ss5qgpl6JxBpUCvcANINoMo4Islml9K74qLNfXIntZrsPHoEw6pXadrdcnx9GxQz9vHD57f5XMxXIKiogeesU/KjFGi9xUtNe0aP4sO/VTM27ysr169QrW2tLYU5qYLXpz7eyrl23iuat85nj/1ubfWPj/FutVi+32CuMYEGJQT5/1cF4bl5M2XEoYFIE0z6au1YNVfIQ5Rjhfzc9FJwmjPr9S4xgyJZVXTavCE4ZS5TPeKeIxZ5XJCDTh10ADCbu+m43XtjDuSVT+lWNCDMN8z63qGtc3N0gpox973ayaqeDXc7rve8SU2OjN+9/Frvv/8ukdlJ+RyeCJthd9jh335wyp9olO+9KYiraqvlpttv8HkPlZjklSTDRp1L13eHX9FaqqQkzqhs4pwpCZjZSxpJmmpBqtymnnGcVFD87o+k6Zt8Zhs1lju71CLieL6s+LBpzUNDj0ykmfNHiTyUPHggXxGIKe7ESo6ga19zh0yizVYt+WRUUjf8cQyoImMKRBA3VTIwYNV0ixGE+tK8bYiBBGxKIzV1SXm9M2RZQ+w8JlbNbg5uYVnLNqOhU1Etmic5tPzBjnj8x7j6qqimFKlHVajC3WWviqwmq1wtD3iFGLSRE5Jsp+5kZUmRCIcop+nPJRlpixSbv+9HHaZp82WxOGbYwJDIG1KpuyziCWjVMqfHRLVp8DT3x3nWBI5vnnc8G+ZRZk4ZITqShHIXXQU+KTOoOKgW1pMF1SYGbHKp1p1OW7JhTSBcj5+wjc6YXr2U/9uHxBL3EJGP9UGNQPcZz9Ad6/H9tnThcE7ufsS/PdNfOyMLzakuGQBWSoRFXpGmCWP2NRUpBoB96CkEsqg3a/7YlpfdKZc5EUkCjjfSKpGSLldHMuxTuDhIpHDMeEZxIYsm9TNPXBsKjDF/6jy+v1peOOjRX6EcjeCatVg7qqMI6D6saNnbNitBk3zh11FNPpJI2dkM7qZZP5363W6xMv21HXvghvinHeRLVtg6ur6/J4Ck7QBqUrRJusKO1hgngURYGx87kUU0CKI6iYaa+urrFarVSCW2qqqUNPhubnx6yTHmMt6qrSTrcIOCcMQ1fkOtp4rZsWBGAcBwD6uoz15bGNNknHEcYoAtOSxfX2GkSEIfSQxIg5Q0jzeiak6dAPiDmXc0Y3FVJky8KCHIOWjs7t+u7wX4nIcHrlXUyJkGes6p+NVObSCmYuFPC0KNQvyGQUbFu37c+3Vzf/aU7sJTNiCCQQGONQ+QrX11cgA/TDCFtwSc55WG9VEpiTavKmNNOmxWa1KcxrpcKEYQBZRRVNXdN+6EsBTDP7fNrWxyk0yWjxv9lssNls5gSzSWZzlM+M6IcBIabiti6R0cZCctYEzL5HCKPKZJzDdr2Gc64EFIgGQZW01umiUiyjatK8d1iv13P6WYxRXxdNJg5dEPXiV+auK4aROUCh4JnIGJhCwPnqq6900SjymYm4Y92x2J+JO2TKCBMnZpPPsnDn4xhZT0yDY/g4TSrPuch993Eygw2YGRwTYlanelVNJCJCTIxcNpmuvPccgcQCKwDT1KmSYikVdbwXh+ukQM1gcNKbH2LRsC6uuKloT0UrM78WotMEHf6Qff95cZkWl3haXOL5rD2YF0tAOsPfLiPq33Wc/YGOM5/ouHN+pjkBAh6X5qW08nM57vt8/5abG/MjPTfsGY9/+dpozm99ZyH/VDrKomyQM6XP0dgq" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "+OabN+i6jkksZ89LCwVnrh4AcaIze7SXi4c3JPWmUXfmm8260WJq8mvtqAP8PfWmoBRzWLfbzRkKKp4loWqUzCM2pr6Ifk+LdAWFDb8h8IUvmvaLiwts1ms4v8AtAcgZ2hp0nUEpgJsWzI6nIyhZivMOUGxIzSkyzjOnNn7brDfIyJinO45CVpbRjy+K5qNHinZSOefr29v3/7b34Ufyhc+ZUR8jyqQHElGfKto/ha38WrC/Hq/H6/EpBfxjjbnn7jP0iMH1pY+hkWZSSjcppd8chvW/AGSJwH7oZ+XHP1wqLT43yWfOGTFlZBToUoBSmHi2v4AiQow89S6lwGpbozngHXujFEE8bkqAE/zrvHTOuYBVuLi4wGq9wjJPTKxRJJ46Xk9ntzSPXm2e9X3fCC5cZE8CruAG3ziOACAeLdU60rXYZ655ONs89NjtdtBaS1EcOMCykmKkCz/Py1m9clrvec3nRmQzpG62OBwOkjJ7SoStm44QAhtcq9FWKXSdZTltDY1cFoTgzp7XAGNMK/Z1g3yohu72Z/QZay12ux36oYcX9j6DMtDqH++D8PA5nVYb9VGibcoRUUysIMIwDnhz+QZUCu6W5bTTFLRlihF3xyNcCNU5CGs7BmWUjCLvGev503+2LO5X5cSMz0hlflCFOx4wpap7XfZzjXvZbA7/2uXl5e8yxuJ4PBlSleWueo3S9T7wi6o4JXSzXkMZhRQyYo6soQaBjJIdHcEFiTIm3UgxnPoJpBwxLxOKGEHXmzU2uy0UERNmBFtkJKk1Rk7Qqt3qtrPV6ky2soiuq46PNlit1u2ENoJjrCdFjBHOnYpspRTW6xW6rmdNV4pYFtc4rbxZkcQ0GefU3fW5fMbLdKF2AC4uLmQqUEMN0IIXUspNy1857+Yjqg7vlGtRT8QYq91u1zYdWsaAWvPnU844OiHdyOMaViNW44icCkKKCE6oLzI9UfX75hk5iPaw558ZPHNgg2j4lGJW/cXFAeNqjUV+Vq16VeH35DhPwnN3IGOhsnoGplAv23zWCPqIIEOAWu7urv/YPE+/ppS6r2t/SsN+34wan0lXe4we80UX+evxerwer8cLZTPlgeK9PEGieWgS/5BhlZ6oJ7qcw//PmB5a2198/PHmM5vdva/Kp8ojUwGyBnIWvF8ApOgcVyvsdlvMy4ylpYFaNo8iM/3E8YS3KIImwmq9wWpcIeeEmJl0kmPijBatQOBk1eOyCOXN8BpXO+qiECgxQxklHXXOW2Gee/qoE18Ke/RORDk0SUuts0/NuCJrscXhsD/lrRCdfQ+1GqE24wBGQddAxihkuBACtKSl17e9cupr87Ry1E8Nvoq4Zvb6er1uUp0q/ambBOfYW3h/UlCDrhgCMp3luxjsdlsopZshVWsN0la48gXLzJkvWinkDBjL4U3GsHogeQaYVCKMktN0nmf4EHhjpjnOi9+vglSALOqLQoT9bo3dxU7CpTzjqKGRS/mb3i3/uZyFz0llniLCfdKabr6nmwM9UfiXEDC8e/cBQCkpJaojEViCLgqZWCedBf6viTDYLfaHCzi/ICzXUMWg64iNnsSJYu/ef8BpA1nQ2Q7GmnZS+nmBWxYOB+r44yR6OMKJD0+crIAigUXMFuUTb71eYxxHXF9fI6WljXO46C+4ubnFNM1CsyEQ6VNMc2YTh/ese+/7EcYYrNcbaK1aoczjKS5UU0q4urpuiEUe9RhY26GU1FLbnFtgbQelhraLZzd0lg78eO7sx7J4lJIaC7/ve2y3GxyPE47HY3Ov1yCIuhFZlqWN0kj05DEmFGRECZUYhh7GdBiHEZv1mvFRQUaGJUNpRlLd3t6wOTkwzrHrNIbVgJgzgl8kkVW4+DSiyI2Co5h5WKmVBpQCEiGVCASFUAJUIahIT/SAyhle5vEmUymgEG7//LIc/zovMHl5oGB/TON+X8+enwhXyp8pjXkt4l+P1+P1wCcErj1Hk8kPFOH3qRh07wYa7zUEwxOd9gf+KHt19eHPf/PN5e/U2v6hUh67r1Xvvvn4YddHQwClAtIJMRdQKixhKRkd2AAaQsTiFhRkkNLN1AoJPIwhoOQEQz1032Ncjxi6AbNMtYdhlEKWgAzc3d5Kl0dkB4ow9D2ngHuP6Dnh0xAXxEklmdSXJpft++Gj58Md9dSKZWMMDoc9QvC4urppjcD65J1zePv2LUKIbSpvjGpdfVYHRITg0HWDqA167Hbb5puztmtd/VKoce85Yb602oSIWoAUby5iM/Wy5IcaWKPruiolP5MFuVa0Eyns92wgvrq6RoyxSXKZ6BLx4cMV11eSol6UhhV6T8lZ6qAFJVkYY2HtgN12i2WacZxm2K7nfRkUrNYIzuOdfwclNRtiRt9ZdD2bfZ33yGlBjgmKmAXvQ0QfEkpgRx4pjUIGtKj+3kZVfcLkCj8pqgw9onNXT1Bl7mMhy7hd/Q9STP81cQYTBPB/2O5hjYZPCTkVlBSZCy4GAiIFN3uUEgHNKElttbxahJzPgxL4JGvRvc5J2A8jn0hrxihNC+KZY9sYI07p0qKAnVvEkMFu4mEYmomj6smrgZSJNaEVvMYYbDYbDBLdmxIbOXKWoAEp6L0P3+mo15MXKNKlL8008uYNa+CYqpPPDCpsSOWOumtvl9Y8tagXYYw8Djw95w6bzVrkQu6Ej9KnhNTz51UnBev1GiEnBBlHpRShzr8nBiyO6T4krNsaBpUBuHlCDAFKM892v9th6PkmyehHTtXVRMhEWOYZ0/HI4yrKUJpRVoYUQinIySNGDwUNo7snLp10do3lh64z6baH/+zdu7f/rphR/RO0mPACWUx8JFjptWh/PV6P1+OH2IF/DvVYPkNDr+4XOqUUBeTi/fx3+mH7X1eK9g//7PJ0v1E33QNKFsW7NP+yZLTEwJN8XTihc7NZY7fZMgoxyTpWEpQybX0OIWCa2aiotIKqnWxwYKP37N9SIs09XFxgvVrjWIMGFWfPWGM46bvS4UppXem+76GUlvW55q2cPHWbzRYxslb+pCc3LSSSPXonYMQ4DhIaWZpstxbGSrCQ8cz4Wn9m7cgTUZO3VknvdnuSz4RQ5TMngAbLZ9i/Vw2lHIZpBF3Jj58fh4XW3AwlUpimY1M8nCekVmluUwf0FrvdHtYY+BgRYkSS7j5pzfLgyJuzlBJyyaL1F7R0zkzGCw5FERQx2efNN2+45hP5DBS1Jm6MEcfpDl4Q4gDQdQbU0a/Nd3d/9WzrmJ7AQZYnsljop1G40zNSmXONex42mz9CGb+DNVqZlDrRUZTSON4dOaFKG3GAq6bRCiFCWw0jJ9l6vWYEpDA6l4XjjLV8n9LMHg1exjmKx1j8JATjeKaj32432O12Z1ortAL8XNd1Lp+x1rQLjrvZ1SnNHendboe+7+WETe3ErCYO7pg70YLz71qtVui6rhlSqwG2SnKM0VLsz20UVTVfJ/29PzOkjmxIJYJzvhXgdZOQUsIkaWkn+czHRhPvnRh5TNPzr9YrOOcRvINRSmKkuTiPKcEvjjXvBIAUNqsVhr5HyZyU5kTrZvoOfJ0ScuQQBd7Z8gaNtEbJCbmiJlFABeh0hzcXPHaclyOQE2+KNMdBP3zEe40l9dClQKXg22+//dG/DZRZLsTwhBE13OOy3zejpgfGZvkB88qrnv31eD1ejx+a7r088bUPGVbpiS77uYG1/r1wsmpZZqv/8ajsv/TdcKbzRku6V//f07trACWDMsFYXhszuIDLgRGPVbu+2q6x221wd1wQPLPLleHagwhInilqILQMlM16hXEYEBKbG4Nj7bixnFKuSMFLYimBWDlgtKCk8VGDrzbVLi8vYK1thXSdemtJHz152cp3pDUn+cz0kc9tv9+3+qLRas4aa67KV2veyjhitVq1Yt97J4W7aTVSKQXTNLXHrs9lQbLJYakLP/bD4WRIZVnQuemUsCyLwDpyUydYe8qmYS/esXkFtTU47HlfN88LkAtLXWwHBSW1" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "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" +
            "W5AI6qprSI0HnSIG0iUpl2qMY557jv1+m3LWff+3VDKauBR79KqqYEMAx0s80CkfvtuaigvJka1xOOxxWB/SZSJ33tWmg7+qalRV3bPtSnWGVJ2ep86QGi+SGaOxWW+gc4OyLsGeRWUKSmmlvP/1uqp+VeKOiAeL395Ii3F3XHaSwefAJ1wfPM8888wzz4+0ZOZW6gzdYN/vxlwCSAjhS4UxORn909BExCTWWypPA3lr6n0xxkBEkp8txCS9gQmzKIoYNOF9DOogAgKBmBKgj2WNIIImhf1mj9V6CVs7WAmR4EuaeI4MHuqmhe1NswnPRH0NkKQunYJhuVzh8fEBWaZQ1yWEI47hVPTYhoBXpxKNtdF4SgSVZciLHBRSyIePRlt4ApiQmxyr5RpN26Bt2oSbVI9nYnDI64z6ZrPBbrdFCB4+ZcQLAMqiPFrAIs6q6vn5t5u2/WVm9hMpd2EkNMOPeO/CZ8G2/yCB+71FB7ec2jIhmbkE8ACQCdCcTqc/8k7+EyjsQCIkilbbFRbFAiHlqMfiTvSgWetYqRvlM90Ln3RhnEqOvI+LhAnZwuDx+IhFUSRAnw4iJrBW8Myo2hanqoRnjpKaJDOxIAQBWATifX+JarVc4nA8wqbqXp8OOFFxwbfBo6prBGGQACoQFssFVssVpHNKuwAhBjjtzEME/XVdvVapfI5FksGOPWrzHx6O2G53aNt2YEilPrrSBotTXcI7L5Qrgoj1df0rbdv+K2aWC22YvcOIGiZSZGQkVuneBrKZaZ9nnnnmmef7wSgyIn3BDQLyMs+d7mDplYjAe/9VSPascvO3lIZGgLAEEmFQKg/a7XZ4eDjCOQ9r7YCM6+StLnbJtO0ZZOvYq8ISZbLCEZyDFDQ0Do97FKbAc1ki+MiKgxRYCAxBbVs0zvUn5jwzWG620MbAew+XVApdZCSSp7BtW1TWgogQkjIgOukIQQQ+eHC6irDOl3jx9AhhoGnaqF8PneQmymfqukZTNz2pqLVOm5hzsByz75+T3W6L7XaTorEdlNYgE/2CyCDWe2pP7TdPp1e/GEIoB9GPY23u7kZue7gDq+CTwij6Ezww7olPUhhvU8UdqTOC2HB1Ct7/sYL+z2CoUEbJw+5I2802AmLvk5b8vNibpukZ9U4WslzGvPaQ5CWSMlCBaDxdL5YIElDVVXxJRQEmgmV2ybjpAuABZkK2iUkxUApsLZxITK1J+fFWBGXbomoa2BAjk0gpwCuwi2w4gkDa0JsrtostHg5HuMbGXWha5CoFnjrv0mM+Z8cvFgsURR4LEThApNsp637HrpTC6VT2mxik8gIowIuX4DxRBoKjD+ry1X8bnPsdieK2gHMjqr2ia3cTLWThRnrMFMM+g/Z55plnnnk+KbPqWLLMm0qE6Qp40yJCIdhvSvDfyrPlz4qWpfgAkSAUMx5RFFnskamqhGXOMCim3nHy00kKzzA4Ho9Yr9ZwzsZ+mv6BJDKujfIZZ10886oIwMlJ9P1pArc+6uWJoFWGx3eeoDOD57JCEAFUTN/zRGiZYZsWpY1pNkEEKsuwWi5AIRpSxTLEh5gnGQgm5dg3bY22bM+PS50Z9a6ltSMZt9stDoc9mMPAA3BOveuitq2NTDxyQAUF0iTQIFi839TP/xVz+E7CkM1EMaR7Aznvm5hR5W1k3N80OxV3xEOqK3r3jkbORfij4P2fGFX8bSjKWTGHJlCVHMXdpZTh8xcvOZ3zyx8fn7BcLhJbLT1bHQ2pwKks0VQNxMfnXpNCnuWAiZtFgCEhsvTQhIUpsNvu4Z1HfUrtoxKTLUUIwcVGtGBDn0azLlbY7LegVK4gnWxFKZCn/nJZWZY9ox4LlehCFtQx6hrH4x77/eFcSkU00M4R6rruc++7qxKZMdBagTUzGArEgPN/7OrT32PmPxmYOeyNIiV3Y+FfKzGQWSIzzzzzzDPPZwDeh9r3W2k0dMXkOvWx9NIZ5vfYNr+vs+wLlJlHMBFpYhIi2zqcTiVCOMtn8jyDMTpd+U8JcQMv236/hTEZqqpK5OT5nI+ELWKBIiAQZDrDfrdDnhfw4sE2QJIWV5GKJ2QX0DQWTd0kHEMQiY3vJATvOcZRh2hVXRUrPB2fAEWoT3VCb4lR1wrBB5xelbCN7R+XMQZZliGqdWQgC4p/Z7NZY7FYoq5rOOcHZOw5ats5F680SKQ09+/sw3q7Vr7yL6vTx/81s/+zhF/aGx68MFG2FCZaUvF51Ljfmy5zbWFf05IpXDe55oC8Jz58w6j85524ZV3VAgJB4uJbrqIWzDkX80yZk+s5vvjxa9EpHV+PLo6REiBGMp0i5agv8fjwiFxnqKs6gnfp9rUE7wLqqkZd1gg+9AtJK31+ub2AUw48icJqtcTD4QBnHeqqgSLdN6UREULwvbG0W7SLRYHlcpXiIn1i1AVEAUSCLNNgjgD9LAtS35UX2z2zWW7w8PiI5WYVWm81h2BJ+Ddc2/6PPoQuo91OZJ1O7VyntGPhzgSZGbTPM88888zzabaq3pLT0Mh56RK73GLtBUDGIqU49642WpM2X1BGG0mom0PEi50B83g89Olw3bk7WuMit1nXr2I+fGKllYpMfJQIRwwQ5d1dN43Gfn9Enmc4vSrBLFCIkZAEgjDQ1ha2sYlkBDJtsFqtYZSBa2NUowROZ+qoBDBao07Mfuxyird3/jwWTpgqYpL9fouHh0eEwLC2HhhSdUqksWiaNmG0M9iPOfXSB2yIxJZWZRRvD1tdUPHBRx++/3esbb4BKAPIJX6xdybf8RW2nT/NRaw/ZR2ZuvL5rdQZNWEG6Q6eXMDfZh++rlX+H0PzSsBCDNLG4MWLJyyXS5TlORYyMurxRa+qEk3zqtfDa01YLg2UyhBCxKLxa3GRaa2xWq3ALCjLciAxwWu558yh/3yVqnu7MqOu9TT9EESi3qvT3seDTqX72P2LOLelEgU8PDzgcNiiaU7pkhkA+L7yt2n8oLwJCewvkGWmN8QyR7DfNZItNgvJV0adXr76S3uqf6Vtq3/J8Z8IT5QUuCvFSu5i8fsbu9chUKeRA2KWycwzzzzzzPNpsO635DOXGncZSHnpxrlpeL5TLMLO2j+Ax7dX6+UXVKE2gYPAeRKEKItVCnlewJgMZVnGhlGlXitvEgGc6yIeA4zJcDjssFrlsLZBCDbpxM+ylBACTqcy+dySkVXr80MlBovvH+ZiucSP/dgLiCCSgqDX4qVD6GQrrv+ZLMuwWi3jCb9n1H0XtgNjDBYLg6apUptsl8JB6HjGKAM+G1K32y32+13U3lsXo0sEQEECo1So/F+9fP87f6eqn7+llMpEuB1gEjdBQIaJbpkhZpELzHIr7U7eduB+bzwkrrDo9zStXspnBMBCwN8OPnxNE/4jUbSmVIwkEDjnU/sWXjNgnuMQff/riqLA4+Mj8jxH01Tpa6rH2cwBdX1CVdXpslHc1Xa559G3Kf2OEklvfjgc0LZtWpjqNQbc+4B2UN0LAJvNBuv1CiFYBPavucoB7i+VVdUp7aZV0r4hWQA6oM99xOPj42MqPBjIZ1LQpmiBbVr66DvlbzXVy1/xwX0ZQDHYmV4ueDthRg0XB4G/kdN+K1JpBuzzzDPPPPN80uBd7kyKGTOpvimjf/mzGYv/FsR/XfLlFo5/HCaVRhoF4di3EkG77wFslw4X5bTSN6oTReJvv99B665Hhvt21K43pm0beB963JFlGfb7PYwxcM73yXxDsjMERtu20TSbuFWlzpgq3g/uNwjb7QYPDw9gFtT1qf9bsZ09bjaqKuXUJ2iXZRmyLE8qCUr34xy8sdlsIiFbnRAoRPVCpqCMInL+W6ePPv4F6+s/B5Cl2Gp/Rc/uJsqW/J145VMB7Z8FcMeddcH3lB6MAfxkWOUPmPkPijz/CWT6hUDQVq00bUvdwjbGYLVawZgsNply17wlaTELlsslrG1Q11V/bMVFxqlowPe7RiLGcpnj6ekIIKBtGwAKIpyy0s9O" +
            "6QjO5bW89HjX4xpijsVOSgl2uzW223Wq7q37TNVu1+lci7rutGwCpYDlcoU8X/UHV7x8dN6gLBYFAMLz8ym2myliaE1UKJDwx/ZU/krTlv+CmT8GkOG7S5X8HbKYMa0YTxwEUwcAz6B9nnnmmWeetwC8jwGyawZUuvPcNfycASy8Dx+7uv5DCuFDU5ifoizL05mShYXC4JxuTDSkbrcbtG070MMTlIrEcF1XKbiii4LufHCSgPCQAQ8oCoOHhz2UEtT1c1IOmJ7dZ+akNXe9SXSxWGC5XKZSSQGzhYgDkfQFT3muUZbP8L5N5ZWSvh4fuvedXj/ev/1+g+PxAc5J35DabQS6JJu6rmFjKZUgI1KZgRb5ner5+b9nCd8eYJgxVYCd8OSFO6S8n1mLu/4MopfubVO9xrRfM75G2YzIs/P+XSmKzBD9TWSkgncMBimlkGUZXrx4QlEsUtGA9H7YaEglVNUzmqaGiE7yGWCxWIHIgNmlXe35uMvzJVarBZxrY8QRAKXOcUUiLZyrwQwQxbWy3W6w328hYuGchYhC1LMBQIxf8t7idKrT/QtJBpOhE4uJ0CDb1eB4fAeHww5l2TnRhxFShLpuUJYlRESgIarQqlhmgRv8bvlc/g+B7VeT5VYmDKhTIH1qxzqVHsNvWKw0zzzzzDPPPJ+1bAZXsIi8AXk5FkHJKcWCA4c/ccCXDBXH1bp4R7Qo9swSAgCmDsCuVksASB44HlzJNykGWlLBo4FIQJ7nOB5foCgyWNuCuUto4VSkdGbAnesIS5/Y9gDAgkjQRaFH4nKJd945QsSiquoesEdMZeC9RVme4Nz5tG/MAkWxBBDSfaBBfHeOxWKBPF+iqlLEo1IJ/3QqidipI4QAQyoz2sHp/+P08Uf/VCScBp48f+MtTIRohDsB+6fGtn9WwP3a53QlQxU32PbLzw1EPDfNV8jTx6ToJwFZCIRJFMU0Fo22adKlGQxcyjotJOkNqUSC5XKFd955AYATMD+/blHXZdE0dZLPxINAawNjdL8Y42Jz/SWuxaLA4bBH0zRomiYdIN39iIbTKO8JvZl2tVphvV7GcoWkSYvynxxEsT2saxY7y2diLmy3pxdwgBKlMkVK0Z9lIfzvH3/8wa8BoXN+uCsaMP8DYtp5Qi8257XPM88888zztoL3N5XD4Eo5z1QySYyhC6Hytv7tItOlED0K0S61zgQFrQSCum5SuaJPbDQhz/PEflPCMyGB7HiV/3DYwhiDV6+e+9jFrtMGiKl3kfiTJJ/JsdttYIyCtW4ghUGPkTom3nvb46Lu950TcM7t7IfDHg8PsTQymmk7/54GkUHb+j7isZPHZFkeZUGpT4fJMxRrYvrAPdf/qG4+/g2Ax4jHW148P5EkM4VbPjM8oj+Dg+EW444bbDvdIbUZft0E9l+j4L8lWfGOMfoJJpLNTVlT3TRJEy7IsiifAQghUM9kd6+L1hpFUcBam0A2fVfcZNeC2t22Wq1wPB4BoN8gdBr7bsdYVVUC59LvJjut2PCtO+AeHh6wXq/QNBbOMYhMYuDj34w59XV/UMUd+QrGGDCzsAoQBBUgDXv+v+pXH/3jqq6/mi4phSvxjvYO1j3caEW9jH3EhDxmnnnmY/jKVQAAE7pJREFUmWeeeT5r4C64Ly2GLoAc3ZFMc++Ypmm/Zuv6K1mWicr0T5DSmSgREoIw0zmhhZBlBsfjA5bLBZqmSRHXKslnDJijnLcszyl1Qza7wxtd1w2QkvQeH3twPsQ+MfUuvKa9B2Lz63K5HIB26YM3Oi291iYx+64H7IBJv0OS9Ef6+7jf72OqTrDi4EiRIt+074prf9kF9y6iuc+NMO1jBUv+wo8XJkqWAqZjHz91AK8/o6YyecOG1Xt2vlMHlABYsMi3mcKXlSdnFvnPCIQi8xzS98e0lcfHB+R5hqo6pdcqS7tGSQvz1MtgujiiuLOl71qYRNHkut1u0TRNv2scAn5mjtmjA0PqbrfDZrPpNwHDoiii6Kz2XlBVFYA8LeiQLoN1xhDuF3uWZ/J4PNJmv0FV1sQShCT8pnX2V4OrvwiBBWBGjKaXgP2WXCZM5J7ynVntPKfHzDPPPPPM85Zq3uUNAT7eQP45BgR5cG4sAJTBtl+hQF83uVJFsfwbwiBWDHYeIBFAEZHCbrcFEfpyRaWiAifCjAzeM7w/qw2ifOYAY0xfYtThCaVUL0vpii27UUoNWHd6Df9st1s8PBwhIqNkp7V2ANozEGnkeYE8L3rsE7X3Z237er2WIsuotBWJOB+a9leds7/GIu8n0N6O4JNrEdbhBnYZS5K5R9sun1fg/ibZ7phg3sey3+XGgSYX7wOAAoFtYPdVpegbhrK/FogPQoEkQNKCImN0Sn2xvfM6xjxqADET/QykY8Tj09MTAEHb2tcWcEyK8SjLst+hdsx9lmWv7Tw74K6UwmazwW63i6aLHuwj7URzOBfQtiEZRhhKZViv11guo3wmmmYZIiJEChCQLjScdbatT79dn55/2Qf3byWEv4D0LHs7AdTtjaICd2fD2DWDxwza55lnnnnmeduA+xh4pyu57tdul5EIyamiQRkJZwgAlAA6sH/PO/fHbO27WWaWAryDjBQYRFBRUdC0NGTUAZVS71TCHp2cPipyisLgcDimeOyqxzhdn00HvrtoaaSkvO1222Odc8jHGQcB1De/nm/rQjY0mFWSAkdpz+Gwx+FwgHM2Afrk0UPUEbewVFYl6tZ92brmH7i2/beD16a98Nu5K7LfS9xyrRRSRpQC9xqOf6iA+2U72Zh85lp505S2fWoX3K1Q5Z37jrX1b2VancDqx1WulgRFzMxVVaNtLXWmzyzTWK2WUCpV96aCo3NckcZyuUJd12iadgCy0buvQwivyWf2+z32+11q+vKv7VCRskqbpL2PO94MSunBgue+Ea2LYDoeH7Ber7tWVSaQQCmlckUhyLNr6ndffvjtf9A09RcF8pGcA1TdHYy6m1jsbsLIccuNfU3HPgP0eeaZZ5553kbwjjsMqmPfIxOlTTLCsF8CfR78XHcezUTEBw4ftW3zJUj4UqbNhkRvVaFzsFDwgUMI0qU9F8UCT0+PyLIMbWtfayZVKkZYt61L7fG+Jxm7+MfXSUYk+cwCT09PCMEncpJ6Fn5YGtlp77uo7cViBUAhBE4k47lAKs8LaG1Qlqe46YASEEQZrSgDQu3/yvvqH7fl6dfEh5cDctZeSb3zV8jGS2nvrXhqwmdcCqk/o4PhGui+xaTfawSRiUKfnuH33n/De/s7mVZGlNoqobUQSNiH6NMg6hh1IkqNXWpQtJTB+4Dn5xLOhf4YMyYuvLhLpcHCjA91sVhhtVqhrls4Z5OhVCcTiAGzwFoHZkr6dcJ2u8dms4b30SEOEQg63ZoAELHWcVVXREorRSBd0Aeu5d9pUf8TW5X/t4g0F5otOxHxGK5IZK7tWMOd9cD8hkkyM5ifZ5555pnnbQPv8gZ4BFeSZKawCk8w837QZSPMfHLWftFk9E0SpVVGOwRaMByJCBOUaK2w3W7prFGXhC9M/yedcymVRkFEYblcYrfbQ2vdN7GKdGWTEd9En14N73mgUqDB9wpEKOnXFfb7I47HJzhn0bY8KK+MJGTTNImAZAEJK6PVIi9ITPirYJt/U1enX/Le/0kfszcuhXE3Ph/DLzKRJMM3mtw/da27fotqhuUHUHRwT7bqcBdrAFjv/b8Lrv2GImpEhRekaCkMAkgUEbTRVFV1WrjUxy527WOd8aJLpNlstnh6egFmn7RiKuWYRrlLTHypUNdtegliBJNSRV+6dtaXaShlsN8fsF5vUVUlvHeDSCQSpUja1qm2bZXSIBb3ZfbtF0nCv2qq02/Ahzo91iHAthfJL1O7UjtSouQn2lCHC1/uWPT8hv/w5plnnnnmmedtMazeum0K5NMdjZs88j0yIqfpfib33n/oXPPbRql/H5hfkuJMa3NUUBQCU13XUlcN+eB7aW6WGRCl" +
            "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" +
            "4h67pPSmBo4ZtM8zzzzzzDMz79PBG5eAUo2cP9XFeXkoo6E7wDtdKYHChQQYFxjnTTENX1FCjGGOcEdy3r1KAZ5QC/CI1PpziVXoc3z/pvJExyqH1ZWP79mJjv0MRj6eKpC6B7hPyVAudeZjC5QnNPDXvu+aFOaaNGZOjJlnnnnmmWeeH1zb6lRjPCb05mOFTuoOjHMtQYZw2693L6aZYt6nYiGv6d75BvbhKzr677Vf5q3GMfRDtPDpCoi/tvDpSiMr3QHc6cqm4XLnTBM7bx4pmrpmUL0HkF/7PlxxVs8M+zzzzDPPPPN8uiQkrrDa6koLK27EU19iGH3Hz1xrdld3ZtbLlThIugO/3PM5PgF571uPYf5/r0HWq6nuLVcAAAAASUVORK5CYII=");
        public static readonly byte[] CapPng = Convert.FromBase64String(
            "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" +
            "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" +
            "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" +
            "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");

        static Image Load(byte[] png) { return Image.FromStream(new MemoryStream(png)); }   // the stream stays open with the image
        public static readonly Image Ps = Load(PsPng), Xbox = Load(XboxPng), Cap = Load(CapPng);
    }

    // Reads an Xbox-style (XInput) controller
    static class Pad
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct State
        {
            public uint Packet;
            public ushort Buttons;
            public byte LeftTrigger, RightTrigger;
            public short LeftX, LeftY, RightX, RightY;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern int NewGet(int index, out State state);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern int OldGet(int index, out State state);

        static bool old;

        static int Get(int index, out State state)
        {
            if (!old)
            {
                try { return NewGet(index, out state); }
                catch (DllNotFoundException) { old = true; }
            }
            return OldGet(index, out state);
        }

        // ---------- PlayStation controllers, read directly through Windows ----------

        [StructLayout(LayoutKind.Sequential)]
        struct JoyInfo
        {
            public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
        }

        [DllImport("winmm.dll")] static extern int joyGetPosEx(int id, ref JoyInfo info);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int joyGetDevCapsW(IntPtr id, IntPtr caps, int size);

        static readonly List<int> sony = new List<int>();
        static DateTime nextScan;

        static void FindSony()
        {
            if (DateTime.UtcNow < nextScan) return;
            nextScan = DateTime.UtcNow.AddSeconds(2);
            sony.Clear();
            IntPtr caps = Marshal.AllocHGlobal(1024);
            try
            {
                for (int id = 0; id < 16; id++)
                    if (joyGetDevCapsW(new IntPtr(id), caps, 728) == 0 && Marshal.ReadInt16(caps) == 0x054C)   // made by Sony
                        sony.Add(id);
            }
            finally { Marshal.FreeHGlobal(caps); }
        }

        static short Axis(uint value)
        {
            return (short)Math.Max(-32768, Math.Min(32767, (int)value - 32768));
        }

        static bool ReadSony(int id, out State state)
        {
            state = new State();
            JoyInfo j = new JoyInfo();
            j.Size = (uint)Marshal.SizeOf(typeof(JoyInfo));
            j.Flags = 0xFF;     // everything
            if (joyGetPosEx(id, ref j) != 0) return false;

            // the controller's own button order, turned into the XInput one
            int[] map = { 0x4000, 0x1000, 0x2000, 0x8000, 0x100, 0x200, 0, 0, 0x20, 0x10, 0x40, 0x80 };
            int b = 0;
            for (int i = 0; i < map.Length; i++)
                if ((j.Buttons & (1u << i)) != 0) b |= map[i];
            if (j.Pov < 36000)
            {
                if (j.Pov >= 31500 || j.Pov <= 4500) b |= 1;
                if (j.Pov >= 13500 && j.Pov <= 22500) b |= 2;
                if (j.Pov >= 22500 && j.Pov <= 31500) b |= 4;
                if (j.Pov >= 4500 && j.Pov <= 13500) b |= 8;
            }
            state.Buttons = (ushort)b;
            state.LeftTrigger = (byte)((j.Buttons & 64) != 0 ? 255 : 0);
            state.RightTrigger = (byte)((j.Buttons & 128) != 0 ? 255 : 0);
            state.LeftX = Axis(j.X);
            state.LeftY = Axis(65535 - Math.Min(65535u, j.Y));
            state.RightX = Axis(j.Z);
            state.RightY = Axis(65535 - Math.Min(65535u, j.R));
            return true;
        }

        // ---------- pick the controller that is being used ----------

        static readonly Dictionary<int, string> seen = new Dictionary<int, string>();
        static int active = -1;
        static readonly object gate = new object();

        // rounded so that a stick resting slightly off centre doesn't count as use
        static string Feel(State s)
        {
            return s.Buttons + "," + s.LeftTrigger / 64 + "," + s.RightTrigger / 64 + "," +
                   s.LeftX / 16000 + "," + s.LeftY / 16000 + "," + s.RightX / 16000 + "," + s.RightY / 16000;
        }

        public static bool Read(out State state)
        {
            lock (gate)
            {
                Dictionary<int, State> found = new Dictionary<int, State>();
                State one;
                try
                {
                    for (int i = 0; i < 4; i++)
                        if (Get(i, out one) == 0) found[i] = one;
                }
                catch (Exception) { }
                try
                {
                    FindSony();
                    foreach (int id in sony)
                        if (ReadSony(id, out one)) found[100 + id] = one;
                }
                catch (Exception) { }

                foreach (KeyValuePair<int, State> pad in found)
                {
                    string now = Feel(pad.Value), before;
                    if (seen.TryGetValue(pad.Key, out before) && before != now) active = pad.Key;
                    seen[pad.Key] = now;
                }
                if (!found.ContainsKey(active))
                    foreach (int key in found.Keys) { active = key; break; }
                if (found.TryGetValue(active, out state)) return true;
                state = new State();
                return false;
            }
        }

        public static volatile bool PlayStation;   // which controller the overlay draws

        // connected,buttons,lt,rt,lx,ly,rx,ry,colour,playstation
        public static string Line()
        {
            State s;
            bool on = Read(out s);
            Color c = Theme.Violet;
            return (on ? "1," : "0,") + s.Buttons + "," + s.LeftTrigger + "," + s.RightTrigger + "," +
                   (s.LeftX / 512 * 512) + "," + (s.LeftY / 512 * 512) + "," + (s.RightX / 512 * 512) + "," + (s.RightY / 512 * 512) + "," +
                   c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2") + (PlayStation ? ",1" : ",0");
        }
    }

    // A tiny web server that only this PC can reach. Streaming software loads the overlay from it.
    class OverlayServer
    {
        const string Page = @"<!DOCTYPE html>
<html><head><meta charset=""utf-8""><title>Flops controller overlay</title>
<style>
html,body{margin:0;background:transparent;overflow:hidden}
svg{width:100vw;height:100vh;display:block;font-family:Arial,sans-serif;font-weight:700}
.glow{opacity:0;transition:opacity .14s ease-out}
.glow.on{opacity:1;transition:none}
text{fill:#d9dee8;text-anchor:middle;font-size:12px}
#msg{font-size:14px;stroke:#000;stroke-width:3;paint-order:stroke}
</style></head><body>
<svg viewBox=""0 0 600 400"">
<defs><radialGradient id=""g""><stop offset=""0"" stop-color=""#5dff9d""/><stop offset="".55"" stop-color=""#34d673""/><stop offset="".66"" stop-color=""#34d673"" stop-opacity="".75""/><stop offset=""1"" stop-color=""#34d673"" stop-opacity=""0""/></radialGradient></defs>
<image id=""base"" href=""/xbox.png"" width=""600"" height=""400""/>
<ellipse id=""lt"" cx=""143"" cy=""34"" rx=""40"" ry=""22"" fill=""url(#g)"" opacity=""0""/><ellipse id=""rt"" cx=""457"" cy=""34"" rx=""40"" ry=""22"" fill=""url(#g)"" opacity=""0""/>
<text id=""nlt"" x=""143"" y=""40"">LT</text><text id=""nrt"" x=""457"" y=""40"">RT</text>
<image id=""ls"" href=""/cap.png"" width=""74"" height=""74""/><image id=""rs"" href=""/cap.png"" width=""74"" height=""74""/>
<g id=""glows""></g>
<text id=""msg"" x=""300"" y=""330""></text>
</svg>
<script>
var SPOTS = {""ps"": {""1"": [150, 106, 14, 14], ""2"": [150, 162, 14, 14], ""4"": [122, 134, 14, 14], ""8"": [178, 134, 14, 14], ""32768"": [450, 105, 16, 16], ""16384"": [421, 134, 16, 16], ""8192"": [479, 134, 16, 16], ""4096"": [450, 163, 16, 16], ""32"": [208, 90, 7, 14], ""16"": [392, 90, 7, 14], ""256"": [143, 56, 33, 8], ""512"": [457, 56, 33, 8], ""64"": [220, 208, 33, 33], ""128"": [380, 208, 33, 33]}, ""xbox"": {""1"": [220, 180, 14, 14], ""2"": [220, 236, 14, 14], ""4"": [192, 208, 14, 14], ""8"": [248, 208, 14, 14], ""32768"": [450, 105, 16, 16], ""16384"": [421, 134, 16, 16], ""8192"": [479, 134, 16, 16], ""4096"": [450, 163, 16, 16], ""32"": [262, 140, 10, 10], ""16"": [338, 140, 10, 10], ""256"": [143, 56, 33, 8], ""512"": [457, 56, 33, 8], ""64"": [150, 134, 33, 33], ""128"": [380, 208, 33, 33]}};
var STICKS = {""ps"": [[220, 208], [380, 208]], ""xbox"": [[150, 134], [380, 208]]};
var NS = 'http://www.w3.org/2000/svg', mode = '', glows = {};
function el(id) { return document.getElementById(id); }
Object.keys(SPOTS.xbox).forEach(function (k) {
  var e = document.createElementNS(NS, 'ellipse');
  e.setAttribute('class', 'glow'); e.setAttribute('fill', 'url(#g)');
  el('glows').appendChild(e); glows[k] = e;
});
function use(next) {
  if (next === mode) return;
  mode = next;
  el('base').setAttribute('href', '/' + mode + '.png');
  Object.keys(glows).forEach(function (k) {
    var p = SPOTS[mode][k], stick = k === '64' || k === '128', grow = stick ? 1.25 : 1.5;
    glows[k].setAttribute('cx', p[0]); glows[k].setAttribute('cy', p[1]);
    glows[k].setAttribute('rx', p[2] * grow); glows[k].setAttribute('ry', p[3] * grow);
    glows[k].style.mixBlendMode = stick ? 'screen' : 'normal';
  });
  var ps = mode === 'ps';
  el('nlt').style.fill = el('nrt').style.fill = ps ? '#30343d' : '#d9dee8';
  el('nlt').textContent = ps ? 'L2' : 'LT';  el('nrt').textContent = ps ? 'R2' : 'RT';
}
function stick(id, n, x, y, key) {
  var c = STICKS[mode][n], px = c[0] + x / 32768 * 12, py = c[1] - y / 32768 * 12;
  el(id).setAttribute('x', px - 37); el(id).setAttribute('y', py - 37);
  glows[key].setAttribute('cx', px); glows[key].setAttribute('cy', py);
}
function show(line) {
  var v = line.split(',');   // connected,buttons,lt,rt,lx,ly,rx,ry,colour,playstation
  var b = +v[1];
  use(v[9] === '1' ? 'ps' : 'xbox');
  Object.keys(glows).forEach(function (k) { glows[k].classList.toggle('on', (b & +k) !== 0); });
  el('lt').setAttribute('opacity', v[2] / 255); el('rt').setAttribute('opacity', v[3] / 255);
  stick('ls', 0, +v[4], +v[5], '64');
  stick('rs', 1, +v[6], +v[7], '128');
  el('msg').textContent = v[0] === '1' ? '' : 'No controller found';
}
show('1,0,0,0,0,0,0,0,0,0');
var source = new EventSource('/events');   // reconnects by itself if Flops restarts
source.onmessage = function (e) { show(e.data); };
source.onerror = function () { el('msg').textContent = 'Open Flops'; };
</script>
</body></html>";

        TcpListener listener;
        volatile bool running;
        int viewers;
        public string Link;
        public int Viewers { get { return viewers; } }

        public bool Start()
        {
            for (int port = 8765; port < 8775; port++)
            {
                try
                {
                    TcpListener next = new TcpListener(IPAddress.Loopback, port);
                    next.ExclusiveAddressUse = true;
                    next.Start();
                    listener = next;
                    running = true;
                    Link = "http://127.0.0.1:" + port + "/";
                    Thread accept = new Thread(Accept);
                    accept.IsBackground = true;
                    accept.Start();
                    return true;
                }
                catch (SocketException) { }   // port in use, try the next one
            }
            return false;
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); }
            catch (SocketException) { }
        }

        void Accept()
        {
            while (running)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (Exception) { return; }
                Thread worker = new Thread(delegate() { Serve(client); });
                worker.IsBackground = true;
                worker.Start();
            }
        }

        static void Send(Stream stream, string text)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        static void SendPicture(Stream stream, byte[] png)
        {
            Send(stream, "HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nCache-Control: no-cache\r\nContent-Length: " + png.Length + "\r\nConnection: close\r\n\r\n");
            stream.Write(png, 0, png.Length);
        }

        void Serve(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.NoDelay = true;
                    client.ReceiveTimeout = 3000;
                    client.SendTimeout = 3000;
                    NetworkStream stream = client.GetStream();

                    // read the request up to the blank line
                    System.Text.StringBuilder request = new System.Text.StringBuilder();
                    byte[] block = new byte[1024];
                    while (request.Length < 8192 && request.ToString().IndexOf("\r\n\r\n") < 0)
                    {
                        int n = stream.Read(block, 0, block.Length);
                        if (n <= 0) return;
                        request.Append(System.Text.Encoding.ASCII.GetString(block, 0, n));
                    }

                    if (request.ToString().StartsWith("GET /events "))
                    {
                        Send(stream, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n");
                        Interlocked.Increment(ref viewers);
                        try
                        {
                            string last = null;
                            int quiet = 0;
                            while (running)
                            {
                                string now = Pad.Line();
                                if (now != last || ++quiet > 60)      // send changes, plus a heartbeat
                                {
                                    Send(stream, "data: " + now + "\n\n");
                                    last = now;
                                    quiet = 0;
                                }
                                Thread.Sleep(12);
                            }
                        }
                        finally { Interlocked.Decrement(ref viewers); }
                    }
                    else if (request.ToString().StartsWith("GET / "))
                    {
                        byte[] body = System.Text.Encoding.UTF8.GetBytes(Page);
                        Send(stream, "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-cache\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(body, 0, body.Length);
                    }
                    else if (request.ToString().StartsWith("GET /ps.png ")) SendPicture(stream, Art.PsPng);
                    else if (request.ToString().StartsWith("GET /xbox.png ")) SendPicture(stream, Art.XboxPng);
                    else if (request.ToString().StartsWith("GET /cap.png ")) SendPicture(stream, Art.CapPng);
                    else Send(stream, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                }
            }
            catch (Exception) { }   // the viewer closed the page
        }
    }

    // The Stream tab: the link to paste, and a live preview of the controller
    class StreamPage : Buffered
    {
        readonly OverlayServer server = new OverlayServer();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly Buffered preview;
        readonly TextBox link;
        readonly Label status;
        Pad.State state;
        bool connected;
        string last;

        public StreamPage(string folder)
        {
            string modeFile = Path.Combine(folder, "stream.txt");
            try { Pad.PlayStation = File.Exists(modeFile) && File.ReadAllText(modeFile).Trim() == "playstation"; }
            catch (Exception) { }
            SetBounds(0, 0, 546, 532);
            BackColor = Theme.Panel;
            Font = new Font("Segoe UI", 9.5f);
            bool ok = server.Start();

            AddText("Stream overlay", 0, 0, 300, 30, new Font("Segoe UI Semibold", 14f), Theme.Text);

            TabStrip mode = new TabStrip();
            mode.SetBounds(316, 0, 230, 30);
            mode.Items = new string[] { "Xbox", "PlayStation" };
            mode.Font = new Font("Segoe UI Semibold", 9.5f);
            mode.Selected = Pad.PlayStation ? 1 : 0;
            mode.Changed += delegate(int i)
            {
                Pad.PlayStation = i == 1;     // an open overlay switches right away
                try { File.WriteAllText(modeFile, i == 1 ? "playstation" : "xbox"); }
                catch (Exception) { }
                last = null;
            };
            Controls.Add(mode);

            link = new TextBox();
            link.SetBounds(0, 44, 300, 26);
            link.ReadOnly = true;
            link.BorderStyle = BorderStyle.FixedSingle;
            link.BackColor = Theme.Raised;
            link.ForeColor = Theme.Text;
            link.Font = new Font("Segoe UI", 10.5f);
            link.Text = ok ? server.Link : "Couldn't start. Restart your PC and try again.";
            Controls.Add(link);

            Label copied = null;
            AddButton("Copy link", 310, 40, 114, delegate
            {
                if (server.Link == null) return;
                try { Clipboard.SetText(server.Link); copied.Text = "Copied. Paste it into a Browser source."; }
                catch (Exception) { copied.Text = "Could not copy. Select the link and press Ctrl+C."; }
            }).Accent = true;
            AddButton("Test it", 432, 40, 114, delegate
            {
                if (server.Link == null) return;
                try { Process.Start(server.Link); }
                catch (Exception) { copied.Text = "Could not open your browser."; }
            });
            copied = AddText("", 0, 78, 546, 20, Font, Theme.Muted);

            preview = new Buffered();
            preview.SetBounds(63, 102, 420, 280);
            preview.BackColor = Theme.Panel;
            preview.Paint += PaintPad;
            Controls.Add(preview);

            status = AddText("", 0, 388, 546, 22, new Font("Segoe UI Semibold", 9.5f), Theme.Text);
            status.TextAlign = ContentAlignment.MiddleCenter;
            AddText("In OBS: under Sources click +, choose Browser, paste the link, set Width 600 and Height 400, then OK.",
                0, 424, 546, 40, Font, Theme.Muted);
            AddText("Keep Flops open while you stream. Works with Xbox and PlayStation controllers.",
                0, 468, 546, 40, Font, Theme.Muted);

            timer.Interval = 30;
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        public void Stop()
        {
            timer.Stop();
            server.Stop();
        }

        Label AddText(string text, int x, int y, int w, int h, Font font, Color color)
        {
            Label l = new Label();
            l.SetBounds(x, y, w, h);
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            Controls.Add(l);
            return l;
        }

        FButton AddButton(string text, int x, int y, int w, EventHandler click)
        {
            FButton b = new FButton();
            b.SetBounds(x, y, w, 34);
            b.Text = text;
            b.Font = new Font("Segoe UI Semibold", 9.5f);
            b.Click += click;
            Controls.Add(b);
            return b;
        }

        void Tick()
        {
            if (!Visible || FindForm() == null || !FindForm().Visible) return;
            connected = Pad.Read(out state);
            string now = Pad.Line() + server.Viewers;
            if (now == last) return;
            last = now;
            status.Text = (connected ? "Controller connected" : "No controller found") +
                          (server.Viewers > 0 ? "  |  Overlay is live" : "");
            preview.Invalidate();
        }

        // button, centre x, centre y, half width, half height (600 x 400 canvas)
        static readonly float[][] PsSpots = {
            new float[] { 1, 150, 106, 14, 14 },
            new float[] { 2, 150, 162, 14, 14 },
            new float[] { 4, 122, 134, 14, 14 },
            new float[] { 8, 178, 134, 14, 14 },
            new float[] { 32768, 450, 105, 16, 16 },
            new float[] { 16384, 421, 134, 16, 16 },
            new float[] { 8192, 479, 134, 16, 16 },
            new float[] { 4096, 450, 163, 16, 16 },
            new float[] { 32, 208, 90, 7, 14 },
            new float[] { 16, 392, 90, 7, 14 },
            new float[] { 256, 143, 56, 33, 8 },
            new float[] { 512, 457, 56, 33, 8 },
            new float[] { 64, 220, 208, 33, 33 },
            new float[] { 128, 380, 208, 33, 33 } };
        static readonly float[][] XboxSpots = {
            new float[] { 1, 220, 180, 14, 14 },
            new float[] { 2, 220, 236, 14, 14 },
            new float[] { 4, 192, 208, 14, 14 },
            new float[] { 8, 248, 208, 14, 14 },
            new float[] { 32768, 450, 105, 16, 16 },
            new float[] { 16384, 421, 134, 16, 16 },
            new float[] { 8192, 479, 134, 16, 16 },
            new float[] { 4096, 450, 163, 16, 16 },
            new float[] { 32, 262, 140, 10, 10 },
            new float[] { 16, 338, 140, 10, 10 },
            new float[] { 256, 143, 56, 33, 8 },
            new float[] { 512, 457, 56, 33, 8 },
            new float[] { 64, 150, 134, 33, 33 },
            new float[] { 128, 380, 208, 33, 33 } };

        // the soft green light on a pressed button
        static void Light(Graphics g, float cx, float cy, float rx, float ry, float strength)
        {
            if (strength <= 0.02f) return;
            using (GraphicsPath oval = new GraphicsPath())
            {
                oval.AddEllipse(cx - rx, cy - ry, rx * 2, ry * 2);
                using (PathGradientBrush brush = new PathGradientBrush(oval))
                {
                    ColorBlend blend = new ColorBlend();     // runs from the edge (0) to the centre (1)
                    blend.Positions = new float[] { 0f, 0.34f, 0.45f, 1f };
                    blend.Colors = new Color[] { Color.FromArgb(0, 52, 214, 115), Color.FromArgb((int)(190 * strength), 52, 214, 115),
                        Color.FromArgb((int)(255 * strength), 52, 214, 115), Color.FromArgb((int)(255 * strength), 93, 255, 157) };
                    brush.InterpolationColors = blend;
                    g.FillPath(brush, oval);
                }
            }
        }

        void PaintPad(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.ScaleTransform(preview.Width / 600f, preview.Height / 400f);
            bool ps = Pad.PlayStation;
            int b = state.Buttons;

            Theme.Fill(g, new RectangleF(0, 0, 600, 400), 24, Color.Black);
            g.DrawImage(ps ? Art.Ps : Art.Xbox, new RectangleF(0, 0, 600, 400));

            Light(g, 143, 34, 40, 22, state.LeftTrigger / 255f);
            Light(g, 457, 34, 40, 22, state.RightTrigger / 255f);
            using (Font f = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                Theme.Write(g, ps ? "L2" : "LT", f, ps ? Color.FromArgb(48, 52, 61) : Color.White, new RectangleF(113, 24, 60, 24), StringAlignment.Center);
                Theme.Write(g, ps ? "R2" : "RT", f, ps ? Color.FromArgb(48, 52, 61) : Color.White, new RectangleF(427, 24, 60, 24), StringAlignment.Center);
            }

            PointF left = Stick(g, ps ? 220 : 150, ps ? 208 : 134, state.LeftX, state.LeftY);
            PointF right = Stick(g, 380, 208, state.RightX, state.RightY);

            foreach (float[] spot in ps ? PsSpots : XboxSpots)
            {
                int key = (int)spot[0];
                if ((b & key) == 0) continue;
                if (key == 64) Light(g, left.X, left.Y, 41, 41, 0.55f);
                else if (key == 128) Light(g, right.X, right.Y, 41, 41, 0.55f);
                else Light(g, spot[1], spot[2], spot[3] * 1.5f, spot[4] * 1.5f, 1f);
            }
        }

        static PointF Stick(Graphics g, float cx, float cy, short x, short y)
        {
            PointF at = new PointF(cx + x / 32768f * 12, cy - y / 32768f * 12);
            g.DrawImage(Art.Cap, new RectangleF(at.X - 37, at.Y - 37, 74, 74));
            return at;
        }
    }

    // Changes the main monitor's resolution for as long as Flops is open
    static class Display
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct Mode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            public short SpecVersion, DriverVersion, Size, DriverExtra;
            public int Fields, PositionX, PositionY, Orientation, FixedOutput;
            public short Color, Duplex, YResolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
            public short LogPixels;
            public int BitsPerPel, Width, Height, Flags, Frequency, ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettingsW(string device, int number, ref Mode mode);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
        static extern int Change(string device, ref Mode mode, IntPtr window, int flags, IntPtr extra);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
        static extern int Restore(string device, IntPtr mode, IntPtr window, int flags, IntPtr extra);

        const int Temporary = 4, TestOnly = 2;
        public static bool Changed;

        static Mode Empty()
        {
            Mode m = new Mode();
            m.Size = (short)Marshal.SizeOf(typeof(Mode));
            return m;
        }

        public static Mode Current()
        {
            Mode m = Empty();
            EnumDisplaySettingsW(null, -1, ref m);
            return m;
        }

        // every size the monitor reports, biggest first, each at its fastest refresh rate
        public static List<Mode> Sizes()
        {
            Dictionary<long, Mode> best = new Dictionary<long, Mode>();
            Mode m = Empty();
            for (int i = 0; EnumDisplaySettingsW(null, i, ref m); i++)
            {
                if (m.BitsPerPel == 32 && m.Width >= 1024 && m.Height >= 720)
                {
                    long key = m.Width * 100000L + m.Height;
                    Mode have;
                    if (!best.TryGetValue(key, out have) || m.Frequency > have.Frequency) best[key] = m;
                }
                m = Empty();
            }
            List<long> keys = new List<long>(best.Keys);
            keys.Sort();
            keys.Reverse();
            List<Mode> list = new List<Mode>();
            foreach (long key in keys) list.Add(best[key]);
            return list;
        }

        public static bool Apply(Mode m)
        {
            m.Fields = 0x40000 | 0x80000 | 0x100000 | 0x400000;   // colour depth, width, height, refresh rate
            if (Change(null, ref m, IntPtr.Zero, TestOnly, IntPtr.Zero) != 0)
            {
                m.Fields = 0x40000 | 0x80000 | 0x100000;           // let Windows pick the refresh rate
                if (Change(null, ref m, IntPtr.Zero, TestOnly, IntPtr.Zero) != 0) return false;
            }
            if (Change(null, ref m, IntPtr.Zero, Temporary, IntPtr.Zero) != 0) return false;
            Changed = true;
            return true;
        }

        public static void PutBack()
        {
            if (!Changed) return;
            Restore(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            Changed = false;
        }
    }

    // Asks to keep a new resolution, and goes back by itself if nobody can see the screen
    class KeepDialog : Form
    {
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        int left = 12;

        public KeepDialog()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Flops";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(320, 120);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;

            Label text = new Label();
            text.SetBounds(20, 16, 280, 44);
            text.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(text);
            Action show = delegate { text.Text = "Keep this resolution?\nGoing back in " + left + " seconds."; };
            show();

            FButton keep = new FButton();
            keep.Text = "Keep it";
            keep.Accent = true;
            keep.SetBounds(20, 72, 136, 34);
            keep.Click += delegate { DialogResult = DialogResult.OK; };
            Controls.Add(keep);
            FButton back = new FButton();
            back.Text = "Go back";
            back.SetBounds(164, 72, 136, 34);
            back.Click += delegate { DialogResult = DialogResult.Cancel; };
            Controls.Add(back);
            ResumeLayout(false);

            timer.Interval = 1000;
            timer.Tick += delegate
            {
                if (--left <= 0) DialogResult = DialogResult.Cancel;
                else show();
            };
            timer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    // Video > Resolution
    class ResolutionPage : Buffered
    {
        const int Slots = 20;
        readonly TextBox wide, tall;
        readonly FButton[] buttons = new FButton[Slots];
        readonly Display.Mode[] modes = new Display.Mode[Slots];
        readonly Label now, message;
        readonly Action changed;

        public ResolutionPage(Action whenChanged)
        {
            changed = whenChanged;
            SetBounds(0, 0, 546, 532);
            BackColor = Theme.Panel;
            Font = new Font("Segoe UI", 9.5f);

            now = AddText(44, 24, new Font("Segoe UI Semibold", 11f), Theme.Text);
            AddText(70, 22, Font, Theme.Muted).Text = "Sizes your main monitor supports. Click one to try it.";

            for (int i = 0; i < Slots; i++)
            {
                int slot = i;
                FButton b = new FButton();
                b.SetBounds((i % 4) * 138, 102 + (i / 4) * 42, 132, 34);
                b.Font = new Font("Segoe UI Semibold", 9.5f);
                b.Visible = false;
                b.Click += delegate { Pick(modes[slot]); };
                Controls.Add(b);
                buttons[i] = b;
            }

            AddText(318, 20, Font, Theme.Muted).Text = "CUSTOM SIZE";
            wide = AddBox(0);
            tall = AddBox(132);
            Label by = AddText(344, 24, Font, Theme.Muted);
            by.SetBounds(112, 345, 16, 24);
            by.Text = "x";
            by.BringToFront();
            FButton use = new FButton();
            use.Text = "Apply";
            use.Font = new Font("Segoe UI Semibold", 9.5f);
            use.SetBounds(264, 340, 132, 34);
            use.Click += delegate { Custom(); };
            Controls.Add(use);

            FButton normal = new FButton();
            normal.Text = "Back to normal resolution";
            normal.Accent = true;
            normal.Font = new Font("Segoe UI Semibold", 9.5f);
            normal.SetBounds(0, 386, 546, 34);
            normal.Click += delegate
            {
                Display.PutBack();
                Refreshed("Back to your normal resolution.");
            };
            Controls.Add(normal);

            message = AddText(428, 40, Font, Theme.Cyan);
            AddText(472, 56, Font, Theme.Muted).Text = "Closing Flops puts your normal resolution back. For stretched instead of black bars, set scaling to Full-screen in your graphics card settings.";
            Fill();
        }

        TextBox AddBox(int x)
        {
            TextBox t = new TextBox();
            t.SetBounds(x, 343, 108, 26);
            t.MaxLength = 4;
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Theme.Raised;
            t.ForeColor = Theme.Text;
            t.Font = new Font("Segoe UI", 10.5f);
            t.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Custom(); }
            };
            Controls.Add(t);
            return t;
        }

        // a size typed in by hand; Windows only accepts ones the graphics driver knows about
        void Custom()
        {
            int w, h;
            if (!int.TryParse(wide.Text.Trim(), out w) || !int.TryParse(tall.Text.Trim(), out h) || w < 640 || w > 7680 || h < 480 || h > 4320)
            {
                message.Text = "Type a width and height, like 1440 and 1080.";
                return;
            }
            foreach (Display.Mode listed in Display.Sizes())
                if (listed.Width == w && listed.Height == h) { Pick(listed); return; }
            Display.Mode custom = Display.Current();
            custom.Width = w;
            custom.Height = h;
            Pick(custom);
        }

        Label AddText(int y, int height, Font font, Color color)
        {
            Label l = new Label();
            l.SetBounds(0, y, 546, height);
            l.Font = font;
            l.ForeColor = color;
            Controls.Add(l);
            return l;
        }

        public void Fill()
        {
            try
            {
                Display.Mode current = Display.Current();
                now.Text = "Now: " + current.Width + " x " + current.Height + "  at " + current.Frequency + " Hz";
                List<Display.Mode> list = Display.Sizes();
                for (int i = 0; i < Slots; i++)
                {
                    bool used = i < list.Count;
                    buttons[i].Visible = used;
                    if (!used) continue;
                    modes[i] = list[i];
                    buttons[i].Text = list[i].Width + " x " + list[i].Height;
                    buttons[i].Selected = list[i].Width == current.Width && list[i].Height == current.Height;
                    buttons[i].Invalidate();
                }
            }
            catch (Exception) { now.Text = "Could not read your monitor."; }
        }

        void Refreshed(string text)
        {
            message.Text = text;
            Fill();
            changed();
        }

        void Pick(Display.Mode mode)
        {
            Display.Mode before = Display.Current();
            bool wasChanged = Display.Changed;
            if (mode.Width == before.Width && mode.Height == before.Height) return;
            if (!Display.Apply(mode)) { message.Text = "Windows refused that size. Add it first in NVIDIA or AMD settings, then try again."; return; }
            using (KeepDialog ask = new KeepDialog())
            {
                if (ask.ShowDialog(FindForm()) == DialogResult.OK) { Refreshed("Resolution changed."); return; }
            }
            if (wasChanged) Display.Apply(before);
            else Display.PutBack();
            Refreshed("Went back.");
        }
    }

    // Crosshair > Community > Players: crosshairs that people have published, with who made them.
    // They live in a Supabase database. The key is the "publishable" one, which is made to be inside
    // apps: the database only lets it call the functions in Flops-database.sql.
    static class Cloud
    {
        const string Url = "https://fzowmxnebtneonnrqtfb.supabase.co";
        const string Key = "sb_publishable_M5cIg3ouPCYKKrklUDq_KQ_3XcNA_VP";

        public static string B64(string text) { return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text)); }
        public static string FromB64(string text) { return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(text)); }

        static string Quote(string text)
        {
            if (text == null) return "null";
            System.Text.StringBuilder b = new System.Text.StringBuilder("\"");
            foreach (char c in text)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            return b.Append('"').ToString();
        }

        // Calls a database function in the background; pairs are name, value, name, value...
        // done gets the reply, or "ERR|reason".
        public static void Call(Control owner, string function, Action<string> done, params string[] pairs)
        {
            System.Text.StringBuilder body = new System.Text.StringBuilder("{");
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                body.Append(i == 0 ? "" : ",").Append(Quote(pairs[i])).Append(':').Append(Quote(pairs[i + 1]));
            body.Append('}');
            string json = body.ToString();

            Thread worker = new Thread(delegate()
            {
                string reply;
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2
                    using (WebClient web = new WebClient())
                    {
                        web.Encoding = System.Text.Encoding.UTF8;
                        web.Headers.Add("apikey", Key);
                        web.Headers.Add("Content-Type", "application/json");
                        reply = web.UploadString(Url + "/rest/v1/rpc/" + function, "POST", json).Trim().Trim('"');
                    }
                }
                catch (WebException ex)
                {
                    HttpWebResponse answer = ex.Response as HttpWebResponse;
                    reply = answer != null && answer.StatusCode == HttpStatusCode.NotFound
                        ? "ERR|The database needs the newest Flops-database.sql."
                        : "ERR|Could not reach the server. Try again in a minute.";
                }
                catch (Exception) { reply = "ERR|Something went wrong. Try again."; }
                try { owner.BeginInvoke((MethodInvoker)delegate { done(reply); }); }
                catch (InvalidOperationException) { }   // the window was closed meanwhile
            });
            worker.IsBackground = true;
            worker.Start();
        }

        // a profile picture from the database; anything odd is ignored
        public static Image Picture(string data)
        {
            try
            {
                if (data.Length == 0 || data.Length > 60000) return null;
                Image img = Image.FromStream(new MemoryStream(Convert.FromBase64String(data)));
                if (img.Width > 256 || img.Height > 256) { img.Dispose(); return null; }
                return img;
            }
            catch (Exception) { return null; }
        }

        public static void Avatar(Graphics g, RectangleF spot, Image face, string name)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (GraphicsPath circle = new GraphicsPath())
            {
                circle.AddEllipse(spot);
                if (face != null)
                {
                    GraphicsState state = g.Save();
                    g.SetClip(circle);
                    g.DrawImage(face, spot);
                    g.Restore(state);
                }
                else
                {
                    Theme.Gradient(g, spot, spot.Width / 2);
                    using (Font letter = new Font("Segoe UI Semibold", spot.Height * 0.45f, GraphicsUnit.Pixel))
                        Theme.Write(g, name.Substring(0, Math.Min(1, name.Length)).ToUpper(), letter, Color.White, spot, StringAlignment.Center);
                }
            }
        }
    }

    // the founder's crown, sitting on top of a round picture
    static class Crown
    {
        public static readonly Color Gold = Color.FromArgb(255, 205, 70);

        public static void Draw(Graphics g, RectangleF face)
        {
            float d = face.Width, w = d * 0.8f, h = w * 0.62f;
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (Pen ring = new Pen(Gold, Math.Max(1.5f, d * 0.055f)))
                g.DrawEllipse(ring, face);

            g.TranslateTransform(face.X + d * 0.5f, face.Y + d * 0.13f);   // where the crown rests
            g.RotateTransform(-9);
            PointF[] shape =
            {
                new PointF(-w * 0.40f, 0), new PointF(-w * 0.50f, -h * 0.78f), new PointF(-w * 0.22f, -h * 0.42f),
                new PointF(0, -h), new PointF(w * 0.22f, -h * 0.42f), new PointF(w * 0.50f, -h * 0.78f), new PointF(w * 0.40f, 0)
            };
            using (LinearGradientBrush gold = new LinearGradientBrush(new RectangleF(-w / 2, -h - 1, w, h + 2),
                       Color.FromArgb(255, 240, 150), Color.FromArgb(230, 145, 20), LinearGradientMode.Vertical))
                g.FillPolygon(gold, shape);
            using (Pen edge = new Pen(Color.FromArgb(120, 70, 5), Math.Max(1f, d * 0.022f)))
            {
                edge.LineJoin = LineJoin.Round;
                g.DrawPolygon(edge, shape);
                g.DrawLine(edge, -w * 0.41f, -h * 0.20f, w * 0.41f, -h * 0.20f);
            }
            float ball = w * 0.13f;
            using (SolidBrush tip = new SolidBrush(Color.FromArgb(255, 232, 130)))
                for (int i = 1; i <= 5; i += 2)
                    g.FillEllipse(tip, shape[i].X - ball / 2, shape[i].Y - ball / 2, ball, ball);
            float gem = w * 0.12f;
            Color[] gems = { Color.FromArgb(34, 211, 238), Color.FromArgb(236, 72, 153), Color.FromArgb(34, 211, 238) };
            for (int i = 0; i < 3; i++)
                using (SolidBrush stone = new SolidBrush(gems[i]))
                    g.FillEllipse(stone, (i - 1) * w * 0.23f - gem / 2, -h * 0.42f, gem, gem);
            g.Restore(state);
        }
    }

    // the gold frame and tag that mark the founder in the player lists
    static class FounderFrame
    {
        public static readonly Color RoleColor = Color.FromArgb(34, 211, 238);
        static readonly Color Purple = Color.FromArgb(147, 51, 234);

        public static void Draw(Graphics g, RectangleF r, float radius, RectangleF tag, Color fill, Color ink)
        {
            Theme.Stroke(g, r, radius, Crown.Gold);
            Theme.Stroke(g, RectangleF.Inflate(r, -1, -1), radius - 1, Crown.Gold);
            Theme.Stroke(g, RectangleF.Inflate(r, -3, -3), radius - 3, Color.FromArgb(90, Crown.Gold));
            Pill(g, tag, "FOUNDER", fill, ink);
        }

        // a role tag: purple for Co Owner, blue for any other role
        public static void Tag(Graphics g, RectangleF tag, string role)
        {
            if (Banner.Kind(false, role) != 2) { Pill(g, tag, role, RoleColor, Color.FromArgb(14, 20, 30)); return; }
            Theme.Fill(g, RectangleF.Inflate(tag, 1.5f, 1.5f), (tag.Height + 3) / 2, Color.FromArgb(235, 225, 255));
            Pill(g, tag, role, Purple, Color.White);
        }

        static void Pill(Graphics g, RectangleF tag, string text, Color fill, Color ink)
        {
            Theme.Fill(g, tag, tag.Height / 2, fill);
            using (Font small = new Font("Segoe UI", tag.Height * 0.6f, FontStyle.Bold, GraphicsUnit.Pixel))
                Theme.Write(g, text.ToUpper(), small, ink, tag, StringAlignment.Center);
        }
    }

    // white gold for the founder, purple for Co Owners
    static class Banner
    {
        public static int Kind(bool owner, string role)
        {
            if (owner) return 1;
            return role.Replace(" ", "").Replace("-", "").ToLower() == "coowner" ? 2 : 0;
        }

        public static Color Ink(int kind) { return kind == 1 ? Color.FromArgb(66, 44, 6) : Color.White; }
        public static Color SoftInk(int kind) { return kind == 1 ? Color.FromArgb(125, 90, 25) : Color.FromArgb(232, 218, 255); }

        public static void Draw(Graphics g, RectangleF r, float radius, int kind)
        {
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath shape = Theme.Round(r, radius))
            using (LinearGradientBrush fill = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1), Color.White, Color.Black, 12f))
            {
                ColorBlend blend = new ColorBlend();
                blend.Positions = new float[] { 0f, 0.35f, 0.7f, 1f };
                blend.Colors = kind == 1
                    ? new Color[] { Color.FromArgb(255, 253, 244), Color.FromArgb(246, 222, 150), Color.FromArgb(255, 247, 222), Color.FromArgb(218, 176, 82) }
                    : new Color[] { Color.FromArgb(66, 20, 120), Color.FromArgb(126, 58, 206), Color.FromArgb(94, 33, 165), Color.FromArgb(170, 92, 240) };
                fill.InterpolationColors = blend;
                g.FillPath(fill, shape);
                g.SetClip(shape, CombineMode.Intersect);

                // slanted streaks of light
                float h = r.Height, w = r.Width;
                using (SolidBrush shine = new SolidBrush(Color.FromArgb(kind == 1 ? 110 : 38, Color.White)))
                {
                    float[] at = { 0.30f, 0.40f, 0.78f };
                    float[] wide = { 0.055f, 0.02f, 0.035f };
                    for (int i = 0; i < 3; i++)
                    {
                        float x = r.X + w * at[i], t = w * wide[i];
                        g.FillPolygon(shine, new PointF[] { new PointF(x + h * 0.6f, r.Y), new PointF(x + h * 0.6f + t, r.Y),
                            new PointF(x + t, r.Bottom), new PointF(x, r.Bottom) });
                    }
                }
                // a few sparkles
                using (SolidBrush star = new SolidBrush(kind == 1 ? Color.White : Color.FromArgb(225, 210, 255)))
                {
                    float[] xs = { 0.56f, 0.66f, 0.91f }, ys = { 0.28f, 0.72f, 0.30f }, size = { 0.13f, 0.08f, 0.10f };
                    for (int i = 0; i < 3; i++)
                    {
                        float x = r.X + w * xs[i], y = r.Y + h * ys[i], s = h * size[i], n = s * 0.22f;
                        g.FillPolygon(star, new PointF[] { new PointF(x, y - s), new PointF(x + n, y - n), new PointF(x + s, y), new PointF(x + n, y + n),
                            new PointF(x, y + s), new PointF(x - n, y + n), new PointF(x - s, y), new PointF(x - n, y - n) });
                    }
                }
            }
            g.Restore(state);
        }
    }

    class Shared
    {
        public string Id, Name, Title, Role = "";
        public Settings Preset;
        public Image Face;
        public bool Mine, Following, CanDelete, Owner, CanBan;
    }

    // one published crosshair: the preview (click to use) and who made it (click to see them)
    class PlayerCard : Widget
    {
        public Shared Item;
        public event Action<Shared> UseIt, SeeProfile;

        public PlayerCard()
        {
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (Item == null || e.Button != MouseButtons.Left) return;
            if (e.Y < Height * 0.68f) { if (UseIt != null) UseIt(Item); }
            else if (SeeProfile != null) SeeProfile(Item);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            if (Item == null) return;
            RectangleF r = new RectangleF(2, 2, Width - 4, Height - 4);
            Theme.Fill(g, r, 12, Animator.Mix(Theme.Raised, Theme.Hover, Glow));
            Theme.Stroke(g, r, 12, Animator.Mix(Theme.Line, Theme.Violet, Glow));
            RectangleF stage = new RectangleF(8, 8, Width - 16, Height * 0.5f);
            Theme.Fill(g, stage, 8, Color.FromArgb(10, 11, 17));
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.None;
            g.SetClip(stage);
            g.TranslateTransform(Width / 2, (int)(stage.Y + stage.Height / 2));
            Renderer.Draw(g, Item.Preset, 0);
            g.Restore(state);
            if (Item.Owner) FounderFrame.Draw(g, r, 12, new RectangleF(Width * 0.07f, Height * 0.085f, Width * 0.36f, Height * 0.12f), Crown.Gold, Color.FromArgb(50, 30, 0));
            else if (Item.Role.Length > 0) FounderFrame.Tag(g, new RectangleF(Width * 0.07f, Height * 0.085f, Width * 0.56f, Height * 0.12f), Item.Role);

            Theme.Write(g, Item.Title, Font, Theme.Text, new RectangleF(8, Height * 0.56f, Width - 16, Height * 0.14f), StringAlignment.Center);
            float d = Height * 0.19f;
            RectangleF who = new RectangleF(10, Height * 0.74f, d, d);
            int rank = Banner.Kind(Item.Owner, Item.Role);
            if (rank > 0) Banner.Draw(g, new RectangleF(6, Height * 0.715f, Width - 12, Height * 0.245f), 8, rank);
            Cloud.Avatar(g, who, Item.Face, Item.Name);
            if (Item.Owner) Crown.Draw(g, who);
            Theme.Write(g, Item.Name, Font, rank > 0 ? Banner.Ink(rank) : Theme.Text, new RectangleF(d + 18, Height * 0.74f, Width - d - 26, d), StringAlignment.Near);
        }
    }

    // Joining: one button that logs in, or creates the account if the name is free
    class JoinDialog : Form
    {
        readonly TextBox name, pass;
        readonly Label problem;
        readonly FButton join;
        public string Token, UserName;

        public JoinDialog(string suggested)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Join the community";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(320, 266);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            Caption("USERNAME (everyone sees this)", 14);
            name = Box(36);
            name.MaxLength = 20;
            name.Text = suggested;
            Caption("PASSWORD (6 or more characters)", 74);
            pass = Box(96);
            pass.MaxLength = 64;
            pass.UseSystemPasswordChar = true;
            problem = Caption("", 132);
            problem.Height = 50;
            join = new FButton();
            join.Text = "Join";
            join.Accent = true;
            join.SetBounds(20, 188, 280, 34);
            join.Click += delegate { Submit(); };
            Controls.Add(join);
            Caption("Your profile picture and About me are shown too.", 232);
            ResumeLayout(false);
        }

        Label Caption(string text, int y)
        {
            Label l = new Label();
            l.SetBounds(20, y, 280, 22);
            l.Text = text;
            l.ForeColor = Theme.Muted;
            Controls.Add(l);
            return l;
        }

        TextBox Box(int y)
        {
            TextBox t = new TextBox();
            t.SetBounds(20, y, 280, 26);
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Theme.Raised;
            t.ForeColor = Theme.Text;
            t.Font = new Font("Segoe UI", 10.5f);
            t.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Submit(); }
                if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
            };
            Controls.Add(t);
            return t;
        }

        void Submit()
        {
            if (!join.Enabled) return;
            string user = name.Text.Trim(), secret = pass.Text;
            join.Enabled = false;
            problem.Text = "Joining...";
            Cloud.Call(this, "flops_login", delegate(string first)
            {
                if (first.StartsWith("OK|")) { Finish(first); return; }
                Cloud.Call(this, "flops_signup", delegate(string second)
                {
                    if (second.StartsWith("OK|")) { Finish(second); return; }
                    join.Enabled = true;
                    problem.Text = second.Contains("taken") ? "That name is taken, or the password is wrong." : second.Substring(4);
                }, "p_name", user, "p_pass", secret);
            }, "p_name", user, "p_pass", secret);
        }

        void Finish(string reply)
        {
            string[] part = reply.Split('|');     // OK|token|name
            Token = part[1];
            UserName = Cloud.FromB64(part[2]);
            DialogResult = DialogResult.OK;
        }
    }

    // Someone's public profile
    class PlayerProfileDialog : Form
    {
        Image face;
        string name, counts = "";
        bool following, mine, owner;
        int rank;
        readonly Buffered avatar;
        readonly Label title, about, numbers;
        readonly FButton follow;
        readonly string token;
        public bool ShowTheirs, FollowChanged;

        public PlayerProfileDialog(string userName, string session)
        {
            name = userName;
            token = session;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Profile";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(320, 340);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            avatar = new Buffered();
            avatar.SetBounds(112, 4, 96, 114);
            avatar.BackColor = Color.Transparent;     // the banner shows through
            avatar.Paint += delegate(object o, PaintEventArgs e)
            {
                float d = avatar.Width * 0.85f;
                RectangleF spot = new RectangleF((avatar.Width - d) / 2, avatar.Height - d - 3, d, d);
                Cloud.Avatar(e.Graphics, spot, face, name);
                if (owner) Crown.Draw(e.Graphics, spot);
            };
            Controls.Add(avatar);
            title = Line(120, 32, new Font("Segoe UI Semibold", 14f), Theme.Text);
            title.Text = name;
            numbers = Line(154, 22, Font, Theme.Muted);
            numbers.Text = "Loading...";
            about = Line(180, 56, Font, Theme.Text);

            follow = new FButton();
            follow.Text = "Follow";
            follow.Accent = true;
            follow.Visible = false;
            follow.SetBounds(20, 248, 280, 34);
            follow.Click += delegate { Toggle(); };
            Controls.Add(follow);
            FButton theirs = new FButton();
            theirs.Text = "See their crosshairs";
            theirs.SetBounds(20, 290, 280, 34);
            theirs.Click += delegate { ShowTheirs = true; DialogResult = DialogResult.OK; };
            Controls.Add(theirs);
            ResumeLayout(false);
        }

        Label Line(int y, int height, Font font, Color color)
        {
            Label l = new Label();
            l.SetBounds(20, y, 280, height);
            l.Font = font;
            l.ForeColor = color;
            l.TextAlign = ContentAlignment.MiddleCenter;
            l.UseMnemonic = false;
            Controls.Add(l);
            return l;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            if (rank > 0) Banner.Draw(e.Graphics, new RectangleF(8, 8, ClientSize.Width - 16, avatar.Top + avatar.Height * 0.7f - 8), 12, rank);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Fetch();
        }

        void Fetch()
        {
            Cloud.Call(this, "flops_user", delegate(string reply)
            {
                string[] f = reply.Split('|');
                if (f[0] != "OK" || f.Length < 8) { numbers.Text = f.Length > 1 ? f[1] : "Could not load."; return; }
                name = title.Text = Cloud.FromB64(f[1]);
                if (face != null) face.Dispose();
                face = Cloud.Picture(f[2]);
                about.Text = Cloud.FromB64(f[3]);
                owner = f.Length > 8 && f[8] == "1";
                rank = Banner.Kind(owner, f.Length > 9 ? Cloud.FromB64(f[9]) : "");
                title.ForeColor = owner ? Crown.Gold : rank == 2 ? Color.FromArgb(192, 132, 252) : Theme.Text;
                Invalidate(true);
                string role = f.Length > 9 ? Cloud.FromB64(f[9]) : "";
                counts = (owner ? "FOUNDER  |  " : role.Length > 0 ? role.ToUpper() + "  |  " : "") + f[4] + " followers  |  " + f[5] + " crosshairs";
                numbers.Text = counts;
                following = f[6] == "1";
                mine = f[7] == "1";
                follow.Text = following ? "Unfollow" : "Follow";
                follow.Visible = token != null && !mine;
                avatar.Invalidate();
            }, "p_token", token, "p_name", name);
        }

        void Toggle()
        {
            Cloud.Call(this, "flops_follow", delegate(string reply)
            {
                if (reply != "OK") return;
                FollowChanged = true;
                Fetch();
            }, "p_token", token, "p_name", name, "p_on", following ? "false" : "true");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && face != null) { face.Dispose(); face = null; }
            base.Dispose(disposing);
        }
    }

    class PlayersPanel : Buffered
    {
        const int Slots = 6;
        readonly string folder, sessionFile;
        readonly Func<Settings> current;
        readonly Action<Settings> use;
        readonly TabStrip filter;
        readonly PlayerCard[] cards = new PlayerCard[Slots];
        readonly FButton[] follows = new FButton[Slots], removes = new FButton[Slots], bans = new FButton[Slots];
        readonly FButton back, next, everyone;
        readonly Label message;
        string token, myName, onlyUser;
        int page, request;

        public PlayersPanel(string dataFolder, Func<Settings> currentCrosshair, Action<Settings> useCrosshair)
        {
            folder = dataFolder;
            sessionFile = Path.Combine(folder, "online.dat");
            current = currentCrosshair;
            use = useCrosshair;
            string saved = TokenStore.Load(sessionFile);
            if (saved != null && saved.IndexOf('|') > 0)
            {
                token = saved.Substring(0, saved.IndexOf('|'));
                myName = saved.Substring(saved.IndexOf('|') + 1);
            }

            SetBounds(0, 0, 546, 440);
            BackColor = Theme.Panel;
            Font = new Font("Segoe UI", 9.5f);

            filter = new TabStrip();
            filter.SetBounds(0, 1, 210, 30);
            filter.Items = new string[] { "Everyone", "Following" };
            filter.Font = new Font("Segoe UI Semibold", 9.5f);
            filter.Changed += delegate { page = 0; onlyUser = null; Reload(); };
            Controls.Add(filter);
            everyone = Button(this, "Show all", 218, 0, 90, delegate { onlyUser = null; page = 0; Reload(); });
            everyone.Visible = false;
            Button(this, "Publish mine", 316, 0, 130, delegate { Publish(); }).Accent = true;
            Button(this, "Refresh", 452, 0, 94, delegate { Reload(); });

            for (int i = 0; i < Slots; i++)
            {
                int slot = i, x = (i % 3) * 185, y = 40 + (i / 3) * 176;
                PlayerCard card = new PlayerCard();
                card.SetBounds(x, y, 176, 136);
                card.Font = new Font("Segoe UI Semibold", 9.5f);
                card.Visible = false;
                card.UseIt += delegate(Shared item) { use(item.Preset); message.Text = "Using " + item.Title + " by " + item.Name + "."; };
                card.SeeProfile += delegate(Shared item) { See(item.Name); };
                Controls.Add(card);
                cards[i] = card;
                follows[i] = Button(this, "Follow", x, y + 138, 100, delegate { Follow(cards[slot].Item); });
                removes[i] = Button(this, "Report", x + 104, y + 138, 72, delegate { Remove(cards[slot].Item); });
                bans[i] = Button(this, "Ban", x + 128, y + 138, 48, delegate { Ban(cards[slot].Item); });
                follows[i].Visible = removes[i].Visible = bans[i].Visible = false;
            }

            back = Button(this, "< Back", 0, 394, 80, delegate { page--; Reload(); });
            next = Button(this, "Next >", 466, 394, 80, delegate { page++; Reload(); });
            back.Visible = next.Visible = false;
            message = new Label();
            message.SetBounds(86, 394, 374, 40);
            message.ForeColor = Theme.Muted;
            message.TextAlign = ContentAlignment.TopCenter;
            message.UseMnemonic = false;
            Controls.Add(message);
        }

        FButton Button(Control parent, string text, int x, int y, int w, EventHandler click)
        {
            FButton b = new FButton();
            b.SetBounds(x, y, w, 32);
            b.Text = text;
            b.Font = new Font("Segoe UI Semibold", 9f);
            b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        public string Token { get { return token; } }
        public string UserName { get { return myName; } }

        public void ShowPlayer(string who)
        {
            filter.Selected = 0;     // this clears the player filter, so set it afterwards
            onlyUser = who;
            page = 0;
            Reload();
        }

        // makes sure there is an account before doing something that needs one
        public bool Joined()
        {
            if (token != null) return true;
            LocalAccount local = LocalAccount.Load(Path.Combine(folder, "user.txt"));
            using (JoinDialog join = new JoinDialog(local == null ? "" : local.Name))
            {
                if (join.ShowDialog(FindForm()) != DialogResult.OK) return false;
                token = join.Token;
                myName = join.UserName;
            }
            try { TokenStore.Save(sessionFile, token + "|" + myName); }
            catch (Exception) { }
            SendProfile(delegate { Reload(); });
            return true;
        }

        public void SignedOut()
        {
            token = null;
            try { File.Delete(sessionFile); }
            catch (Exception) { }
            message.Text = "Please join again.";
        }

        // your picture and About me, so others can see them
        void SendProfile(Action then)
        {
            string picture = "", about = "";
            try
            {
                using (Image face = ProfileDialog.LoadFace(Path.Combine(folder, "profile.png")))
                    if (face != null)
                        using (Bitmap small = new Bitmap(face, new Size(72, 72)))
                        using (MemoryStream png = new MemoryStream())
                        {
                            small.Save(png, ImageFormat.Png);
                            picture = Convert.ToBase64String(png.ToArray());
                        }
                string aboutFile = Path.Combine(folder, "about.txt");
                if (File.Exists(aboutFile)) about = File.ReadAllText(aboutFile).Trim();
                if (about.Length > 120) about = about.Substring(0, 120);
            }
            catch (Exception) { }
            Cloud.Call(this, "flops_profile_set", delegate(string reply)
            {
                if (reply == "ERR|login") { SignedOut(); return; }
                if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                then();
            }, "p_token", token, "p_avatar", picture, "p_about", about);
        }

        public void Reload()
        {
            page = Math.Max(0, page);
            int mine = ++request;       // only the newest answer counts
            message.Text = "Loading...";
            everyone.Visible = onlyUser != null;
            Cloud.Call(this, "flops_gallery", delegate(string reply)
            {
                if (mine != request) return;
                if (reply == "ERR|login") { SignedOut(); Reload(); return; }
                if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                List<Shared> list = new List<Shared>();
                foreach (string line in reply.Substring(3).Split(';'))     // OK|row;row;...
                {
                    string[] f = line.Split(',');
                    if (f.Length < 8) continue;
                    try
                    {
                        Shared item = new Shared();
                        item.Id = f[0];
                        item.Name = Cloud.FromB64(f[1]);
                        item.Title = Cloud.FromB64(f[2]);
                        item.Preset = Share.Decode(Cloud.FromB64(f[3]));
                        item.Preset.Image = "";
                        item.Face = Cloud.Picture(f[4]);
                        item.Mine = f[5] == "1";
                        item.Following = f[6] == "1";
                        item.CanDelete = f[7] == "1";
                        item.Owner = f.Length > 8 && f[8] == "1";
                        item.CanBan = f.Length > 9 && f[9] == "1";
                        if (f.Length > 10) item.Role = Cloud.FromB64(f[10]);
                        list.Add(item);
                    }
                    catch (Exception) { }   // skip a damaged one
                }
                Fill(list);
            }, "p_token", token, "p_following", filter.Selected == 1 ? "true" : "false", "p_user", onlyUser, "p_page", page.ToString());
        }

        void Fill(List<Shared> list)
        {
            for (int i = 0; i < Slots; i++)
            {
                if (cards[i].Item != null && cards[i].Item.Face != null) cards[i].Item.Face.Dispose();
                bool used = i < list.Count;
                cards[i].Item = used ? list[i] : null;
                cards[i].Visible = used;
                cards[i].Invalidate();
                follows[i].Visible = used && !list[i].Mine;
                removes[i].Visible = used;
                bans[i].Visible = used && list[i].CanBan;
                if (!used) continue;
                // make room for the founder's Ban button (sizes follow the screen scaling)
                int w = cards[i].Width, left = cards[i].Left, top = follows[i].Top, h = follows[i].Height;
                bool three = list[i].CanBan;
                follows[i].SetBounds(left, top, w * (three ? 66 : 100) / 176, h);
                removes[i].SetBounds(left + w * (three ? 69 : 104) / 176, top, w * (three ? 56 : 72) / 176, h);
                bans[i].SetBounds(left + w * 128 / 176, top, w * 48 / 176, h);
                follows[i].Text = list[i].Following ? "Unfollow" : "Follow";
                removes[i].Text = list[i].CanDelete ? "Delete" : "Report";
                follows[i].Invalidate();
                removes[i].Invalidate();
            }
            back.Visible = page > 0;
            next.Visible = list.Count > Slots;     // the server sends one extra if there is more
            message.Text = list.Count > 0 ? "Click a crosshair to use it, or a name to see the player."
                : filter.Selected == 1 ? "Follow players to see their crosshairs here." : "Nothing published yet. Be the first.";
        }

        void Publish()
        {
            if (!Joined()) return;
            Settings mine = current();
            if (mine.Mode == 2) { message.Text = "Picture crosshairs can't be published."; return; }
            string title;
            using (NameDialog ask = new NameDialog())
            {
                ask.Text = "Publish crosshair";
                if (ask.ShowDialog(FindForm()) != DialogResult.OK) return;
                title = ask.Chosen.Trim();
            }
            if (title.Length == 0) title = "My crosshair";
            if (MessageBox.Show(FindForm(), "Everyone using Flops will see this with your name, picture and About me. Publish it?", "Flops", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Settings copy = Share.Decode(Share.Encode(mine));
            copy.Image = "";
            message.Text = "Publishing...";
            SendProfile(delegate
            {
                Cloud.Call(this, "flops_post", delegate(string reply)
                {
                    if (reply == "ERR|login") { SignedOut(); return; }
                    if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                    page = 0;
                    onlyUser = null;
                    filter.Selected = 0;
                    Reload();
                }, "p_token", token, "p_kind", "crosshair", "p_caption", title, "p_data", Share.Encode(copy));
            });
        }

        void See(string who)
        {
            using (PlayerProfileDialog profile = new PlayerProfileDialog(who, token))
            {
                profile.ShowDialog(FindForm());
                if (profile.ShowTheirs) { onlyUser = who; page = 0; Reload(); }
                else if (profile.FollowChanged) Reload();
            }
        }

        void Follow(Shared item)
        {
            if (item == null) return;
            bool on = !item.Following;
            if (!Joined()) return;
            Cloud.Call(this, "flops_follow", delegate(string reply)
            {
                if (reply == "ERR|login") { SignedOut(); return; }
                Reload();
            }, "p_token", token, "p_name", item.Name, "p_on", on ? "true" : "false");
        }

        void Ban(Shared item)
        {
            if (item == null || !Joined()) return;
            if (MessageBox.Show(FindForm(), "Ban " + item.Name + "? Their crosshairs and profile get hidden and they can't publish.\n\nYou can unban them on the Follow page.", "Flops", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Cloud.Call(this, "flops_ban", delegate(string reply)
            {
                if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                page = 0;
                Reload();
            }, "p_token", token, "p_name", item.Name, "p_on", "true");
        }

        void Remove(Shared item)
        {
            if (item == null || !Joined()) return;
            string question = item.CanDelete ? "Delete this crosshair from the community?" : "Report this as bad?";
            if (MessageBox.Show(FindForm(), question, "Flops", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Cloud.Call(this, item.CanDelete ? "flops_delete" : "flops_report", delegate(string reply)
            {
                if (reply == "ERR|login") { SignedOut(); return; }
                Reload();
                if (!item.CanDelete) message.Text = "Reported.";
            }, "p_token", token, "p_id", item.Id);
        }
    }


    // one player on the Follow page; click to open their profile
    class PlayerRow : Widget
    {
        public string Who = "", Info = "", Role = "";
        public Image Face;
        public bool Owner;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            RectangleF r = new RectangleF(1, 1, Width - 3, Height - 3);
            Theme.Fill(g, r, 12, Animator.Mix(Theme.Raised, Theme.Hover, Glow));
            Theme.Stroke(g, r, 12, Animator.Mix(Theme.Line, Theme.Violet, Glow));
            int rank = Banner.Kind(Owner, Role);
            if (rank > 0)
            {
                Banner.Draw(g, r, 12, rank);
                Theme.Fill(g, r, 12, Color.FromArgb((int)(30 * Glow), Color.White));
            }
            float d = Height - 16;
            RectangleF spot = Owner ? new RectangleF(13, 14, d - 6, d - 6) : new RectangleF(10, 7, d, d);
            Cloud.Avatar(g, spot, Face, Who);
            if (Owner) Crown.Draw(g, spot);
            Theme.Write(g, Who, Font, rank > 0 ? Banner.Ink(rank) : Theme.Text, new RectangleF(d + 22, 6, Width - d - 30, Height * 0.45f), StringAlignment.Near);
            if (Owner) FounderFrame.Draw(g, r, 12, new RectangleF(Width - 92, (Height - 20) / 2f, 78, 20), Color.FromArgb(56, 39, 8), Color.FromArgb(255, 226, 140));
            else if (Role.Length > 0) FounderFrame.Tag(g, new RectangleF(Width - Width * 0.28f, Height * 0.33f, Width * 0.25f, Height * 0.34f), Role);
            Theme.Write(g, Info, Font, rank > 0 ? Banner.SoftInk(rank) : Theme.Muted, new RectangleF(d + 22, Height * 0.48f, Width - d - 30, Height * 0.4f), StringAlignment.Near);
        }
    }

    // The Follow page: find players, follow them, open their profiles
    class FollowPage : Buffered
    {
        const int Slots = 6;
        readonly PlayersPanel account;
        readonly Action<string> showCrosshairs;
        readonly TabStrip filter;
        readonly TextBox search;
        readonly PlayerRow[] rows = new PlayerRow[Slots];
        readonly FButton[] follows = new FButton[Slots], bans = new FButton[Slots];
        readonly bool[] following = new bool[Slots], banned = new bool[Slots];
        readonly FButton back, next, join;
        readonly Label message;
        int page, request;

        public FollowPage(PlayersPanel players, Action<string> showTheirCrosshairs)
        {
            account = players;
            showCrosshairs = showTheirCrosshairs;
            SetBounds(0, 0, 546, 532);
            BackColor = Theme.Panel;
            Font = new Font("Segoe UI", 9.5f);

            filter = new TabStrip();
            filter.SetBounds(0, 1, 220, 30);
            filter.Items = new string[] { "Find players", "Following" };
            filter.Font = new Font("Segoe UI Semibold", 9.5f);
            filter.Changed += delegate { page = 0; Reload(); };
            Controls.Add(filter);

            search = new TextBox();
            search.SetBounds(236, 4, 210, 26);
            search.BorderStyle = BorderStyle.FixedSingle;
            search.BackColor = Theme.Raised;
            search.ForeColor = Theme.Text;
            search.Font = new Font("Segoe UI", 10.5f);
            search.MaxLength = 20;
            search.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; page = 0; Reload(); }
            };
            Controls.Add(search);
            Add("Search", 452, 0, 94, delegate { page = 0; Reload(); });

            for (int i = 0; i < Slots; i++)
            {
                int slot = i, y = 42 + i * 66;
                PlayerRow row = new PlayerRow();
                row.SetBounds(0, y, 436, 58);
                row.Font = new Font("Segoe UI Semibold", 10f);
                row.Visible = false;
                row.Click += delegate { See(rows[slot].Who); };
                Controls.Add(row);
                rows[i] = row;
                follows[i] = Add("Follow", 444, y + 13, 102, delegate { Follow(slot); });
                follows[i].Visible = false;
                bans[i] = Add("Ban", 444, y + 30, 102, delegate { Ban(slot); });
                bans[i].Visible = false;
            }

            back = Add("< Back", 0, 442, 80, delegate { page--; Reload(); });
            next = Add("Next >", 466, 442, 80, delegate { page++; Reload(); });
            back.Visible = next.Visible = false;
            message = new Label();
            message.SetBounds(86, 446, 374, 40);
            message.ForeColor = Theme.Muted;
            message.TextAlign = ContentAlignment.TopCenter;
            message.UseMnemonic = false;
            Controls.Add(message);
            join = Add("Join so people can follow you", 143, 492, 260, delegate { if (account.Joined()) Reload(); });
            join.Accent = true;
        }

        FButton Add(string text, int x, int y, int w, EventHandler click)
        {
            FButton b = new FButton();
            b.SetBounds(x, y, w, 32);
            b.Text = text;
            b.Font = new Font("Segoe UI Semibold", 9f);
            b.Click += click;
            Controls.Add(b);
            return b;
        }

        public void Reload()
        {
            page = Math.Max(0, page);
            int mine = ++request;       // only the newest answer counts
            join.Visible = account.Token == null;
            if (filter.Selected == 1 && account.Token == null)
            {
                Fill(new List<string[]>());
                message.Text = "Join to start following players.";
                return;
            }
            message.Text = "Loading...";
            Cloud.Call(this, "flops_players", delegate(string reply)
            {
                if (mine != request) return;
                if (reply == "ERR|login") { account.SignedOut(); Reload(); return; }
                if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                List<string[]> list = new List<string[]>();
                foreach (string line in reply.Substring(3).Split(';'))     // OK|row;row;...
                {
                    string[] f = line.Split(',');
                    if (f.Length >= 6) list.Add(f);
                }
                Fill(list);
            }, "p_token", account.Token, "p_following", filter.Selected == 1 ? "true" : "false", "p_search", search.Text.Trim(), "p_page", page.ToString());
        }

        void Fill(List<string[]> list)
        {
            for (int i = 0; i < Slots; i++)
            {
                if (rows[i].Face != null) { rows[i].Face.Dispose(); rows[i].Face = null; }
                bool used = i < list.Count;
                rows[i].Visible = used;
                follows[i].Visible = false;
                bans[i].Visible = false;
                if (!used) continue;
                string[] f = list[i];
                try { rows[i].Who = Cloud.FromB64(f[0]); }
                catch (FormatException) { rows[i].Visible = false; continue; }
                rows[i].Face = Cloud.Picture(f[1]);
                bool me = f[5] == "1";
                rows[i].Owner = f.Length > 6 && f[6] == "1";
                rows[i].Role = "";
                try { if (f.Length > 9) rows[i].Role = Cloud.FromB64(f[9]); }
                catch (FormatException) { }
                rows[i].Info = f[2] + " followers  |  " + f[3] + " crosshairs" + (me ? "  |  this is you" : "");
                following[i] = f[4] == "1";
                follows[i].Text = following[i] ? "Unfollow" : "Follow";
                follows[i].Accent = !following[i];
                banned[i] = f.Length > 7 && f[7] == "1";
                bool canBan = f.Length > 8 && f[8] == "1" && !me;
                if (banned[i]) rows[i].Info = "BANNED  |  " + rows[i].Info;
                follows[i].Visible = !me && !banned[i];
                bans[i].Visible = canBan;
                bans[i].Text = banned[i] ? "Unban" : "Ban";
                // stacked when there are two buttons (sizes follow the screen scaling)
                int top = rows[i].Top, tall = rows[i].Height, x = follows[i].Left, w = follows[i].Width;
                if (canBan) follows[i].SetBounds(x, top, w, tall / 2 - 1);
                else follows[i].SetBounds(x, top + tall * 13 / 58, w, tall * 32 / 58);
                bans[i].SetBounds(x, banned[i] ? top + tall / 4 : top + tall / 2 + 1, w, tall / 2 - 1);
                bans[i].Invalidate();
                rows[i].Invalidate();
                follows[i].Invalidate();
            }
            back.Visible = page > 0;
            next.Visible = list.Count > Slots;     // the server sends one extra if there is more
            message.Text = list.Count > 0 ? "Click a player to see their profile."
                : filter.Selected == 1 ? "You aren't following anyone yet." : "No players found.";
        }

        void Ban(int slot)
        {
            string who = rows[slot].Who;
            bool on = !banned[slot];
            if (!account.Joined()) return;
            string question = on ? "Ban " + who + "? Their crosshairs and profile get hidden and they can't publish." : "Unban " + who + "?";
            if (MessageBox.Show(FindForm(), question, "Flops", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Cloud.Call(this, "flops_ban", delegate(string reply)
            {
                if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                Reload();
            }, "p_token", account.Token, "p_name", who, "p_on", on ? "true" : "false");
        }

        void Follow(int slot)
        {
            string who = rows[slot].Who;
            bool on = !following[slot];
            if (!account.Joined()) return;
            Cloud.Call(this, "flops_follow", delegate(string reply)
            {
                if (reply == "ERR|login") { account.SignedOut(); }
                else if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                Reload();
            }, "p_token", account.Token, "p_name", who, "p_on", on ? "true" : "false");
        }

        void See(string who)
        {
            using (PlayerProfileDialog profile = new PlayerProfileDialog(who, account.Token))
            {
                profile.ShowDialog(FindForm());
                if (profile.ShowTheirs) showCrosshairs(who);
                else if (profile.FollowChanged) Reload();
            }
        }
    }

    // Founder only: give players a role like Co Owner, or take it away
    class RolesPage : Buffered
    {
        readonly PlayersPanel account;
        readonly TextBox who;
        readonly ComboBox role;
        readonly ListBox holders;
        readonly Label message;
        readonly List<string[]> shown = new List<string[]>();

        public RolesPage(PlayersPanel players)
        {
            account = players;
            SetBounds(0, 0, 546, 532);
            BackColor = Theme.Panel;
            Font = new Font("Segoe UI", 9.5f);

            Caption("Roles", 0, new Font("Segoe UI Semibold", 14f), Theme.Text, 30);
            Caption("PLAYER USERNAME", 46, Font, Theme.Muted, 20);
            who = new TextBox();
            who.SetBounds(0, 68, 260, 26);
            who.BorderStyle = BorderStyle.FixedSingle;
            who.BackColor = Theme.Raised;
            who.ForeColor = Theme.Text;
            who.Font = new Font("Segoe UI", 10.5f);
            who.MaxLength = 20;
            Controls.Add(who);

            Caption("ROLE (pick one or type a new one)", 108, Font, Theme.Muted, 20);
            role = new ComboBox();
            role.SetBounds(0, 130, 260, 26);
            role.FlatStyle = FlatStyle.Flat;
            role.BackColor = Theme.Raised;
            role.ForeColor = Theme.Text;
            role.Font = new Font("Segoe UI", 10.5f);
            role.MaxLength = 16;
            role.Items.Add("Co Owner");
            role.Text = "Co Owner";
            Controls.Add(role);

            Add("Give role", 0, 174, 126, delegate { Set(role.Text.Trim()); }).Accent = true;
            Add("Remove role", 134, 174, 126, delegate { Set(""); });
            message = Caption("", 216, Font, Theme.Muted, 40);

            Caption("PEOPLE WITH ROLES", 264, Font, Theme.Muted, 20);
            holders = new ListBox();
            holders.SetBounds(0, 288, 546, 200);
            holders.BorderStyle = BorderStyle.FixedSingle;
            holders.BackColor = Theme.Raised;
            holders.ForeColor = Theme.Text;
            holders.Font = new Font("Segoe UI", 10.5f);
            holders.IntegralHeight = false;
            holders.SelectedIndexChanged += delegate
            {
                int i = holders.SelectedIndex;
                if (i < 0 || i >= shown.Count) return;
                who.Text = shown[i][0];
                role.Text = shown[i][1];
            };
            Controls.Add(holders);
        }

        Label Caption(string text, int y, Font font, Color color, int height)
        {
            Label l = new Label();
            l.SetBounds(0, y, 546, height);
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.UseMnemonic = false;
            Controls.Add(l);
            return l;
        }

        FButton Add(string text, int x, int y, int w, EventHandler click)
        {
            FButton b = new FButton();
            b.SetBounds(x, y, w, 34);
            b.Text = text;
            b.Font = new Font("Segoe UI Semibold", 9f);
            b.Click += click;
            Controls.Add(b);
            return b;
        }

        public void Reload()
        {
            if (account.Token == null) { message.Text = "Join on the Follow page as MrFlopper first."; return; }
            Cloud.Call(this, "flops_roles", delegate(string reply)
            {
                if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                shown.Clear();
                holders.Items.Clear();
                foreach (string line in reply.Substring(3).Split(';'))
                {
                    string[] f = line.Split(',');
                    if (f.Length < 2) continue;
                    try
                    {
                        string[] pair = { Cloud.FromB64(f[0]), Cloud.FromB64(f[1]) };
                        shown.Add(pair);
                        holders.Items.Add(pair[0] + "   -   " + pair[1]);
                    }
                    catch (FormatException) { }
                }
            }, "p_token", account.Token);
        }

        void Set(string value)
        {
            string name = who.Text.Trim();
            if (name.Length == 0) { message.Text = "Type the player's username."; return; }
            if (!account.Joined()) return;
            message.Text = "Saving...";
            Cloud.Call(this, "flops_role", delegate(string reply)
            {
                if (reply == "ERR|login") { account.SignedOut(); return; }
                if (reply.StartsWith("ERR|")) { message.Text = reply.Substring(4); return; }
                message.Text = value.Length > 0 ? name + " is now " + value + "." : "Removed " + name + "'s role.";
                Reload();
            }, "p_token", account.Token, "p_name", name, "p_role", value);
        }
    }
    static class Hsv
    {
        public static Color From(float h, float s, float v)
        {
            h = ((h % 360) + 360) % 360;
            float c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
            float r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromArgb((int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
        }
    }

    // Panel with rounded corners
    class Rounded : Buffered
    {
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width < 2 || Height < 2) return;
            using (GraphicsPath path = Theme.Round(new RectangleF(0, 0, Width, Height), Math.Max(10, Width / 45)))
                Region = new Region(path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Fx.Edge(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), Math.Max(10, Width / 45));
        }
    }

    // Segmented tabs with a pill that slides to the selected one
    class TabStrip : Widget
    {
        public string[] Items = new string[0];
        public event Action<int> Changed;
        int selected, hover = -1;
        float pos;

        public int Selected
        {
            get { return selected; }
            set
            {
                if (value == selected || value < 0 || value >= Items.Length) return;
                selected = value;
                Animate();
                if (Changed != null) Changed(value);
            }
        }

        protected override bool Step()
        {
            bool done = base.Step();
            float target = selected;
            pos = Animator.Toward(pos, target, 0.25f);
            return done && pos == target;
        }

        int At(int x) { return Math.Max(0, Math.Min(Items.Length - 1, x * Items.Length / Math.Max(1, Width))); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = At(e.X);
            if (i != hover) { hover = i; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Selected = At(e.X); base.OnMouseDown(e); }
        protected override bool IsInputKey(Keys key) { return key == Keys.Left || key == Keys.Right || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Selected--;
            if (e.KeyCode == Keys.Right) Selected++;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            float w = (Width - 6f) / Math.Max(1, Items.Length);
            Theme.Fill(g, new RectangleF(0, 0, Width, Height), 12, Theme.Back);
            Theme.Stroke(g, new RectangleF(0, 0, Width - 1, Height - 1), 12, Theme.Line);
            if (hover >= 0 && hover != selected)
                Theme.Fill(g, new RectangleF(3 + hover * w, 3, w, Height - 6), 10, Theme.Panel);
            RectangleF pill = new RectangleF(3 + pos * w, 3, w, Height - 7);
            Theme.Fill(g, pill, 10, Theme.Raised);
            Theme.Stroke(g, pill, 10, Theme.Line);
            Theme.Gradient(g, new RectangleF(pill.X + w * 0.3f, pill.Bottom - 3, w * 0.4f, 3), 1.5f);
            for (int i = 0; i < Items.Length; i++)
                Theme.Write(g, Items[i], Font, i == selected ? Color.White : Theme.Muted,
                    new RectangleF(3 + i * w, 0, w, Height), StringAlignment.Center);
        }
    }

    // Sidebar button with a drawn icon
    class NavItem : FButton
    {
        public int Glyph;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            RectangleF r = new RectangleF(1, 1, Width - 2, Height - 2);
            if (Selected)
            {
                Theme.Fill(g, r, 12, Animator.Mix(Theme.Panel, Theme.Violet, 0.2f));
                Theme.Stroke(g, r, 12, Animator.Mix(Theme.Line, Theme.Violet, 0.6f));
                Theme.Gradient(g, new RectangleF(1, Height * 0.26f, 4, Height * 0.48f), 2);
            }
            else Theme.Fill(g, r, 12, Animator.Mix(Theme.Back, Theme.Raised, Glow));
            Color ink = Selected ? Color.White : Animator.Mix(Theme.Muted, Color.White, Glow);
            float u = Height / 48f, x = 14 * u + 3 * u * Glow, y = 13 * u;
            using (Pen p = new Pen(ink, 2 * u))
            {
                if (Glyph == 0)
                {
                    g.DrawEllipse(p, x + 3 * u, y + 3 * u, 16 * u, 16 * u);
                    g.DrawLine(p, x + 11 * u, y, x + 11 * u, y + 7 * u);
                    g.DrawLine(p, x + 11 * u, y + 15 * u, x + 11 * u, y + 22 * u);
                    g.DrawLine(p, x, y + 11 * u, x + 7 * u, y + 11 * u);
                    g.DrawLine(p, x + 15 * u, y + 11 * u, x + 22 * u, y + 11 * u);
                }
                else if (Glyph == 1)
                {
                    g.DrawRectangle(p, x, y + 2 * u, 22 * u, 15 * u);
                    g.DrawLine(p, x + 6 * u, y + 21 * u, x + 16 * u, y + 21 * u);
                    using (SolidBrush b = new SolidBrush(ink))
                        g.FillPolygon(b, new PointF[] { new PointF(x + 8 * u, y + 5 * u), new PointF(x + 16 * u, y + 9.5f * u), new PointF(x + 8 * u, y + 14 * u) });
                }
                else if (Glyph == 2)
                {
                    g.DrawArc(p, x, y + 4 * u, 10 * u, 14 * u, 90, 180);
                    g.DrawArc(p, x + 12 * u, y + 4 * u, 10 * u, 14 * u, 270, 180);
                    g.DrawLine(p, x + 5 * u, y + 4 * u, x + 17 * u, y + 4 * u);
                    g.DrawLine(p, x + 5 * u, y + 18 * u, x + 17 * u, y + 18 * u);
                    g.DrawLine(p, x + 4 * u, y + 11 * u, x + 9 * u, y + 11 * u);
                    g.DrawLine(p, x + 6.5f * u, y + 8.5f * u, x + 6.5f * u, y + 13.5f * u);
                    using (SolidBrush b = new SolidBrush(ink))
                        g.FillEllipse(b, x + 14 * u, y + 9 * u, 4 * u, 4 * u);
                }
                else if (Glyph == 5)     // crown
                {
                    g.DrawPolygon(p, new PointF[] { new PointF(x + 2 * u, y + 18 * u), new PointF(x, y + 5 * u), new PointF(x + 6 * u, y + 10 * u),
                        new PointF(x + 11 * u, y + 2 * u), new PointF(x + 16 * u, y + 10 * u), new PointF(x + 22 * u, y + 5 * u), new PointF(x + 20 * u, y + 18 * u) });
                }
                else if (Glyph == 4)     // two people
                {
                    g.DrawEllipse(p, x + 4 * u, y + 2 * u, 8 * u, 8 * u);
                    g.DrawArc(p, x, y + 12 * u, 16 * u, 16 * u, 180, 180);
                    g.DrawArc(p, x + 12 * u, y + 3 * u, 7 * u, 7 * u, 270, 270);
                    g.DrawArc(p, x + 10 * u, y + 13 * u, 13 * u, 14 * u, 270, 90);
                }
                else
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float line = y + (4 + i * 7) * u;
                        g.DrawLine(p, x, line, x + 22 * u, line);
                        using (SolidBrush b = new SolidBrush(ink))
                            g.FillEllipse(b, x + (i == 1 ? 13 : 4) * u, line - 3.5f * u, 7 * u, 7 * u);
                    }
                }
            }
            if (Hot) Fx.Shine(g, r, 12, Glow);
            Theme.Write(g, Text, Font, ink, new RectangleF(x + 32 * u, 0, Width - x - 32 * u, Height), StringAlignment.Near);
        }
    }

    // Saturation / brightness square with a hue bar underneath
    class ColorPicker : Widget
    {
        public event Action<Color> Picked;
        float hue, sat = 1, val = 1;
        int drag;    // 0 none, 1 square, 2 hue bar

        public ColorPicker() { Cursor = Cursors.Cross; }

        public void Show(Color c)
        {
            if (c.ToArgb() == Hsv.From(hue, sat, val).ToArgb()) return;
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            if (max != min) hue = c.GetHue();
            sat = max == 0 ? 0 : (max - min) / (float)max;
            val = max / 255f;
            Invalidate();
        }

        float BarHeight { get { return Math.Max(12f, Height * 0.09f); } }
        float SquareHeight { get { return Height - BarHeight - 10; } }

        static float Unit(float v) { return Math.Max(0f, Math.Min(1f, v)); }

        void Pick(int x, int y)
        {
            if (drag == 1)
            {
                sat = Unit(x / (float)(Width - 1));
                val = 1 - Unit(y / SquareHeight);
            }
            else if (drag == 2) hue = Unit(x / (float)(Width - 1)) * 359.9f;
            else return;
            Invalidate();
            if (Picked != null) Picked(Hsv.From(hue, sat, val));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left) { drag = e.Y <= SquareHeight + 5 ? 1 : 2; Pick(e.X, e.Y); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e) { Pick(e.X, e.Y); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { drag = 0; base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            RectangleF box = new RectangleF(0, 0, Width, SquareHeight);
            using (LinearGradientBrush a = new LinearGradientBrush(box, Color.White, Hsv.From(hue, 1, 1), 0f))
            {
                a.WrapMode = WrapMode.TileFlipXY;
                g.FillRectangle(a, box);
            }
            using (LinearGradientBrush b = new LinearGradientBrush(box, Color.Transparent, Color.Black, 90f))
            {
                b.WrapMode = WrapMode.TileFlipXY;
                g.FillRectangle(b, box);
            }
            RectangleF bar = new RectangleF(0, Height - BarHeight, Width, BarHeight);
            using (LinearGradientBrush rainbow = new LinearGradientBrush(bar, Color.Red, Color.Red, 0f))
            {
                ColorBlend blend = new ColorBlend();
                blend.Colors = new Color[] { Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta, Color.Red };
                blend.Positions = new float[] { 0f, 0.167f, 0.333f, 0.5f, 0.667f, 0.833f, 1f };
                rainbow.InterpolationColors = blend;
                g.FillRectangle(rainbow, bar);
            }
            float x = sat * (Width - 1), y = (1 - val) * SquareHeight, hx = hue / 360f * (Width - 1);
            using (Pen ring = new Pen(Color.White, 2))
            using (Pen shade = new Pen(Color.Black, 1))
            {
                g.DrawEllipse(shade, x - 7, y - 7, 14, 14);
                g.DrawEllipse(ring, x - 6, y - 6, 12, 12);
                g.DrawRectangle(shade, hx - 4, bar.Y - 1, 8, bar.Height);
                g.DrawRectangle(ring, hx - 3, bar.Y, 6, bar.Height - 2);
            }
        }
    }

    // A local account: the password is never stored, only a salted PBKDF2 hash of it
    class LocalAccount
    {
        public string Name;
        public byte[] Salt, Hash;
        public bool SignedIn;

        static byte[] HashOf(string password, byte[] salt)
        {
            using (System.Security.Cryptography.Rfc2898DeriveBytes key =
                   new System.Security.Cryptography.Rfc2898DeriveBytes(password, salt, 100000))
                return key.GetBytes(32);
        }

        public static LocalAccount Create(string name, string password)
        {
            LocalAccount a = new LocalAccount();
            a.Name = name;
            a.Salt = new byte[16];
            using (System.Security.Cryptography.RandomNumberGenerator rng = System.Security.Cryptography.RandomNumberGenerator.Create())
                rng.GetBytes(a.Salt);
            a.Hash = HashOf(password, a.Salt);
            a.SignedIn = true;
            return a;
        }

        public bool Matches(string name, string password)
        {
            byte[] tried = HashOf(password, Salt);
            int difference = tried.Length ^ Hash.Length;
            for (int i = 0; i < tried.Length && i < Hash.Length; i++) difference |= tried[i] ^ Hash[i];
            return difference == 0 && string.Equals(name, Name, StringComparison.OrdinalIgnoreCase);
        }

        public void Save(string path)
        {
            File.WriteAllLines(path, new string[] { Name, Convert.ToBase64String(Salt), Convert.ToBase64String(Hash), SignedIn ? "1" : "0" });
        }

        public static LocalAccount Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string[] lines = File.ReadAllLines(path);
                LocalAccount a = new LocalAccount();
                a.Name = lines[0];
                a.Salt = Convert.FromBase64String(lines[1]);
                a.Hash = Convert.FromBase64String(lines[2]);
                a.SignedIn = lines[3] == "1";
                return a;
            }
            catch (Exception) { return null; }
        }
    }

    // Small dark window for creating an account or logging in
    class LoginDialog : Form
    {
        readonly TextBox name, password, again;
        readonly Label problem;
        readonly LocalAccount existing;
        public LocalAccount Result;
        public bool Delete;

        public LoginDialog(LocalAccount current)
        {
            existing = current;
            bool creating = current == null;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = creating ? "Create account" : "Log in";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(320, creating ? 326 : 300);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            int y = 16;
            name = AddField("USERNAME", ref y, false);
            password = AddField("PASSWORD", ref y, true);
            if (creating) again = AddField("CONFIRM PASSWORD", ref y, true);
            if (!creating) name.Text = current.Name;

            problem = new Label();
            problem.SetBounds(20, y, 280, 34);
            problem.ForeColor = Color.FromArgb(255, 120, 130);
            Controls.Add(problem);
            y += 38;

            FButton ok = AddButton(creating ? "Create account" : "Log in", y);
            ok.Accent = true;
            ok.Click += delegate { Submit(); };

            if (!creating)
            {
                FButton forgot = AddButton("Forgot it? Delete account", y + 42);
                forgot.Click += delegate
                {
                    if (MessageBox.Show(this, "Delete this account? Your crosshairs are kept.", "Flops", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    Delete = true;
                    DialogResult = DialogResult.OK;
                };
            }
            ResumeLayout(false);
        }

        TextBox AddField(string caption, ref int y, bool hidden)
        {
            Label label = new Label();
            label.Text = caption;
            label.ForeColor = Theme.Muted;
            label.SetBounds(20, y, 280, 20);
            Controls.Add(label);
            TextBox box = new TextBox();
            box.SetBounds(20, y + 22, 280, 26);
            box.BorderStyle = BorderStyle.FixedSingle;
            box.BackColor = Theme.Raised;
            box.ForeColor = Theme.Text;
            box.Font = new Font("Segoe UI", 10.5f);
            box.MaxLength = hidden ? 64 : 20;
            box.UseSystemPasswordChar = hidden;
            box.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Submit(); }
                if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
            };
            Controls.Add(box);
            y += 60;
            return box;
        }

        FButton AddButton(string text, int y)
        {
            FButton b = new FButton();
            b.Text = text;
            b.SetBounds(20, y, 280, 34);
            Controls.Add(b);
            return b;
        }

        void Submit()
        {
            string user = name.Text.Trim();
            if (existing == null)
            {
                if (user.Length < 3) { problem.Text = "Username needs at least 3 characters."; return; }
                if (password.Text.Length < 6) { problem.Text = "Password needs at least 6 characters."; return; }
                if (password.Text != again.Text) { problem.Text = "The passwords don't match."; return; }
                Result = LocalAccount.Create(user, password.Text);
            }
            else
            {
                if (!existing.Matches(user, password.Text)) { problem.Text = "Wrong username or password."; return; }
                existing.SignedIn = true;
                Result = existing;
            }
            DialogResult = DialogResult.OK;
        }
    }

    // Asks what to call a saved crosshair
    class NameDialog : Form
    {
        public string Chosen = "";

        public NameDialog()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Save crosshair";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(320, 126);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            Label label = new Label();
            label.Text = "NAME";
            label.ForeColor = Theme.Muted;
            label.SetBounds(20, 14, 280, 20);
            Controls.Add(label);

            TextBox box = new TextBox();
            box.SetBounds(20, 36, 280, 26);
            box.MaxLength = 24;
            box.BorderStyle = BorderStyle.FixedSingle;
            box.BackColor = Theme.Raised;
            box.ForeColor = Theme.Text;
            box.Font = new Font("Segoe UI", 10.5f);
            box.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Chosen = box.Text; DialogResult = DialogResult.OK; }
                if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
            };
            Controls.Add(box);

            FButton save = new FButton();
            save.Text = "Save";
            save.Accent = true;
            save.SetBounds(20, 78, 136, 34);
            save.Click += delegate { Chosen = box.Text; DialogResult = DialogResult.OK; };
            Controls.Add(save);
            FButton cancel = new FButton();
            cancel.Text = "Cancel";
            cancel.SetBounds(164, 78, 136, 34);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            Controls.Add(cancel);
            ResumeLayout(false);
        }
    }

    // Lets the player drag and zoom a photo until it looks right in the round profile picture
    class CropDialog : Form
    {
        readonly Bitmap photo;
        readonly Buffered view;
        readonly Slider zoom;
        float centerX, centerY;     // the point of the photo shown in the middle
        Point last;

        public CropDialog(Bitmap source)
        {
            photo = source;
            centerX = photo.Width / 2f;
            centerY = photo.Height / 2f;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Fit your picture";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(320, 420);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            view = new Buffered();
            view.SetBounds(20, 16, 280, 280);
            view.Cursor = Cursors.SizeAll;
            view.Paint += PaintView;
            view.MouseDown += delegate(object o, MouseEventArgs e) { last = e.Location; };
            view.MouseMove += delegate(object o, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                float perPixel = Side / view.Width;
                centerX -= (e.X - last.X) * perPixel;
                centerY -= (e.Y - last.Y) * perPixel;
                last = e.Location;
                Keep();
            };
            Controls.Add(view);

            zoom = new Slider();
            zoom.SetBounds(20, 308, 280, 42);
            zoom.Text = "Zoom (drag the picture to move it)";
            zoom.Minimum = 100;
            zoom.Maximum = 400;
            zoom.Value = 100;
            zoom.ValueChanged += delegate { Keep(); };
            Controls.Add(zoom);

            FButton use = new FButton();
            use.Text = "Use this";
            use.Accent = true;
            use.SetBounds(20, 366, 136, 34);
            use.Click += delegate { DialogResult = DialogResult.OK; };
            Controls.Add(use);
            FButton cancel = new FButton();
            cancel.Text = "Cancel";
            cancel.SetBounds(164, 366, 136, 34);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            Controls.Add(cancel);
            ResumeLayout(false);
        }

        // how many photo pixels wide the visible square is
        float Side { get { return Math.Min(photo.Width, photo.Height) * 100f / zoom.Value; } }

        // never show past the edge of the photo
        void Keep()
        {
            float half = Side / 2;
            centerX = Math.Max(half, Math.Min(photo.Width - half, centerX));
            centerY = Math.Max(half, Math.Min(photo.Height - half, centerY));
            view.Invalidate();
        }

        void Draw(Graphics g, int size)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float side = Side;
            g.DrawImage(photo, new RectangleF(0, 0, size, size),
                new RectangleF(centerX - side / 2, centerY - side / 2, side, side), GraphicsUnit.Pixel);
        }

        public Bitmap Cut(int size)
        {
            Bitmap result = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(result)) Draw(g, size);
            return result;
        }

        void PaintView(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Draw(g, view.Width);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF circle = new RectangleF(1, 1, view.Width - 3, view.Height - 3);
            using (GraphicsPath outside = new GraphicsPath())     // darken what gets cut off
            {
                outside.AddRectangle(new Rectangle(-1, -1, view.Width + 2, view.Height + 2));
                outside.AddEllipse(circle);
                using (SolidBrush shade = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillPath(shade, outside);
            }
            using (Pen ring = new Pen(Theme.Violet, 3)) g.DrawEllipse(ring, circle);
        }
    }

    // Profile window: picture, "about me", a couple of stats and log out
    class ProfileDialog : Form
    {
        readonly string pictureFile, aboutFile;
        readonly Buffered avatar;
        readonly TextBox about;
        readonly string name;
        Image face;
        public bool LogOut, Founder;

        public static Image LoadFace(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (Image img = Image.FromFile(path)) return new Bitmap(img);
            }
            catch (Exception) { return null; }
        }

        public ProfileDialog(string user, string since, int saved, string picturePath, string aboutPath)
        {
            name = user;
            pictureFile = picturePath;
            aboutFile = aboutPath;
            face = LoadFace(pictureFile);

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Your profile";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(320, 420);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            avatar = new Buffered();
            avatar.SetBounds(112, 4, 96, 114);
            avatar.BackColor = Color.Transparent;     // the founder banner shows through
            avatar.Paint += PaintAvatar;
            Controls.Add(avatar);

            AddLabel(user, 120, 30, new Font("Segoe UI Semibold", 14f), Theme.Text);
            AddLabel("Member since " + since + "  |  " + saved + " saved", 150, 22, Font, Theme.Muted);
            AddButton("Change picture", 20, 182, 136).Click += delegate { PickPicture(); };
            AddButton("Remove picture", 164, 182, 136).Click += delegate { RemovePicture(); };

            Label caption = AddLabel("ABOUT ME", 228, 20, Font, Theme.Muted);
            caption.TextAlign = ContentAlignment.MiddleLeft;
            about = new TextBox();
            about.SetBounds(20, 252, 280, 60);
            about.Multiline = true;
            about.MaxLength = 120;
            about.BorderStyle = BorderStyle.FixedSingle;
            about.BackColor = Theme.Raised;
            about.ForeColor = Theme.Text;
            try { if (File.Exists(aboutFile)) about.Text = File.ReadAllText(aboutFile); }
            catch (Exception) { }
            Controls.Add(about);

            FButton done = AddButton("Save profile", 20, 326, 280);
            done.Accent = true;
            done.Click += delegate { DialogResult = DialogResult.OK; };
            AddButton("Log out", 20, 368, 280).Click += delegate { LogOut = true; DialogResult = DialogResult.OK; };
            ResumeLayout(false);
        }

        // the text is kept however the window is closed
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try { File.WriteAllText(aboutFile, about.Text); }
            catch (Exception) { }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && face != null) { face.Dispose(); face = null; }
            base.Dispose(disposing);
        }

        Label AddLabel(string text, int y, int height, Font font, Color color)
        {
            Label l = new Label();
            l.SetBounds(20, y, 280, height);
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.TextAlign = ContentAlignment.MiddleCenter;
            l.UseMnemonic = false;
            Controls.Add(l);
            return l;
        }

        FButton AddButton(string text, int x, int y, int w)
        {
            FButton b = new FButton();
            b.Text = text;
            b.SetBounds(x, y, w, 34);
            Controls.Add(b);
            return b;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            if (Founder) Banner.Draw(e.Graphics, new RectangleF(8, 8, ClientSize.Width - 16, avatar.Top + avatar.Height * 0.7f - 8), 12, 1);
        }

        void PaintAvatar(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float size = avatar.Width * 0.85f;
            RectangleF spot = new RectangleF((avatar.Width - size) / 2, avatar.Height - size - 3, size, size);
            using (GraphicsPath circle = new GraphicsPath())
            {
                circle.AddEllipse(spot);
                if (face != null)
                {
                    GraphicsState state = g.Save();
                    g.SetClip(circle);
                    g.DrawImage(face, spot);
                    g.Restore(state);
                }
                else
                {
                    Theme.Gradient(g, spot, spot.Width / 2);
                    using (Font big = new Font("Segoe UI Semibold", 28f))
                        Theme.Write(g, name.Substring(0, Math.Min(1, name.Length)).ToUpper(), big, Color.White, spot, StringAlignment.Center);
                }
                using (Pen ring = new Pen(Theme.Violet, 3)) g.DrawPath(ring, circle);
            }
            if (Founder) Crown.Draw(g, spot);
        }

        void PickPicture()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (Bitmap full = OpenPhoto(d.FileName))
                    using (CropDialog crop = new CropDialog(full))
                    {
                        if (crop.ShowDialog(this) != DialogResult.OK) return;
                        using (Bitmap small = crop.Cut(256)) small.Save(pictureFile, ImageFormat.Png);
                    }
                    if (face != null) face.Dispose();
                    face = LoadFace(pictureFile);
                    avatar.Invalidate();
                }
                catch (Exception ex) { MessageBox.Show(this, "Could not use that picture: " + ex.Message, "Flops"); }
            }
        }

        // phone photos are often stored sideways, with a note saying which way is up
        static Bitmap OpenPhoto(string path)
        {
            using (Image img = Image.FromFile(path))
            {
                int turn = 1;
                if (Array.IndexOf(img.PropertyIdList, 0x0112) >= 0) turn = img.GetPropertyItem(0x0112).Value[0];
                Bitmap copy = new Bitmap(img);
                if (turn == 3) copy.RotateFlip(RotateFlipType.Rotate180FlipNone);
                if (turn == 6) copy.RotateFlip(RotateFlipType.Rotate90FlipNone);
                if (turn == 8) copy.RotateFlip(RotateFlipType.Rotate270FlipNone);
                return copy;
            }
        }

        void RemovePicture()
        {
            try { File.Delete(pictureFile); }
            catch (Exception) { }
            if (face != null) face.Dispose();
            face = null;
            avatar.Invalidate();
        }
    }

    // Header button that shows who is signed in
    class AccountButton : FButton
    {
        public Image Face;
        public bool Founder;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            RectangleF r = new RectangleF(1, 1, Width - 2, Height - 2);
            if (!Selected)
            {
                Theme.Gradient(g, r, 10);
                if (Glow > 0) Theme.Fill(g, r, 10, Color.FromArgb((int)(45 * Glow), Color.White));
                Theme.Write(g, Text, Font, Color.White, r, StringAlignment.Center);
                return;
            }
            Theme.Fill(g, r, 10, Animator.Mix(Theme.Raised, Theme.Hover, Glow));
            Theme.Stroke(g, r, 10, Theme.Line);
            float d = Height - 12;
            RectangleF spot = Founder ? new RectangleF(9, 12, d - 4, d - 4) : new RectangleF(7, 6, d, d);
            if (Face != null)
            {
                using (GraphicsPath circle = new GraphicsPath())
                {
                    circle.AddEllipse(spot);
                    GraphicsState state = g.Save();
                    g.SetClip(circle);
                    g.DrawImage(Face, spot);
                    g.Restore(state);
                }
            }
            else
            {
                Theme.Gradient(g, spot, d / 2);
                Theme.Write(g, Text.Substring(0, Math.Min(1, Text.Length)).ToUpper(), Font, Color.White, spot, StringAlignment.Center);
            }
            if (Founder) Crown.Draw(g, spot);
            float x = d + 16;
            Theme.Write(g, Text, Font, Theme.Text, new RectangleF(x, Height * 0.08f, Width - x - 4, Height * 0.46f), StringAlignment.Near);
            using (Font tiny = new Font("Segoe UI", 7.5f))
                Theme.Write(g, Founder ? "FOUNDER" : "Signed in", tiny, Founder ? Crown.Gold : Theme.Muted, new RectangleF(x, Height * 0.52f, Width - x - 4, Height * 0.38f), StringAlignment.Near);
        }
    }

    // Rain or snow drawn on a click-through layer that sits over the Flops window
    class Weather : Overlay
    {
        class Drop { public float X, Y, Speed, Size, Phase; public int Alpha; }

        readonly List<Drop> drops = new List<Drop>();
        readonly Random random = new Random();
        Bitmap canvas;
        int kind;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle &= ~0x8;   // stays with the app, not above every window
                return p;
            }
        }

        Drop Make(int width, int height, bool anywhere)
        {
            Drop d = new Drop();
            d.X = random.Next(-40, width + 40);
            d.Y = anywhere ? random.Next(height) : -random.Next(10, 80);
            d.Phase = (float)(random.NextDouble() * 6.28);
            float depth = (float)random.NextDouble();   // nearer drops are bigger and faster
            if (kind == 1) { d.Speed = 11 + depth * 11; d.Size = 9 + depth * 14; d.Alpha = 30 + (int)(depth * 70); }
            else { d.Speed = 0.6f + depth * 1.7f; d.Size = 1.5f + depth * 3.5f; d.Alpha = 60 + (int)(depth * 130); }
            return d;
        }

        public void Frame(int mode, int amount, Rectangle area)
        {
            if (area.Width < 2 || area.Height < 2) return;
            if (canvas == null || canvas.Size != area.Size)
            {
                if (canvas != null) canvas.Dispose();
                canvas = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
                drops.Clear();
            }
            if (mode != kind) { kind = mode; drops.Clear(); }
            float k = area.Height / 640f;
            int w = (int)(area.Width / k), h = 640;
            while (drops.Count < amount) drops.Add(Make(w, h, true));
            if (drops.Count > amount) drops.RemoveRange(amount, drops.Count - amount);

            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(k, k);
                for (int i = 0; i < drops.Count; i++)
                {
                    Drop d = drops[i];
                    d.Y += d.Speed;
                    if (kind == 1)
                    {
                        d.X -= d.Speed * 0.18f;
                        using (Pen pen = new Pen(Color.FromArgb(d.Alpha, 170, 200, 255), 1.2f))
                            g.DrawLine(pen, d.X, d.Y, d.X - d.Size * 0.18f, d.Y + d.Size);
                    }
                    else
                    {
                        d.Phase += 0.04f;
                        d.X += (float)Math.Sin(d.Phase) * 0.6f;
                        using (SolidBrush flake = new SolidBrush(Color.FromArgb(d.Alpha, Color.White)))
                            g.FillEllipse(flake, d.X, d.Y, d.Size, d.Size);
                    }
                    if (d.Y > h || d.X < -60) drops[i] = Make(w, h, false);
                }
            }
            Push(canvas, area.X, area.Y, 255);
        }
    }

    // The owner's GitHub token, encrypted for this Windows user and kept in AppData,
    // never in the app folder that gets shared.
    static class TokenStore
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Blob { public int Size; public IntPtr Data; }

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode)]
        static extern bool CryptProtectData(ref Blob input, string note, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
        [DllImport("crypt32.dll")]
        static extern bool CryptUnprotectData(ref Blob input, IntPtr note, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);

        static byte[] Crypt(byte[] data, bool protect)
        {
            Blob input = new Blob(), output = new Blob();
            input.Size = data.Length;
            input.Data = Marshal.AllocHGlobal(data.Length);
            try
            {
                Marshal.Copy(data, 0, input.Data, data.Length);
                bool ok = protect
                    ? CryptProtectData(ref input, "Flops", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output);
                if (!ok) throw new Exception("Windows could not protect the token.");
                byte[] result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(input.Data);
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }

        public static void Save(string path, string token)
        {
            File.WriteAllBytes(path, Crypt(System.Text.Encoding.UTF8.GetBytes(token), true));
        }

        public static string Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return System.Text.Encoding.UTF8.GetString(Crypt(File.ReadAllBytes(path), false));
            }
            catch (Exception) { return null; }
        }
    }

    // Opened with Ctrl+Shift+A. Useless without a token for the owner's repository.
    // The update window: what's new, with a loading bar under it
    class UpdateDialog : Form
    {
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly Action<Action<int, string>> install;
        readonly Buffered bar;
        readonly Label status;
        readonly FButton go, quit;
        float shown;
        int target, hold;
        bool working, finished;
        public string Problem = "";
        public bool AutoStart;

        public UpdateDialog(string notes, Action<Action<int, string>> installer)
        {
            install = installer;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Flops update";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(420, 370);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            Label heading = Line(18, 34, "A new update is out");
            heading.Font = new Font("Segoe UI Semibold", 15f);
            Line(62, 20, "WHAT'S NEW").ForeColor = Theme.Muted;

            TextBox log = new TextBox();
            log.SetBounds(20, 86, 380, 160);
            log.Multiline = true;
            log.ReadOnly = true;
            log.TabStop = false;
            log.ScrollBars = notes.Length > 250 ? ScrollBars.Vertical : ScrollBars.None;
            log.BorderStyle = BorderStyle.FixedSingle;
            log.BackColor = Theme.Raised;
            log.ForeColor = Theme.Text;
            log.Font = new Font("Segoe UI", 10.5f);
            log.Text = notes;
            Controls.Add(log);

            bar = new Buffered();
            bar.SetBounds(20, 260, 380, 14);
            bar.Paint += delegate(object o, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Theme.Fill(e.Graphics, new RectangleF(0, 0, bar.Width - 1, bar.Height - 1), (bar.Height - 1) / 2f, Theme.Raised);
                float width = (bar.Width - 1) * shown / 100f;
                if (width >= bar.Height) Theme.Gradient(e.Graphics, new RectangleF(0, 0, width, bar.Height - 1), (bar.Height - 1) / 2f);
            };
            Controls.Add(bar);
            status = Line(280, 22, "You need this update to keep using Flops.");
            status.ForeColor = Theme.Muted;

            go = new FButton();
            go.Text = "Install update";
            go.Accent = true;
            go.SetBounds(20, 316, 246, 36);
            go.Click += delegate { Begin(); };
            Controls.Add(go);
            quit = new FButton();
            quit.Text = "Close Flops";
            quit.SetBounds(276, 316, 124, 36);
            quit.Click += delegate { DialogResult = DialogResult.Cancel; };
            Controls.Add(quit);
            ResumeLayout(false);

            timer.Interval = 30;
            timer.Tick += delegate { Step(); };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (AutoStart) Begin();
        }

        Label Line(int y, int height, string text)
        {
            Label l = new Label();
            l.SetBounds(20, y, 380, height);
            l.Text = text;
            Controls.Add(l);
            return l;
        }

        void Begin()
        {
            if (working) return;
            working = true;
            go.Visible = quit.Visible = false;
            timer.Start();
            Thread worker = new Thread(delegate()
            {
                try
                {
                    install(delegate(int percent, string what)
                    {
                        BeginInvoke((MethodInvoker)delegate { target = percent; status.Text = what; });
                    });
                    BeginInvoke((MethodInvoker)delegate { target = 100; status.Text = "Done! Restarting..."; finished = true; });
                }
                catch (Exception ex)
                {
                    string reason = ex.Message;
                    BeginInvoke((MethodInvoker)delegate { Problem = reason; working = false; DialogResult = DialogResult.Abort; });
                }
            });
            worker.Start();
        }

        // the bar glides toward where the install has got to
        void Step()
        {
            shown = Math.Min(target, shown + Math.Max(0.25f, (target - shown) * 0.07f));
            bar.Invalidate();
            if (finished && shown >= 100 && ++hold > 20)     // leave the full bar up for a moment
            {
                working = false;
                timer.Stop();
                DialogResult = DialogResult.OK;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (working && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;   // don't stop halfway
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    // shared eye candy
    static class Fx
    {
        // a streak of light that crosses once as t goes from 0 to 1
        public static void Shine(Graphics g, RectangleF r, float radius, float t)
        {
            if (t <= 0.02f || t >= 0.98f) return;
            GraphicsState state = g.Save();
            using (GraphicsPath shape = Theme.Round(r, radius))
                g.SetClip(shape, CombineMode.Intersect);
            float x = r.X - r.Height + (r.Width + r.Height * 2) * t, wide = Math.Max(10, r.Height * 0.55f);
            using (SolidBrush light = new SolidBrush(Color.FromArgb(48, Color.White)))
                g.FillPolygon(light, new PointF[] { new PointF(x, r.Y), new PointF(x + wide, r.Y),
                    new PointF(x + wide - r.Height * 0.6f, r.Bottom), new PointF(x - r.Height * 0.6f, r.Bottom) });
            g.Restore(state);
        }

        // a panel border that glows at two opposite corners
        public static void Edge(Graphics g, RectangleF r, float radius)
        {
            Theme.Stroke(g, r, radius, Theme.Line);
            using (LinearGradientBrush fade = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1), Color.Black, Color.White, 35f))
            {
                ColorBlend blend = new ColorBlend();
                blend.Positions = new float[] { 0f, 0.28f, 0.72f, 1f };
                blend.Colors = new Color[] { Color.FromArgb(230, Theme.Violet), Color.FromArgb(0, Theme.Violet),
                    Color.FromArgb(0, Theme.Cyan), Color.FromArgb(230, Theme.Cyan) };
                fade.InterpolationColors = blend;
                using (Pen pen = new Pen(fade, 1.6f))
                using (GraphicsPath path = Theme.Round(r, radius))
                    g.DrawPath(pen, path);
            }
        }

        // a soft round light
        public static void Glow(Graphics g, float x, float y, float radius, Color c, int alpha)
        {
            if (radius < 1 || alpha < 1) return;
            using (GraphicsPath circle = new GraphicsPath())
            {
                circle.AddEllipse(x - radius, y - radius, radius * 2, radius * 2);
                using (PathGradientBrush light = new PathGradientBrush(circle))
                {
                    light.CenterColor = Color.FromArgb(Math.Min(255, alpha), c);
                    light.SurroundColors = new Color[] { Color.FromArgb(0, c) };
                    g.FillPath(light, circle);
                }
            }
        }
    }

    // The opening animation: a crosshair locks on, the logo lands, the name drops in
    class Intro : Form
    {
        const float Length = 2.7f;     // seconds
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly Stopwatch clock = new Stopwatch();
        readonly float[,] dust = new float[46, 4];     // x, y, speed, size
        readonly Font letters = new Font("Segoe UI", 58f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font tag = new Font("Segoe UI Semibold", 13f, FontStyle.Regular, GraphicsUnit.Pixel);

        public Intro()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, 320);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(9, 10, 15);
            Text = "Flops";
            Opacity = 0;
            ResumeLayout(false);

            Random random = new Random();
            for (int i = 0; i < dust.GetLength(0); i++)
            {
                dust[i, 0] = random.Next(560);
                dust[i, 1] = random.Next(320);
                dust[i, 2] = 12 + random.Next(46);
                dust[i, 3] = 1 + (float)random.NextDouble() * 2.2f;
            }
            timer.Interval = 15;
            timer.Tick += delegate
            {
                float t = (float)clock.Elapsed.TotalSeconds;
                if (t >= Length) { timer.Stop(); Close(); return; }
                Opacity = Math.Max(0, Math.Min(1, Math.Min(t / 0.2f, (Length - t) / 0.3f)));
                Invalidate();
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            using (GraphicsPath shape = Theme.Round(new RectangleF(0, 0, Width, Height), Width / 26f))
                Region = new Region(shape);
            clock.Start();
            timer.Start();
        }

        protected override void OnMouseDown(MouseEventArgs e) { Close(); }   // click to skip
        protected override void OnKeyDown(KeyEventArgs e) { Close(); }

        // 0 before "from", 1 after "to"
        static float Part(float t, float from, float to) { return Math.Max(0, Math.Min(1, (t - from) / (to - from))); }
        static float Ease(float k) { return 1 - (1 - k) * (1 - k) * (1 - k); }
        static float Bounce(float k) { float a = k - 1; return 1 + a * a * (2.7f * a + 1.7f); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float t = (float)clock.Elapsed.TotalSeconds;
            g.ScaleTransform(ClientSize.Width / 560f, ClientSize.Height / 320f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            const float cx = 280, cy = 112;

            using (LinearGradientBrush back = new LinearGradientBrush(new RectangleF(0, -1, 560, 322),
                       Color.FromArgb(8, 9, 14), Color.FromArgb(24, 17, 48), 90f))
                g.FillRectangle(back, 0, 0, 560, 320);
            Fx.Glow(g, 70 + 40 * (float)Math.Sin(t * 1.4), 290, 240, Theme.Violet, 90);
            Fx.Glow(g, 500 - 40 * (float)Math.Sin(t * 1.2), 30, 230, Theme.Cyan, 75);

            for (int i = 0; i < dust.GetLength(0); i++)
            {
                float y = (dust[i, 1] - dust[i, 2] * t + 640) % 320;
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(30 + dust[i, 3] * 30), i % 2 == 0 ? Theme.Violet : Theme.Cyan)))
                    g.FillEllipse(b, dust[i, 0], y, dust[i, 3], dust[i, 3]);
            }

            // the crosshair flies in and locks on
            float lockOn = Ease(Part(t, 0.05f, 0.65f)), gone = Part(t, 0.65f, 0.85f);
            if (gone < 1)
            {
                int alpha = (int)(255 * lockOn * (1 - gone));
                float far = 14 + (1 - lockOn) * 300;
                using (Pen line = new Pen(Color.FromArgb(alpha, Color.White), 4))
                {
                    line.StartCap = line.EndCap = LineCap.Round;
                    g.DrawLine(line, cx - far - 34, cy, cx - far, cy);
                    g.DrawLine(line, cx + far, cy, cx + far + 34, cy);
                    g.DrawLine(line, cx, cy - far - 34, cx, cy - far);
                    g.DrawLine(line, cx, cy + far, cx, cy + far + 34);
                }
                float ring = 66 + (1 - lockOn) * 190;
                using (Pen arc = new Pen(Color.FromArgb(alpha, Theme.Cyan), 3))
                    for (int i = 0; i < 4; i++)
                        g.DrawArc(arc, cx - ring, cy - ring, ring * 2, ring * 2, i * 90 + 20 + (1 - lockOn) * 200, 50);
            }

            // flash and shockwave as it locks, then the logo lands
            float hit = Part(t, 0.65f, 1.35f);
            if (hit > 0 && hit < 1)
            {
                Fx.Glow(g, cx, cy, 90 + 130 * hit, Color.White, (int)(190 * (1 - hit) * (1 - hit)));
                float ring = 40 + 250 * Ease(hit);
                using (Pen wave = new Pen(Color.FromArgb((int)(170 * (1 - hit)), Theme.Violet), 1 + 6 * (1 - hit)))
                    g.DrawEllipse(wave, cx - ring, cy - ring, ring * 2, ring * 2);
            }
            float land = Part(t, 0.65f, 1.15f);
            if (land > 0)
            {
                float size = 104 * Math.Max(0.02f, Bounce(land));
                Fx.Glow(g, cx, cy, 108 + 6 * (float)Math.Sin(t * 5), Theme.Violet, (int)(130 * land));
                Theme.DrawLogo(g, cx - size / 2, cy - size / 2, size);
            }

            // the name, one letter at a time
            const string name = "FLOPS";
            using (StringFormat tight = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                float[] wide = new float[name.Length];
                float total = 0, gap = 8;
                for (int i = 0; i < name.Length; i++)
                {
                    wide[i] = g.MeasureString(name.Substring(i, 1), letters, 200, tight).Width;
                    total += wide[i] + (i > 0 ? gap : 0);
                }
                float x = cx - total / 2;
                for (int i = 0; i < name.Length; i++)
                {
                    float k = Part(t, 1.0f + i * 0.09f, 1.4f + i * 0.09f);
                    if (k > 0)
                        using (SolidBrush ink = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, k * 2)), Color.White)))
                            g.DrawString(name.Substring(i, 1), letters, ink, x, 188 - (1 - Bounce(k)) * 40, tight);
                    x += wide[i] + gap;
                }
            }
            float show = Part(t, 1.55f, 1.9f);
            if (show > 0)
                Theme.Write(g, "L O C K   I N", tag, Color.FromArgb((int)(255 * show), Theme.Cyan), new RectangleF(0, 258, 560, 22), StringAlignment.Center);

            float done = Ease(Part(t, 0.2f, Length - 0.35f));
            Theme.Fill(g, new RectangleF(180, 296, 200, 5), 2.5f, Color.FromArgb(46, 46, 70));
            if (done * 200 >= 5) Theme.Gradient(g, new RectangleF(180, 296, done * 200, 5), 2.5f);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); letters.Dispose(); tag.Dispose(); }
            base.Dispose(disposing);
        }
    }

    class AdminDialog : Form
    {
        readonly string tokenFile;
        readonly TextBox token, file;
        readonly Label status;
        public string ChosenFile, Token, Notes = "";

        public AdminDialog(string tokenPath, string defaultFile, string link)
        {
            tokenFile = tokenPath;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Admin panel";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            ClientSize = new Size(440, 480);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            AddLabel("GITHUB TOKEN (stays on this PC)", 16);
            token = AddBox(40, 400);
            token.UseSystemPasswordChar = true;
            string saved = TokenStore.Load(tokenFile);
            if (saved != null) token.Text = saved;
            AddButton("Save token", 20, 74, 196).Click += delegate
            {
                if (token.Text.Trim().Length == 0) { status.Text = "Paste your token first."; return; }
                try { TokenStore.Save(tokenFile, token.Text.Trim()); status.Text = "Saved. This PC is now the admin PC."; }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            AddButton("Forget token", 224, 74, 196).Click += delegate
            {
                try { File.Delete(tokenFile); token.Text = ""; status.Text = "Token removed."; }
                catch (Exception ex) { status.Text = ex.Message; }
            };

            AddLabel("NEW Flops.cs FILE", 126);
            file = AddBox(150, 300);
            file.Text = defaultFile;
            AddButton("Browse...", 330, 147, 90).Click += delegate
            {
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Filter = "C# source|*.cs";
                    if (d.ShowDialog(this) == DialogResult.OK) file.Text = d.FileName;
                }
            };

            AddLabel("CHANGELOG (everyone sees this when updating)", 196);
            TextBox log = AddBox(220, 400);
            log.Multiline = true;
            log.AcceptsReturn = true;
            log.ScrollBars = ScrollBars.Vertical;
            log.MaxLength = 600;
            log.Height = 110;

            FButton push = AddButton("Push update to everyone", 20, 342, 400);
            push.Accent = true;
            push.Click += delegate
            {
                if (token.Text.Trim().Length == 0) { status.Text = "Paste your GitHub token first."; return; }
                if (!File.Exists(file.Text)) { status.Text = "That file doesn't exist."; return; }
                if (MessageBox.Show(this, "Send this file to everyone using Flops?", "Flops", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                try { TokenStore.Save(tokenFile, token.Text.Trim()); }
                catch (Exception ex) { status.Text = ex.Message; return; }
                Token = token.Text.Trim();
                ChosenFile = file.Text;
                Notes = log.Text.Trim();
                DialogResult = DialogResult.OK;
            };

            status = AddLabel("Pick the new Flops.cs, then push. Flops finds your GitHub repo by itself.", 388);
            status.Height = 76;
            ResumeLayout(false);
        }

        Label AddLabel(string text, int y)
        {
            Label l = new Label();
            l.SetBounds(20, y, 400, 22);
            l.Text = text;
            l.ForeColor = Theme.Muted;
            Controls.Add(l);
            return l;
        }

        TextBox AddBox(int y, int w)
        {
            TextBox t = new TextBox();
            t.SetBounds(20, y, w, 26);
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Theme.Raised;
            t.ForeColor = Theme.Text;
            Controls.Add(t);
            return t;
        }

        FButton AddButton(string text, int x, int y, int w)
        {
            FButton b = new FButton();
            b.Text = text;
            b.SetBounds(x, y, w, 34);
            Controls.Add(b);
            return b;
        }
    }

    class MainForm : Form
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        static readonly string[] ThemeNames = { "Aurora", "Sunset", "Toxic", "Ice", "Rose", "Gold" };
        static readonly Color[] ThemeFrom = { Color.FromArgb(139, 92, 246), Color.FromArgb(236, 72, 153), Color.FromArgb(16, 163, 74),
                                              Color.FromArgb(37, 99, 235), Color.FromArgb(225, 29, 72), Color.FromArgb(217, 119, 6) };
        static readonly Color[] ThemeTo = { Color.FromArgb(56, 160, 255), Color.FromArgb(249, 115, 22), Color.FromArgb(132, 204, 22),
                                            Color.FromArgb(56, 189, 248), Color.FromArgb(244, 114, 182), Color.FromArgb(234, 179, 8) };

        Settings s = new Settings();
        readonly Overlay overlay = new Overlay();
        readonly List<Action> refreshers = new List<Action>();
        readonly System.Windows.Forms.Timer topTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer rainbowTimer = new System.Windows.Forms.Timer();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly List<Control> mainPages = new List<Control>();
        readonly List<NavItem> nav = new List<NavItem>();
        readonly Dictionary<Control, int> restingLeft = new Dictionary<Control, int>();
        readonly List<Card> communityCards = new List<Card>();
        readonly List<Card> yourCards = new List<Card>();
        readonly Font bold = new Font("Segoe UI Semibold", 9.5f);
        readonly Font title = new Font("Segoe UI Semibold", 14f);
        readonly Font brand = new Font("Segoe UI", 17f, FontStyle.Bold);
        readonly Font small = new Font("Segoe UI", 8f);

        string dir, autoSave, colorFile, themeFile, yoursDir;
        ColorSettings colors = new ColorSettings();
        Panel[] crossViews, editorViews;
        Buffered preview, editor;
        Panel yourGrid;
        TabStrip crossTabs, communityTabs;
        PlayersPanel players;
        Label communityHint;
        Label status, colorStatus, yourEmpty, pageLabel;
        TextBox nameBox;
        Toggle visible, mirror, deleteMode;
        Color brush = Color.FromArgb(34, 211, 238);
        bool loading, editingOutline;
        int yourPage, theme, backdrop;
        float pop, rainbowHue;
        static readonly string[] BackNames = { "Midnight", "Black", "Navy", "Plum", "Forest", "Graphite" };
        // background, panel, raised, hover, border
        static readonly int[][] Backs = {
            new int[] { 0x090A0F, 0x11131C, 0x1C1F2C, 0x282C3E, 0x2C3043 },
            new int[] { 0x000000, 0x0A0A0C, 0x161619, 0x232327, 0x2A2A30 },
            new int[] { 0x070D1F, 0x0E1730, 0x182444, 0x22325C, 0x293A66 },
            new int[] { 0x110916, 0x1C1024, 0x2B1A38, 0x3B254C, 0x442B57 },
            new int[] { 0x07100C, 0x0D1A14, 0x162A20, 0x1F3A2D, 0x264536 },
            new int[] { 0x141416, 0x1E1E21, 0x2B2B30, 0x3A3A41, 0x45454D } };
        readonly Weather weather = new Weather();
        readonly System.Windows.Forms.Timer weatherTimer = new System.Windows.Forms.Timer();
        int backIndex, effect, rainAmount = 90;   // effect: 0 none, 1 rain, 2 snow, 3 performance
        bool editingEnd;
        AccountButton accountButton;
        readonly System.Windows.Forms.Timer headerTimer = new System.Windows.Forms.Timer();
        float headerPhase;
        LocalAccount account;
        readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer();
        bool checking, updating;
        string skipped;

        public MainForm()
        {
            LoadFiles();

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Flops";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            ClientSize = new Size(1040, 640);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { Icon = SystemIcons.Application; }

            BuildHeader();
            BuildSidebar();
            BuildCrosshair(AddMainPage("Crosshair", 0));
            BuildVideo(AddMainPage("Video", 1));
            BuildStream(AddMainPage("Stream", 2));
            BuildFollow(AddMainPage("Follow", 4));
            BuildSettings(AddMainPage("Settings", 3));
            // only the founder's PC (the one with the admin token) gets this page
            if (File.Exists(TokenFile)) BuildRoles(AddMainPage("Roles", 5));
            BuildRight();
            ShowMain(0);
            Opacity = 0;
            ResumeLayout(false);

            tray.Icon = Icon;
            tray.Text = "Flops";
            tray.Visible = true;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open Flops", null, delegate { ShowSettings(); });
            menu.Items.Add("Show / hide crosshair", null, delegate { visible.Checked = !visible.Checked; });
            menu.Items.Add("Reset screen colors", null, delegate { ResetColors(); });
            menu.Items.Add("Exit", null, delegate { Close(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowSettings(); };

            topTimer.Interval = 1000;
            topTimer.Tick += delegate { if (overlay.Visible) overlay.KeepOnTop(); };

            rainbowTimer.Interval = 66;
            rainbowTimer.Tick += delegate
            {
                if (!s.Rainbow || s.Mode != 0) return;
                rainbowHue = (rainbowHue + 4) % 360;
                if (overlay.Visible) RenderOverlay();
                if (Visible) preview.Invalidate();
            };
        }

        void LoadFiles()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            dir = Path.Combine(root, "Flops");
            yoursDir = Path.Combine(dir, "yours");
            Directory.CreateDirectory(yoursDir);
            autoSave = Path.Combine(dir, "last.xml");
            colorFile = Path.Combine(dir, "colors.xml");
            themeFile = Path.Combine(dir, "theme.txt");
            ScreenColors.BackupFile = Path.Combine(dir, "gamma.bin");
            ScreenColors.Recover();
            try
            {
                if (File.Exists(colorFile))
                    using (FileStream f = File.OpenRead(colorFile))
                        colors = (ColorSettings)new XmlSerializer(typeof(ColorSettings)).Deserialize(f);
                colors.Clean();
            }
            catch (Exception) { colors = new ColorSettings(); }
            string previous = Path.Combine(Path.Combine(root, "CrosshairOverlay"), "last.xml");
            try
            {
                if (File.Exists(autoSave)) s = Settings.Load(autoSave);
                else if (File.Exists(previous)) s = Settings.Load(previous);
                Share.Clean(s);
            }
            catch (Exception) { s = new Settings(); }
            Theme.Violet = ThemeFrom[0];
            Theme.Cyan = ThemeTo[0];
            try
            {
                string look = Path.Combine(dir, "look.txt");
                if (File.Exists(look))
                {
                    string[] v = File.ReadAllLines(look);
                    theme = Math.Max(-1, Math.Min(ThemeNames.Length - 1, int.Parse(v[0])));
                    Theme.Violet = Color.FromArgb(int.Parse(v[1]) | unchecked((int)0xFF000000));
                    Theme.Cyan = Color.FromArgb(int.Parse(v[2]) | unchecked((int)0xFF000000));
                    backIndex = Math.Max(0, Math.Min(Backs.Length - 1, int.Parse(v[3])));
                    effect = Math.Max(0, Math.Min(3, int.Parse(v[4])));
                    rainAmount = Math.Max(20, Math.Min(250, int.Parse(v[5])));
                }
                else if (File.Exists(themeFile))
                {
                    theme = Math.Max(0, Math.Min(ThemeNames.Length - 1, int.Parse(File.ReadAllText(themeFile).Trim())));
                    Theme.Violet = ThemeFrom[theme];
                    Theme.Cyan = ThemeTo[theme];
                }
            }
            catch (Exception) { theme = 0; }
            SetPalette(backIndex);
            Animator.Instant = effect == 3;
        }

        static Color Rgb(int v) { return Color.FromArgb(v | unchecked((int)0xFF000000)); }

        static void SetPalette(int index)
        {
            Theme.Back = Rgb(Backs[index][0]);
            Theme.Panel = Rgb(Backs[index][1]);
            Theme.Raised = Rgb(Backs[index][2]);
            Theme.Hover = Rgb(Backs[index][3]);
            Theme.Line = Rgb(Backs[index][4]);
        }

        void SaveLook()
        {
            try
            {
                File.WriteAllLines(Path.Combine(dir, "look.txt"), new string[] {
                    theme.ToString(), Theme.Violet.ToArgb().ToString(), Theme.Cyan.ToArgb().ToString(),
                    backIndex.ToString(), effect.ToString(), rainAmount.ToString() });
            }
            catch (Exception) { }
        }

        static void Recolor(Control root, Color[] before, Color[] after)
        {
            for (int i = 0; i < before.Length; i++)
                if (root.BackColor.ToArgb() == before[i].ToArgb()) { root.BackColor = after[i]; break; }
            foreach (Control child in root.Controls) Recolor(child, before, after);
        }

        void UseBackground(int index)
        {
            Color[] before = { Theme.Back, Theme.Panel, Theme.Raised };
            SetPalette(index);
            backIndex = index;
            Recolor(this, before, new Color[] { Theme.Back, Theme.Panel, Theme.Raised });
            Invalidate(true);
            SaveLook();
        }

        void AccentChanged()
        {
            colorStatus.ForeColor = Theme.Cyan;
            Invalidate(true);
        }

        void SetEffect(int value)
        {
            effect = value;
            Animator.Instant = value == 3;
            rainbowTimer.Interval = value == 3 ? 200 : 66;
            SaveLook();
        }

        void WeatherTick()
        {
            bool wanted = (effect == 1 || effect == 2) && Visible && WindowState != FormWindowState.Minimized;
            if (!wanted)
            {
                if (weather.Visible) weather.Hide();
                return;
            }
            if (!weather.Visible) weather.Show();
            weather.Frame(effect, rainAmount, Bounds);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.Style |= 0x20000; // lets the taskbar minimise a borderless window
                return p;
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            try { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); }
            catch (Exception) { }
            const uint ctrlAlt = 0x1 | 0x2;
            bool a = RegisterHotKey(Handle, 1, ctrlAlt, (uint)Keys.X);
            bool b = RegisterHotKey(Handle, 2, ctrlAlt, (uint)Keys.C);
            bool r = RegisterHotKey(Handle, 3, ctrlAlt, (uint)Keys.R);
            if (!a || !b || !r)
                MessageBox.Show("Another program is using Ctrl+Alt+X, C or R. Close it or use the tray icon.");
            overlay.Show();
            ReloadYours();
            RefreshControls();
            Apply();
            ApplyColors();
            topTimer.Start();
            rainbowTimer.Start();
            if (effect == 3) rainbowTimer.Interval = 200;
            weather.Owner = this;
            updateTimer.Interval = 3000;   // first check just after opening, then every 5 minutes
            updateTimer.Tick += delegate { updateTimer.Interval = 300000; CheckForUpdates(false); };
            updateTimer.Start();
            weatherTimer.Interval = 33;
            weatherTimer.Tick += delegate { WeatherTick(); };
            weatherTimer.Start();
            for (int i = 0; i < communityCards.Count; i++) communityCards[i].Appear(i % 12);
            FadeIn();
        }

        void FadeIn()
        {
            float t = 0;
            Opacity = 0;
            Animator.Run("fade", delegate
            {
                t = Math.Min(1f, t + 0.09f);
                Opacity = t;
                return t >= 1f;
            });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) // WM_HOTKEY
            {
                if (m.WParam.ToInt32() == 1) visible.Checked = !visible.Checked;
                else if (m.WParam.ToInt32() == 3) ResetColors();
                else if (Visible) Hide();
                else ShowSettings();
            }
            base.WndProc(ref m);
        }

        void ShowSettings()
        {
            if (!Visible) FadeIn();
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            rainbowTimer.Stop();
            weatherTimer.Stop();
            updateTimer.Stop();
            weather.Close();
            SaveLook();
            ScreenColors.Shutdown();
            SaveColors();
            try { s.Save(autoSave); } catch (Exception) { }
            UnregisterHotKey(Handle, 1);
            UnregisterHotKey(Handle, 2);
            UnregisterHotKey(Handle, 3);
            tray.Visible = false;
            overlay.Close();
            base.OnFormClosing(e);
        }

        // ---------- account ----------

        string AccountFile { get { return Path.Combine(dir, "user.txt"); } }

        void LoadAccount()
        {
            account = LocalAccount.Load(AccountFile);
            try   // clear anything left from the old Discord sign-in
            {
                File.Delete(Path.Combine(dir, "account.txt"));
                File.Delete(Path.Combine(dir, "avatar.png"));
            }
            catch (Exception) { }
            ShowAccount();
        }

        string PictureFile { get { return Path.Combine(dir, "profile.png"); } }
        string AboutFile { get { return Path.Combine(dir, "about.txt"); } }

        void ShowProfile()
        {
            int saved = 0;
            try { saved = Directory.GetFiles(yoursDir, "*.flops").Length; }
            catch (Exception) { }
            string since = File.GetCreationTime(AccountFile).ToString("MMM yyyy");
            using (ProfileDialog dialog = new ProfileDialog(account.Name, since, saved, PictureFile, AboutFile))
            {
                dialog.Founder = File.Exists(TokenFile);   // the admin PC is the founder's
                dialog.ShowDialog(this);
                if (dialog.LogOut)
                {
                    account.SignedIn = false;
                    account.Save(AccountFile);
                }
            }
        }

        void ShowAccount()
        {
            bool signedIn = account != null && account.SignedIn;
            if (accountButton.Face != null) { accountButton.Face.Dispose(); accountButton.Face = null; }
            if (signedIn) accountButton.Face = ProfileDialog.LoadFace(PictureFile);
            accountButton.Selected = signedIn;
            accountButton.Founder = signedIn && File.Exists(TokenFile);
            accountButton.Text = signedIn ? account.Name : account != null ? "Log in" : "Create account";
            accountButton.Invalidate();
        }

        void AccountClicked()
        {
            try
            {
                if (account != null && account.SignedIn) ShowProfile();
                else
                {
                    using (LoginDialog dialog = new LoginDialog(account))
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) return;
                        if (dialog.Delete)
                        {
                            File.Delete(AccountFile);
                            File.Delete(PictureFile);
                            File.Delete(AboutFile);
                            account = null;
                        }
                        else
                        {
                            account = dialog.Result;
                            account.Save(AccountFile);
                            ShowAccount();
                            ShowProfile();   // set up the profile right away
                        }
                    }
                }
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not update the account: " + ex.Message, "Flops"); }
            ShowAccount();
        }

        // ---------- drawing the crosshair ----------

        void RenderOverlay()
        {
            int keep = s.Color;
            if (s.Rainbow) s.Color = Hsv.From(rainbowHue, 1, 1).ToArgb();
            overlay.Render(s);
            s.Color = keep;
        }

        void Apply()
        {
            if (loading) return;
            if (overlay.Visible) RenderOverlay();
            preview.Invalidate();
            editor.Invalidate();
            foreach (Card c in communityCards) c.Invalidate();
            foreach (Card c in yourCards) c.Invalidate();
            status.Text = "Active: " + (s.Mode == 1 ? "your drawing" : s.Mode == 2 ? "image" : "shape");
        }

        // is this preset the crosshair that's live right now?
        bool SameLook(Settings p)
        {
            if (p.Mode != s.Mode) return false;
            if (s.Mode == 2) return p.Image == s.Image && p.ImageScale == s.ImageScale;
            if (s.Mode == 1)
            {
                for (int i = 0; i < p.Pixels.Length; i++) if (p.Pixels[i] != s.Pixels[i]) return false;
                return p.PixelScale == s.PixelScale;
            }
            return p.Color == s.Color && p.OutlineColor == s.OutlineColor && p.Lines == s.Lines && p.TStyle == s.TStyle &&
                   p.Dot == s.Dot && p.RoundDot == s.RoundDot && p.Circle == s.Circle && p.Length == s.Length &&
                   p.Thickness == s.Thickness && p.Gap == s.Gap && p.Outline == s.Outline && p.Rotation == s.Rotation &&
                   p.DotSize == s.DotSize && p.Radius == s.Radius && p.CircleWidth == s.CircleWidth && p.Rainbow == s.Rainbow;
        }

        void RefreshControls()
        {
            loading = true;
            foreach (Action r in refreshers) r();
            loading = false;
        }

        // ---------- helpers ----------

        static T Place<T>(Control parent, T c, int x, int y, int w, int h) where T : Control
        {
            c.SetBounds(x, y, w, h);
            parent.Controls.Add(c);
            return c;
        }

        Panel AddPanel(Control parent, int x, int y, int w, int h)
        {
            Panel p = Place(parent, new Buffered(), x, y, w, h);
            p.BackColor = parent.BackColor;
            return p;
        }

        FButton AddButton(Control parent, string text, int x, int y, int w, EventHandler click)
        {
            FButton b = Place(parent, new FButton(), x, y, w, 34);
            b.Text = text;
            b.Font = bold;
            b.Click += click;
            return b;
        }

        Label AddLabel(Control parent, string text, int x, int y, int w, Font f, Color c)
        {
            Label l = Place(parent, new Label(), x, y, w, f.Size > 12 ? 30 : 22);
            l.Text = text;
            l.Font = f;
            l.ForeColor = c;
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        TabStrip AddTabs(Control parent, int x, int y, int w, int h, params string[] items)
        {
            TabStrip t = Place(parent, new TabStrip(), x, y, w, h);
            t.Items = items;
            t.Font = bold;
            return t;
        }

        TextBox AddTextBox(Control parent, int x, int y, int w)
        {
            TextBox t = Place(parent, new TextBox(), x, y, w, 26);
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Theme.Raised;
            t.ForeColor = Theme.Text;
            t.Font = new Font("Segoe UI", 10.5f);
            return t;
        }

        Toggle AddToggle(Control p, string text, int x, int y, int w, Func<bool> get, Action<bool> set)
        {
            Toggle t = Place(p, new Toggle(), x, y, w, 26);
            t.Text = text;
            t.CheckedChanged += delegate { if (!loading) { set(t.Checked); Apply(); } };
            refreshers.Add(delegate { t.Checked = get(); });
            return t;
        }

        void AddSlider(Control p, string text, int x, int y, int w, int min, int max, Func<int> get, Action<int> set)
        {
            Slider t = Place(p, new Slider(), x, y, w, 44);
            t.Text = text;
            t.Minimum = min;
            t.Maximum = max;
            t.Value = min;
            t.ValueChanged += delegate { if (!loading) { set(t.Value); Apply(); } };
            refreshers.Add(delegate { t.Value = get(); t.Invalidate(); });
        }

        // picker, hex box and quick swatches that all edit one color
        void AddColorTools(Control p, int x, int y, int w, int pickerHeight, Func<Color> get, Action<Color> set)
        {
            Color[] choices = { Color.White, Color.Black, Color.Red, Color.FromArgb(255, 128, 0), Color.Yellow, Color.Lime, Color.FromArgb(0, 255, 160),
                                Color.Cyan, Color.FromArgb(34, 211, 238), Color.DodgerBlue, Color.Blue, Color.FromArgb(124, 92, 255), Color.Magenta, Color.DeepPink };
            ColorPicker picker = Place(p, new ColorPicker(), x, y, w, pickerHeight);
            AddLabel(p, "HEX  #", x, y + pickerHeight + 10, 50, small, Theme.Muted);
            TextBox hex = AddTextBox(p, x + 52, y + pickerHeight + 8, w - 52);
            hex.MaxLength = 7;
            List<Control> row = new List<Control>();
            Action sync = delegate
            {
                Color c = get();
                picker.Show(c);
                if (!hex.Focused) hex.Text = c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
                foreach (Control item in row) item.Invalidate();
            };
            picker.Picked += delegate(Color c) { set(c); sync(); Apply(); };
            hex.TextChanged += delegate
            {
                if (!hex.Focused) return;
                string text = hex.Text.Trim().TrimStart('#');
                int rgb;
                if (text.Length != 6 || !int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out rgb)) return;
                set(Color.FromArgb(unchecked((int)0xFF000000) | rgb));
                sync();
                Apply();
            };
            int columns = Math.Max(1, w / 31);
            for (int i = 0; i < choices.Length; i++)
            {
                Color choice = choices[i];
                Swatch swatch = Place(p, new Swatch(), x + (i % columns) * 31, y + pickerHeight + 42 + (i / columns) * 31, 29, 29);
                swatch.Fill = choice;
                swatch.IsOn = delegate { return get().ToArgb() == choice.ToArgb(); };
                swatch.Click += delegate { set(choice); sync(); Apply(); };
                row.Add(swatch);
            }
            refreshers.Add(sync);
        }

        // ---------- navigation ----------

        void Slide(Control c)
        {
            if (!IsHandleCreated) return;
            int rest;
            if (!restingLeft.TryGetValue(c, out rest)) { rest = c.Left; restingLeft[c] = rest; }
            float left = 1f;
            int distance = c.Width / 10;
            c.Left = rest + distance;
            Animator.Run(c, delegate
            {
                left = Math.Max(0f, left - 0.09f);
                c.Left = rest + (int)(distance * left * left);
                return left <= 0f;
            });
        }

        void BuildStream(Panel p)
        {
            StreamPage stream = Place(p, new StreamPage(dir), 0, 0, 546, 532);
            FormClosed += delegate { stream.Stop(); };
        }

        void BuildRoles(Panel p)
        {
            RolesPage roles = Place(p, new RolesPage(players), 0, 0, 546, 532);
            nav[nav.Count - 1].Click += delegate { roles.Reload(); };
        }

        void BuildFollow(Panel p)
        {
            FollowPage follow = Place(p, new FollowPage(players, delegate(string who)
            {
                ShowMain(0);
                crossTabs.Selected = 0;
                communityTabs.Selected = 3;
                players.ShowPlayer(who);
            }), 0, 0, 546, 532);
            nav[nav.Count - 1].Click += delegate { follow.Reload(); };
        }

        Panel AddMainPage(string name, int glyph)
        {
            int index = mainPages.Count;
            Rounded page = Place(this, new Rounded(), 174, 72, 570, 556);
            page.BackColor = Theme.Panel;
            Panel inner = AddPanel(page, 12, 12, 546, 532);
            mainPages.Add(page);

            NavItem item = Place(this, new NavItem(), 12, 72 + index * 56, 150, 48);
            item.BackColor = Theme.Back;
            item.Text = name;
            item.Glyph = glyph;
            item.Font = bold;
            item.Click += delegate { ShowMain(index); };
            nav.Add(item);
            return inner;
        }

        void ShowMain(int index)
        {
            for (int i = 0; i < mainPages.Count; i++)
            {
                mainPages[i].Visible = i == index;
                nav[i].Selected = i == index;
                nav[i].Invalidate();
            }
            Slide(mainPages[index].Controls[0]);
        }

        static void ShowOnly(Panel[] views, int index)
        {
            for (int i = 0; i < views.Length; i++) views[i].Visible = i == index;
        }

        // ---------- header, sidebar, right column ----------

        void BuildHeader()
        {
            Buffered bar = Place(this, new Buffered(), 1, 1, 1038, 60);
            bar.BackColor = Theme.Back;
            bar.Paint += delegate(object o, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                float k = bar.Height / 60f;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath halo = new GraphicsPath())
                {
                    halo.AddEllipse(-90 * k, -80 * k, 360 * k, 200 * k);
                    using (PathGradientBrush light = new PathGradientBrush(halo))
                    {
                        light.CenterColor = Color.FromArgb(75, Theme.Violet);
                        light.SurroundColors = new Color[] { Color.FromArgb(0, Theme.Violet) };
                        g.FillPath(light, halo);
                    }
                }
                Theme.DrawLogo(g, 16 * k, 10 * k, 40 * k);
                Theme.Write(g, "FLOPS", brand, Theme.Text, new RectangleF(64 * k, 6 * k, 220 * k, 32 * k), StringAlignment.Near);
                Theme.Write(g, "Crosshair overlay  \u2022  updated!", small, Theme.Muted, new RectangleF(67 * k, 36 * k, 220 * k, 18 * k), StringAlignment.Near);
                Theme.Gradient(g, new RectangleF(0, bar.Height - 2 * k, bar.Width, 2 * k), 1);
                if (!Animator.Instant)
                {
                    float wide = 240 * k, x = headerPhase * (bar.Width + wide) - wide;
                    RectangleF spark = new RectangleF(x, bar.Height - 3 * k, wide, 3 * k);
                    using (LinearGradientBrush glint = new LinearGradientBrush(spark, Color.Black, Color.White, 0f))
                    {
                        ColorBlend blend = new ColorBlend();
                        blend.Positions = new float[] { 0f, 0.5f, 1f };
                        blend.Colors = new Color[] { Color.FromArgb(0, Color.White), Color.FromArgb(235, Color.White), Color.FromArgb(0, Color.White) };
                        glint.InterpolationColors = blend;
                        g.FillRectangle(glint, spark);
                    }
                }
            };
            headerTimer.Interval = 30;
            headerTimer.Tick += delegate
            {
                if (Animator.Instant || !Visible || WindowState == FormWindowState.Minimized) return;
                headerPhase = (headerPhase + 0.006f) % 1f;
                int strip = bar.Height / 12 + 2;
                bar.Invalidate(new Rectangle(0, bar.Height - strip, bar.Width, strip));
            };
            headerTimer.Start();
            bar.MouseDown += delegate(object o, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                ReleaseCapture();
                SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero); // drag the window
            };
            accountButton = Place(bar, new AccountButton(), 752, 9, 186, 42);
            accountButton.Font = bold;
            accountButton.Click += delegate { AccountClicked(); };
            LoadAccount();
            AddButton(bar, "Check for updates", 592, 13, 148, delegate { CheckForUpdates(true); });
            AddButton(bar, "\u2013", 948, 13, 36, delegate { WindowState = FormWindowState.Minimized; });
            AddButton(bar, "\u2715", 990, 13, 36, delegate { Close(); });
        }

        void BuildSidebar()
        {
            Buffered keys = Place(this, new Buffered(), 12, 522, 150, 106);
            keys.BackColor = Theme.Back;
            keys.Paint += delegate(object o, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                float k = keys.Width / 150f;
                RectangleF area = new RectangleF(0, 0, keys.Width - 1, keys.Height - 1);
                Theme.Fill(g, area, 12 * k, Theme.Panel);
                Theme.Stroke(g, area, 12 * k, Theme.Line);
                string[] letters = { "X", "C", "R" }, uses = { "Crosshair", "Hide app", "Reset color" };
                Theme.Write(g, "CTRL + ALT +", small, Theme.Muted, new RectangleF(12 * k, 6 * k, 130 * k, 20 * k), StringAlignment.Near);
                for (int i = 0; i < 3; i++)
                {
                    RectangleF cap = new RectangleF(12 * k, (30 + i * 24) * k, 22 * k, 20 * k);
                    Theme.Fill(g, cap, 5 * k, Theme.Raised);
                    Theme.Stroke(g, cap, 5 * k, Theme.Line);
                    Theme.Write(g, letters[i], small, Theme.Text, cap, StringAlignment.Center);
                    Theme.Write(g, uses[i], small, Theme.Muted, new RectangleF(42 * k, cap.Y, 100 * k, cap.Height), StringAlignment.Near);
                }
            };
        }

        void BuildRight()
        {
            Rounded box = Place(this, new Rounded(), 756, 72, 272, 240);
            box.BackColor = Color.FromArgb(12, 13, 20);
            box.Cursor = Cursors.Hand;
            preview = box;
            preview.Click += delegate { backdrop = (backdrop + 1) % 3; preview.Invalidate(); };
            preview.Paint += delegate(object o, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                Color[] middle = { Color.FromArgb(52, 58, 82), Color.FromArgb(235, 238, 245), Color.FromArgb(150, 190, 220) };
                Color[] outer = { Color.FromArgb(12, 13, 20), Color.FromArgb(170, 176, 190), Color.FromArgb(62, 92, 60) };
                g.Clear(outer[backdrop]);
                using (GraphicsPath spot = new GraphicsPath())
                {
                    spot.AddEllipse(-preview.Width * 0.2f, -preview.Height * 0.2f, preview.Width * 1.4f, preview.Height * 1.4f);
                    using (PathGradientBrush light = new PathGradientBrush(spot))
                    {
                        light.CenterColor = middle[backdrop];
                        light.SurroundColors = new Color[] { outer[backdrop] };
                        g.FillPath(light, spot);
                    }
                }
                using (Pen grid = new Pen(Color.FromArgb(16, backdrop == 1 ? Color.Black : Color.White)))
                {
                    int step = Math.Max(12, preview.Width / 12);
                    for (int x = preview.Width / 2 % step; x < preview.Width; x += step) g.DrawLine(grid, x, 0, x, preview.Height);
                    for (int y = preview.Height / 2 % step; y < preview.Height; y += step) g.DrawLine(grid, 0, y, preview.Width, y);
                }
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                Color ink = backdrop == 1 ? Color.FromArgb(70, 74, 90) : Color.FromArgb(190, Color.White);
                Theme.Write(g, "LIVE PREVIEW", small, ink, new RectangleF(12, 8, preview.Width - 24, 22), StringAlignment.Near);
                Theme.Write(g, "Click to change backdrop", small, ink, new RectangleF(0, preview.Height - 28, preview.Width, 20), StringAlignment.Center);
                GraphicsState state = g.Save();
                g.TranslateTransform(preview.Width / 2, preview.Height / 2);
                g.ScaleTransform(1 + pop, 1 + pop);
                int keep = s.Color;
                if (s.Rainbow) s.Color = Hsv.From(rainbowHue, 1, 1).ToArgb();
                Renderer.Draw(g, s, 0);
                s.Color = keep;
                g.Restore(state);
            };
            status = AddLabel(this, "", 756, 318, 272, small, Theme.Muted);

            visible = Place(this, new Toggle(), 756, 346, 272, 28);
            visible.BackColor = Theme.Back;
            visible.Text = "Crosshair on";
            visible.Font = bold;
            visible.Checked = true;
            visible.CheckedChanged += delegate
            {
                overlay.Visible = visible.Checked;
                Apply();
            };

            AddLabel(this, "SHARE", 756, 390, 200, small, Theme.Muted);
            AddButton(this, "Copy code", 756, 416, 132, delegate
            {
                try { Clipboard.SetText(Share.Encode(s)); status.Text = "Share code copied"; }
                catch (Exception ex) { MessageBox.Show(this, "Could not copy: " + ex.Message); }
            });
            AddButton(this, "Paste code", 896, 416, 132, delegate
            {
                try { Use(Share.Decode(Clipboard.GetText())); }
                catch (Exception) { MessageBox.Show(this, "Copy a Flops share code first, then click Paste code."); }
            });
            AddButton(this, "Save crosshair", 756, 466, 272, delegate { AskAndSave(); }).Accent = true;
            AddButton(this, "Reset crosshair", 756, 510, 272, delegate
            {
                Settings fresh = new Settings();
                fresh.Pixels = (int[])s.Pixels.Clone();
                Use(fresh);
            });
        }

        // name it, keep it inside Flops, and show it in Yours
        void AskAndSave()
        {
            using (NameDialog ask = new NameDialog())
            {
                if (ask.ShowDialog(this) != DialogResult.OK) return;
                nameBox.Text = ask.Chosen;
            }
            SaveCurrent();
            ShowMain(0);
            crossTabs.Selected = 1;
        }

        // Switch to another crosshair but keep this PC's screen settings
        void Use(Settings source)
        {
            Settings next = Share.Decode(Share.Encode(source));   // independent copy
            next.Monitor = s.Monitor;
            next.OffsetX = s.OffsetX;
            next.OffsetY = s.OffsetY;
            next.Opacity = s.Opacity;
            s = next;
            RefreshControls();
            Apply();
            pop = 1f;
            Animator.Run("pop", delegate
            {
                pop = Animator.Toward(pop, 0f, 0.18f);
                preview.Invalidate();
                return pop == 0f;
            });
        }

        // ---------- crosshair page ----------

        void BuildCrosshair(Panel p)
        {
            crossTabs = AddTabs(p, 0, 0, 546, 40, "Community", "Yours", "Editor");
            crossViews = new Panel[] { AddPanel(p, 0, 52, 546, 480), AddPanel(p, 0, 52, 546, 480), AddPanel(p, 0, 52, 546, 480) };
            BuildCommunity(crossViews[0]);
            BuildYours(crossViews[1]);
            BuildEditor(crossViews[2]);
            ShowOnly(crossViews, 0);
            crossTabs.Changed += delegate(int i)
            {
                ShowOnly(crossViews, i);
                Slide(crossViews[i]);
                if (i == 0) ShowCommunity(communityTabs.Selected);
                if (i == 1) ShowYours();
            };
        }

        void BuildCommunity(Panel p)
        {
            communityTabs = AddTabs(p, 93, 0, 360, 30, "Popular", "Shapes", "Pixel art", "Players");
            List<Card> all = Library.All();
            for (int i = 0; i < all.Count; i++)
            {
                Card c = Place(p, all[i], (i % 4) * 138, 42 + (i % 12 / 4) * 140, 132, 132);
                c.Font = bold;
                c.Visible = i < 12;
                c.Click += delegate { Use(c.Preset); };
                c.IsActive = delegate { return SameLook(c.Preset); };
                communityCards.Add(c);
            }
            players = Place(p, new PlayersPanel(dir, delegate { return s; }, Use), 0, 40, 546, 440);
            players.Visible = false;
            communityTabs.Changed += ShowCommunity;
            Random dice = new Random();
            AddButton(p, "Random", 459, 0, 87, delegate
            {
                Settings pick;
                do { pick = all[dice.Next(all.Count)].Preset; } while (SameLook(pick));   // never the one already on
                Use(pick);
            }).Height = 30;
            communityHint = AddLabel(p, "Ready-made crosshairs. Click one to use it.", 0, 458, 546, small, Theme.Muted);
            communityHint.TextAlign = ContentAlignment.MiddleCenter;
        }

        void ShowCommunity(int set)
        {
            bool online = set == 3;
            bool opening = online && !players.Visible;
            players.Visible = online;
            if (communityHint != null) communityHint.Visible = !online;
            if (opening) players.Reload();
            for (int i = 0; i < communityCards.Count; i++)
            {
                communityCards[i].Visible = i / 12 == set;
                if (i / 12 == set) communityCards[i].Appear(i % 12);
            }
        }

        void BuildYours(Panel p)
        {
            AddLabel(p, "NAME", 0, 4, 46, small, Theme.Muted);
            nameBox = AddTextBox(p, 48, 2, 200);
            nameBox.MaxLength = 24;
            AddButton(p, "Save current", 258, 0, 130, delegate { SaveCurrent(); }).Accent = true;
            deleteMode = Place(p, new Toggle(), 408, 4, 138, 26);
            deleteMode.Text = "Delete mode";

            yourGrid = AddPanel(p, 0, 42, 546, 392);
            yourEmpty = AddLabel(yourGrid, "Nothing saved yet. Make one in the Editor, then Save current.", 0, 160, 546, Font, Theme.Muted);
            yourEmpty.TextAlign = ContentAlignment.MiddleCenter;

            AddButton(p, "< Back", 150, 442, 80, delegate { yourPage--; ShowYours(); });
            pageLabel = AddLabel(p, "", 236, 448, 74, small, Theme.Muted);
            pageLabel.TextAlign = ContentAlignment.MiddleCenter;
            AddButton(p, "Next >", 316, 442, 80, delegate { yourPage++; ShowYours(); });
        }

        void SaveCurrent()
        {
            try
            {
                string name = nameBox.Text.Trim();
                foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad.ToString(), "");
                if (name.Length == 0) name = "My crosshair";
                name = "c " + name;    // prefix avoids reserved Windows file names such as CON
                string path = Path.Combine(yoursDir, name + ".flops");
                for (int n = 2; File.Exists(path); n++) path = Path.Combine(yoursDir, name + " " + n + ".flops");
                File.WriteAllText(path, Share.Encode(s));
                nameBox.Text = "";
                status.Text = "Saved. Find it under Yours.";
                ReloadYours();
                yourPage = (yourCards.Count - 1) / 12;
                ShowYours();
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not save: " + ex.Message); }
        }

        void ReloadYours()
        {
            foreach (Card old in yourCards)
            {
                yourGrid.Controls.Remove(old);
                old.Dispose();
            }
            yourCards.Clear();
            float k = yourGrid.Width / 546f;   // these are created after DPI scaling
            List<FileInfo> files = new List<FileInfo>(new DirectoryInfo(yoursDir).GetFiles("*.flops"));
            files.Sort(delegate(FileInfo a, FileInfo b) { return a.CreationTimeUtc.CompareTo(b.CreationTimeUtc); });
            foreach (FileInfo file in files)
            {
                Settings preset;
                try
                {
                    if (file.Length > 3000000) continue;
                    preset = Share.Decode(File.ReadAllText(file.FullName));
                }
                catch (Exception) { continue; }

                int i = yourCards.Count;
                string path = file.FullName;
                Card c = new Card();
                string shown = Path.GetFileNameWithoutExtension(file.Name);
                c.Title = shown.StartsWith("c ") ? shown.Substring(2) : shown;
                c.Kind = "Saved by you";
                c.Preset = preset;
                c.Font = bold;
                c.Visible = false;
                c.IsActive = delegate { return SameLook(c.Preset); };
                Place(yourGrid, c, (int)((i % 4) * 138 * k), (int)((i % 12 / 4) * 131 * k), (int)(132 * k), (int)(125 * k));
                c.Click += delegate(object o, EventArgs e)
                {
                    MouseEventArgs mouse = e as MouseEventArgs;
                    bool right = mouse != null && mouse.Button == MouseButtons.Right;
                    if (!deleteMode.Checked && !right) { Use(c.Preset); return; }
                    if (MessageBox.Show(this, "Delete \"" + c.Title + "\"?", "Flops", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    try { File.Delete(path); }
                    catch (Exception ex) { MessageBox.Show(this, "Could not delete: " + ex.Message); }
                    // wait until this click has finished before disposing the card
                    BeginInvoke((MethodInvoker)delegate { ReloadYours(); ShowYours(); });
                };
                yourCards.Add(c);
            }
        }

        void ShowYours()
        {
            int pages = Math.Max(1, (yourCards.Count + 11) / 12);
            yourPage = Math.Max(0, Math.Min(yourPage, pages - 1));
            for (int i = 0; i < yourCards.Count; i++)
            {
                yourCards[i].Visible = i / 12 == yourPage;
                if (i / 12 == yourPage) yourCards[i].Appear(i % 12);
            }
            yourEmpty.Visible = yourCards.Count == 0;
            pageLabel.Text = (yourPage + 1) + " / " + pages;
        }

        void BuildEditor(Panel p)
        {
            TabStrip tabs = AddTabs(p, 93, 0, 360, 30, "Shape", "Draw", "Image");
            editorViews = new Panel[] { AddPanel(p, 0, 42, 546, 438), AddPanel(p, 0, 42, 546, 438), AddPanel(p, 0, 42, 546, 438) };
            BuildShape(editorViews[0]);
            BuildDraw(editorViews[1]);
            BuildImage(editorViews[2]);
            ShowOnly(editorViews, 0);
            tabs.Changed += delegate(int i)
            {
                ShowOnly(editorViews, i);
                Slide(editorViews[i]);
            };
            refreshers.Add(delegate { tabs.Selected = s.Mode; ShowOnly(editorViews, s.Mode); });
        }

        void BuildShape(Panel p)
        {
            AddToggle(p, "Lines", 0, 0, 150, delegate { return s.Lines; }, delegate(bool v) { s.Lines = v; s.Mode = 0; });
            AddToggle(p, "T-style", 162, 0, 150, delegate { return s.TStyle; }, delegate(bool v) { s.TStyle = v; s.Mode = 0; });
            AddToggle(p, "Circle", 0, 30, 150, delegate { return s.Circle; }, delegate(bool v) { s.Circle = v; s.Mode = 0; });
            AddToggle(p, "Center dot", 162, 30, 150, delegate { return s.Dot; }, delegate(bool v) { s.Dot = v; s.Mode = 0; });
            AddToggle(p, "Round dot", 0, 60, 150, delegate { return s.RoundDot; }, delegate(bool v) { s.RoundDot = v; s.Mode = 0; });
            AddToggle(p, "Rainbow", 162, 60, 150, delegate { return s.Rainbow; }, delegate(bool v) { s.Rainbow = v; s.Mode = 0; });

            int y = 100;
            AddSlider(p, "Length", 0, y, 148, 0, 100, delegate { return s.Length; }, delegate(int v) { s.Length = v; s.Mode = 0; });
            AddSlider(p, "Thickness", 164, y, 148, 1, 20, delegate { return s.Thickness; }, delegate(int v) { s.Thickness = v; s.Mode = 0; });
            y += 52;
            AddSlider(p, "Gap", 0, y, 148, 0, 60, delegate { return s.Gap; }, delegate(int v) { s.Gap = v; s.Mode = 0; });
            AddSlider(p, "Outline", 164, y, 148, 0, 6, delegate { return s.Outline; }, delegate(int v) { s.Outline = v; s.Mode = 0; });
            y += 52;
            AddSlider(p, "Dot size", 0, y, 148, 1, 30, delegate { return s.DotSize; }, delegate(int v) { s.DotSize = v; s.Mode = 0; });
            AddSlider(p, "Rotation", 164, y, 148, 0, 359, delegate { return s.Rotation; }, delegate(int v) { s.Rotation = v; s.Mode = 0; });
            y += 52;
            AddSlider(p, "Circle size", 0, y, 148, 2, 200, delegate { return s.Radius; }, delegate(int v) { s.Radius = v; s.Mode = 0; });
            AddSlider(p, "Circle width", 164, y, 148, 1, 20, delegate { return s.CircleWidth; }, delegate(int v) { s.CircleWidth = v; s.Mode = 0; });
            y += 52;
            AddSlider(p, "Opacity %", 0, y, 312, 10, 100, delegate { return s.Opacity; }, delegate(int v) { s.Opacity = v; });

            AddButton(p, "Use this shape", 0, 376, 312, delegate { s.Mode = 0; Apply(); }).Accent = true;

            TabStrip part = AddTabs(p, 329, 0, 217, 30, "Color", "Outline");
            part.Changed += delegate(int i) { editingOutline = i == 1; RefreshControls(); };
            AddColorTools(p, 329, 40, 217, 190,
                delegate { return Color.FromArgb(editingOutline ? s.OutlineColor : s.Color); },
                delegate(Color c)
                {
                    if (editingOutline) s.OutlineColor = c.ToArgb();
                    else { s.Color = c.ToArgb(); s.Rainbow = false; RefreshControls(); }
                    s.Mode = 0;
                });
        }

        void BuildDraw(Panel p)
        {
            editor = Place(p, new Buffered(), 0, 0, 364, 364);
            editor.Cursor = Cursors.Cross;
            editor.Paint += PaintEditor;
            editor.MouseDown += PaintPixel;
            editor.MouseMove += PaintPixel;

            mirror = Place(p, new Toggle(), 0, 374, 150, 26);
            mirror.Text = "Mirror 4 ways";
            mirror.Checked = true;
            AddLabel(p, "Right click erases", 154, 376, 120, small, Theme.Muted);
            AddButton(p, "Clear", 274, 370, 90, delegate { Array.Clear(s.Pixels, 0, s.Pixels.Length); Apply(); });
            AddSlider(p, "Pixel size on screen", 0, 390 + 4, 364, 1, 8, delegate { return s.PixelScale; }, delegate(int v) { s.PixelScale = v; s.Mode = 1; });

            AddButton(p, "Use drawing", 381, 394, 165, delegate { s.Mode = 1; Apply(); }).Accent = true;
            AddLabel(p, "BRUSH", 381, 0, 100, small, Theme.Muted);
            AddColorTools(p, 381, 26, 165, 170, delegate { return brush; }, delegate(Color c) { brush = c; });
        }

        int Cell { get { return Math.Max(1, (Math.Min(editor.Width, editor.Height) - 1) / Settings.Grid); } }

        void PaintEditor(object sender, PaintEventArgs e)
        {
            int n = Settings.Grid, k = Cell;
            e.Graphics.Clear(Theme.Back);
            using (SolidBrush centre = new SolidBrush(Theme.Hover))
                e.Graphics.FillRectangle(centre, (n / 2) * k, (n / 2) * k, k, k);
            for (int i = 0; i < n * n; i++)
            {
                if (s.Pixels[i] == 0) continue;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(s.Pixels[i])))
                    e.Graphics.FillRectangle(b, (i % n) * k, (i / n) * k, k, k);
            }
            using (Pen line = new Pen(Theme.Raised))
                for (int i = 0; i <= n; i++)
                {
                    e.Graphics.DrawLine(line, i * k, 0, i * k, n * k);
                    e.Graphics.DrawLine(line, 0, i * k, n * k, i * k);
                }
        }

        void PaintPixel(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;
            int n = Settings.Grid, x = e.X / Cell, y = e.Y / Cell;
            if (e.X < 0 || e.Y < 0 || x >= n || y >= n) return;
            int v = e.Button == MouseButtons.Left ? brush.ToArgb() : 0;
            s.Pixels[y * n + x] = v;
            if (mirror.Checked)
            {
                s.Pixels[y * n + (n - 1 - x)] = v;
                s.Pixels[(n - 1 - y) * n + x] = v;
                s.Pixels[(n - 1 - y) * n + (n - 1 - x)] = v;
            }
            s.Mode = 1;
            Apply();
        }

        void BuildImage(Panel p)
        {
            AddLabel(p, "Use a PNG with a transparent background, up to 512 x 512.", 0, 10, 546, Font, Theme.Muted);
            AddButton(p, "Import image...", 0, 44, 546, delegate { ImportImage(); }).Accent = true;
            AddSlider(p, "Image size %", 0, 100, 546, 5, 400, delegate { return s.ImageScale; }, delegate(int v) { s.ImageScale = v; s.Mode = 2; });
            AddSlider(p, "Opacity %", 0, 156, 546, 10, 100, delegate { return s.Opacity; }, delegate(int v) { s.Opacity = v; });
            AddButton(p, "Use image", 0, 212, 546, delegate { s.Mode = 2; Apply(); });
        }

        void ImportImage()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Images|*.png;*.gif;*.bmp;*.jpg;*.jpeg";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (Image img = Image.FromFile(d.FileName))
                    {
                        if (img.Width > 512 || img.Height > 512)
                        {
                            MessageBox.Show(this, "That image is larger than 512 x 512.");
                            return;
                        }
                        using (MemoryStream m = new MemoryStream())
                        {
                            img.Save(m, ImageFormat.Png);
                            s.Image = Convert.ToBase64String(m.ToArray());
                        }
                    }
                    s.Mode = 2;
                    Apply();
                }
                catch (Exception ex) { MessageBox.Show(this, "Could not load that image: " + ex.Message); }
            }
        }

        // ---------- video (screen color) page ----------

        void BuildVideo(Panel p)
        {
            TabStrip videoTabs = AddTabs(p, 0, 0, 300, 30, "Colors", "Resolution");
            Panel[] videoViews = { AddPanel(p, 0, 0, 546, 532), AddPanel(p, 0, 0, 546, 532) };
            ResolutionPage resolution = Place(videoViews[1], new ResolutionPage(delegate
            {
                ApplyColors();     // a mode change can drop the gamma setting
                Apply();           // keep the crosshair in the middle
            }), 0, 0, 546, 532);
            // the tabs sit on top of both views
            videoTabs.BringToFront();
            ShowOnly(videoViews, 0);
            videoTabs.Changed += delegate(int i)
            {
                ShowOnly(videoViews, i);
                if (i == 1) resolution.Fill();
            };
            FormClosed += delegate { Display.PutBack(); };
            p = videoViews[0];
            AddToggle(p, "Color changes on", 374, 2, 172, delegate { return colors.On; }, delegate(bool v) { colors.On = v; ApplyColors(); });

            AddLook(p, "Vivid", 0, 40, 140, 105, 0, 100, 0);
            AddLook(p, "See in shadows", 1, 40, 115, 100, 0, 135, 0);
            AddLook(p, "Punchy", 2, 40, 125, 118, 0, 100, 0);
            AddLook(p, "Crisp", 3, 40, 110, 125, -2, 110, 0);
            AddLook(p, "Warm", 0, 80, 110, 100, 0, 100, 35);
            AddLook(p, "Cool", 1, 80, 110, 100, 0, 100, -35);
            AddLook(p, "Night", 2, 80, 90, 95, -8, 100, 70);
            AddLook(p, "Noir", 3, 80, 0, 115, 0, 100, 0);

            int y = 128;
            AddColorSlider(p, "Saturation %", 0, y, 0, 250, delegate { return colors.Saturation; }, delegate(int v) { colors.Saturation = v; });
            AddColorSlider(p, "Contrast %", 283, y, 60, 150, delegate { return colors.Contrast; }, delegate(int v) { colors.Contrast = v; });
            y += 52;
            AddColorSlider(p, "Brightness", 0, y, -30, 30, delegate { return colors.Brightness; }, delegate(int v) { colors.Brightness = v; });
            AddColorSlider(p, "Gamma %", 283, y, 70, 180, delegate { return colors.Gamma; }, delegate(int v) { colors.Gamma = v; });
            y += 52;
            AddColorSlider(p, "Warmth", 0, y, -100, 100, delegate { return colors.Warmth; }, delegate(int v) { colors.Warmth = v; });
            AddColorSlider(p, "Hue shift", 283, y, -180, 180, delegate { return colors.Hue; }, delegate(int v) { colors.Hue = v; });
            y += 52;
            AddColorSlider(p, "Red %", 0, y, 50, 150, delegate { return colors.Red; }, delegate(int v) { colors.Red = v; });
            AddColorSlider(p, "Green %", 283, y, 50, 150, delegate { return colors.Green; }, delegate(int v) { colors.Green = v; });
            y += 52;
            AddColorSlider(p, "Blue %", 0, y, 50, 150, delegate { return colors.Blue; }, delegate(int v) { colors.Blue = v; });
            y += 52;
            AddColorSlider(p, "Tint color", 0, y, 0, 359, delegate { return colors.TintHue; }, delegate(int v) { colors.TintHue = v; });
            AddColorSlider(p, "Tint strength", 283, y, 0, 60, delegate { return colors.TintAmount; }, delegate(int v) { colors.TintAmount = v; });
            Buffered chip = Place(p, new Buffered(), 283, 340, 263, 30);
            chip.Paint += delegate(object o, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                Theme.Fill(e.Graphics, new RectangleF(0, 0, chip.Width, chip.Height), 8, Hsv.From(colors.TintHue, 0.75f, 0.9f));
                Theme.Write(e.Graphics, "Tint preview", small, Color.Black, new RectangleF(0, 0, chip.Width, chip.Height), StringAlignment.Center);
            };
            refreshers.Add(delegate { chip.Invalidate(); });

            AddButton(p, "Reset to normal monitor colors", 0, 444, 546, delegate { ResetColors(); }).Accent = true;
            colorStatus = AddLabel(p, "", 0, 484, 546, Font, Theme.Cyan);
            AddLabel(p, "Affects all monitors. Closing Flops restores your colors.", 0, 508, 546, small, Theme.Muted);
        }

        void AddLook(Control p, string name, int column, int y, int saturation, int contrast, int brightness, int gamma, int warmth)
        {
            AddButton(p, name, column * 138, y, 132, delegate
            {
                colors = new ColorSettings();
                colors.On = true;
                colors.Saturation = saturation;
                colors.Contrast = contrast;
                colors.Brightness = brightness;
                colors.Gamma = gamma;
                colors.Warmth = warmth;
                RefreshControls();
                ApplyColors();
            });
        }

        void AddColorSlider(Control p, string text, int x, int y, int min, int max, Func<int> get, Action<int> set)
        {
            AddSlider(p, text, x, y, 263, min, max, get, delegate(int v)
            {
                set(v);
                colors.On = true;
                RefreshControls();
                ApplyColors();
            });
        }

        void ApplyColors()
        {
            bool ok = ScreenColors.Apply(colors);
            colorStatus.Text = !colors.On ? "Off: your normal monitor colors."
                : ok ? "On. Ctrl+Alt+R resets at any time."
                : "Your PC or display refused part of this change.";
        }

        void SaveColors()
        {
            try
            {
                using (FileStream f = File.Create(colorFile))
                    new XmlSerializer(typeof(ColorSettings)).Serialize(f, colors);
            }
            catch (Exception) { }
        }

        void ResetColors()
        {
            colors = new ColorSettings();
            RefreshControls();
            ApplyColors();
            SaveColors();
        }

        // ---------- settings page ----------

        void BuildSettings(Panel p)
        {
            AddLabel(p, "Settings", 0, 0, 200, title, Theme.Text);
            TabStrip tabs = AddTabs(p, 286, 0, 260, 32, "Appearance", "Screen");
            Panel[] views = { AddPanel(p, 0, 44, 546, 488), AddPanel(p, 0, 44, 546, 488) };
            BuildAppearance(views[0]);
            BuildScreen(views[1]);
            ShowOnly(views, 0);
            tabs.Changed += delegate(int i) { ShowOnly(views, i); Slide(views[i]); };
        }

        void BuildAppearance(Panel p)
        {
            AddLabel(p, "EFFECTS", 0, 0, 200, small, Theme.Muted);
            TabStrip effects = AddTabs(p, 0, 24, 546, 36, "None", "Rain", "Snow", "Performance");
            effects.Selected = effect;
            effects.Changed += SetEffect;
            AddSlider(p, "Rain / snow amount", 0, 68, 546, 20, 250, delegate { return rainAmount; }, delegate(int v) { rainAmount = v; });
            AddLabel(p, "Performance turns off effects and animations.", 0, 112, 546, small, Theme.Muted);

            AddLabel(p, "ACCENT COLOR", 0, 140, 200, small, Theme.Muted);
            List<FButton> themes = new List<FButton>();
            Action mark = delegate
            {
                for (int j = 0; j < themes.Count; j++) { themes[j].Selected = j == theme; themes[j].Invalidate(); }
            };
            for (int i = 0; i < ThemeNames.Length; i++)
            {
                int index = i;
                themes.Add(AddButton(p, ThemeNames[i], (i % 3) * 185, 164 + (i / 3) * 40, 176, delegate
                {
                    theme = index;
                    Theme.Violet = ThemeFrom[index];
                    Theme.Cyan = ThemeTo[index];
                    mark();
                    RefreshControls();
                    AccentChanged();
                    SaveLook();
                }));
            }
            mark();

            AddLabel(p, "CUSTOM ACCENT", 0, 252, 200, small, Theme.Muted);
            TabStrip side = AddTabs(p, 0, 276, 260, 30, "First color", "Second color");
            ColorPicker picker = Place(p, new ColorPicker(), 0, 316, 260, 160);
            Action sync = delegate { picker.Show(editingEnd ? Theme.Cyan : Theme.Violet); };
            side.Changed += delegate(int i) { editingEnd = i == 1; sync(); };
            picker.Picked += delegate(Color c)
            {
                if (editingEnd) Theme.Cyan = c;
                else Theme.Violet = c;
                theme = -1;
                mark();
                AccentChanged();
            };
            refreshers.Add(sync);

            AddLabel(p, "BACKGROUND", 286, 252, 200, small, Theme.Muted);
            List<FButton> backs = new List<FButton>();
            for (int i = 0; i < BackNames.Length; i++)
            {
                int index = i;
                backs.Add(AddButton(p, BackNames[i], 286 + (i % 2) * 134, 276 + (i / 2) * 42, 126, delegate
                {
                    UseBackground(index);
                    for (int j = 0; j < backs.Count; j++) { backs[j].Selected = j == index; backs[j].Invalidate(); }
                }));
            }
            backs[backIndex].Selected = true;
        }

        void BuildScreen(Panel p)
        {
            AddLabel(p, "MONITOR FOR THE CROSSHAIR", 0, 0, 300, small, Theme.Muted);
            Screen[] all = Screen.AllScreens;
            List<FButton> picks = new List<FButton>();
            Action mark = delegate
            {
                int current = Math.Max(0, Math.Min(s.Monitor, picks.Count - 1));
                for (int i = 0; i < picks.Count; i++) { picks[i].Selected = i == current; picks[i].Invalidate(); }
            };
            int y = 26;
            for (int i = 0; i < Math.Min(all.Length, 4); i++)
            {
                int index = i;
                string name = "Monitor " + (i + 1) + "   " + all[i].Bounds.Width + " x " + all[i].Bounds.Height + (all[i].Primary ? "   (primary)" : "");
                picks.Add(AddButton(p, name, 0, y, 546, delegate { s.Monitor = index; mark(); Apply(); }));
                y += 40;
            }
            refreshers.Add(mark);
            AddSlider(p, "Nudge left / right", 0, y + 14, 546, -300, 300, delegate { return s.OffsetX; }, delegate(int v) { s.OffsetX = v; });
            AddSlider(p, "Nudge up / down", 0, y + 68, 546, -300, 300, delegate { return s.OffsetY; }, delegate(int v) { s.OffsetY = v; });
            AddLabel(p, "Run your game in Borderless or Windowed mode.", 0, y + 128, 546, Font, Theme.Muted);
        }

        // ---------- updates ----------
        // No version numbers: if the Flops.cs online differs from the one on this PC,
        // there is an update.

        static string Normal(string code)
        {
            return code.Replace("\uFEFF", "").Replace("\r", "").Trim();
        }

        // Filled in by the admin panel when it pushes, so friends' copies always know where to look.
        public const string BakedLink = "https://raw.githubusercontent.com/MrFlopper1/flops/main/Flops.cs";

        // what's new, typed in the admin panel (base64); filled in when pushing
        const string BakedNotes = "";

        // reads the changelog out of the downloaded update
        static string NotesIn(string code)
        {
            try
            {
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(code, @"const string BakedNotes = ""([A-Za-z0-9+/=]*)"";");
                string notes = m.Success ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value)).Trim() : "";
                if (notes.Length > 0) return notes.Replace("\r", "").Replace("\n", "\r\n");
            }
            catch (FormatException) { }
            return "Small fixes and improvements.";
        }

        static string UpdateLink()
        {
            if (BakedLink.Length > 0) return BakedLink;
            string config = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "update.txt");
            try
            {
                string url = File.Exists(config) ? File.ReadAllText(config).Trim() : "";
                if (!url.StartsWith("https://")) return null;
                if (url.EndsWith("Flops.cs")) return url;
                return url.TrimEnd('/') + "/Flops.cs";
            }
            catch (Exception) { return null; }
        }

        // asked = the person clicked the button, so always tell them the result
        readonly DateTime opened = DateTime.UtcNow;

        void CheckForUpdates(bool asked)
        {
            // the admin PC publishes updates, so never let an older online copy replace its file
            if (!asked && File.Exists(TokenFile)) return;
            string url = UpdateLink();
            if (url == null)
            {
                if (asked) MessageBox.Show(this, "Updates aren't set up yet. Put your https link in update.txt (see README).", "Flops");
                return;
            }
            if (checking || updating) return;
            checking = true;
            string local = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Flops.cs");

            Thread worker = new Thread(delegate()
            {
                byte[] latest = null;
                bool different = false;
                string problem = null;
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2
                    using (WebClient web = new WebClient())
                    {
                        web.Headers.Add("Cache-Control", "no-cache");
                        latest = web.DownloadData(url + "?t=" + DateTime.UtcNow.Ticks);
                    }
                    string online = Normal(System.Text.Encoding.UTF8.GetString(latest));
                    if (!online.StartsWith("using ") || !online.Contains("namespace Flops"))
                        throw new Exception("The link in update.txt doesn't point to Flops.cs.");
                    different = !File.Exists(local) || Normal(File.ReadAllText(local)) != online;
                    if (different && !asked && online == skipped) different = false;
                }
                catch (Exception ex) { problem = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        checking = false;
                        if (problem != null) { if (asked) MessageBox.Show(this, "Could not check for updates. " + problem, "Flops"); }
                        else if (different) InstallUpdate(latest);
                        else if (asked) MessageBox.Show(this, "You're up to date.", "Flops");
                    });
                }
                catch (InvalidOperationException) { }   // the app was closed meanwhile
            });
            worker.IsBackground = true;
            worker.Start();
        }

        // ---------- admin: publish an update ----------

        string TokenFile { get { return Path.Combine(dir, "admin.dat"); } }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Shift | Keys.A)) { OpenAdmin(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void OpenAdmin()
        {
            string folder = Path.GetDirectoryName(Application.ExecutablePath);
            using (AdminDialog dialog = new AdminDialog(TokenFile, Path.Combine(folder, "Flops.cs"), UpdateLink()))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                PushUpdate(dialog.ChosenFile, dialog.Token, dialog.Notes);
            }
        }

        static WebClient GitHub(string token)
        {
            WebClient web = new WebClient();
            web.Headers.Add("User-Agent", "Flops-admin");
            web.Headers.Add("Accept", "application/vnd.github+json");
            web.Headers.Add("Authorization", "Bearer " + token);
            return web;
        }

        static void Upload(string api, string branch, string token, byte[] code)
        {
            string sha = null;   // GitHub needs the current file's id to replace it
            try
            {
                using (WebClient web = GitHub(token))
                {
                    web.Headers.Add("Cache-Control", "no-cache");
                    string info = web.DownloadString(api + "?ref=" + Uri.EscapeDataString(branch) + "&t=" + DateTime.UtcNow.Ticks);
                    System.Text.RegularExpressions.Match found = System.Text.RegularExpressions.Regex.Match(info, "\"sha\"\\s*:\\s*\"([0-9a-f]{40})\"");
                    if (found.Success) sha = found.Groups[1].Value;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse reply = ex.Response as HttpWebResponse;
                if (reply == null || reply.StatusCode != HttpStatusCode.NotFound) throw;
            }

            string body = "{\"message\":\"Flops update\",\"branch\":\"" + branch + "\",\"content\":\"" + Convert.ToBase64String(code) + "\"" +
                          (sha == null ? "" : ",\"sha\":\"" + sha + "\"") + "}";
            using (WebClient web = GitHub(token))
            {
                web.Headers.Add("Content-Type", "application/json");
                web.UploadData(api, "PUT", System.Text.Encoding.UTF8.GetBytes(body));
            }
        }

        static string Ask(string url, string token, string failed)
        {
            try
            {
                using (WebClient web = GitHub(token)) return web.DownloadString(url);
            }
            catch (WebException ex) { throw new Exception(failed + "\n" + ex.Message); }
        }

        static string Field(string json, string name)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) throw new Exception("GitHub sent an unexpected reply.");
            return m.Groups[1].Value;
        }

        // the explanation GitHub sends along with an error
        static string Reason(WebException ex)
        {
            try
            {
                using (StreamReader reader = new StreamReader(ex.Response.GetResponseStream()))
                {
                    System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(reader.ReadToEnd(),
                        "\"message\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
                    return m.Success ? m.Groups[1].Value : "(no reason given)";
                }
            }
            catch (Exception) { return "(no reason given)"; }
        }

        // test-build the file, upload it to GitHub, then install it here too
        void PushUpdate(string path, string token, string notes)
        {
            string folder = Path.GetDirectoryName(Application.ExecutablePath);
            string source = Path.Combine(folder, "Flops.new.cs");
            string built = Path.Combine(folder, "Flops.new.exe");
            try
            {
                Cursor = Cursors.WaitCursor;
                byte[] code = File.ReadAllBytes(path);
                string text = System.Text.Encoding.UTF8.GetString(code);
                if (!Normal(text).StartsWith("using ") || !text.Contains("namespace Flops"))
                    throw new Exception("That isn't a Flops.cs file.");
                if (!text.Contains("class AdminDialog"))
                    throw new Exception("That file is an older copy without the admin panel.");
                File.WriteAllBytes(source, code);
                Compile(folder, source, built);   // stops here if it doesn't build, before anything is uploaded

                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2
                // Work out where to upload from the token itself, so there is no link to type.
                // The repo name comes from update.txt if it has one, otherwise it is "flops".
                string before = UpdateLink();
                System.Text.RegularExpressions.Match named = System.Text.RegularExpressions.Regex.Match(before ?? "",
                    @"^https://raw\.githubusercontent\.com/[^/]+/([^/]+)/");
                string repo = named.Success ? named.Groups[1].Value : "flops";
                string owner = Field(Ask("https://api.github.com/user", token, "That token didn't work. Make a new one."), "login");
                string info = Ask("https://api.github.com/repos/" + owner + "/" + repo, token,
                    "Your GitHub account " + owner + " has no repo called " + repo + ".");
                if (System.Text.RegularExpressions.Regex.IsMatch(info, "\"private\"\\s*:\\s*true"))
                    throw new Exception("Your " + repo + " repo is private. Make it public on GitHub so people can get updates.");
                string branch = Field(info, "default_branch");
                string api = "https://api.github.com/repos/" + owner + "/" + repo + "/contents/Flops.cs";
                string link = "https://raw.githubusercontent.com/" + owner + "/" + repo + "/" + branch + "/Flops.cs";

                // write the link and the changelog into the app itself, then build that exact file
                System.Text.RegularExpressions.Regex baked = new System.Text.RegularExpressions.Regex(@"const string BakedLink = ""[^""]*"";");
                System.Text.RegularExpressions.Regex news = new System.Text.RegularExpressions.Regex(@"const string BakedNotes = ""[^""]*"";");
                text = baked.Replace(text, "const string BakedLink = \"" + link + "\";", 1);
                text = news.Replace(text, "const string BakedNotes = \"" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(notes)) + "\";", 1);
                code = System.Text.Encoding.UTF8.GetBytes(text);
                File.WriteAllBytes(source, code);
                Compile(folder, source, built);

                // a 409 can be temporary (GitHub still processing an earlier change), so try again
                for (int attempt = 1; ; attempt++)
                {
                    try { Upload(api, branch, token, code); break; }
                    catch (WebException ex)
                    {
                        HttpWebResponse reply = ex.Response as HttpWebResponse;
                        if (attempt < 3 && reply != null && reply.StatusCode == HttpStatusCode.Conflict)
                        {
                            Thread.Sleep(3000);
                            continue;
                        }
                        throw new Exception(ex.Message + "\nGitHub says: " + Reason(ex));
                    }
                }

                File.WriteAllText(Path.Combine(folder, "update.txt"), link);
                UploadIcon(folder, "https://api.github.com/repos/" + owner + "/" + repo + "/contents/Flops.ico", branch, token);
                string exe = Application.ExecutablePath, old = exe + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(built, exe); }
                catch (Exception) { File.Move(old, exe); throw; }
                File.Copy(source, Path.Combine(folder, "Flops.cs"), true);
                File.Copy(exe, Path.Combine(folder, "FlopsSetup.exe"), true);
                MessageBox.Show(this, "Pushed. Friends get it when they open Flops, or within about 5 minutes if it's already open.\n\n" +
                    "To give someone Flops, send them \"FlopsSetup.exe\" from your Flops folder. They only need it one time.\n\n" +
                    "Flops will now restart with the new version.", "Flops");
                Program.Restart = true;
                Close();
            }
            catch (Exception ex)
            {
                string hint = ex.Message.Contains("(401)") || ex.Message.Contains("(403)")
                    ? "\n\nThe token is wrong or lacks Contents write access." : "";
                MessageBox.Show(this, "Could not finish the update.\n\n" + ex.Message + hint, "Flops");
            }
            finally
            {
                Cursor = Cursors.Default;
                try { File.Delete(source); File.Delete(built); }
                catch (Exception) { }
            }
        }

        // the installer downloads the icon too; it only needs uploading once, and Flops works without it
        static void UploadIcon(string folder, string api, string branch, string token)
        {
            try
            {
                string icon = Path.Combine(folder, "Flops.ico");
                if (!File.Exists(icon)) return;
                try { using (WebClient web = GitHub(token)) web.DownloadString(api + "?ref=" + Uri.EscapeDataString(branch)); }
                catch (WebException) { Upload(api, branch, token, File.ReadAllBytes(icon)); }
            }
            catch (Exception) { }
        }

        void InstallUpdate(byte[] latest)
        {
            if (updating) return;
            updating = true;
            ShowSettings();
            string text = System.Text.Encoding.UTF8.GetString(latest);
            using (UpdateDialog window = new UpdateDialog(NotesIn(text), delegate(Action<int, string> report) { InstallFiles(latest, report); }))
            {
                // found while opening: just do it, like a game launcher. Later on, ask first.
                window.AutoStart = (DateTime.UtcNow - opened).TotalSeconds < 60;
                DialogResult result = window.ShowDialog(this);
                if (result == DialogResult.OK) { Program.Restart = true; Close(); }
                else if (result == DialogResult.Abort)
                {
                    // a broken upload must not lock everyone out
                    skipped = Normal(text);
                    updating = false;
                    MessageBox.Show(this, "Update failed, so your current app was kept.\n\n" + window.Problem, "Flops");
                }
                else Close();
            }
        }

        // runs in the background while the update window shows the bar
        static void InstallFiles(byte[] latest, Action<int, string> report)
        {
            string folder = Path.GetDirectoryName(Application.ExecutablePath);
            string source = Path.Combine(folder, "Flops.new.cs");
            string built = Path.Combine(folder, "Flops.new.exe");
            try
            {
                report(15, "Saving the new files...");
                File.WriteAllBytes(source, latest);
                if (!File.Exists(Path.Combine(folder, "Flops.ico")) && BakedLink.EndsWith("Flops.cs"))
                {
                    // a copy installed from FlopsSetup.exe has no icon file yet
                    try
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                        using (WebClient web = new WebClient())
                            web.DownloadFile(BakedLink.Substring(0, BakedLink.Length - "Flops.cs".Length) + "Flops.ico", Path.Combine(folder, "Flops.ico"));
                    }
                    catch (WebException) { }
                }
                report(85, "Building the new version...");
                Compile(folder, source, built);

                // Windows lets a running exe be renamed, so swap the files and restart
                report(95, "Installing...");
                string exe = Application.ExecutablePath, old = exe + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(built, exe); }
                catch (Exception) { File.Move(old, exe); throw; }
                File.Copy(source, Path.Combine(folder, "Flops.cs"), true);
            }
            finally
            {
                try { File.Delete(source); File.Delete(built); }
                catch (Exception) { }
            }
        }

        static void Compile(string folder, string source, string output)
        {
            string csc = Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "csc.exe");
            ProcessStartInfo info = new ProcessStartInfo(csc,
                "/nologo /target:winexe " + (File.Exists(Path.Combine(folder, "Flops.ico")) ? "/win32icon:Flops.ico " : "") + "/out:\"" + output + "\" /r:System.dll /r:System.Drawing.dll " +
                "/r:System.Windows.Forms.dll /r:System.Xml.dll \"" + source + "\"");
            info.WorkingDirectory = folder;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            using (Process p = Process.Start(info))
            {
                string log = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new Exception(log.Length > 800 ? log.Substring(0, 800) : log);
            }
        }

    }

    static class Program
    {
        public const string AppVersion = "2.5.0";
        public static bool Restart;

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        // FlopsSetup.exe (or any copy of a pushed Flops.exe) moves itself into its own folder,
        // makes shortcuts and opens from there, so updates always have a home.
        static bool Installed()
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Flops");
            if (MainForm.BakedLink.Length == 0 || File.Exists(Path.Combine(data, "admin.dat"))) return false;
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlopsApp");
            string home = Path.Combine(folder, "Flops.exe");
            if (string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(home), StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                Directory.CreateDirectory(folder);
                if (!File.Exists(home)) File.Copy(Application.ExecutablePath, home);   // never replace a newer one
                Shortcut(Environment.SpecialFolder.DesktopDirectory, home, folder);
                Shortcut(Environment.SpecialFolder.Programs, home, folder);
                ProcessStartInfo start = new ProcessStartInfo(home);
                start.WorkingDirectory = folder;
                Process.Start(start);
                return true;
            }
            catch (Exception) { return false; }   // if it can't install, just run from here
        }

        static void Shortcut(Environment.SpecialFolder place, string target, string folder)
        {
            try
            {
                Type type = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(type);
                object link = type.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell,
                    new object[] { Path.Combine(Environment.GetFolderPath(place), "Flops.lnk") });
                Type kind = link.GetType();
                kind.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { target });
                kind.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { folder });
                kind.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, link, null);
            }
            catch (Exception) { }
        }

        [STAThread]
        static void Main()
        {
            if (Installed()) return;
            bool first;
            using (Mutex m = new Mutex(true, "FlopsSingleInstance", out first))
            {
                if (!first)
                {
                    MessageBox.Show("Flops is already running. Check the tray.");
                    return;
                }
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm main = new MainForm();
                if (!Animator.Instant)          // Performance mode skips the intro
                    using (Intro intro = new Intro()) intro.ShowDialog();
                Application.Run(main);
                if (Restart)
                {
                    m.ReleaseMutex();
                    Process.Start(Application.ExecutablePath);
                }
            }
        }
    }
}
