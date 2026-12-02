using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PhoneCast
{
    class ObsUnavailableException : Exception { }

    /// <summary>Минимальный клиент obs-websocket 5.x: вход и несколько запросов.</summary>
    static class ObsClient
    {
        /// <summary>Ищет настройки WebSocket сначала у переносимого OBS, затем в профиле пользователя.</summary>
        static string FindObsConfig()
        {
            foreach (string processName in new[] { "obs64", "obs" })
            {
                Process[] processes;
                try { processes = Process.GetProcessesByName(processName); }
                catch { continue; }
                string found = null;
                try
                {
                    foreach (Process process in processes)
                    {
                        try
                        {
                            string exe = process.MainModule.FileName;
                            string cfg = Path.Combine(Path.GetDirectoryName(exe),
                                @"config\obs-studio\plugin_config\obs-websocket\config.json");
                            if (File.Exists(cfg)) { found = cfg; break; }
                        }
                        catch { /* Доступ к чужому процессу может быть запрещён. */ }
                    }
                }
                finally
                {
                    foreach (Process process in processes) process.Dispose();
                }
                if (found != null) return found;
            }
            string appDataCfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"obs-studio\plugin_config\obs-websocket\config.json");
            return File.Exists(appDataCfg) ? appDataCfg : null;
        }

        /// <summary>Подключается к OBS на этом компьютере и проходит вход. Бросает ObsUnavailableException, если OBS не отвечает.</summary>
        static ClientWebSocket Open()
        {
            int port = 4455;
            string password = "";
            // Порт и пароль берём из настроек самого OBS на этом компьютере.
            try
            {
                string cfg = FindObsConfig();
                if (cfg != null)
                {
                    Dictionary<string, object> c = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfg));
                    if (c.ContainsKey("server_port")) port = Convert.ToInt32(c["server_port"]);
                    if (c.ContainsKey("server_password")) password = Convert.ToString(c["server_password"]);
                }
            }
            catch { }

            ClientWebSocket ws = new ClientWebSocket();
            try
            {
                try
                {
                    using (CancellationTokenSource cts = new CancellationTokenSource(3000))
                    {
                        ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port), cts.Token).GetAwaiter().GetResult();
                    }
                }
                catch
                {
                    throw new ObsUnavailableException();
                }

                Dictionary<string, object> hello = Receive(ws);
                Dictionary<string, object> identify = new Dictionary<string, object>();
                identify["rpcVersion"] = 1;
                identify["eventSubscriptions"] = 0;
                Dictionary<string, object> helloData = (Dictionary<string, object>)hello["d"];
                if (helloData.ContainsKey("authentication"))
                {
                    Dictionary<string, object> auth = (Dictionary<string, object>)helloData["authentication"];
                    string secret = Sha256Base64(password + Convert.ToString(auth["salt"]));
                    identify["authentication"] = Sha256Base64(secret + Convert.ToString(auth["challenge"]));
                }
                Send(ws, 1, identify);
                Dictionary<string, object> identified;
                try
                {
                    identified = Receive(ws);
                }
                catch
                {
                    throw new Exception("OBS не принял пароль WebSocket.");
                }
                if (Convert.ToInt32(identified["op"]) != 2) throw new Exception("OBS не принял подключение.");
                return ws;
            }
            catch
            {
                ws.Dispose();
                throw;
            }
        }

        static bool? captureAudioAvailable;

        /// <summary>Проверяет поддержку звука в захвате окна один раз за время работы программы.</summary>
        static bool SupportsWindowCaptureAudio(ClientWebSocket ws)
        {
            if (captureAudioAvailable.HasValue) return captureAudioAvailable.Value;
            bool available = false;
            try
            {
                Dictionary<string, object> q = new Dictionary<string, object>();
                q["inputKind"] = "window_capture";
                Dictionary<string, object> defaults = (Dictionary<string, object>)Request(ws, "GetInputDefaultSettings", q)["defaultInputSettings"];
                available = defaults.ContainsKey("capture_audio");
            }
            catch (Exception ex) { AppLog.Write("OBS: поддержку захвата звука определить не удалось: " + AppLog.ErrorCode(ex)); }
            captureAudioAvailable = available;
            return available;
        }

        public static string AddSource(string name, string window, bool android)
        {
            using (ClientWebSocket ws = Open())
            {
                bool captureAudio = SupportsWindowCaptureAudio(ws);
                Dictionary<string, object> settings = new Dictionary<string, object>();
                settings["window"] = window;
                settings["priority"] = 2;        // искать окно по имени процесса
                settings["method"] = 2;          // Windows Graphics Capture: видит окно, даже если оно перекрыто
                settings["cursor"] = false;
                settings["client_area"] = true;  // без рамки и заголовка
                if (captureAudio) settings["capture_audio"] = true; // звук телефона тем же источником
                string audioNote = captureAudio
                    ? " Звук телефона идёт этим же источником."
                    : "\n\nДля звука добавьте отдельный источник «Захват звука приложения» (OBS 30+, Windows 10 2004+).";

                Dictionary<string, object> list = Request(ws, "GetInputList", null);
                bool exists = false;
                foreach (object o in (IEnumerable)list["inputs"])
                {
                    Dictionary<string, object> input = (Dictionary<string, object>)o;
                    if (Convert.ToString(input["inputName"]) == name) exists = true;
                }

                Dictionary<string, object> data = new Dictionary<string, object>();
                if (exists)
                {
                    data["inputName"] = name;
                    data["inputSettings"] = settings;
                    Request(ws, "SetInputSettings", data);
                    bool picked = PickWindow(ws, name, android ? ":scrcpy.exe" : ":GSTD3D11:uxplay.exe");
                    bool framed = FrameExisting(ws, name);
                    string message = "Источник «" + name + "» уже есть в OBS — его настройки обновлены."
                        + (framed ? "\n\nИсточнику задана постоянная рамка на его нынешнем месте: при повороте телефона картинка вписывается в неё и больше не «прыгает»." : "")
                        + audioNote;
                    // Если окна ещё нет, в настройках остаётся переданное имя окна как запасной вариант.
                    if (!android && !picked) message += "\n\nОкно с картинкой ещё не появилось — нажмите кнопку ещё раз после начала трансляции.";
                    return message;
                }
                bool preview;
                string scene = CurrentScene(ws, out preview);
                data["sceneName"] = scene;
                data["inputName"] = name;
                data["inputKind"] = "window_capture";
                data["inputSettings"] = settings;
                Dictionary<string, object> created = Request(ws, "CreateInput", data);
                const string frameNote = "\n\nИсточник вписан в рамку во весь кадр: при повороте телефона картинка остаётся по центру и не «прыгает». Рамку можно двигать и растягивать в OBS как обычно.";
                bool fitted = false;
                try
                {
                    if (created.ContainsKey("sceneItemId")) { FitToCanvas(ws, scene, Convert.ToInt32(created["sceneItemId"])); fitted = true; }
                }
                catch (Exception ex) { AppLog.Write("OBS: рамку задать не удалось: " + AppLog.ErrorCode(ex)); }
                bool windowPicked = PickWindow(ws, name, android ? ":scrcpy.exe" : ":GSTD3D11:uxplay.exe");
                string result = "Источник «" + name + "» добавлен в сцену «" + scene + "»."
                    + (preview ? "\n\nДобавлено в сцену предпросмотра — выведите её в эфир." : "") + "\n\n"
                    + (android ? "Картинка появится, когда идёт трансляция с Android." : "Картинка появится, когда iPhone подключён.")
                    + audioNote + (fitted ? frameNote : "");
                if (!android && !windowPicked) result += "\n\nОкно с картинкой ещё не появилось — нажмите кнопку ещё раз после начала трансляции.";
                return result;
            }
        }

        static string CurrentScene(ClientWebSocket ws)
        {
            bool preview;
            return CurrentScene(ws, out preview);
        }

        /// <summary>В режиме Studio возвращает сцену предпросмотра, иначе — текущую эфирную сцену.</summary>
        static string CurrentScene(ClientWebSocket ws, out bool preview)
        {
            Dictionary<string, object> studio = Request(ws, "GetStudioModeEnabled", null);
            preview = Convert.ToBoolean(studio["studioModeEnabled"]);
            Dictionary<string, object> r = Request(ws, preview ? "GetCurrentPreviewScene" : "GetCurrentProgramScene", null);
            if (r.ContainsKey("sceneName") && r["sceneName"] != null) return Convert.ToString(r["sceneName"]);
            return Convert.ToString(r[preview ? "currentPreviewSceneName" : "currentProgramSceneName"]);
        }

        // ---------- постоянная рамка источника ----------
        // Окно с экраном телефона меняет размер при повороте, и источник в OBS «прыгал» бы вместе с ним.
        // Рамка (bounds) фиксирует место: картинка любого размера вписывается в неё с сохранением пропорций.

        static void SetBounds(ClientWebSocket ws, string scene, int itemId, double x, double y, double w, double h, int alignment)
        {
            Dictionary<string, object> t = new Dictionary<string, object>();
            t["boundsType"] = "OBS_BOUNDS_SCALE_INNER";
            t["boundsWidth"] = w;
            t["boundsHeight"] = h;
            t["boundsAlignment"] = 0;      // картинка по центру рамки
            t["positionX"] = x;
            t["positionY"] = y;
            t["alignment"] = alignment;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["sceneName"] = scene;
            d["sceneItemId"] = itemId;
            d["sceneItemTransform"] = t;
            Request(ws, "SetSceneItemTransform", d);
        }

        /// <summary>Новый источник: рамка во весь кадр OBS.</summary>
        static void FitToCanvas(ClientWebSocket ws, string scene, int itemId)
        {
            Dictionary<string, object> v = Request(ws, "GetVideoSettings", null);
            SetBounds(ws, scene, itemId, 0, 0, Convert.ToDouble(v["baseWidth"]), Convert.ToDouble(v["baseHeight"]), 5);   // 5 — левый верхний угол
        }

        /// <summary>
        /// Уже существующий источник: если рамки нет, задаём её на том месте и того размера, как источник стоит сейчас,
        /// чтобы не сломать раскладку пользователя. Если рамка уже есть — не трогаем.
        /// </summary>
        static bool FrameExisting(ClientWebSocket ws, string name)
        {
            try
            {
                string scene = CurrentScene(ws);
                return FrameExistingIn(ws, scene, name);
            }
            catch (Exception ex)
            {
                AppLog.Write("OBS: рамку существующему источнику не задали: " + AppLog.ErrorCode(ex));
                return false;
            }
        }

        static bool FrameExistingIn(ClientWebSocket ws, string scene, string name)
        {
            try
            {
                Dictionary<string, object> q = new Dictionary<string, object>();
                q["sceneName"] = scene;
                q["sourceName"] = name;
                int itemId = Convert.ToInt32(Request(ws, "GetSceneItemId", q)["sceneItemId"]);
                Dictionary<string, object> g = new Dictionary<string, object>();
                g["sceneName"] = scene;
                g["sceneItemId"] = itemId;
                Dictionary<string, object> t = (Dictionary<string, object>)Request(ws, "GetSceneItemTransform", g)["sceneItemTransform"];
                if (Convert.ToString(t["boundsType"]) != "OBS_BOUNDS_NONE") return false;
                double w = Convert.ToDouble(t["width"]), h = Convert.ToDouble(t["height"]);
                if (w < 2 || h < 2)
                {
                    FitToCanvas(ws, scene, itemId);   // картинки сейчас нет — размера источника не узнать
                    return true;
                }
                SetBounds(ws, scene, itemId, Convert.ToDouble(t["positionX"]), Convert.ToDouble(t["positionY"]), w, h, Convert.ToInt32(t["alignment"]));
                return true;
            }
            catch (Exception ex)
            {
                // источник есть в OBS, но не в текущей сцене, или OBS старой версии — рамка необязательна
                AppLog.Write("OBS: рамку существующему источнику не задали: " + AppLog.ErrorCode(ex));
                return false;
            }
        }

        /// <summary>Находит в списке окон, который видит сам OBS, окно нужного процесса и назначает его источнику.</summary>
        static bool PickWindow(ClientWebSocket ws, string name, string suffix)
        {
            Dictionary<string, object> q = new Dictionary<string, object>();
            q["inputName"] = name;
            q["propertyName"] = "window";
            Dictionary<string, object> r = Request(ws, "GetInputPropertiesListPropertyItems", q);
            string best = null;
            foreach (object o in (IEnumerable)r["propertyItems"])
            {
                string value = Convert.ToString(((Dictionary<string, object>)o)["itemValue"]);
                if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { best = value; break; }
            }
            if (best == null) return false;
            Dictionary<string, object> s = new Dictionary<string, object>();
            s["window"] = best;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["inputName"] = name;
            d["inputSettings"] = s;
            Request(ws, "SetInputSettings", d);
            return true;
        }

#if TEST_BUILD
        /// <summary>
        /// Проверка рамки на работающем OBS: всё делается во временной сцене с временным источником,
        /// которые в конце удаляются; сцены пользователя не затрагиваются.
        /// </summary>
        public static string FrameSelfTest()
        {
            StringBuilder sb = new StringBuilder();
            string scene = "PhoneCast-test-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            string src = scene + "-src";
            using (ClientWebSocket ws = Open())
            {
                Dictionary<string, object> ver = Request(ws, "GetVersion", null);
                sb.AppendLine("OBS " + ver["obsVersion"] + ", obs-websocket " + ver["obsWebSocketVersion"]);
                Dictionary<string, object> v = Request(ws, "GetVideoSettings", null);
                sb.AppendLine("canvas " + v["baseWidth"] + "x" + v["baseHeight"]);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["sceneName"] = scene;
                Request(ws, "CreateScene", d);
                try
                {
                    // 1) новый источник: рамка во весь кадр
                    Dictionary<string, object> st = new Dictionary<string, object>();
                    st["width"] = 300;
                    st["height"] = 650;
                    Dictionary<string, object> c = new Dictionary<string, object>();
                    c["sceneName"] = scene;
                    c["inputName"] = src;
                    c["inputKind"] = "color_source_v3";
                    c["inputSettings"] = st;
                    int id = Convert.ToInt32(Request(ws, "CreateInput", c)["sceneItemId"]);
                    FitToCanvas(ws, scene, id);
                    sb.AppendLine("new source:      " + Describe(ws, scene, id));

                    // 2) источник «повернули» (стал широким): рамка та же, картинка вписана
                    st["width"] = 650;
                    st["height"] = 300;
                    Dictionary<string, object> u = new Dictionary<string, object>();
                    u["inputName"] = src;
                    u["inputSettings"] = st;
                    Request(ws, "SetInputSettings", u);
                    Thread.Sleep(400);
                    sb.AppendLine("after rotation:  " + Describe(ws, scene, id));

                    // 3) существующий источник без рамки, поставленный пользователем: рамка на его месте
                    Dictionary<string, object> t = new Dictionary<string, object>();
                    t["boundsType"] = "OBS_BOUNDS_NONE";
                    t["positionX"] = 100.0;
                    t["positionY"] = 50.0;
                    t["scaleX"] = 0.5;
                    t["scaleY"] = 0.5;
                    Dictionary<string, object> sst = new Dictionary<string, object>();
                    sst["sceneName"] = scene;
                    sst["sceneItemId"] = id;
                    sst["sceneItemTransform"] = t;
                    Request(ws, "SetSceneItemTransform", sst);
                    Thread.Sleep(300);
                    sb.AppendLine("user layout:     " + Describe(ws, scene, id));
                    sb.AppendLine("FrameExisting -> " + FrameExistingIn(ws, scene, src));
                    sb.AppendLine("framed in place: " + Describe(ws, scene, id));
                    sb.AppendLine("second call   -> " + FrameExistingIn(ws, scene, src) + " (ожидается False: рамка уже есть)");

                    // 4) проверка захвата окна: набор настроек, который мы задаём, принят OBS
                    Dictionary<string, object> ws2 = new Dictionary<string, object>();
                    ws2["window"] = "PhoneCast Android:SDL_app:scrcpy.exe";
                    ws2["priority"] = 2;
                    ws2["method"] = 2;
                    ws2["cursor"] = false;
                    ws2["client_area"] = true;
                    ws2["capture_audio"] = true;
                    Dictionary<string, object> c2 = new Dictionary<string, object>();
                    c2["sceneName"] = scene;
                    c2["inputName"] = src + "-win";
                    c2["inputKind"] = "window_capture";
                    c2["inputSettings"] = ws2;
                    Request(ws, "CreateInput", c2);
                    Dictionary<string, object> gq = new Dictionary<string, object>();
                    gq["inputName"] = src + "-win";
                    Dictionary<string, object> got = (Dictionary<string, object>)Request(ws, "GetInputSettings", gq)["inputSettings"];
                    StringBuilder keys = new StringBuilder();
                    foreach (KeyValuePair<string, object> kv in got) keys.Append(kv.Key + "=" + kv.Value + " ");
                    sb.AppendLine("window_capture settings kept: " + keys.ToString().Trim());
                    Dictionary<string, object> defs = (Dictionary<string, object>)Request(ws, "GetInputDefaultSettings", MakeKind("window_capture"))["defaultInputSettings"];
                    StringBuilder dk = new StringBuilder();
                    foreach (KeyValuePair<string, object> kv in defs) dk.Append(kv.Key + "=" + kv.Value + " ");
                    sb.AppendLine("window_capture defaults: " + dk.ToString().Trim());
                }
                finally
                {
                    foreach (string n in new[] { src, src + "-win" })
                    {
                        try { Dictionary<string, object> r = new Dictionary<string, object>(); r["inputName"] = n; Request(ws, "RemoveInput", r); } catch { }
                    }
                    try { Dictionary<string, object> r = new Dictionary<string, object>(); r["sceneName"] = scene; Request(ws, "RemoveScene", r); sb.AppendLine("cleanup: временная сцена и источники удалены"); }
                    catch (Exception ex) { sb.AppendLine("cleanup FAILED: " + AppLog.ErrorCode(ex) + " (сцена " + scene + ")"); }
                }
            }
            return sb.ToString();
        }

        static Dictionary<string, object> MakeKind(string kind)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["inputKind"] = kind;
            return d;
        }

        static string Describe(ClientWebSocket ws, string scene, int id)
        {
            Dictionary<string, object> g = new Dictionary<string, object>();
            g["sceneName"] = scene;
            g["sceneItemId"] = id;
            Dictionary<string, object> t = (Dictionary<string, object>)Request(ws, "GetSceneItemTransform", g)["sceneItemTransform"];
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "bounds={0} {1}x{2} pos=({3},{4}) shown={5}x{6} source={7}x{8}",
                t["boundsType"], t["boundsWidth"], t["boundsHeight"], t["positionX"], t["positionY"], t["width"], t["height"], t["sourceWidth"], t["sourceHeight"]);
        }
#endif

        static string Sha256Base64(string s)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(s)));
            }
        }

        static int nextId = 1;

        static Dictionary<string, object> Request(ClientWebSocket ws, string type, Dictionary<string, object> data)
        {
            string id = "pc" + (nextId++);
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["requestType"] = type;
            d["requestId"] = id;
            if (data != null) d["requestData"] = data;
            Send(ws, 6, d);
            while (true)
            {
                Dictionary<string, object> msg = Receive(ws);
                if (Convert.ToInt32(msg["op"]) != 7) continue;
                Dictionary<string, object> r = (Dictionary<string, object>)msg["d"];
                if (Convert.ToString(r["requestId"]) != id) continue;
                Dictionary<string, object> st = (Dictionary<string, object>)r["requestStatus"];
                if (!Convert.ToBoolean(st["result"]))
                {
                    string comment = st.ContainsKey("comment") ? Convert.ToString(st["comment"]) : "";
                    throw new Exception(type + ": код " + st["code"] + (comment.Length > 0 ? " — " + comment : ""));
                }
                return r.ContainsKey("responseData") && r["responseData"] != null
                    ? (Dictionary<string, object>)r["responseData"]
                    : new Dictionary<string, object>();
            }
        }

        static void Send(ClientWebSocket ws, int op, Dictionary<string, object> d)
        {
            Dictionary<string, object> msg = new Dictionary<string, object>();
            msg["op"] = op;
            msg["d"] = d;
            byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(msg));
            using (CancellationTokenSource cts = new CancellationTokenSource(5000))
            {
                ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token).GetAwaiter().GetResult();
            }
        }

        static Dictionary<string, object> Receive(ClientWebSocket ws)
        {
            byte[] buffer = new byte[16384];
            using (MemoryStream ms = new MemoryStream())
            using (CancellationTokenSource cts = new CancellationTokenSource(5000))
            {
                while (true)
                {
                    WebSocketReceiveResult r = ws.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token).GetAwaiter().GetResult();
                    if (r.MessageType == WebSocketMessageType.Close) throw new Exception("OBS закрыл соединение.");
                    ms.Write(buffer, 0, r.Count);
                    if (r.EndOfMessage) break;
                }
                return Json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(ms.ToArray()));
            }
        }
    }
}
