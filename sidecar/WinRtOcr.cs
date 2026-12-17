using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace AgyDesktopSidecar;

public sealed record OcrLineItem(
    string Text,
    int X,
    int Y,
    int Left,
    int Top,
    int Width,
    int Height
);

public sealed record OcrResultPayload(
    bool Available,
    string Language,
    List<OcrLineItem> Lines,
    List<OcrLineItem> Matches,
    string? Error = null
);

public sealed class WinRtOcr
{
    private readonly OcrEngine? _engine;
    private readonly string _lang;

    public WinRtOcr()
    {
        try
        {
            // Prefer Simplified Chinese (reads both Chinese & English!) if installed, then user profile default
            var available = OcrEngine.AvailableRecognizerLanguages;
            var zhLang = available.FirstOrDefault(l =>
                l.LanguageTag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
                l.LanguageTag.Equals("zh-CN", StringComparison.OrdinalIgnoreCase));
            if (zhLang != null)
            {
                _engine = OcrEngine.TryCreateFromLanguage(zhLang);
            }
            _engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
            if (_engine == null)
            {
                foreach (var tag in new[] { "zh-Hans-CN", "en-US" })
                {
                    var lang = new Language(tag);
                    if (OcrEngine.IsLanguageSupported(lang))
                    {
                        _engine = OcrEngine.TryCreateFromLanguage(lang);
                        if (_engine != null) break;
                    }
                }
            }
            _lang = _engine?.RecognizerLanguage?.LanguageTag ?? "unavailable";
        }
        catch
        {
            _engine = null;
            _lang = "unavailable";
        }
    }

    public async Task<OcrResultPayload> RecognizeAsync(HotFrame frame, PixelRect cropRect, string? query = null)
    {
        if (_engine == null)
            return new OcrResultPayload(false, _lang, new(), new(), "Windows.Media.Ocr engine not installed.");

        PixelRect effective = cropRect.Intersect(frame.Monitor.Rect);
        if (effective.IsEmpty) effective = frame.Monitor.Rect;

        int relX = effective.Left - frame.Monitor.Left;
        int relY = effective.Top - frame.Monitor.Top;
        int w = effective.Width;
        int h = effective.Height;
        if (w < 8 || h < 8)
            return new OcrResultPayload(true, _lang, new(), new());

        // Copy cropped BGRA region into contiguous buffer for WinRT SoftwareBitmap
        byte[] cropped = new byte[w * h * 4];
        int srcStride = frame.Width * 4;
        int dstStride = w * 4;
        for (int y = 0; y < h; y++)
        {
            Buffer.BlockCopy(frame.Bgra, (relY + y) * srcStride + relX * 4, cropped, y * dstStride, dstStride);
        }

        try
        {
            using var sb = new SoftwareBitmap(BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
            sb.CopyFromBuffer(cropped.AsBuffer());
            var ocrResult = await _engine.RecognizeAsync(sb);

            var lines = new List<OcrLineItem>();
            var matches = new List<OcrLineItem>();
            string? q = string.IsNullOrWhiteSpace(query) ? null : query.Trim();

            foreach (var line in ocrResult.Lines)
            {
                // WinRT zh-Hans OCR inserts spaces between individual CJK characters; collapse inter-CJK spaces!
                string compactText = System.Text.RegularExpressions.Regex.Replace(
                    line.Text,
                    @"(?<=[\u4e00-\u9fff\u3000-\u303f\uff00-\uffef])\s+(?=[\u4e00-\u9fff\u3000-\u303f\uff00-\uffef])",
                    ""
                );
                string cleaned = Uia3Engine.CleanName(compactText);
                if (string.IsNullOrEmpty(cleaned) || line.Words.Count == 0) continue;

                double minX = line.Words.Min(wd => wd.BoundingRect.X);
                double minY = line.Words.Min(wd => wd.BoundingRect.Y);
                double maxX = line.Words.Max(wd => wd.BoundingRect.X + wd.BoundingRect.Width);
                double maxY = line.Words.Max(wd => wd.BoundingRect.Y + wd.BoundingRect.Height);

                var lineItem = MakeItem(cleaned, minX, minY, maxX - minX, maxY - minY, w, h);
                lines.Add(lineItem);

                if (q != null && cleaned.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    var wordMatch = line.Words.FirstOrDefault(wd =>
                        wd.Text.Contains(q, StringComparison.OrdinalIgnoreCase));
                    if (wordMatch != null)
                    {
                        var r = wordMatch.BoundingRect;
                        matches.Add(MakeItem(wordMatch.Text, r.X, r.Y, r.Width, r.Height, w, h));
                    }
                    else
                    {
                        matches.Add(lineItem);
                    }
                }
            }

            return new OcrResultPayload(true, _lang, lines.Take(80).ToList(), matches.Take(20).ToList());
        }
        catch (Exception ex)
        {
            return new OcrResultPayload(false, _lang, new(), new(), ex.Message);
        }
    }

    private static OcrLineItem MakeItem(string text, double x, double y, double bw, double bh, int imgW, int imgH)
    {
        int normLeft = Math.Clamp((int)Math.Round(x * 1000.0 / imgW), 0, 1000);
        int normTop = Math.Clamp((int)Math.Round(y * 1000.0 / imgH), 0, 1000);
        int normW = Math.Clamp((int)Math.Round(bw * 1000.0 / imgW), 1, 1000);
        int normH = Math.Clamp((int)Math.Round(bh * 1000.0 / imgH), 1, 1000);
        int cx = Math.Clamp((int)Math.Round((x + bw / 2.0) * 1000.0 / imgW), 0, 1000);
        int cy = Math.Clamp((int)Math.Round((y + bh / 2.0) * 1000.0 / imgH), 0, 1000);
        return new OcrLineItem(text, cx, cy, normLeft, normTop, normW, normH);
    }
}
