#if IOS_USB_DEV
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace PhoneCast
{
    internal static class IosUsbOffline
    {
        internal static async Task<string> CheckAsync()
        {
            IosUsbPresence.SelfTest();
            IosUsbDescriptors.SelfTest();
            IosBulkReplay.SelfTest();
            IosAvcc.SelfTest();
            IosAvcConfig.SelfTest();
            IosUsbProtocol.SelfTest();
            IosFeed.SelfTest();
            bool gpu = await TryDecodeAsync("--ios-gpu-worker").ConfigureAwait(false);
            if (!gpu && !await TryDecodeAsync("--ios-video-worker").ConfigureAwait(false))
                throw new InvalidDataException("H.264");
            string decoder = gpu ? "GPU, D3D11" : "CPU, резервный режим";
            return $"Имитатор USB · PING, CVRP и 12 пакетов FEED\r\nДекодировано 12 из 12 кадров ({decoder})."
                + "\r\nКадры из встроенного ролика. Задержка iPhone не измерялась.";
        }

        static async Task<bool> TryDecodeAsync(string mode)
        {
            var info = new ProcessStartInfo(Environment.ProcessPath, mode)
            {
                UseShellExecute = false, CreateNoWindow = true
            };
            using var worker = Process.Start(info);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await worker.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                if (!worker.HasExited) worker.Kill(true);
                return false;
            }
            return worker.ExitCode == 0;
        }
        // Изолированный процесс. Загружаем только комплектные плагины и тестовые данные.
        internal static int Decode(bool gpu)
        {
            string root = AppContext.BaseDirectory;
            string bin = Path.Combine(root, "bin");
            if (!File.Exists(Path.Combine(bin, Gst))) return 2;
            string registry = Path.Combine(Path.GetTempPath(), "phonecast-" + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                Environment.SetEnvironmentVariable("GST_PLUGIN_SYSTEM_PATH_1_0", Path.Combine(root, @"lib\gstreamer-1.0"));
                Environment.SetEnvironmentVariable("GST_PLUGIN_PATH_1_0", "");
                Environment.SetEnvironmentVariable("GST_PLUGIN_PATH", "");
                Environment.SetEnvironmentVariable("GST_REGISTRY_1_0", registry);
                Environment.SetEnvironmentVariable("GST_REGISTRY_FORK", "no");
                Environment.SetEnvironmentVariable("PATH", bin + ";" + Environment.SystemDirectory);
                NativeLibrary.SetDllImportResolver(typeof(IosUsbOffline).Assembly, (name, _, _) =>
                    name == Gst || name == App ? NativeLibrary.Load(Path.Combine(bin, name)) : IntPtr.Zero);
                return DecodeBars(gpu);
            }
            catch (Exception) { return 3; }
            finally { try { File.Delete(registry); } catch (IOException) { } }
        }

        static int DecodeBars(bool gpu)
        {
            if (!gst_init_check(0, 0, 0)) return 4;
            string decoder = gpu ? "d3d11h264dec ! video/x-raw,format=NV12" : "avdec_h264 ! video/x-raw,format=I420";
            nint pipeline = gst_parse_launch("appsrc name=src caps=video/x-h264,stream-format=byte-stream ! "
                + "h264parse ! " + decoder + ",width=320,height=180 ! appsink name=frames sync=false", out nint error);
            if (pipeline == 0 || error != 0) return 5;
            nint src = gst_bin_get_by_name(pipeline, "src");
            nint sink = gst_bin_get_by_name(pipeline, "frames");
            try
            {
                if (src == 0 || sink == 0 || gst_element_set_state(pipeline, 4) == 0) return 6;
                IosBulkReplay.Replay(chunk =>
                {
                    nuint size = (nuint)chunk.Length;
                    nint buffer = gst_buffer_new_allocate(0, size, 0);
                    if (buffer == 0) throw new OutOfMemoryException();
                    if (gst_buffer_fill(buffer, 0, chunk, size) != size)
                    {
                        gst_buffer_unref(buffer);
                        throw new InvalidDataException();
                    }
                    if (gst_app_src_push_buffer(src, buffer) != 0) throw new InvalidOperationException();
                });
                if (gst_app_src_end_of_stream(src) != 0) return 9;
                int count = 0;
                while (true)
                {
                    nint sample = gst_app_sink_try_pull_sample(sink, 3_000_000_000);
                    if (sample == 0) break;
                    gst_sample_unref(sample);
                    count++;
                }
                return count == 12 && gst_app_sink_is_eos(sink) ? 0 : 10;
            }
            finally
            {
                gst_element_set_state(pipeline, 1);
                if (src != 0) gst_object_unref(src);
                if (sink != 0) gst_object_unref(sink);
                gst_object_unref(pipeline);
            }
        }

        const string Gst = "libgstreamer-1.0-0.dll", App = "libgstapp-1.0-0.dll";
        [DllImport(Gst)] static extern bool gst_init_check(nint argc, nint argv, nint error);
        [DllImport(Gst)] static extern nint gst_parse_launch(string desc, out nint error);
        [DllImport(Gst)] static extern nint gst_bin_get_by_name(nint bin, string name);
        [DllImport(Gst)] static extern int gst_element_set_state(nint element, int state);
        [DllImport(Gst)] static extern nint gst_buffer_new_allocate(nint allocator, nuint size, nint param);
        [DllImport(Gst)] static extern nuint gst_buffer_fill(nint buffer, nuint offset, byte[] data, nuint size);
        [DllImport(Gst)] static extern void gst_buffer_unref(nint buffer);
        [DllImport(Gst)] static extern void gst_sample_unref(nint sample);
        [DllImport(Gst)] static extern void gst_object_unref(nint obj);
        [DllImport(App)] static extern int gst_app_src_push_buffer(nint src, nint buffer);
        [DllImport(App)] static extern int gst_app_src_end_of_stream(nint src);
        [DllImport(App)] static extern nint gst_app_sink_try_pull_sample(nint sink, ulong timeout);
        [DllImport(App)] static extern bool gst_app_sink_is_eos(nint sink);
    }
}
#endif
