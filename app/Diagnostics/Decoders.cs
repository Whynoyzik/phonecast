using System;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace PhoneCast
{
    partial class MainForm
    {
        static readonly Regex ReIphoneDecoder = new Regex(
            @"^PHONECAST_DECODER codec=(h264|h265) backend=(d3d11|d3d12|software|hardware|unknown)$");

        Label iphoneDecoderStatus, androidDecoderStatus;
        bool iphoneDecoderFallback, androidSoftwareRequested, androidDecoderFallback;
        bool androidSoftwareFrame;

        Label AddDecoderStatus(GroupBox parent, int top)
        {
            Label label = new Label { Font = Font, ForeColor = Theme.TextMuted, AutoEllipsis = true };
            label.SetBounds(CardInset, top, CardContent, 21);
            parent.Controls.Add(label);
            return label;
        }

        static void SetDecoderStatus(Label label, string value)
        {
            if (label != null) label.Text = value == null ? "" : "Декодирование: " + value;
        }

        void ResetIphoneDecoder()
        {
            iphoneDecoderFallback = false;
            SetDecoderStatus(iphoneDecoderStatus, null);
        }

        bool ParseIphoneDecoder(string line)
        {
            if (line == "PHONECAST_DECODER_UNAVAILABLE backend=d3d11" ||
                line == "PHONECAST_DECODER_UNAVAILABLE backend=d3d12" ||
                line == "PHONECAST_DECODER_UNAVAILABLE backend=software")
            {
                iphoneDecoderFallback = true;
                AppLog.Write("iPhone: выбранный декодер недоступен, включён автовыбор");
                return true;
            }

            Match match = ReIphoneDecoder.Match(line);
            if (!match.Success) return false;
            if (iphoneStreamStart == DateTime.MinValue) return true;
            string backend = match.Groups[2].Value;
            string value = backend switch
            {
                "d3d12" => "видеокарта (Direct3D 12)",
                "d3d11" => "видеокарта (Direct3D 11)",
                "hardware" => "видеокарта",
                "software" => "процессор",
                _ => "не определено"
            };
            SetDecoderStatus(iphoneDecoderStatus, value + (iphoneDecoderFallback && match.Groups[1].Value == "h265" ? " · автовыбор" : ""));
            AppLog.Write("iPhone: декодер " + backend + ", кодек " + match.Groups[1].Value);
            return true;
        }

        void ResetAndroidDecoder()
        {
            androidSoftwareRequested = androidDecoderFallback = androidSoftwareFrame = false;
            SetDecoderStatus(androidDecoderStatus, null);
        }

        void ParseAndroidDecoder(string line)
        {
            if (line.StartsWith("WARN: Decoder 'video':", StringComparison.OrdinalIgnoreCase) &&
                (line.Contains("using software decoding", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("falling back to software decoding", StringComparison.OrdinalIgnoreCase)))
            {
                androidDecoderFallback = !androidSoftwareRequested;
                if (androidSoftwareFrame) UpdateAndroidSoftwareDecoder();
            }
            else if (line.Equals("INFO: Interop: d3d11va", StringComparison.OrdinalIgnoreCase) ||
                     line.StartsWith("INFO: Texture (D3D11VA):", StringComparison.OrdinalIgnoreCase))
            {
                androidSoftwareFrame = false;
                if (androidDecoderStatus?.Text != "Декодирование: видеокарта (D3D11VA)")
                {
                    SetDecoderStatus(androidDecoderStatus, "видеокарта (D3D11VA)");
                    AppLog.Write("Android: декодер d3d11va");
                }
            }
            else if (line.Equals("INFO: Interop: software", StringComparison.OrdinalIgnoreCase) ||
                     line.StartsWith("INFO: Texture:", StringComparison.OrdinalIgnoreCase))
            {
                androidSoftwareFrame = true;
                UpdateAndroidSoftwareDecoder();
            }
        }

        void UpdateAndroidSoftwareDecoder()
        {
            if (androidDecoderStatus == null) return;
            string value = androidSoftwareRequested ? "процессор" : androidDecoderFallback ? "процессор · автовыбор" : "не определено";
            if (androidDecoderStatus.Text == "Декодирование: " + value) return;
            SetDecoderStatus(androidDecoderStatus, value);
            if (androidSoftwareRequested || androidDecoderFallback)
                AppLog.Write("Android: программный декодер" + (androidDecoderFallback ? " (автовыбор)" : ""));
        }
    }
}
