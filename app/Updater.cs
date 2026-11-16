// Обновление scrcpy с официальной страницы выпусков на GitHub.
// Новая версия ставится в %LOCALAPPDATA%\PhoneCast\scrcpy\<версия>; версия из комплекта остаётся запасной.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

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

        static WebClient NewClient()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            WebClient c = new WebClient();
            c.Headers[HttpRequestHeader.UserAgent] = "PhoneCast";
            c.Encoding = Encoding.UTF8;
            return c;
        }

        public static ScrcpyRelease Latest()
        {
            string json;
            using (WebClient c = NewClient()) json = c.DownloadString(LatestUrl);
            Dictionary<string, object> d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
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
            string zip = Path.Combine(root, r.ZipName + ".download");
            string target = Path.Combine(root, "v" + r.Version.ToString(3));
            string temp = target + ".tmp";
            try
            {
                string sums;
                using (WebClient c = NewClient())
                {
                    sums = c.DownloadString(r.SumsUrl);
                    c.DownloadFile(r.ZipUrl, zip);
                }
                // Сверяем контрольную сумму с опубликованной в том же выпуске.
                Match m = Regex.Match(sums, @"^([0-9a-fA-F]{64})\s+\*?" + Regex.Escape(r.ZipName) + @"\s*$", RegexOptions.Multiline);
                if (!m.Success) throw new Exception("В SHA256SUMS.txt нет записи для " + r.ZipName + ".");
                string actual;
                using (SHA256 sha = SHA256.Create())
                using (FileStream fs = File.OpenRead(zip))
                    actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                if (!string.Equals(actual, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Контрольная сумма скачанного файла не совпала — файл не установлен.");

                if (Directory.Exists(temp)) Directory.Delete(temp, true);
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
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(inner, target);
            }
            finally
            {
                try { if (File.Exists(zip)) File.Delete(zip); } catch { }
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
            }
        }
    }
}
