#if TEST_BUILD
using System;
using System.Collections.Generic;

namespace PhoneCast
{
    // USB samples may arrive on a receiver thread while the window is updated on the UI thread.
    class UsbFps
    {
        const int HistoryLimit = 60;
        readonly object gate = new object();
        readonly Queue<int> history = new Queue<int>();
        long sum;
        int count, current, minimum, pcMs, overruns;

        internal void Add(int fps, int pcMs, int overruns)
        {
            lock (gate)
            {
                current = fps;
                minimum = count == 0 ? fps : Math.Min(minimum, fps);
                sum += fps;
                count++;
                this.pcMs = pcMs;
                this.overruns = overruns;
                history.Enqueue(fps);
                if (history.Count > HistoryLimit) history.Dequeue();
            }
        }

        internal void Reset()
        {
            lock (gate)
            {
                history.Clear();
                sum = 0;
                count = 0;
                current = minimum = pcMs = overruns = 0;
            }
        }

        internal void Render(FpsWindow window)
        {
            int? fps, average, min, duration, dropped;
            int[] samples;
            lock (gate)
            {
                fps = count > 0 ? current : (int?)null;
                average = count > 0 ? (int)(sum / count) : (int?)null;
                min = count > 0 ? minimum : (int?)null;
                duration = count > 0 ? pcMs : (int?)null;
                dropped = count > 0 ? overruns : (int?)null;
                samples = history.ToArray();
            }
            window.UpdateUsbStats(fps, average, min, duration, dropped, samples);
        }
    }
}
#endif
