using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Net;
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
            Theme.Stroke(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), Math.Max(10, Width / 45), Theme.Line);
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

    // Profile window: picture, "about me", a couple of stats and log out
    class ProfileDialog : Form
    {
        readonly string pictureFile, aboutFile;
        readonly Buffered avatar;
        readonly TextBox about;
        readonly string name;
        Image face;
        public bool LogOut;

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
            avatar.SetBounds(112, 18, 96, 96);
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

        void PaintAvatar(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            RectangleF spot = new RectangleF(3, 3, avatar.Width - 7, avatar.Height - 7);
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
        }

        void PickPicture()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    // crop the middle square and shrink it
                    using (Image img = Image.FromFile(d.FileName))
                    using (Bitmap small = new Bitmap(128, 128))
                    {
                        using (Graphics g = Graphics.FromImage(small))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            int side = Math.Min(img.Width, img.Height);
                            g.DrawImage(img, new Rectangle(0, 0, 128, 128),
                                new Rectangle((img.Width - side) / 2, (img.Height - side) / 2, side, side), GraphicsUnit.Pixel);
                        }
                        small.Save(pictureFile, ImageFormat.Png);
                    }
                    if (face != null) face.Dispose();
                    face = LoadFace(pictureFile);
                    avatar.Invalidate();
                }
                catch (Exception ex) { MessageBox.Show(this, "Could not use that picture: " + ex.Message, "Flops"); }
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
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
            RectangleF spot = new RectangleF(7, 6, d, d);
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
            float x = d + 16;
            Theme.Write(g, Text, Font, Theme.Text, new RectangleF(x, Height * 0.08f, Width - x - 4, Height * 0.46f), StringAlignment.Near);
            using (Font tiny = new Font("Segoe UI", 7.5f))
                Theme.Write(g, "Signed in", tiny, Theme.Muted, new RectangleF(x, Height * 0.52f, Width - x - 4, Height * 0.38f), StringAlignment.Near);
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
    class AdminDialog : Form
    {
        readonly string tokenFile;
        readonly TextBox token, file;
        readonly Label status;
        public string ChosenFile, Token;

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
            ClientSize = new Size(440, 340);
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

            FButton push = AddButton("Push update to everyone", 20, 196, 400);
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
                DialogResult = DialogResult.OK;
            };

            status = AddLabel(link == null ? "Set up update.txt first." : link, 244);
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
            BuildSettings(AddMainPage("Settings", 2));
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
                Theme.Write(g, "Crosshair overlay", small, Theme.Muted, new RectangleF(67 * k, 36 * k, 220 * k, 18 * k), StringAlignment.Near);
                Theme.Gradient(g, new RectangleF(0, bar.Height - 2 * k, bar.Width, 2 * k), 1);
            };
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
            AddButton(this, "Export file", 756, 458, 132, delegate { ExportFile(); });
            AddButton(this, "Import file", 896, 458, 132, delegate { ImportFile(); });
            AddButton(this, "Save to Yours", 756, 510, 272, delegate { SaveCurrent(); }).Accent = true;
            AddButton(this, "Reset crosshair", 756, 552, 272, delegate
            {
                Settings fresh = new Settings();
                fresh.Pixels = (int[])s.Pixels.Clone();
                Use(fresh);
            });
        }

        void ExportFile()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "Flops preset|*.xml";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { s.Save(d.FileName); }
                catch (Exception ex) { MessageBox.Show(this, "Could not save: " + ex.Message); }
            }
        }

        void ImportFile()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Flops preset|*.xml";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Settings loaded = Settings.Load(d.FileName);
                    Share.Clean(loaded);
                    Use(loaded);
                }
                catch (Exception) { MessageBox.Show(this, "That isn't a valid preset file."); }
            }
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
            communityTabs = AddTabs(p, 93, 0, 360, 30, "Popular", "Shapes", "Pixel art");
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
            communityTabs.Changed += ShowCommunity;
            Random dice = new Random();
            AddButton(p, "Random", 459, 0, 87, delegate
            {
                Settings pick;
                do { pick = all[dice.Next(all.Count)].Preset; } while (SameLook(pick));   // never the one already on
                Use(pick);
            }).Height = 30;
            AddLabel(p, "Ready-made crosshairs. Click one to use it.", 0, 458, 546, small, Theme.Muted).TextAlign = ContentAlignment.MiddleCenter;
        }

        void ShowCommunity(int set)
        {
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
                status.Text = "Saved to Yours";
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
            AddLabel(p, "Video", 0, 0, 200, title, Theme.Text);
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

        static string UpdateLink()
        {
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
                PushUpdate(dialog.ChosenFile, dialog.Token);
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
        void PushUpdate(string path, string token)
        {
            string folder = Path.GetDirectoryName(Application.ExecutablePath);
            string source = Path.Combine(folder, "Flops.new.cs");
            string built = Path.Combine(folder, "Flops.new.exe");
            try
            {
                Cursor = Cursors.WaitCursor;
                System.Text.RegularExpressions.Match link = System.Text.RegularExpressions.Regex.Match(UpdateLink() ?? "",
                    @"^https://raw\.githubusercontent\.com/([^/]+)/([^/]+)/(?:refs/heads/)?([^/]+)/(.+)$");
                if (!link.Success) throw new Exception("update.txt needs your raw.githubusercontent.com link to Flops.cs.");
                string api = "https://api.github.com/repos/" + link.Groups[1].Value + "/" + link.Groups[2].Value + "/contents/" + link.Groups[4].Value;
                string branch = link.Groups[3].Value;

                byte[] code = File.ReadAllBytes(path);
                string text = System.Text.Encoding.UTF8.GetString(code);
                if (!Normal(text).StartsWith("using ") || !text.Contains("namespace Flops"))
                    throw new Exception("That isn't a Flops.cs file.");
                if (!text.Contains("class AdminDialog"))
                    throw new Exception("That file is an older copy without the admin panel.");
                File.WriteAllBytes(source, code);
                Compile(folder, source, built);   // stops here if it doesn't build

                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2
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

                MessageBox.Show(this, "Pushed. Open apps will ask to update within about 10 minutes.\n\nFlops will now restart with the new version.", "Flops");
                string exe = Application.ExecutablePath, old = exe + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(built, exe); }
                catch (Exception) { File.Move(old, exe); throw; }
                File.Copy(source, Path.Combine(folder, "Flops.cs"), true);
                Program.Restart = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not finish the update.\n\n" + ex.Message +
                    "\n\n401 or 403 means the token is wrong or lacks Contents write access.", "Flops");
            }
            finally
            {
                Cursor = Cursors.Default;
                try { File.Delete(source); File.Delete(built); }
                catch (Exception) { }
            }
        }

        void InstallUpdate(byte[] latest)
        {
            if (updating) return;
            updating = true;
            ShowSettings();
            if (MessageBox.Show(this, "A new Flops update is out. You need to install it to keep using the app.\n\n" +
                    "OK = install now and restart\nCancel = close Flops", "Update required",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            {
                Close();
                return;
            }

            string folder = Path.GetDirectoryName(Application.ExecutablePath);
            string source = Path.Combine(folder, "Flops.new.cs");
            string built = Path.Combine(folder, "Flops.new.exe");
            try
            {
                Cursor = Cursors.WaitCursor;
                File.WriteAllBytes(source, latest);
                Compile(folder, source, built);

                // Windows lets a running exe be renamed, so swap the files and restart
                string exe = Application.ExecutablePath, old = exe + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(built, exe); }
                catch (Exception) { File.Move(old, exe); throw; }
                File.Copy(source, Path.Combine(folder, "Flops.cs"), true);
                Program.Restart = true;
                Close();
            }
            catch (Exception ex)
            {
                // a broken upload must not lock everyone out
                skipped = Normal(System.Text.Encoding.UTF8.GetString(latest));
                updating = false;
                MessageBox.Show(this, "Update failed, so your current app was kept.\n\n" + ex.Message, "Flops");
            }
            finally
            {
                Cursor = Cursors.Default;
                try { File.Delete(source); File.Delete(built); }
                catch (Exception) { }
            }
        }

        static void Compile(string folder, string source, string output)
        {
            string csc = Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "csc.exe");
            ProcessStartInfo info = new ProcessStartInfo(csc,
                "/nologo /target:winexe /win32icon:Flops.ico /out:\"" + output + "\" /r:System.dll /r:System.Drawing.dll " +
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

        [STAThread]
        static void Main()
        {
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
                Application.Run(new MainForm());
                if (Restart)
                {
                    m.ReleaseMutex();
                    Process.Start(Application.ExecutablePath);
                }
            }
        }
    }
}
