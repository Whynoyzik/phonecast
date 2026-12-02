// Обновление scrcpy с официальной страницы выпусков на GitHub.
// Новая версия ставится в %LOCALAPPDATA%\PhoneCast\scrcpy\<версия>; версия из комплекта остаётся запасной.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace PhoneCast
{
    class ScrcpyRelease
    {
        public Version Version;
        public string Tag, ZipName, ZipUrl, SumsUrl;
        public long Size;
    }

    static class ScrcpyUpdater
    {
        const string LatestUrl = "https://api.github.com/repos/Genymobile/scrcpy/releases/latest";
        const string DownloadPrefix = "https://github.com/Genymobile/scrcpy/releases/download/";

        static readonly HttpClient Client;

        static ScrcpyUpdater()
        {
            SocketsHttpHandler h = new SocketsHttpHandler();
            h.PooledConnectionLifetime = TimeSpan.FromMinutes(2);
            Client = new HttpClient(h);
            Client.DefaultRequestHeaders.Add("User-Agent", "PhoneCast");
            Client.Timeout = TimeSpan.FromMinutes(5);
        }

        public static ScrcpyRelease Latest()
        {
            string json = Client.GetStringAsync(LatestUrl).GetAwaiter().GetResult();
            Dictionary<string, object> d = Json.Deserialize<Dictionary<string, object>>(json);
            ScrcpyRelease r = new ScrcpyRelease();
            r.Tag = Convert.ToString(d["tag_name"]);
            r.Version = Scrcpy.ParseVersion(r.Tag);
            if (r.Version == null) throw new Exception("Не удалось разобрать номер версии: " + r.Tag);
            string wanted = Environment.Is64BitOperatingSystem ? "win64" : "win32";
            foreach (object o in (IEnumerable)d["assets"])
            {
                Dictionary<string, object> a = (Dictionary<string, object>)o;
                string name = Convert.ToString(a["name"]);
                string url = Convert.ToString(a["browser_download_url"]);
                // Берём только файлы с официального адреса выпусков scrcpy.
                if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue;
                if (name == "SHA256SUMS.txt") r.SumsUrl = url;
                else if (name.StartsWith("scrcpy-" + wanted + "-", StringComparison.Ordinal) && name.EndsWith(".zip", StringComparison.Ordinal))
                {
                    r.ZipName = name;
                    r.ZipUrl = url;
                    r.Size = Convert.ToInt64(a["size"]);
                }
            }
            if (r.ZipUrl == null || r.SumsUrl == null) throw new Exception("В выпуске " + r.Tag + " нет сборки для Windows.");
            return r;
        }

        public static void Install(ScrcpyRelease r)
        {
            string root = Scrcpy.DataRoot;
            Directory.CreateDirectory(root);
            // Остатки прошлых неудачных попыток не нужны: скачиваем заново.
            try { CleanupOnStart(); } catch { }
            string zip = Path.Combine(root, r.ZipName + ".download");
            string target = Path.Combine(root, VersionFolder(r.Version));
            string temp = target + ".tmp";
            try
            {
                string sums = Client.GetStringAsync(r.SumsUrl).GetAwaiter().GetResult();
                // Сначала находим запись в списке контрольных сумм, потом качаем: незачем трафик на файл,
                // который не с чем сверить.
                Match m = Regex.Match(sums, @"^([0-9a-fA-F]{64})\s+\*?" + Regex.Escape(r.ZipName) + @"\s*$", RegexOptions.Multiline);
                if (!m.Success) throw new Exception("В SHA256SUMS.txt нет записи для " + r.ZipName + ".");

                // Скачиваем потоком (архив не держим в памяти) и одновременно считаем SHA256.
                string actual = Download(r.ZipUrl, zip);
                if (!string.Equals(actual, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Контрольная сумма скачанного файла не совпала — файл не установлен.");

                if (Directory.Exists(temp)) DeleteFolder(temp, "распакованную копию " + Path.GetFileName(temp));
                ZipFile.ExtractToDirectory(zip, temp);
                // В архиве одна вложенная папка scrcpy-win64-vX.Y.Z — поднимаем её содержимое на уровень выше.
                string inner = temp;
                if (!File.Exists(Path.Combine(inner, "scrcpy.exe")))
                {
                    string[] dirs = Directory.GetDirectories(temp);
                    if (dirs.Length == 1) inner = dirs[0];
                }
                if (!File.Exists(Path.Combine(inner, "scrcpy.exe")) || !File.Exists(Path.Combine(inner, "adb.exe")))
                    throw new Exception("В скачанном архиве нет scrcpy.exe или adb.exe.");
                File.WriteAllText(Path.Combine(inner, "version.txt"), r.Version.ToString(3));
                if (Directory.Exists(target)) DeleteFolder(target, Path.GetFileName(target));
                Directory.Move(inner, target);
                // Старые версии в папке обновлений больше не нужны: оставляем новую и предыдущую.
                try { PruneVersions(root, Scrcpy.Dir, 2); } catch { }
            }
            finally
            {
                try { if (File.Exists(zip)) File.Delete(zip); } catch { }
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
            }
        }

        /// <summary>Папка версии: сюда Scrcpy.Locate смотрит и по имени, и по version.txt.</summary>
        static string VersionFolder(Version v) { return "v" + v.ToString(3); }

        /// <summary>
        /// Скачивает файл потоком и попутно считает SHA256 — без GetByteArrayAsync, который держал
        /// весь архив в памяти. Возвращает сумму в верхнем регистре без дефисов.
        /// </summary>
        static string Download(string url, string file)
        {
            using (HttpResponseMessage response = Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
            {
                response.EnsureSuccessStatusCode();
                using (Stream input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (FileStream output = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] buffer = new byte[1 << 16];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        sha.TransformBlock(buffer, 0, read, null, 0);
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    return BitConverter.ToString(sha.Hash).Replace("-", "");
                }
            }
        }

        /// <summary>
        /// Удаляет папку и при занятости объясняет по-человечески: обычно файлы держит запущенный вывод экрана.
        /// </summary>
        static void DeleteFolder(string folder, string what)
        {
            try { Directory.Delete(folder, true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new Exception("Не удалось заменить " + what + ": " + BusyHint() + "\n" + ex.Message);
            }
        }

        /// <summary>Понятная причина занятой папки: вывод экрана или другой процесс держит файлы scrcpy.</summary>
        static string BusyHint()
        {
            return ScrcpyRunning()
                ? "сейчас идёт вывод экрана — нажмите «Стоп», дождитесь закрытия окна телефона и повторите установку."
                : "закройте окно вывода экрана и другие программы, которые используют scrcpy.exe и adb.exe, и повторите установку.";
        }

        /// <summary>Работает ли сейчас scrcpy: его процесс держит файлы установленной версии.</summary>
        static bool ScrcpyRunning()
        {
            try { return Process.GetProcessesByName("scrcpy").Length > 0; }
            catch { return false; }
        }

        /// <summary>
        /// Порядок в папке обновлений при запуске: удаляем недокачанные файлы и недособранные папки,
        /// из готовых версий оставляем две самые новые — текущую и предыдущую.
        /// Вызывается до поиска scrcpy, поэтому опираемся на номера версий, а не на Scrcpy.Dir.
        /// </summary>
        public static void CleanupOnStart()
        {
            string root = Scrcpy.DataRoot;
            if (!Directory.Exists(root)) return;
            // Недокачанное (scrcpy-….zip.download) и недособранное (папка …tmp): продолжить нельзя, только заново.
            try
            {
                foreach (string f in Directory.GetFiles(root))
                {
                    string ext = Path.GetExtension(f);
                    if (ext.Equals(".download", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
            }
            catch { }
            try
            {
                foreach (string d in Directory.GetDirectories(root, "*.tmp"))
                    try { Directory.Delete(d, true); } catch { }
            }
            catch { }
            PruneVersions(root, Scrcpy.Dir, 2);
        }

        /// <summary>
        /// Оставляет keepCount самых новых папок версий и папку keepDir (используемую сейчас),
        /// остальные удаляет. Занятую папку оставляем до следующего раза — установку она не ломает.
        /// </summary>
        static void PruneVersions(string root, string keepDir, int keepCount)
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { return; }
            List<KeyValuePair<Version, string>> found = new List<KeyValuePair<Version, string>>();
            foreach (string d in dirs)
            {
                string name = Path.GetFileName(d.TrimEnd('\\', '/'));
                if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;   // уже удалены выше
                if (keepDir != null && SamePath(d, keepDir)) continue;                     // используемую не трогаем никогда
                Version v = Scrcpy.ParseVersion(name);
                if (v == null) continue;   // папка с другим именем — не наша, не рискуем
                found.Add(new KeyValuePair<Version, string>(v, d));
            }
            found.Sort(delegate(KeyValuePair<Version, string> a, KeyValuePair<Version, string> b)
            {
                return b.Key.CompareTo(a.Key);
            });
            for (int i = keepCount; i < found.Count; i++)
            {
                try { Directory.Delete(found[i].Value, true); } catch { }
            }
        }

        static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }
}
