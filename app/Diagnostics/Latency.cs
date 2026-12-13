// Замер задержки — только для тестовых сборок (символ TEST_BUILD). В рабочей сборке этого кода нет вовсе.
//
// Как работает: телефон открывает в браузере страницу, которую отдаёт PhoneCast. Страница сверяет часы
// с компьютером и в каждом кадре рисует текущее время компьютера как сетку чёрно-белых клеток в зелёной рамке.
// Экран телефона приходит на компьютер (iPhone — окно UxPlay, Android — окно scrcpy); PhoneCast снимает только
// это окно, читает время из клеток и сравнивает с часами: разница — полная задержка от экрана телефона
// до экрана компьютера.
#if TEST_BUILD
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PhoneCast
{
    /// <summary>Часы, кодирование времени в клетки и чтение его обратно.</summary>
    static class LatencyCode
    {
        public const int Port = 47810;
        public const int Cols = 4, Rows = 6, Bits = 24;
        public const int Mask = 0xFFFFF;          // 20 бит миллисекунд — круг примерно 17,5 минуты
        static readonly Stopwatch clock = Stopwatch.StartNew();

        public static double NowMs { get { return clock.Elapsed.TotalMilliseconds; } }

        public static int Checksum(int v) { return (v ^ (v >> 4) ^ (v >> 8) ^ (v >> 12) ^ (v >> 16)) & 0xF; }

        public static int Pack(int v)
        {
            v &= Mask;
            return v | (Checksum(v) << 20);
        }

        /// <summary>Раскладка кадра — та же, что в странице (Page): рамка 5% и отступ 4% от меньшей стороны.</summary>
        public static void Layout(double w, double h, out double gx, out double gy, out double gw, out double gh)
        {
            double m = Math.Min(w, h), b = 0.05 * m, p = 0.04 * m;
            gx = b + p;
            gy = b + p;
            gw = w - 2 * (b + p);
            gh = h - 2 * (b + p);
        }

        /// <summary>Рисует кадр так же, как страница на телефоне (для проверки).</summary>
        public static Bitmap Render(int value, int w, int h)
        {
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(128, 128, 128));
                double m = Math.Min(w, h), b = 0.05 * m;
                using (SolidBrush green = new SolidBrush(Color.FromArgb(0, 255, 0)))
                {
                    g.FillRectangle(green, 0, 0, w, (float)b);
                    g.FillRectangle(green, 0, (float)(h - b), w, (float)b);
                    g.FillRectangle(green, 0, 0, (float)b, h);
                    g.FillRectangle(green, (float)(w - b), 0, (float)b, h);
                }
                double gx, gy, gw, gh;
                Layout(w, h, out gx, out gy, out gw, out gh);
                int pk = Pack(value);
                double cw = gw / Cols, ch = gh / Rows;
                for (int i = 0; i < Bits; i++)
                {
                    Brush br = ((pk >> i) & 1) != 0 ? Brushes.White : Brushes.Black;
                    g.FillRectangle(br, (float)(gx + (i % Cols) * cw), (float)(gy + (i / Cols) * ch), (float)Math.Ceiling(cw), (float)Math.Ceiling(ch));
                }
            }
            return bmp;
        }

        /// <summary>Находит зелёную рамку и читает время. Возвращает -1, если кадра нет или он нечёткий.</summary>
        /// <param name="buffer">Массив пикселей для повторного использования между кадрами (растёт один раз при смене размера).</param>
        public static int Decode(Bitmap src, ref byte[] buffer)
        {
            int w = src.Width, h = src.Height;
            if (w < 40 || h < 40) return -1;
            Bitmap bmp = src.PixelFormat == PixelFormat.Format32bppArgb ? src : src.Clone(new Rectangle(0, 0, w, h), PixelFormat.Format32bppArgb);
            try
            {
                BitmapData d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                int stride = d.Stride, size = stride * h;
                if (buffer == null || buffer.Length < size) buffer = new byte[size];
                Marshal.Copy(d.Scan0, buffer, 0, size);
                bmp.UnlockBits(d);
                byte[] px = buffer;

                // 1. Рамка: ярко-зелёные точки.
                int minX = w, minY = h, maxX = -1, maxY = -1, count = 0;
                for (int y = 0; y < h; y += 2)
                {
                    int row = y * stride;
                    for (int x = 0; x < w; x += 2)
                    {
                        int o = row + x * 4;
                        int bl = px[o], gr = px[o + 1], rd = px[o + 2];
                        if (gr > 150 && rd < 110 && bl < 110 && gr - Math.Max(rd, bl) > 80)
                        {
                            count++;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
                if (count < 40) return -1;
                double fw = maxX - minX + 2, fh = maxY - minY + 2;
                if (fw < 40 || fh < 40) return -1;

                // 2. Клетки: средняя яркость в центре каждой.
                double gx, gy, gw, gh;
                Layout(fw, fh, out gx, out gy, out gw, out gh);
                double cw = gw / Cols, ch = gh / Rows;
                int half = Math.Max(1, (int)(Math.Min(cw, ch) * 0.18));
                int packed = 0;
                for (int i = 0; i < Bits; i++)
                {
                    int cx = (int)(minX + gx + (i % Cols + 0.5) * cw);
                    int cy = (int)(minY + gy + (i / Cols + 0.5) * ch);
                    long sum = 0;
                    int n = 0;
                    for (int y = cy - half; y <= cy + half; y++)
                    {
                        if (y < 0 || y >= h) continue;
                        for (int x = cx - half; x <= cx + half; x++)
                        {
                            if (x < 0 || x >= w) continue;
                            int o = y * stride + x * 4;
                            sum += (px[o] * 114 + px[o + 1] * 587 + px[o + 2] * 299) / 1000;
                            n++;
                        }
                    }
                    if (n == 0) return -1;
                    double lum = (double)sum / n;
                    if (Math.Abs(lum - 128) < 35) return -1;   // клетка посередине между чёрным и белым — кадр смазан
                    if (lum > 128) packed |= 1 << i;
                }
                int v = packed & Mask;
                return Checksum(v) == (packed >> 20) ? v : -1;
            }
            finally
            {
                if (!ReferenceEquals(bmp, src)) bmp.Dispose();
            }
        }

        /// <summary>Разовый разбор снимка (без повторного использования буфера).</summary>
        public static int Decode(Bitmap src)
        {
            byte[] buffer = null;
            return Decode(src, ref buffer);
        }

        /// <summary>Сколько миллисекунд прошло от времени, записанного в кадре, до момента now (с учётом круга).</summary>
        public static double Age(int value, double now)
        {
            double d = (now % (Mask + 1)) - value;
            if (d < -1000) d += Mask + 1;
            return d;
        }
    }

    /// <summary>Страница для телефона.</summary>
    static class LatencyPage
    {
        public const string Html = @"<!doctype html>
<html lang=ru><head><meta charset=utf-8>
<meta name=viewport content='width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no'>
<title>PhoneCast: замер задержки</title>
<style>html,body{margin:0;height:100%;background:#808080;overflow:hidden}canvas{position:absolute;display:block}</style>
</head><body><canvas id=c></canvas><script>
var c=document.getElementById('c'),g=c.getContext('2d'),off=null,samples=[],selftest=location.search.indexOf('selftest')>=0,lastSnap=0;
var base=location.pathname.replace(/\/$/,'');
var viewport=window.visualViewport;
function size(){
  var d=window.devicePixelRatio||1;
  var w=viewport?viewport.width:innerWidth,h=viewport?viewport.height:innerHeight;
  if(w<=0||h<=0)return;
  // Keep the entire green frame inside the browser's visible area with room around it.
  var margin=Math.min(24,Math.min(w,h)*.08);
  var width=Math.min(w-2*margin,(h-2*margin)*1.5);
  var height=Math.min(h-2*margin,width*1.35);
  c.style.left=((viewport?viewport.pageLeft:0)+(w-width)/2)+'px';
  c.style.top=((viewport?viewport.pageTop:0)+(h-height)/2)+'px';
  c.style.width=width+'px';c.style.height=height+'px';
  var pixelsWide=Math.max(1,Math.round(width*d)),pixelsHigh=Math.max(1,Math.round(height*d));
  if(c.width!==pixelsWide)c.width=pixelsWide;
  if(c.height!==pixelsHigh)c.height=pixelsHigh;
}
addEventListener('resize',size);
if(viewport){viewport.addEventListener('resize',size);viewport.addEventListener('scroll',size);}
size();
function sync(){var t0=performance.now(),x=new XMLHttpRequest();x.open('GET',base+'/t?'+Math.random(),true);
x.onload=function(){var t1=performance.now(),rtt=t1-t0,s=parseFloat(x.responseText);if(isNaN(s))return;
samples.push({rtt:rtt,off:s+rtt/2-t1});if(samples.length>20)samples.shift();
var b=samples[0];for(var i=1;i<samples.length;i++)if(samples[i].rtt<b.rtt)b=samples[i];off=b.off;};
x.send();}
sync();setInterval(sync,500);
function cs(v){return (v^(v>>4)^(v>>8)^(v>>12)^(v>>16))&15;}
function draw(){requestAnimationFrame(draw);
var W=c.width,H=c.height,m=Math.min(W,H),b=.05*m,p=.04*m;
g.fillStyle='#808080';g.fillRect(0,0,W,H);
g.fillStyle='#00ff00';g.fillRect(0,0,W,b);g.fillRect(0,H-b,W,b);g.fillRect(0,0,b,H);g.fillRect(W-b,0,b,H);
if(off===null){g.fillStyle='#000';g.font=Math.round(m/14)+'px sans-serif';g.textAlign='center';g.fillText('Связь с компьютером…',W/2,H/2);return;}
var v=Math.floor(performance.now()+off)&0xFFFFF,pk=v|(cs(v)<<20),gx=b+p,gy=b+p,gw=W-2*(b+p),gh=H-2*(b+p),cw=gw/4,ch=gh/6;
for(var i=0;i<24;i++){g.fillStyle=((pk>>i)&1)?'#ffffff':'#000000';g.fillRect(gx+(i%4)*cw,gy+Math.floor(i/4)*ch,Math.ceil(cw),Math.ceil(ch));}
if(selftest&&performance.now()-lastSnap>700){lastSnap=performance.now();var y=new XMLHttpRequest();y.open('POST',base+'/snap',true);y.setRequestHeader('X-Value',String(v));y.send(c.toDataURL('image/png'));}}
requestAnimationFrame(draw);
</script></body></html>";
    }

    /// <summary>Крошечный HTTP-сервер: страница, время компьютера и (для самопроверки) приём снимков страницы.</summary>
    class LatencyServer
    {
        TcpListener listener;
        Thread thread;
        volatile bool running;

        // Одноразовый код на один замер: страница открывается только по адресу с ним, поэтому
        // посторонний в домашней сети не найдёт сервер и не пришлёт свой «снимок».
        readonly string token = NewToken();

        public Action<string, int> OnSnapshot;   // dataURL снимка и значение, которое страница нарисовала

        /// <summary>Адрес страницы для телефона.</summary>
        public string Url(string host) { return "http://" + host + ":" + LatencyCode.Port + "/" + token + "/"; }

        /// <summary>Короткий случайный код из букв и цифр без похожих друг на друга символов.</summary>
        static string NewToken()
        {
            const string alphabet = "abcdefghijkmnpqrstuvwxyz23456789";
            byte[] bytes = new byte[8];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            char[] chars = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++) chars[i] = alphabet[bytes[i] % alphabet.Length];
            return new string(chars);
        }

        /// <summary>Слушаем только адрес компьютера в домашней сети (или 127.0.0.1 для самопроверки).</summary>
        public void Start(IPAddress address)
        {
            listener = new TcpListener(address, LatencyCode.Port);
            listener.Start();
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
        }

        /// <summary>Убирает правило брандмауэра, созданное для замера: постоянное разрешение больше не нужно.</summary>
        public static void RemoveFirewallRule()
        {
            try
            {
                bool ok = Proc.RunElevated("netsh advfirewall firewall delete rule name=\"PhoneCast (замер задержки)\"");
                AppLog.Write("брандмауэр (замер задержки): правило " + (ok ? "удалено" : "не удалено"));
            }
            catch (Exception ex)
            {
                AppLog.Write("брандмауэр (замер задержки): правило не удалено: " + AppLog.ErrorCode(ex));
            }
        }

        void Loop()
        {
            while (running)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch { return; }
                ThreadPool.QueueUserWorkItem(delegate { Handle(client); });
            }
        }

        void Handle(TcpClient client)
        {
            try
            {
                using (client)
                using (NetworkStream s = client.GetStream())
                {
                    client.ReceiveTimeout = 5000;
                    // заголовки
                    MemoryStream head = new MemoryStream();
                    int b, state = 0;
                    while (state < 4 && (b = s.ReadByte()) >= 0)
                    {
                        head.WriteByte((byte)b);
                        state = (b == '\r' && (state == 0 || state == 2)) || (b == '\n' && (state == 1 || state == 3)) ? state + 1 : (b == '\r' ? 1 : 0);
                        if (head.Length > 16384) return;
                    }
                    string[] lines = Encoding.ASCII.GetString(head.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);
                    string[] first = lines[0].Split(' ');
                    if (first.Length < 2) return;
                    string method = first[0], path = first[1];
                    int query = path.IndexOf('?');
                    string route = query >= 0 ? path.Substring(0, query) : path;
                    int length = 0, value = -1;
                    foreach (string l in lines)
                    {
                        int c = l.IndexOf(':');
                        if (c <= 0) continue;
                        string k = l.Substring(0, c).Trim().ToLowerInvariant(), v = l.Substring(c + 1).Trim();
                        if (k == "content-length") int.TryParse(v, out length);
                        if (k == "x-value") int.TryParse(v, out value);
                    }

                    // Все адреса начинаются с одноразового кода: /код/, /код/t, /код/snap.
                    string prefix = "/" + token;
                    if (method == "GET" && route == prefix + "/t")
                    {
                        Reply(s, "200 OK", "text/plain", LatencyCode.NowMs.ToString("F3", CultureInfo.InvariantCulture));
                    }
                    else if (method == "GET" && (route == prefix || route == prefix + "/"))
                    {
                        Reply(s, "200 OK", "text/html; charset=utf-8", LatencyPage.Html);
                    }
                    else if (method == "POST" && route == prefix + "/snap" && OnSnapshot != null && length > 0 && length < 20000000)
                    {
                        byte[] body = new byte[length];
                        int read = 0;
                        while (read < length)
                        {
                            int n = s.Read(body, read, length - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        OnSnapshot(Encoding.ASCII.GetString(body, 0, read), value);
                        Reply(s, "200 OK", "text/plain", "ok");
                    }
                    else Reply(s, "404 Not Found", "text/plain", "not found");
                }
            }
            catch { }
        }

        static void Reply(NetworkStream s, string status, string type, string text)
        {
            byte[] body = Encoding.UTF8.GetBytes(text);
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type
                + "\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n");
            s.Write(head, 0, head.Length);
            s.Write(body, 0, body.Length);
        }

        /// <summary>Адрес компьютера в домашней сети, доступный телефону (см. Net.HomeAddress).</summary>
        public static string LocalAddress(string phoneAddress) { return Net.HomeAddress(phoneAddress); }
    }

    /// <summary>Снимок одного окна (окна с экраном телефона), без захвата остального экрана.</summary>
    static class WindowShot
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        delegate bool EnumProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);

        /// <summary>Окно ещё существует (не закрылось между кадрами замера).</summary>
        public static bool Alive(IntPtr h) { return h != IntPtr.Zero && IsWindow(h); }

        /// <summary>Видимое окно заданного класса у процесса pid (pid = 0 — у любого процесса).</summary>
        public static IntPtr Find(int pid, string className)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (pid != 0 && p != (uint)pid) return true;
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                StringBuilder c = new StringBuilder(64);
                GetClassName(h, c, 64);
                if (c.ToString() != className) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Содержимое клиентской области окна; работает и для окон Direct3D, и когда окно перекрыто.</summary>
        public static Bitmap Capture(IntPtr h)
        {
            RECT r;
            if (!GetClientRect(h, out r)) return null;
            int w = r.Right - r.Left, hh = r.Bottom - r.Top;
            if (w <= 0 || hh <= 0) return null;
            Bitmap bmp = new Bitmap(w, hh, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr dc = g.GetHdc();
                bool ok = PrintWindow(h, dc, 3);   // PW_CLIENTONLY | PW_RENDERFULLCONTENT
                g.ReleaseHdc(dc);
                if (!ok) { bmp.Dispose(); return null; }
            }
            return bmp;
        }

        /// <summary>
        /// Многоразовый снимок одного окна: Bitmap создаётся заново только при смене размера окна,
        /// поэтому в замере (10 кадров в секунду) не копится мусор от сотен выделенных битмапов.
        /// </summary>
        public class Grabber
        {
            Bitmap bmp;

            public Bitmap Capture(IntPtr h)
            {
                RECT r;
                if (!GetClientRect(h, out r)) return null;
                int w = r.Right - r.Left, hh = r.Bottom - r.Top;
                if (w <= 0 || hh <= 0) return null;
                if (bmp == null || bmp.Width != w || bmp.Height != hh)
                {
                    if (bmp != null) bmp.Dispose();
                    bmp = new Bitmap(w, hh, PixelFormat.Format32bppArgb);
                }
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr dc = g.GetHdc();
                    bool ok = PrintWindow(h, dc, 3);
                    g.ReleaseHdc(dc);
                    if (!ok) return null;
                }
                return bmp;
            }
        }
    }

    class MirrorWindow
    {
        public IntPtr Handle;
        public string Source;
    }

    /// <summary>Снимает окно с экраном телефона, читает время и копит статистику.</summary>
    class LatencyMeter
    {
        readonly Func<MirrorWindow> find;
        readonly object gate = new object();
        Thread thread;
        volatile bool running;

        // статистика (под gate)
        readonly List<double[]> recent = new List<double[]>();   // {время замера, задержка}
        int total, decodeOk, decodeFail, captures, stalls;
        double sum, sumSq, min = double.MaxValue, max, last, lastNewFrameAt;
        int lastValue = -1;
        string source = "", state = "";

        public LatencyMeter(Func<MirrorWindow> find) { this.find = find; }

        public void Start()
        {
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }

        public void Stop() { running = false; }

        public void Reset()
        {
            lock (gate)
            {
                recent.Clear();
                total = decodeOk = decodeFail = captures = stalls = 0;
                sum = sumSq = max = last = 0;
                min = double.MaxValue;
                lastValue = -1;
            }
        }

        void Loop()
        {
            WindowShot.Grabber grabber = new WindowShot.Grabber();
            byte[] pixels = null;
            IntPtr handle = IntPtr.Zero;
            string sourceName = "";
            while (running)
            {
                // Окно ищем только когда прежнее закрылось: перебор всех окон на каждом кадре дорог,
                // а окно вывода живёт весь замер. Геометрию и Bitmap тоже кэширует Grabber.
                if (!WindowShot.Alive(handle))
                {
                    MirrorWindow mw = null;
                    try { mw = find(); } catch { }
                    if (mw == null || mw.Handle == IntPtr.Zero)
                    {
                        lock (gate) { state = "Окно с экраном телефона не найдено — включите вывод экрана."; source = ""; }
                        Thread.Sleep(300);
                        continue;
                    }
                    handle = mw.Handle;
                    sourceName = mw.Source;
                }
                double t0 = LatencyCode.NowMs;
                Bitmap bmp = null;
                try { bmp = grabber.Capture(handle); } catch { }
                double t1 = LatencyCode.NowMs;
                if (bmp == null)
                {
                    // Вывод могли перезапустить: в следующий раз ищем окно заново.
                    handle = IntPtr.Zero;
                    lock (gate) { state = "Не удаётся снять окно с экраном телефона."; source = sourceName; }
                    Thread.Sleep(300);
                    continue;
                }
                int v = LatencyCode.Decode(bmp, ref pixels);
                double now = (t0 + t1) / 2;
                lock (gate)
                {
                    captures++;
                    source = sourceName;
                    if (v < 0)
                    {
                        decodeFail++;
                        state = decodeOk == 0 ? "Жду страницу замера на экране телефона…" : "Идёт замер";
                    }
                    else
                    {
                        decodeOk++;
                        state = "Идёт замер";
                        if (v != lastValue)
                        {
                            // Первый снимок, на котором появилось новое время, — момент показа этого кадра.
                            double age = LatencyCode.Age(v, now);
                            if (lastValue >= 0 && lastNewFrameAt > 0 && now - lastNewFrameAt > 100) stalls++;
                            lastValue = v;
                            lastNewFrameAt = now;
                            if (age >= 0 && age < 5000)
                            {
                                last = age;
                                total++;
                                sum += age;
                                sumSq += age * age;
                                if (age < min) min = age;
                                if (age > max) max = age;
                                recent.Add(new[] { now, age });
                            }
                        }
                    }
                    while (recent.Count > 0 && now - recent[0][0] > 10000) recent.RemoveAt(0);
                }
                // 9 мс: около 100 снимков в секунду — хватает, чтобы ловить даже смену кадров 120 Гц,
                // и процессор не занят бесконечными копиями, как при Sleep(2).
                Thread.Sleep(9);
            }
        }

        /// <summary>Текст для окна: текущая задержка и статистика за 10 секунд и за весь замер.</summary>
        public string[] Report()
        {
            lock (gate)
            {
                if (total == 0) return new[] { "—", state, source.Length > 0 ? "Источник: " + source : "" };
                double ravg = 0, rmin = double.MaxValue, rmax = 0;
                foreach (double[] r in recent) { ravg += r[1]; if (r[1] < rmin) rmin = r[1]; if (r[1] > rmax) rmax = r[1]; }
                int rc = recent.Count;
                if (rc > 0) ravg /= rc; else rmin = 0;
                double avg = sum / total, sd = Math.Sqrt(Math.Max(0, sumSq / total - avg * avg));
                double fps = 0;
                if (rc > 1) fps = (rc - 1) / ((recent[rc - 1][0] - recent[0][0]) / 1000.0);
                CultureInfo ru = CultureInfo.GetCultureInfo("ru-RU");
                return new[] {
                    string.Format(ru, "{0:F0} мс", last),
                    string.Format(ru, "За 10 с: средняя {0:F0} мс, от {1:F0} до {2:F0} мс, новых кадров {3:F0} в секунду", ravg, rmin, rmax, fps),
                    string.Format(ru, "За весь замер: {0} кадров, средняя {1:F0} мс, от {2:F0} до {3:F0}, разброс ±{4:F0} мс, пауз дольше 0,1 с: {5}",
                        total, avg, min, max, sd, stalls),
                    "Источник: " + source + " · " + state
                };
            }
        }

        public string Summary()
        {
            lock (gate)
            {
                if (total == 0) return "замер задержки: данных нет (" + state + ")";
                double avg = sum / total, sd = Math.Sqrt(Math.Max(0, sumSq / total - avg * avg));
                return string.Format(CultureInfo.InvariantCulture,
                    "замер задержки ({0}): {1} кадров, средняя {2:F0} мс, мин {3:F0}, макс {4:F0}, разброс {5:F0} мс, пауз >0.1 с {6}, нечитаемых снимков {7} из {8}",
                    source, total, avg, min, max, sd, stalls, decodeFail, captures);
            }
        }
    }

    /// <summary>Окно «Замер задержки».</summary>
    class LatencyForm : Form
    {
        readonly LatencyServer server = new LatencyServer();
        readonly LatencyMeter meter;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        Label big, line1, line2, line3;

        public LatencyForm(Func<MirrorWindow> find, string phoneAddress, bool createdFirewallRule)
        {
            meter = new LatencyMeter(find);
            Ui.Dialog(this, "Замер задержки");
            WindowChrome.Apply(this);
            MinimizeBox = true;
            DoubleBuffered = true;
            ClientSize = new Size(686, 566);
            string ip = LatencyServer.LocalAddress(phoneAddress);
            string url = ip != null ? server.Url(ip) : null;

            Label Row(Control parent, string text, int x, int y, int w, int h, float size, bool title=false)
            {
                var label = new Label { Text=text, ForeColor=title?Color.White:Color.FromArgb(210,210,210),
                    Font=new Font(title?"Segoe UI Semibold":"Segoe UI",size),UseMnemonic=false,
                    BackColor=Color.Transparent, TextAlign=ContentAlignment.MiddleLeft, AutoEllipsis=true };
                label.SetBounds(x,y,w,h);parent.Controls.Add(label);return label;
            }
            Row(this,"Замер задержки",18,10,408,44,19,true);
            Row(this,"Измеряем время от кадра на телефоне до его появления в окне трансляции.",20,53,648,30,10.5f);
            Row(this,"01     Подключение",20,94,400,29,12,true);
            Row(this,"Оставьте видео открытым. У телефона и ПК должна быть общая локальная сеть, даже при показе по USB.",20,125,395,61,10.5f);
            Row(this,"02     Сканирование",20,197,400,29,12,true);
            Row(this,"Откройте QR-код камерой телефона. Оставьте страницу с зелёной рамкой в браузере. Замер начнётся автоматически.",20,230,396,80,10.5f);
            PictureBox qr = new PictureBox { SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.White };
            qr.SetBounds(439,90,224,224);
            if(url!=null)qr.Image=Qr.Render(url,6);
            else qr.Visible=false;
            Controls.Add(qr);
#if IOS_USB_DEV
            Panel results = new DiagnosticsForm.Card();
#else
            Panel results = new Panel { BackColor=Theme.Surface };
#endif
            results.SetBounds(20,328,646,164); Controls.Add(results);
            big=Row(results,"Ожидание данных",14,3,614,48,21,true);
            line1=Row(results,"",16,54,614,26,10);
            line2=Row(results,"",16,80,614,42,10);
            line3=Row(results,"",16,123,614,34,10);
            Button reset = new ThemedButton { Text="Сбросить" };
            reset.SetBounds(364,506,145,40);
            reset.Click += delegate { meter.Reset(); ShowReport(); AppLog.Write("замер задержки: статистика сброшена"); };
            Button close = new ThemedButton { Text="Закрыть", DialogResult=DialogResult.Cancel };
            close.SetBounds(521,506,145,40);
            Theme.Primary(close);CancelButton=close;
            Controls.AddRange(new Control[]{reset,close});
            timer.Interval=250;
            timer.Tick+=delegate{ShowReport();};
            Shown+=delegate
            {
                if(url==null || !IPAddress.TryParse(ip,out IPAddress bind))
                {
                    big.Text="Нет подключения";
                    line1.Text="Подключите компьютер к локальной сети и откройте замер ещё раз.";
                    reset.Enabled=false;
                    return;
                }
                try { server.Start(bind); }
                catch(Exception ex)
                {
                    big.Text="Страница недоступна";
                    line1.Text="Не удалось запустить локальный сервер. Проверьте подключение к сети.";
                    reset.Enabled=false;
                    AppLog.Write("замер задержки: сервер не запущен: "+AppLog.ErrorCode(ex));
                    return;
                }
                AppLog.Write("замер задержки: начат");
                meter.Start();timer.Start();ShowReport();
            };
            FormClosed+=delegate
            {
                timer.Stop();timer.Dispose();qr.Image?.Dispose();
                meter.Stop();server.Stop();
                AppLog.Write(meter.Summary());
                if(createdFirewallRule)LatencyServer.RemoveFirewallRule();
            };
            AutoScaleDimensions = new SizeF(96F,96F);
        }
        void ShowReport()
        {
            string[] r = meter.Report();
            big.Text = "Задержка: " + r[0];
            line1.Text = r.Length > 1 ? r[1] : "";
            line2.Text = r.Length > 2 ? r[2] : "";
            line3.Text = r.Length > 3 ? r[3] : "";
        }
    }

    partial class MainForm
    {
        /// <summary>Окно с экраном телефона, которое сейчас показывается: iPhone (UxPlay) или Android (scrcpy).</summary>
        MirrorWindow FindMirrorWindow()
        {
            MirrorWindow Match(int pid,string windowClass,string description)
            {
                if(pid==0)return null;
                var handle=WindowShot.Find(pid,windowClass);
                return handle==IntPtr.Zero ? null : new MirrorWindow { Handle=handle,Source=description };
            }
            MirrorWindow AndroidWindow()=>Match(scrcpyProc?.Id??0,"SDL_app","Android");
            MirrorWindow AirWindow()=>Match(proc?.Id??0,"GSTD3D11","iPhone · AirPlay");
#if IOS_USB_DEV
            MirrorWindow CableWindow()=>Match(usbSession?.ReceiverProcessId??0,"PhoneCastIphoneUsbPreview","iPhone · USB");
            if(isAndroid)return AndroidWindow()??CableWindow()??AirWindow();
            if(isUsb)return CableWindow()??AirWindow()??AndroidWindow();
            return AirWindow()??CableWindow()??AndroidWindow();
#else
            return AirWindow()??AndroidWindow();
#endif
        }
        void OpenLatencyMeter()
        {
            AppLog.Write("кнопка: Замер задержки");
            if(FindMirrorWindow()==null){
                NoticeDialog.Show(this,"Сначала запустите трансляцию и разверните окно видео.","Замер задержки");
                return;
            }
            if(LatencyServer.LocalAddress(PhoneHost())==null){
                NoticeDialog.Show(this,"Для замера подключите телефон и компьютер к одной локальной сети.","Замер задержки");
                return;
            }
            string exe = Application.ExecutablePath;
            // Правило брандмауэра нужно только на время замера: запоминаем, создали ли его сейчас,
            // чтобы убрать за собой при закрытии окна.
            bool createdRule = false;
            if (!Firewall.IsAllowed(exe))
            {
                DialogResult answer = NoticeDialog.Show(this,
                    "Для замера телефон открывает страницу с этого компьютера. Разрешить это в брандмауэре Windows?\n\n"
                    + "Нажмите «Да», затем «Да» в окне Windows.",
                    "Замер задержки", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer == DialogResult.Yes)
                {
                    bool ok = Firewall.AllowServer(exe, LatencyCode.Port);
                    createdRule = ok && Firewall.IsAllowed(exe);
                    AppLog.Write("брандмауэр (замер задержки): " + (createdRule ? "правило создано" : "правило не создано"));
                }
            }
            using (LatencyForm f = new LatencyForm(FindMirrorWindow, PhoneHost(), createdRule)) f.ShowDialog(this);
        }

        /// <summary>
        /// Адрес активного телефона для выбора сетевого интерфейса. Хранится только в памяти.
        /// </summary>
        string PhoneHost()
        {
            if (proc != null && iphoneStreamStart != DateTime.MinValue) return iphoneRemoteAddress;
            string serial = scrcpyProc != null ? preferredSerial : null;
            if (!string.IsNullOrEmpty(serial))
            {
                int colon = serial.LastIndexOf(':');
                if (colon > 0 && IPAddress.TryParse(serial.Substring(0, colon), out IPAddress address))
                    return address.ToString();
            }
            return null;
        }
    }

    /// <summary>Служебные режимы для проверки замера без телефона.</summary>
    static class LatencyTests
    {
        public static bool Run(string[] args)
        {
            if (args.Length == 0) return false;
            CultureInfo inv = CultureInfo.InvariantCulture;
            switch (args[0])
            {
                case "--latency-render":   // значение файл.png ширина высота
                    using (Bitmap b = LatencyCode.Render(int.Parse(args[1]), int.Parse(args[3]), int.Parse(args[4]))) b.Save(args[2], ImageFormat.Png);
                    return true;
                case "--latency-decode":   // файл.png отчёт.txt
                    using (Bitmap b = new Bitmap(args[1])) File.WriteAllText(args[2], "decoded=" + LatencyCode.Decode(b));
                    return true;
                case "--latency-capture":  // классОкна отчёт.txt [снимок.png]
                {
                    IntPtr h = WindowShot.Find(0, args[1]);
                    string text = "window=" + h;
                    if (h != IntPtr.Zero)
                    {
                        Bitmap b = WindowShot.Capture(h);
                        if (b == null) text += " capture=null";
                        else using (b)
                        {
                            text += " size=" + b.Width + "x" + b.Height + " decoded=" + LatencyCode.Decode(b);
                            if (args.Length > 3) b.Save(args[3], ImageFormat.Png);
                        }
                    }
                    File.WriteAllText(args[2], text);
                    return true;
                }
                case "--latency-synth":    // отчёт.txt — устойчивость к сжатию и уменьшению
                {
                    StringBuilder sb = new StringBuilder();
                    Random rnd = new Random(7);
                    int[][] sizes = { new[] { 1170, 2532 }, new[] { 2400, 1080 }, new[] { 400, 860 }, new[] { 300, 640 } };
                    foreach (int[] sz in sizes)
                    {
                        foreach (long q in new long[] { 90, 40, 15 })
                        {
                            int ok = 0, wrong = 0, fail = 0;
                            for (int t = 0; t < 30; t++)
                            {
                                int v = rnd.Next(LatencyCode.Mask + 1);
                                using (Bitmap full = LatencyCode.Render(v, 1170, 2532))
                                using (Bitmap scaled = new Bitmap(full, sz[0], sz[1]))
                                using (Bitmap jpg = Jpeg(scaled, q))
                                {
                                    int d = LatencyCode.Decode(jpg);
                                    if (d == v) ok++; else if (d < 0) fail++; else wrong++;
                                }
                            }
                            sb.AppendLine(string.Format(inv, "{0}x{1} jpeg{2}: ok {3}, unreadable {4}, WRONG {5}", sz[0], sz[1], q, ok, fail, wrong));
                        }
                    }
                    File.WriteAllText(args[1], sb.ToString());
                    return true;
                }
                case "--latency-selftest": // секунды отчёт.txt — сервер на 127.0.0.1, страница открывается в браузере с ?selftest
                {
                    StringBuilder sb = new StringBuilder();
                    object g = new object();
                    LatencyServer s = new LatencyServer();
                    s.OnSnapshot = delegate(string dataUrl, int value)
                    {
                        string line;
                        try
                        {
                            int comma = dataUrl.IndexOf(',');
                            byte[] png = Convert.FromBase64String(dataUrl.Substring(comma + 1));
                            using (MemoryStream ms = new MemoryStream(png))
                            using (Bitmap b = new Bitmap(ms))
                            using (Bitmap jpg = Jpeg(b, 30))
                            {
                                int d1 = LatencyCode.Decode(b), d2 = LatencyCode.Decode(jpg);
                                line = string.Format(inv, "size={0}x{1} drawn={2} png={3} jpeg30={4}", b.Width, b.Height, value, d1, d2);
                            }
                        }
                        catch (Exception ex) { line = "error " + ex.Message; }
                        lock (g) sb.AppendLine(line);
                    };
                    s.Start(IPAddress.Loopback);
                    // Страница отдаётся только по адресу с одноразовым кодом: пишем его в отчёт,
                    // чтобы страницу можно было открыть в браузере.
                    lock (g) sb.AppendLine("page=" + s.Url("127.0.0.1") + "?selftest");
                    Thread.Sleep(int.Parse(args[1]) * 1000);
                    s.Stop();
                    lock (g) File.WriteAllText(args[2], sb.ToString());
                    return true;
                }
            }
            return false;
        }

        /// <summary>Пересохраняет снимок в JPEG заданного качества (как кадр, сжатый телефоном при передаче).</summary>
        static Bitmap Jpeg(Bitmap src, long quality)
        {
            ImageCodecInfo codec = null;
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") codec = c;
            using (EncoderParameters p = new EncoderParameters(1))
            using (MemoryStream ms = new MemoryStream())
            {
                p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                src.Save(ms, codec, p);
                ms.Position = 0;
                // Bitmap поверх потока живёт, пока жив поток: возвращаем независимую копию.
                using (Bitmap decoded = new Bitmap(ms)) return new Bitmap(decoded);
            }
        }
    }
}
#endif
