// ccimg.exe — portable clipboard-image -> CCIMG payload tool for Claude Code.
//
// Tray app that watches the Windows clipboard. When an image appears (e.g. after
// Win+Shift+S) it re-publishes the clipboard with the image AND a "CCIMG:v1:<base64>"
// text payload, registering the IMAGE format FIRST (Win32) so:
//   * Paste into PPT / Word / Paint / image editor -> the picture
//   * Paste into Claude Code in a remote terminal   -> the base64 text payload
//
// CLI:
//   ccimg.exe            run the tray watcher (default)
//   ccimg.exe --once     encode the current clipboard image once, then exit (for hotkeys)
//
// Build with the in-box .NET Framework compiler: run build.bat. No SDK/install needed.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CcImg
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool OpenClipboard(IntPtr h);
        [DllImport("user32.dll")] public static extern bool EmptyClipboard();
        [DllImport("user32.dll")] public static extern IntPtr SetClipboardData(uint fmt, IntPtr h);
        [DllImport("user32.dll")] public static extern bool CloseClipboard();
        [DllImport("user32.dll", CharSet = CharSet.Auto)] public static extern uint RegisterClipboardFormat(string s);
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("kernel32.dll")] public static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr h);
        [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr h);

        public const uint GMEM_MOVEABLE = 0x0002;
        public const uint CF_DIB = 8;
        public const uint CF_UNICODETEXT = 13;
        public const int WM_CLIPBOARDUPDATE = 0x031D;
    }

    static class Clip
    {
        static IntPtr Alloc(byte[] d)
        {
            IntPtr h = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)(uint)d.Length);
            IntPtr p = Native.GlobalLock(h);
            Marshal.Copy(d, 0, p, d.Length);
            Native.GlobalUnlock(h);
            return h; // ownership passes to the clipboard; do not free
        }

        // Register image formats FIRST (higher paste priority), text LAST.
        public static bool Set(byte[] dib, byte[] png, string text)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                if (Native.OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        Native.EmptyClipboard();
                        if (dib != null) Native.SetClipboardData(Native.CF_DIB, Alloc(dib));
                        if (png != null)
                        {
                            uint cfPng = Native.RegisterClipboardFormat("PNG");
                            if (cfPng != 0) Native.SetClipboardData(cfPng, Alloc(png));
                        }
                        byte[] tb = Encoding.Unicode.GetBytes(text + "\0");
                        Native.SetClipboardData(Native.CF_UNICODETEXT, Alloc(tb));
                        return true;
                    }
                    finally { Native.CloseClipboard(); }
                }
                Thread.Sleep(30);
            }
            return false;
        }
    }

    static class Encoder
    {
        public const string SENT = "CCIMG:v1:";

        // Encodes the current clipboard image; returns the payload, or null if no image.
        public static string EncodeFromClipboard()
        {
            Image img = null;
            for (int i = 0; i < 5 && img == null; i++)
            {
                try { if (Clipboard.ContainsImage()) img = Clipboard.GetImage(); }
                catch { }
                if (img == null) Thread.Sleep(40);
            }
            if (img == null) return null;

            using (img)
            {
                byte[] png;
                using (var ms = new MemoryStream()) { img.Save(ms, ImageFormat.Png); png = ms.ToArray(); }
                string payload = SENT + Convert.ToBase64String(png);

                byte[] dib;
                using (var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.DrawImage(img, 0, 0, img.Width, img.Height);
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, ImageFormat.Bmp);
                        byte[] b = ms.ToArray();
                        dib = new byte[b.Length - 14];           // strip BITMAPFILEHEADER
                        Array.Copy(b, 14, dib, 0, dib.Length);
                    }
                }

                Clip.Set(dib, png, payload);
                return payload;
            }
        }
    }

    // Hidden window that receives WM_CLIPBOARDUPDATE.
    class ClipboardListener : NativeWindow, IDisposable
    {
        readonly Action _onUpdate;
        public ClipboardListener(Action onUpdate)
        {
            _onUpdate = onUpdate;
            CreateHandle(new CreateParams());
            Native.AddClipboardFormatListener(this.Handle);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_CLIPBOARDUPDATE)
            {
                try { _onUpdate(); } catch { }
            }
            base.WndProc(ref m);
        }
        public void Dispose()
        {
            try { Native.RemoveClipboardFormatListener(this.Handle); } catch { }
            try { this.DestroyHandle(); } catch { }
        }
    }

    class TrayApp : ApplicationContext
    {
        const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RUN_NAME = "ccimg-watch";

        readonly NotifyIcon _icon;
        readonly ClipboardListener _listener;
        readonly ToolStripMenuItem _miWatch;
        readonly ToolStripMenuItem _miStartup;
        readonly Icon _iconOn;
        readonly Icon _iconOff;
        readonly System.Windows.Forms.Timer _clickTimer;
        bool _watching = true;

        public TrayApp()
        {
            _listener = new ClipboardListener(OnClipboardUpdate);

            _miWatch = new ToolStripMenuItem("Watching clipboard", null, (s, e) => ToggleWatch());
            _miWatch.Checked = true;
            var miOnce = new ToolStripMenuItem("Encode clipboard now", null, (s, e) => EncodeNow());
            _miStartup = new ToolStripMenuItem("Start at login", null, (s, e) => ToggleStartup());
            _miStartup.Checked = IsStartupEnabled();
            var miExit = new ToolStripMenuItem("Exit", null, (s, e) => ExitApp());

            var menu = new ContextMenuStrip();
            menu.Items.Add(_miWatch);
            menu.Items.Add(miOnce);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miStartup);
            menu.Items.Add(miExit);

            _iconOn = LoadResIcon("CcImg.on.icon") ?? LoadExeIcon();
            _iconOff = LoadResIcon("CcImg.off.icon") ?? MakeDimmed(_iconOn);   // distinct "paused" icon

            _icon = new NotifyIcon
            {
                Icon = _iconOn,
                Visible = true,
                Text = "ccimg — watching",
                ContextMenuStrip = menu,
            };

            // Left click toggles watch; double click encodes now. A timer disambiguates
            // single vs double (a single click's action is deferred by the double-click time).
            _clickTimer = new System.Windows.Forms.Timer { Interval = Math.Max(200, SystemInformation.DoubleClickTime) };
            _clickTimer.Tick += (s, e) => { _clickTimer.Stop(); ToggleWatch(); };
            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) { _clickTimer.Stop(); _clickTimer.Start(); } };
            _icon.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left) { _clickTimer.Stop(); EncodeNow(); } };

            _icon.ShowBalloonTip(1500, "ccimg", "Watching clipboard. Left-click = pause/resume, double-click = encode now.", ToolTipIcon.Info);
        }

        // Load an embedded .ico managed resource (crisp, multi-size). Returns null if absent.
        static Icon LoadResIcon(string name)
        {
            try
            {
                var s = typeof(Program).Assembly.GetManifestResourceStream(name);
                if (s != null) using (s) return new Icon(s);
            }
            catch { }
            return null;
        }

        static Icon LoadExeIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return SystemIcons.Application; }
        }

        // Build a greyscale, dimmed copy of an icon to signal the "paused" state.
        static Icon MakeDimmed(Icon src)
        {
            using (var bmp = src.ToBitmap())
            {
                var outBmp = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(outBmp))
                {
                    // Greyscale at FULL opacity + slight brightness lift, so the paused
                    // icon stays clearly visible on a dark taskbar (vs the colour "on" icon).
                    var cm = new ColorMatrix(new float[][] {
                        new float[] {0.30f, 0.30f, 0.30f, 0, 0},
                        new float[] {0.59f, 0.59f, 0.59f, 0, 0},
                        new float[] {0.11f, 0.11f, 0.11f, 0, 0},
                        new float[] {0,     0,     0,     1, 0},
                        new float[] {0.10f, 0.10f, 0.10f, 0, 1},
                    });
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetColorMatrix(cm);
                        g.DrawImage(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height),
                                    0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);
                    }
                }
                return Icon.FromHandle(outBmp.GetHicon());
            }
        }

        void OnClipboardUpdate()
        {
            if (!_watching) return;
            try
            {
                if (!Clipboard.ContainsImage()) return;
                string cur = "";
                try { if (Clipboard.ContainsText()) cur = Clipboard.GetText(); } catch { }
                if (cur != null && cur.StartsWith(Encoder.SENT)) return; // our own update

                string payload = Encoder.EncodeFromClipboard();
                if (payload != null)
                {
                    int kb = Math.Max(1, payload.Length / 1024);
                    _icon.ShowBalloonTip(1000, "ccimg", "Image encoded (" + kb + " KB). Paste into Claude Code.", ToolTipIcon.Info);
                }
            }
            catch { }
        }

        void ToggleWatch()
        {
            _watching = !_watching;
            _miWatch.Checked = _watching;
            _icon.Icon = _watching ? _iconOn : _iconOff;     // colour = on, grey = paused
            _icon.Text = _watching ? "ccimg — watching" : "ccimg — paused";
            _icon.ShowBalloonTip(800, "ccimg", _watching ? "Watching clipboard." : "Paused.", ToolTipIcon.None);
        }

        void EncodeNow()
        {
            string payload = Encoder.EncodeFromClipboard();
            if (payload == null)
                _icon.ShowBalloonTip(1200, "ccimg", "No image on the clipboard.", ToolTipIcon.Warning);
            else
                _icon.ShowBalloonTip(1000, "ccimg", "Image encoded. Paste into Claude Code.", ToolTipIcon.Info);
        }

        static bool IsStartupEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RUN_KEY, false))
                    return k != null && k.GetValue(RUN_NAME) != null;
            }
            catch { return false; }
        }

        void ToggleStartup()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RUN_KEY, true)
                               ?? Registry.CurrentUser.CreateSubKey(RUN_KEY))
                {
                    if (IsStartupEnabled())
                    {
                        k.DeleteValue(RUN_NAME, false);
                        _miStartup.Checked = false;
                    }
                    else
                    {
                        k.SetValue(RUN_NAME, "\"" + Application.ExecutablePath + "\"");
                        _miStartup.Checked = true;
                    }
                }
            }
            catch (Exception ex)
            {
                _icon.ShowBalloonTip(1500, "ccimg", "Could not change startup: " + ex.Message, ToolTipIcon.Error);
            }
        }

        void ExitApp()
        {
            if (_clickTimer != null) _clickTimer.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
            _listener.Dispose();
            ExitThread();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool once = Array.IndexOf(args, "--once") >= 0 || Array.IndexOf(args, "-1") >= 0;
            if (once)
            {
                Encoder.EncodeFromClipboard();
                return;
            }

            bool created;
            using (var mtx = new Mutex(true, "ccimg-watch-singleton", out created))
            {
                if (!created) return; // already running
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
                GC.KeepAlive(mtx);
            }
        }
    }
}
