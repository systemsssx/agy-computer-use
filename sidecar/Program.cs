using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgyDesktopSidecar;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    [STAThread]
    private static int Main()
    {
        NativeWin32.EnablePerMonitorDpiV2();
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);

        using var ring = new CaptureRingBuffer();
        using var uia = new Uia3Engine();
        var ocr = new WinRtOcr();

        Console.Error.WriteLine("[sidecar] AgyDesktopSidecar ready (DPI PerMonitorV2, UIA3 MTA, RingBuffer, WinRT OCR).");

        string? line;
        while ((line = Console.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string reqId = "";
            try
            {
                var doc = JsonNode.Parse(line)?.AsObject();
                if (doc == null) continue;
                reqId = doc["id"]?.GetValue<string>() ?? "";
                string method = doc["method"]?.GetValue<string>() ?? "";
                var p = doc["params"]?.AsObject() ?? new JsonObject();

                object? result = HandleRequestAsync(method, p, ring, uia, ocr).GetAwaiter().GetResult();
                WriteJson(new { id = reqId, ok = true, result });
            }
            catch (Exception ex)
            {
                WriteJson(new { id = reqId, ok = false, error = ex.Message });
            }
        }

        ring.Clear();
        return 0;
    }

    private static async Task<object?> HandleRequestAsync(
        string method,
        JsonObject p,
        CaptureRingBuffer ring,
        Uia3Engine uia,
        WinRtOcr ocr)
    {
        switch (method)
        {
            case "ping":
                return new { pong = true, pid = Environment.ProcessId };

            case "status":
            {
                var fg = NativeWin32.GetForegroundSummary();
                var monitors = NativeWin32.GetAllMonitors();
                NativeWin32.GetCursorPos(out var pt);
                return new
                {
                    foreground = fg,
                    cursor = new { x = pt.X, y = pt.Y },
                    monitors,
                    ring = ring.GetStats()
                };
            }

            case "clear_cache":
                ring.Clear();
                return new { cleared = true, ring = ring.GetStats() };

            case "foreground_info":
                return NativeWin32.GetForegroundSummary();

            case "list_windows":
            {
                bool includeHidden = p["includeHidden"]?.GetValue<bool>() ?? false;
                return new { windows = NativeWin32.ListWindows(includeHidden) };
            }

            case "focus_window":
            {
                string query = p["query"]?.GetValue<string>() ?? "";
                var (found, focused, matched, fg) = NativeWin32.FocusWindowByQuery(query);
                return new { found, focused, matched, foreground = fg };
            }

            case "restore_focus":
            {
                IntPtr hwnd = NativeWin32.ParseHwnd(p["hwndHex"]?.GetValue<string>());
                bool restored = NativeWin32.RestoreForegroundWindow(hwnd);
                return new { restored, foreground = NativeWin32.GetForegroundSummary() };
            }

            case "ime_set_english":
            {
                IntPtr hwnd = NativeWin32.ParseHwnd(p["hwndHex"]?.GetValue<string>());
                if (hwnd == IntPtr.Zero) hwnd = NativeWin32.GetForegroundWindow();
                var (ok, prev) = NativeWin32.SetWindowImeEnglish(hwnd);
                return new { ok, previousMode = prev, hwndHex = $"0x{hwnd.ToInt64():x}" };
            }

            case "ime_restore":
            {
                IntPtr hwnd = NativeWin32.ParseHwnd(p["hwndHex"]?.GetValue<string>());
                int prevMode = p["previousMode"]?.GetValue<int>() ?? 0;
                NativeWin32.RestoreWindowImeMode(hwnd, prevMode);
                return new { restored = true };
            }

            case "mark_epoch":
            {
                var (epochMs, baselineFrameId) = ring.MarkEpoch();
                return new { epochMs, baselineFrameId, foreground = NativeWin32.GetForegroundSummary() };
            }

            case "observe_latest":
            {
                bool fullMonitor = p["fullMonitor"]?.GetValue<bool>() ?? false;
                bool includeImage = p["includeImage"]?.GetValue<bool>() ?? true;
                bool includeUia = p["includeUia"]?.GetValue<bool>() ?? true;
                bool forceFullTree = p["forceFullTree"]?.GetValue<bool>() ?? false;
                bool includeOcr = p["includeOcr"]?.GetValue<bool>() ?? false;
                string? ocrQuery = p["ocrQuery"]?.GetValue<string>();
                bool overlayGrid = p["overlayGrid"]?.GetValue<bool>() ?? true;
                bool overlayBadges = p["overlayBadges"]?.GetValue<bool>() ?? true;
                bool maskToasts = p["maskToasts"]?.GetValue<bool>() ?? true;
                int maxLongEdge = p["maxLongEdge"]?.GetValue<int>() ?? 1440;
                int quality = p["quality"]?.GetValue<int>() ?? 76;

                var fg = NativeWin32.GetForegroundSummary();
                var hotFrame = ring.GetLatestHotFrame(allowCached: false);
                ring.PinObserveFrame(hotFrame);
                var cropRect = fullMonitor ? fg.Monitor.Rect : fg.CropRect;

                UiaSnapshotResult? uiaRes = includeUia ? await uia.SnapshotAsync(fg, forceFullTree) : null;
                OcrResultPayload? ocrRes = (includeOcr || !string.IsNullOrWhiteSpace(ocrQuery))
                    ? await ocr.RecognizeAsync(hotFrame, cropRect, ocrQuery)
                    : null;

                EncodedFrameResult? encoded = null;
                if (includeImage)
                {
                    var badges = overlayBadges && uiaRes != null
                        ? uiaRes.Controls.Select(c => new BadgeOverlay(c.Number, c.Left, c.Top, c.Role)).ToList()
                        : null;
                    var masks = maskToasts && !fullMonitor
                        ? NativeWin32.FindForeignToastRects(fg.Pid, fg.Monitor.Rect)
                        : null;
                    encoded = ring.EncodeFrame(hotFrame, cropRect, maxLongEdge, quality, overlayGrid, badges, masks, exactFrame: true);
                }

                return new
                {
                    foreground = fg,
                    frameId = hotFrame.Id,
                    timestampMs = hotFrame.TimestampMs,
                    cropRect,
                    image = encoded,
                    uia = uiaRes,
                    ocr = ocrRes,
                    ring = ring.GetStats()
                };
            }

            case "observe_replay":
            {
                long sinceMs = p["sinceMs"]?.GetValue<long>() ?? 0;
                int maxFrames = p["maxFrames"]?.GetValue<int>() ?? 3;
                var strip = ring.BuildReplayStrip(sinceMs, maxFrames);
                return new
                {
                    foreground = NativeWin32.GetForegroundSummary(),
                    strip,
                    ring = ring.GetStats()
                };
            }

            case "observe_crop":
            {
                long frameId = p["frameId"]?.GetValue<long>() ?? 0;
                double x = p["x"]?.GetValue<double>() ?? 0;
                double y = p["y"]?.GetValue<double>() ?? 0;
                double w = p["w"]?.GetValue<double>() ?? 250;
                double h = p["h"]?.GetValue<double>() ?? 250;
                bool overlayGrid = p["overlayGrid"]?.GetValue<bool>() ?? true;
                PixelRect? baseCrop = ReadRect(p["baseCrop"]?.AsObject());

                var cropped = ring.CropFrame(frameId, x, y, w, h, baseCrop, overlayGrid);
                return new { image = cropped };
            }

            case "patch_matches":
            {
                long oldFrameId = p["oldFrameId"]?.GetValue<long>() ?? 0;
                double x = p["x"]?.GetValue<double>() ?? 500;
                double y = p["y"]?.GetValue<double>() ?? 500;
                PixelRect? cropBounds = ReadRect(p["cropBounds"]?.AsObject());
                var (matches, reason, diffPixels, limitPixels) = ring.PatchMatches(oldFrameId, x, y, cropBounds);
                return new { matches, reason, diffPixels, limitPixels };
            }

            case "wait_settled":
            {
                long baselineFrameId = p["baselineFrameId"]?.GetValue<long>() ?? 0;
                int timeoutMs = p["timeoutMs"]?.GetValue<int>() ?? 1600;
                int stableMs = p["stableMs"]?.GetValue<int>() ?? 340;
                return ring.WaitUntilSettled(baselineFrameId, timeoutMs, stableMs);
            }

            case "uia_snapshot":
            {
                bool forceFullTree = p["forceFullTree"]?.GetValue<bool>() ?? false;
                var fg = NativeWin32.GetForegroundSummary();
                return await uia.SnapshotAsync(fg, forceFullTree);
            }

            case "uia_act":
            {
                string controlId = p["controlId"]?.GetValue<string>() ?? "";
                string action = p["action"]?.GetValue<string>() ?? "invoke";
                string? value = p["value"]?.GetValue<string>();
                string? expectedWindowToken = p["windowToken"]?.GetValue<string>();
                return await uia.ActAsync(controlId, action, value, expectedWindowToken);
            }

            case "uia_matches":
            {
                string controlId = p["controlId"]?.GetValue<string>() ?? "";
                string expectedWindowToken = p["windowToken"]?.GetValue<string>() ?? "";
                bool ok = await uia.MatchesControlAsync(controlId, expectedWindowToken);
                return new { matches = ok };
            }

            case "ocr_find":
            {
                string? query = p["query"]?.GetValue<string>();
                long frameId = p["frameId"]?.GetValue<long>() ?? 0;
                PixelRect? baseCrop = ReadRect(p["baseCrop"]?.AsObject());
                var fg = NativeWin32.GetForegroundSummary();
                var exact = frameId > 0 ? ring.FindHotFrame(frameId) : null;
                var frame = exact ?? ring.GetLatestHotFrame(false);
                var cropRect = (exact != null && baseCrop.HasValue && !baseCrop.Value.IsEmpty) ? baseCrop.Value : fg.CropRect;
                var ocrRes = await ocr.RecognizeAsync(frame, cropRect, query);
                return new
                {
                    frameId = frame.Id,
                    exactHistoricalFrame = exact != null || frameId <= 0,
                    windowProcess = fg.ProcessName,
                    windowTitle = fg.Title,
                    cropRect,
                    ocr = ocrRes
                };
            }

            default:
                throw new InvalidOperationException($"Unknown sidecar method: {method}");
        }
    }

    private static PixelRect? ReadRect(JsonObject? obj)
    {
        if (obj == null) return null;
        if (obj["left"] == null || obj["top"] == null || obj["right"] == null || obj["bottom"] == null)
            return null;
        return new PixelRect(
            obj["left"]!.GetValue<int>(),
            obj["top"]!.GetValue<int>(),
            obj["right"]!.GetValue<int>(),
            obj["bottom"]!.GetValue<int>()
        );
    }

    private static void WriteJson(object payload)
    {
        Console.WriteLine(JsonSerializer.Serialize(payload, JsonOpts));
        Console.Out.Flush();
    }
}
