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
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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

        // Read-only PNG of the current clipboard image (STA thread only). Unlike
        // EncodeFromClipboard this does NOT re-publish/modify the clipboard, so it is safe
        // to call for every served HTTP request without re-triggering the watcher.
        public static byte[] TryGetClipboardPng()
        {
            try
            {
                if (!Clipboard.ContainsImage()) return null;
                using (Image img = Clipboard.GetImage())
                {
                    if (img == null) return null;
                    using (var ms = new MemoryStream()) { img.Save(ms, ImageFormat.Png); return ms.ToArray(); }
                }
            }
            catch { return null; }
        }
    }

    // Minimal loopback-only HTTP server that hands the current clipboard image to an SSH
    // reverse tunnel (ssh -R PORT:127.0.0.1:PORT). It binds 127.0.0.1 AND ::1 so an
    // "-R PORT:localhost:PORT" that resolves to either family still reaches us. GET /clip
    // returns the live clipboard PNG (200), 204 when the clipboard holds no image, and
    // 401 when the X-CC-Token header doesn't match. Cross-site browser requests are
    // rejected (Origin/Referer/Sec-Fetch-Site). No data is ever written to disk.
    sealed class ClipServer : IDisposable
    {
        readonly int _port;
        readonly string _token;
        readonly Func<byte[]> _getPng;
        readonly Action<bool> _onServe;
        readonly List<TcpListener> _listeners = new List<TcpListener>();
        volatile bool _running;
        const int MaxPng = 32 * 1024 * 1024;

        public ClipServer(int port, string token, Func<byte[]> getPng, Action<bool> onServe)
        { _port = port; _token = token; _getPng = getPng; _onServe = onServe; }

        public void Start()
        {
            _running = true;
            StartOne(IPAddress.Loopback);                       // 127.0.0.1
            try { StartOne(IPAddress.IPv6Loopback); } catch { } // ::1 (may be unavailable)
            if (_listeners.Count == 0) throw new SocketException(10048); // WSAEADDRINUSE
        }

        void StartOne(IPAddress addr)
        {
            var l = new TcpListener(addr, _port);
            l.Start(16);
            _listeners.Add(l);
            var t = new Thread(() => AcceptLoop(l)) { IsBackground = true, Name = "ccimg-http" };
            t.Start();
        }

        void AcceptLoop(TcpListener l)
        {
            while (_running)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch { break; }
                ThreadPool.QueueUserWorkItem(_ => Handle(c));
            }
        }

        void Handle(TcpClient client)
        {
            using (client)
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                var ns = client.GetStream();

                string reqLine = ReadLine(ns, 8192);
                if (reqLine.Length == 0) return;

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string line; int n = 0;
                while ((line = ReadLine(ns, 8192)).Length != 0 && ++n < 100)
                {
                    int ci = line.IndexOf(':');
                    if (ci > 0) headers[line.Substring(0, ci).Trim()] = line.Substring(ci + 1).Trim();
                }

                var p = reqLine.Split(' ');
                string method = p.Length > 0 ? p[0] : "";
                string target = p.Length > 1 ? p[1] : "";
                int q = target.IndexOf('?');
                string path = q < 0 ? target : target.Substring(0, q);

                if (method != "GET" && method != "HEAD") { Write(ns, 405, "Method Not Allowed", null, null); return; }
                if (path != "/clip") { Write(ns, 404, "Not Found", null, null); return; }

                string host; headers.TryGetValue("Host", out host);
                if (!HostAllowed(host ?? "")) { Write(ns, 403, "Forbidden", null, null); return; }

                // Reject anything that smells like a cross-site browser request.
                if (headers.ContainsKey("Origin") || headers.ContainsKey("Referer")
                    || headers.ContainsKey("Sec-Fetch-Site"))
                { Write(ns, 403, "Forbidden", null, null); return; }

                string tok; headers.TryGetValue("X-CC-Token", out tok);
                if (!string.IsNullOrEmpty(_token) && !FixedEquals(tok ?? "", _token))
                { Write(ns, 401, "Unauthorized", null, null); return; }

                byte[] png; try { png = _getPng(); } catch { png = null; }

                if (png == null || png.Length == 0) { Write(ns, 204, "No Content", null, null); }
                else if (png.Length > MaxPng) { Write(ns, 413, "Payload Too Large", null, null); }
                else { Write(ns, 200, "OK", "image/png", method == "HEAD" ? null : png); Notify(); }
            }
            catch { }
        }

        bool HostAllowed(string host)
        {
            if (host.Length == 0) return true;                  // HTTP/1.0 client without Host
            return host == "127.0.0.1" || host == "localhost"
                || host == "127.0.0.1:" + _port || host == "localhost:" + _port
                || host == "[::1]" || host == "[::1]:" + _port;
        }

        void Notify() { try { if (_onServe != null) _onServe(true); } catch { } }

        static string ReadLine(Stream s, int cap)
        {
            var sb = new StringBuilder();
            int b;
            while ((b = s.ReadByte()) != -1)
            {
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > cap) break;
            }
            return sb.ToString();
        }

        // Length-independent compare so a token check can't be timed.
        static bool FixedEquals(string a, string b)
        {
            if (a == null || b == null) return false;
            int d = a.Length ^ b.Length;
            int m = Math.Min(a.Length, b.Length);
            for (int i = 0; i < m; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        static void Write(Stream s, int code, string reason, string ctype, byte[] body)
        {
            var h = new StringBuilder();
            h.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n");
            if (ctype != null) h.Append("Content-Type: ").Append(ctype).Append("\r\n");
            h.Append("Content-Length: ").Append(body == null ? 0 : body.Length).Append("\r\n");
            h.Append("Cache-Control: no-store\r\nConnection: close\r\n\r\n");
            byte[] hb = Encoding.ASCII.GetBytes(h.ToString());
            s.Write(hb, 0, hb.Length);
            if (body != null && body.Length > 0) s.Write(body, 0, body.Length);
            s.Flush();
        }

        public void Dispose()
        {
            _running = false;
            foreach (var l in _listeners) { try { l.Stop(); } catch { } }
            _listeners.Clear();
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
        const string APP_KEY = @"Software\ccimg";

        readonly NotifyIcon _icon;
        readonly ClipboardListener _listener;
        readonly ToolStripMenuItem _miWatch;
        readonly ToolStripMenuItem _miStartup;
        readonly Icon _iconOn;
        readonly Icon _iconOff;
        readonly System.Windows.Forms.Timer _clickTimer;
        bool _watching = true;

        // Clipboard-over-SSH server state.
        readonly Control _marshal;          // marshals clipboard reads onto this STA thread
        ToolStripMenuItem _miServe;
        ClipServer _server;
        int _port;
        string _token;
        int _lastServeTick;

        public TrayApp()
        {
            _listener = new ClipboardListener(OnClipboardUpdate);

            // Hidden control used to marshal clipboard reads onto this STA UI thread
            // (Clipboard.GetImage requires STA; HTTP requests arrive on pool threads).
            _marshal = new Control();
            { var _ = _marshal.Handle; }   // force handle creation now, on the STA thread

            _port = ReadRegInt("Port", 8765);
            _token = ReadRegString("Token");
            if (string.IsNullOrEmpty(_token)) _token = PersistNewToken();

            _miWatch = new ToolStripMenuItem("Watching clipboard", null, (s, e) => ToggleWatch());
            _miWatch.Checked = true;
            var miOnce = new ToolStripMenuItem("Encode clipboard now", null, (s, e) => EncodeNow());

            _miServe = new ToolStripMenuItem("Serve clipboard for SSH  (-R " + _port + ")", null, (s, e) => ToggleServe());
            var miCopySetup = new ToolStripMenuItem("Copy remote setup", null, (s, e) => CopyRemoteSetup());
            var miCopyCurl = new ToolStripMenuItem("Copy curl test command", null, (s, e) => CopyCurlTest());
            var miRegen = new ToolStripMenuItem("Regenerate token", null, (s, e) => RegenToken());

            _miStartup = new ToolStripMenuItem("Start at login", null, (s, e) => ToggleStartup());
            _miStartup.Checked = IsStartupEnabled();
            var miExit = new ToolStripMenuItem("Exit", null, (s, e) => ExitApp());

            var menu = new ContextMenuStrip();
            menu.Items.Add(_miWatch);
            menu.Items.Add(miOnce);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miServe);
            menu.Items.Add(miCopySetup);
            menu.Items.Add(miCopyCurl);
            menu.Items.Add(miRegen);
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

            // Start the clipboard HTTP server unless the user turned it off last time.
            if (ReadRegBool("Serve", true)) StartServer(); else _miServe.Checked = false;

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

        // -------------------------------------------------------------- clipboard server

        void StartServer()
        {
            if (_server != null) return;
            try
            {
                // Read the clipboard PNG on the STA UI thread, however the request arrived.
                Func<byte[]> getPng = () => _marshal.InvokeRequired
                    ? (byte[])_marshal.Invoke(new Func<byte[]>(Encoder.TryGetClipboardPng))
                    : Encoder.TryGetClipboardPng();

                var srv = new ClipServer(_port, _token, getPng, OnServed);
                srv.Start();
                _server = srv;
                _miServe.Checked = true;
            }
            catch (Exception ex)
            {
                _server = null;
                _miServe.Checked = false;
                _icon.ShowBalloonTip(2500, "ccimg",
                    "Could not serve on 127.0.0.1:" + _port + " (" + ex.Message + "). The port may be in use.",
                    ToolTipIcon.Error);
            }
        }

        void StopServer()
        {
            if (_server != null) { _server.Dispose(); _server = null; }
            _miServe.Checked = false;
        }

        void ToggleServe()
        {
            if (_server == null)
            {
                StartServer();
                if (_server != null)
                {
                    WriteRegBool("Serve", true);
                    _icon.ShowBalloonTip(2500, "ccimg",
                        "Serving clipboard on 127.0.0.1:" + _port + ".  Add  -R " + _port + ":127.0.0.1:" + _port + "  to your SSH.",
                        ToolTipIcon.Info);
                }
            }
            else
            {
                StopServer();
                WriteRegBool("Serve", false);
                _icon.ShowBalloonTip(1200, "ccimg", "Clipboard serving stopped.", ToolTipIcon.Info);
            }
        }

        // Called from a pool thread when a request is served; marshal the balloon to the UI
        // thread and throttle so a busy session doesn't spam notifications.
        void OnServed(bool served)
        {
            if (!served) return;
            try
            {
                if (_marshal.IsHandleCreated)
                    _marshal.BeginInvoke(new Action(() =>
                    {
                        int now = Environment.TickCount;
                        if (now - _lastServeTick < 3000) return;
                        _lastServeTick = now;
                        _icon.ShowBalloonTip(700, "ccimg", "Clipboard image sent to the remote.", ToolTipIcon.None);
                    }));
            }
            catch { }
        }

        void CopyRemoteSetup()
        {
            string nl = "\r\n";
            string portLine = _port != 8765 ? "export CC_CLIP_PORT=" + _port + nl : "";
            string setup =
                "# cc-paste-image — run this ON the Claude Code (remote) machine" + nl +
                "# 1) ~/.ssh/config: share ONE reverse tunnel across all terminals to the host." + nl +
                "#    Multi-hop (Windows->mac->linux): add  ProxyJump <jump>  to the final Host." + nl +
                "Host <your-host>" + nl +
                "    RemoteForward " + _port + " 127.0.0.1:" + _port + nl +
                "    ControlMaster auto" + nl +
                "    ControlPath ~/.ssh/cm-%r@%h:%p" + nl +
                "    ControlPersist 10m" + nl +
                "    ServerAliveInterval 30" + nl +
                "# 2) export the token (e.g. append to ~/.bashrc on the remote):" + nl +
                "export CC_CLIP_TOKEN=" + _token + nl +
                portLine +
                "# Then: copy a screenshot here, and run  /paste-image  in Claude Code." + nl;
            TrySetClipboardText(setup);
            _icon.ShowBalloonTip(2500, "ccimg",
                "Remote setup copied. Paste it on the Claude Code machine.", ToolTipIcon.Info);
        }

        void CopyCurlTest()
        {
            string cmd = "curl -H \"X-CC-Token: " + _token + "\" http://127.0.0.1:" + _port + "/clip -o cc-test.png";
            TrySetClipboardText(cmd);
            _icon.ShowBalloonTip(2000, "ccimg",
                "curl test copied. Run it on the remote (over the -R tunnel) to fetch the clipboard.",
                ToolTipIcon.Info);
        }

        void RegenToken()
        {
            _token = PersistNewToken();
            if (_server != null) { StopServer(); StartServer(); WriteRegBool("Serve", true); }
            _icon.ShowBalloonTip(2500, "ccimg",
                "Token regenerated. Re-copy the remote setup and update CC_CLIP_TOKEN.", ToolTipIcon.Warning);
        }

        static void TrySetClipboardText(string text)
        {
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetText(text); return; }
                catch { Thread.Sleep(50); }
            }
        }

        static string PersistNewToken()
        {
            var bytes = new byte[16];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(bytes);
            var sb = new StringBuilder(32);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            string tok = sb.ToString();
            WriteRegString("Token", tok);
            return tok;
        }

        // ----------------------------------------------------------- HKCU\Software\ccimg

        static int ReadRegInt(string name, int def)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(APP_KEY))
                {
                    var v = k != null ? k.GetValue(name) : null;
                    if (v != null) return Convert.ToInt32(v);
                }
            }
            catch { }
            return def;
        }

        static string ReadRegString(string name)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(APP_KEY))
                    if (k != null) return k.GetValue(name) as string;
            }
            catch { }
            return null;
        }

        static bool ReadRegBool(string name, bool def)
        {
            string s = ReadRegString(name);
            if (s == null) return def;
            return s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        static void WriteRegString(string name, string val)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(APP_KEY)) if (k != null) k.SetValue(name, val); }
            catch { }
        }

        static void WriteRegBool(string name, bool val) { WriteRegString(name, val ? "1" : "0"); }

        void ExitApp()
        {
            if (_clickTimer != null) _clickTimer.Dispose();
            if (_server != null) { _server.Dispose(); _server = null; }
            _icon.Visible = false;
            _icon.Dispose();
            _listener.Dispose();
            if (_marshal != null) _marshal.Dispose();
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
