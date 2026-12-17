using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AgyDesktopSidecar;

public sealed class HotFrame
{
    public required long Id { get; init; }
    public required long TimestampMs { get; init; }
    public required MonitorSnapshot Monitor { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Bgra { get; init; }
    public required bool AllBlack { get; init; }
    public required double GlobalDiff { get; init; }
    public required double MaxTileDiff { get; init; }
    public required PixelRect DiffBounds { get; init; }
}

public sealed class EventKeyframe
{
    public required long FrameId { get; init; }
    public required long TimestampMs { get; init; }
    public required MonitorSnapshot Monitor { get; init; }
    public required PixelRect CropRect { get; init; }
    public required byte[] JpegBytes { get; init; }
    public required double GlobalDiff { get; init; }
    public required double MaxTileDiff { get; init; }
}

public sealed record BadgeOverlay(int Number, int X0To1000, int Y0To1000, string Role);

public sealed record EncodedFrameResult(
    long FrameId,
    long TimestampMs,
    MonitorSnapshot Monitor,
    PixelRect CropRect,
    int ImageWidth,
    int ImageHeight,
    string MimeType,
    string Base64Data,
    int ByteLength,
    bool BlackScreen,
    bool ExactFrame
);

public sealed record ReplayStripResult(
    int FrameCount,
    long[] FrameIds,
    long[] OffsetsMs,
    int ImageWidth,
    int ImageHeight,
    string MimeType,
    string Base64Data,
    int ByteLength
);

public sealed record SettleResult(
    bool Changed,
    bool Settled,
    long LatestFrameId,
    long PeakDiffFrameId,
    double PeakTileDiff,
    int EventFramesAfterEpoch,
    long ElapsedMs
);

public sealed class CaptureRingBuffer : IDisposable
{
    private const int HotMaxFrames = 4;
    private const long HotMaxAgeMs = 5000;
    private const int EventMaxFrames = 20;
    private const long EventMaxAgeMs = 15000;
    private const long IdleSleepTimeoutMs = 30000;
    private const int ActivePollIntervalMs = 160;
    private const double TileDiffTrigger = 0.08;
    private const double GlobalDiffTrigger = 0.015;

    private readonly object _lock = new();
    private readonly LinkedList<HotFrame> _hot = new();
    private readonly LinkedList<EventKeyframe> _events = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _captureThread;
    private readonly ImageCodecInfo _jpegCodec;

    private long _nextFrameId = 1;
    private long _lastActivityMs = 0;
    private volatile bool _recordingActive = false;
    private long _epochMs = 0;
    private long _epochFrameId = 0;
    private long _epochHwndLong = 0;
    private HotFrame? _pinnedObserveFrame = null;
    private HotFrame? _epochBaselineFrame = null;

    // Reusable GDI capture surface on capture thread only
    private IntPtr _memDc = IntPtr.Zero;
    private IntPtr _dibBitmap = IntPtr.Zero;
    private IntPtr _dibBits = IntPtr.Zero;
    private int _dibW = 0;
    private int _dibH = 0;

    public CaptureRingBuffer()
    {
        _jpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        _captureThread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "AgyCaptureRingThread"
        };
        _captureThread.Start();
    }

    public object GetStats()
    {
        lock (_lock)
        {
            long hotBytes = _hot.Sum(f => (long)f.Bgra.Length);
            long eventBytes = _events.Sum(e => (long)e.JpegBytes.Length);
            return new
            {
                recordingActive = _recordingActive,
                hotCount = _hot.Count,
                hotMaxFrames = HotMaxFrames,
                hotMemoryMb = Math.Round(hotBytes / (1024.0 * 1024.0), 2),
                eventCount = _events.Count,
                eventMaxFrames = EventMaxFrames,
                eventMemoryMb = Math.Round(eventBytes / (1024.0 * 1024.0), 2),
                latestFrameId = _hot.Last?.Value.Id ?? 0,
                epochMs = _epochMs,
                epochFrameId = _epochFrameId,
                idleTimeoutMs = IdleSleepTimeoutMs
            };
        }
    }

    public void TouchActivity()
    {
        Volatile.Write(ref _lastActivityMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _recordingActive = true;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _hot.Clear();
            _events.Clear();
            _recordingActive = false;
            _epochMs = 0;
            _epochFrameId = 0;
            _epochHwndLong = 0;
            _pinnedObserveFrame = null;
            _epochBaselineFrame = null;
        }
    }

    public void PinObserveFrame(HotFrame frame)
    {
        lock (_lock)
        {
            _pinnedObserveFrame = frame;
        }
    }

    public (long epochMs, long baselineFrameId) MarkEpoch()
    {
        TouchActivity();
        var fg = NativeWin32.GetForegroundSummary();
        var fresh = CaptureAndStore(fg.Monitor, fg.CropRect, forceEvent: false);
        long now = fresh.TimestampMs;
        lock (_lock)
        {
            _epochMs = now;
            _epochFrameId = fresh.Id;
            _epochHwndLong = fg.HwndLong;
            _epochBaselineFrame = fresh;
        }
        return (now, fresh.Id);
    }

    public HotFrame CaptureFreshNow()
    {
        TouchActivity();
        var fg = NativeWin32.GetForegroundSummary();
        return CaptureAndStore(fg.Monitor, fg.CropRect, forceEvent: false);
    }

    public HotFrame? FindHotFrame(long frameId)
    {
        if (frameId <= 0) return null;
        lock (_lock)
        {
            if (_pinnedObserveFrame != null && _pinnedObserveFrame.Id == frameId)
                return _pinnedObserveFrame;
            if (_epochBaselineFrame != null && _epochBaselineFrame.Id == frameId)
                return _epochBaselineFrame;
            for (var node = _hot.Last; node != null; node = node.Previous)
            {
                if (node.Value.Id == frameId) return node.Value;
            }
            return null;
        }
    }

    public HotFrame GetLatestHotFrame(bool allowCached = true)
    {
        TouchActivity();
        var fg = NativeWin32.GetForegroundSummary();
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (allowCached)
        {
            lock (_lock)
            {
                var last = _hot.Last?.Value;
                if (last != null &&
                    now - last.TimestampMs <= 220 &&
                    last.Monitor.Left == fg.Monitor.Left &&
                    last.Monitor.Top == fg.Monitor.Top &&
                    last.Monitor.Width == fg.Monitor.Width &&
                    last.Monitor.Height == fg.Monitor.Height)
                {
                    return last;
                }
            }
        }
        return CaptureAndStore(fg.Monitor, fg.CropRect, forceEvent: false);
    }

    public EncodedFrameResult EncodeFrame(
        HotFrame frame,
        PixelRect cropRect,
        int maxLongEdge = 1440,
        int quality = 76,
        bool overlayGrid = true,
        IReadOnlyList<BadgeOverlay>? badges = null,
        IReadOnlyList<PixelRect>? maskRects = null,
        bool exactFrame = true)
    {
        PixelRect mon = frame.Monitor.Rect;
        PixelRect effective = cropRect.Intersect(mon);
        if (effective.IsEmpty) effective = mon;

        int relX = effective.Left - mon.Left;
        int relY = effective.Top - mon.Top;
        int srcW = effective.Width;
        int srcH = effective.Height;

        double scale = Math.Min(1.0, (double)maxLongEdge / Math.Max(srcW, srcH));
        int dstW = Math.Max(1, (int)Math.Round(srcW * scale));
        int dstH = Math.Max(1, (int)Math.Round(srcH * scale));

        using var srcBmp = CreateBitmapFromBgraRegion(frame.Bgra, frame.Width, frame.Height, relX, relY, srcW, srcH);

        // Mask foreign notification toast banners if intersecting our crop
        if (maskRects != null && maskRects.Count > 0)
        {
            using var gMask = Graphics.FromImage(srcBmp);
            using var darkBrush = new SolidBrush(Color.FromArgb(245, 22, 24, 29));
            foreach (var mr in maskRects)
            {
                var inter = mr.Intersect(effective);
                if (!inter.IsEmpty)
                {
                    gMask.FillRectangle(darkBrush, inter.Left - effective.Left, inter.Top - effective.Top, inter.Width, inter.Height);
                }
            }
        }

        using var dstBmp = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(dstBmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawImage(srcBmp, 0, 0, dstW, dstH);

            if (overlayGrid) DrawCoordinateGrid(g, dstW, dstH);
            if (badges != null && badges.Count > 0) DrawControlBadges(g, dstW, dstH, badges);
        }

        byte[] jpeg = EncodeJpeg(dstBmp, quality);
        return new EncodedFrameResult(
            frame.Id,
            frame.TimestampMs,
            frame.Monitor,
            effective,
            dstW,
            dstH,
            "image/jpeg",
            Convert.ToBase64String(jpeg),
            jpeg.Length,
            frame.AllBlack,
            exactFrame
        );
    }

    public EncodedFrameResult CropFrame(long frameId, double x0, double y0, double w0, double h0, PixelRect? baseCropRect, bool overlayGrid = true)
    {
        TouchActivity();
        HotFrame? target = frameId > 0 ? FindHotFrame(frameId) : null;
        bool exact = target != null;
        target ??= GetLatestHotFrame(allowCached: true);

        PixelRect baseRect = baseCropRect.HasValue && !baseCropRect.Value.IsEmpty
            ? baseCropRect.Value.Intersect(target.Monitor.Rect)
            : target.Monitor.Rect;
        if (baseRect.IsEmpty) baseRect = target.Monitor.Rect;

        int cx = baseRect.Left + Math.Clamp((int)Math.Floor(baseRect.Width * x0 / 1000.0), 0, Math.Max(0, baseRect.Width - 1));
        int cy = baseRect.Top + Math.Clamp((int)Math.Floor(baseRect.Height * y0 / 1000.0), 0, Math.Max(0, baseRect.Height - 1));
        int cw = Math.Clamp((int)Math.Ceiling(baseRect.Width * w0 / 1000.0), 1, Math.Max(1, baseRect.Right - cx));
        int ch = Math.Clamp((int)Math.Ceiling(baseRect.Height * h0 / 1000.0), 1, Math.Max(1, baseRect.Bottom - cy));

        var subRect = new PixelRect(cx, cy, cx + cw, cy + ch);
        return EncodeFrame(target, subRect, maxLongEdge: 1280, quality: 86, overlayGrid: overlayGrid, badges: null, maskRects: null, exactFrame: exact);
    }

    public ReplayStripResult? BuildReplayStrip(long sinceMs, int maxFrames = 3)
    {
        TouchActivity();
        maxFrames = Math.Clamp(maxFrames, 1, 4);
        long anchor = sinceMs > 0 ? sinceMs : (_epochMs > 0 ? _epochMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 5000);

        List<EventKeyframe> candidates;
        lock (_lock)
        {
            candidates = _events.Where(e => e.TimestampMs >= anchor).ToList();
        }

        // Always make sure we have at least the current frame if no event fired
        var latestHot = GetLatestHotFrame(allowCached: false);
        if (candidates.Count == 0)
        {
            var single = EncodeFrame(latestHot, NativeWin32.GetForegroundSummary().CropRect, maxLongEdge: 960, quality: 72, overlayGrid: false);
            return new ReplayStripResult(
                1,
                new[] { single.FrameId },
                new[] { Math.Max(0, single.TimestampMs - anchor) },
                single.ImageWidth,
                single.ImageHeight,
                single.MimeType,
                single.Base64Data,
                single.ByteLength
            );
        }

        // Select up to maxFrames: peak transient frames + final frame
        var selected = new List<EventKeyframe>();
        if (candidates.Count <= maxFrames)
        {
            selected.AddRange(candidates);
        }
        else
        {
            var last = candidates[^1];
            var peaks = candidates
                .Take(candidates.Count - 1)
                .OrderByDescending(c => c.MaxTileDiff + c.GlobalDiff)
                .Take(maxFrames - 1)
                .OrderBy(c => c.TimestampMs)
                .ToList();
            selected.AddRange(peaks);
            selected.Add(last);
        }

        int tileW = 480;
        int tileH = 300;
        int headerH = 26;
        int gap = 6;
        int totalW = selected.Count * tileW + (selected.Count - 1) * gap;
        int totalH = tileH + headerH;

        using var strip = new Bitmap(totalW, totalH, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(strip))
        {
            g.Clear(Color.FromArgb(20, 22, 28));
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            using var headerBrush = new SolidBrush(Color.FromArgb(30, 34, 44));
            using var textBrush = new SolidBrush(Color.FromArgb(230, 236, 245));
            using var font = new Font("Segoe UI", 9.5f, FontStyle.Bold);

            for (int i = 0; i < selected.Count; i++)
            {
                var item = selected[i];
                int ox = i * (tileW + gap);
                g.FillRectangle(headerBrush, ox, 0, tileW, headerH);
                double sec = Math.Max(0, (item.TimestampMs - anchor) / 1000.0);
                g.DrawString($"+{sec:F2}s · frame #{item.FrameId} (diff {item.MaxTileDiff * 100:0}%)", font, textBrush, ox + 8, 4);

                using var ms = new MemoryStream(item.JpegBytes);
                using var frameImg = Image.FromStream(ms);
                double fitScale = Math.Min((double)tileW / frameImg.Width, (double)tileH / frameImg.Height);
                int dw = Math.Max(1, (int)Math.Round(frameImg.Width * fitScale));
                int dh = Math.Max(1, (int)Math.Round(frameImg.Height * fitScale));
                int dx = ox + (tileW - dw) / 2;
                int dy = headerH + (tileH - dh) / 2;
                g.DrawImage(frameImg, dx, dy, dw, dh);
            }
        }

        byte[] jpeg = EncodeJpeg(strip, 74);
        return new ReplayStripResult(
            selected.Count,
            selected.Select(s => s.FrameId).ToArray(),
            selected.Select(s => Math.Max(0, s.TimestampMs - anchor)).ToArray(),
            totalW,
            totalH,
            "image/jpeg",
            Convert.ToBase64String(jpeg),
            jpeg.Length
        );
    }

    /// <summary>
    /// Exact OpenSky patchMatches algorithm (240x108 patch, L1 RGB delta > 84, 0.3% max tolerance capped at 320px),
    /// running directly on raw Hot Track BGRA pixels with zero Electron dependency.
    /// </summary>
    public (bool matches, string reason, int diffPixels, int limitPixels) PatchMatches(
        long oldFrameId,
        double x0To1000,
        double y0To1000,
        PixelRect? cropBounds)
    {
        var oldFrame = FindHotFrame(oldFrameId);
        if (oldFrame == null) return (false, "old_frame_evicted", 0, 0);

        var curFrame = CaptureFreshNow();
        if (oldFrame.Width != curFrame.Width || oldFrame.Height != curFrame.Height ||
            oldFrame.Monitor.Left != curFrame.Monitor.Left || oldFrame.Monitor.Top != curFrame.Monitor.Top)
        {
            return (false, "monitor_geometry_changed", 0, 0);
        }

        PixelRect baseRect = cropBounds.HasValue && !cropBounds.Value.IsEmpty
            ? cropBounds.Value.Intersect(curFrame.Monitor.Rect)
            : curFrame.Monitor.Rect;
        if (baseRect.IsEmpty) baseRect = curFrame.Monitor.Rect;

        int centerX = (baseRect.Left - curFrame.Monitor.Left) + (int)Math.Round(baseRect.Width * x0To1000 / 1000.0);
        int centerY = (baseRect.Top - curFrame.Monitor.Top) + (int)Math.Round(baseRect.Height * y0To1000 / 1000.0);

        int pw = Math.Min(240, curFrame.Width);
        int ph = Math.Min(108, curFrame.Height);
        int startX = Math.Clamp(centerX - pw / 2, 0, Math.Max(0, curFrame.Width - pw));
        int startY = Math.Clamp(centerY - ph / 2, 0, Math.Max(0, curFrame.Height - ph));

        int totalPixels = pw * ph;
        int limit = Math.Min(320, (int)Math.Ceiling(totalPixels * 0.003));
        int diff = 0;

        byte[] a = oldFrame.Bgra;
        byte[] b = curFrame.Bgra;
        int stride = curFrame.Width * 4;

        for (int y = startY; y < startY + ph; y++)
        {
            int row = y * stride + startX * 4;
            for (int x = 0; x < pw; x++)
            {
                int idx = row + x * 4;
                int delta = Math.Abs(a[idx] - b[idx]) +
                            Math.Abs(a[idx + 1] - b[idx + 1]) +
                            Math.Abs(a[idx + 2] - b[idx + 2]);
                if (delta > 84 && ++diff > limit)
                {
                    return (false, "patch_visual_changed", diff, limit);
                }
            }
        }
        return (true, "ok", diff, limit);
    }

    public SettleResult WaitUntilSettled(long baselineFrameId, int timeoutMs = 1400, int stableMs = 260)
    {
        TouchActivity();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long startEpoch;
        long epochHwnd;
        HotFrame? baseline;
        lock (_lock)
        {
            startEpoch = _epochMs > 0 ? _epochMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            epochHwnd = _epochHwndLong;
            baseline = baselineFrameId > 0 ? FindHotFrame(baselineFrameId) : _epochBaselineFrame;
        }

        bool sawChange = false;
        long lastChangeAt = sw.ElapsedMilliseconds;
        long peakFrameId = baselineFrameId;
        double peakTileDiff = 0;

        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            var fg = NativeWin32.GetForegroundSummary();
            var cur = CaptureAndStore(fg.Monitor, fg.CropRect, forceEvent: false);

            // Foreground window switch or recorded event frames after epoch immediately count as changed!
            int eventsSoFar;
            lock (_lock)
            {
                eventsSoFar = _events.Count(e => e.TimestampMs >= startEpoch);
            }

            if (epochHwnd != 0 && fg.HwndLong != epochHwnd)
            {
                if (!sawChange)
                {
                    sawChange = true;
                    lastChangeAt = sw.ElapsedMilliseconds;
                    peakFrameId = cur.Id;
                    peakTileDiff = Math.Max(peakTileDiff, 1.0);
                }
            }

            if (cur.MaxTileDiff >= TileDiffTrigger || cur.GlobalDiff >= GlobalDiffTrigger)
            {
                sawChange = true;
                lastChangeAt = sw.ElapsedMilliseconds;
                if (cur.MaxTileDiff >= peakTileDiff)
                {
                    peakTileDiff = cur.MaxTileDiff;
                    peakFrameId = cur.Id;
                }
            }
            else if (baseline != null && baseline.Width == cur.Width && baseline.Height == cur.Height)
            {
                var (gDiff, tDiff, _) = ComputeTileMaxDiff(baseline.Bgra, cur.Bgra, cur.Width, cur.Height);
                if (tDiff >= TileDiffTrigger || gDiff >= GlobalDiffTrigger)
                {
                    if (!sawChange) lastChangeAt = sw.ElapsedMilliseconds;
                    sawChange = true;
                    if (tDiff >= peakTileDiff)
                    {
                        peakTileDiff = tDiff;
                        peakFrameId = cur.Id;
                    }
                }
            }
            else if (eventsSoFar > 0 && !sawChange)
            {
                sawChange = true;
                lastChangeAt = sw.ElapsedMilliseconds;
                peakFrameId = cur.Id;
            }

            if (sawChange && sw.ElapsedMilliseconds - lastChangeAt >= stableMs)
            {
                break;
            }
            if (!sawChange && sw.ElapsedMilliseconds >= Math.Min(380, timeoutMs))
            {
                break;
            }

            Thread.Sleep(95);
        }

        int eventsCount;
        long latestId;
        lock (_lock)
        {
            eventsCount = _events.Count(e => e.TimestampMs >= startEpoch);
            latestId = _hot.Last?.Value.Id ?? baselineFrameId;
        }

        if (peakFrameId == 0) peakFrameId = latestId;
        return new SettleResult(
            sawChange,
            sawChange && (sw.ElapsedMilliseconds - lastChangeAt >= stableMs),
            latestId,
            peakFrameId,
            Math.Round(peakTileDiff, 4),
            eventsCount,
            sw.ElapsedMilliseconds
        );
    }

    private void CaptureLoop()
    {
        NativeWin32.EnablePerMonitorDpiV2();
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                long lastAct = Volatile.Read(ref _lastActivityMs);

                if (!_recordingActive || now - lastAct > IdleSleepTimeoutMs)
                {
                    if (_recordingActive)
                    {
                        // Auto-evict memory buffers when idle for privacy & zero idle RAM
                        Clear();
                    }
                    Thread.Sleep(250);
                    continue;
                }

                var fg = NativeWin32.GetForegroundSummary();
                if (!fg.SecureDesktop)
                {
                    CaptureAndStore(fg.Monitor, fg.CropRect, forceEvent: false);
                }

                Thread.Sleep(ActivePollIntervalMs);
            }
            catch
            {
                Thread.Sleep(300);
            }
        }
        ReleaseGdiSurface();
    }

    private readonly object _gdiLock = new();

    private HotFrame CaptureAndStore(MonitorSnapshot monitor, PixelRect cropRect, bool forceEvent)
    {
        byte[] bgra;
        bool allBlack;
        lock (_gdiLock)
        {
            (bgra, allBlack) = CaptureMonitorBgra(monitor);
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        double globalDiff = 0;
        double maxTileDiff = 0;
        PixelRect diffBounds = default;

        HotFrame? prev;
        lock (_lock)
        {
            prev = _hot.Last?.Value;
        }

        if (prev != null && prev.Width == monitor.Width && prev.Height == monitor.Height &&
            prev.Monitor.Left == monitor.Left && prev.Monitor.Top == monitor.Top)
        {
            (globalDiff, maxTileDiff, diffBounds) = ComputeTileMaxDiff(prev.Bgra, bgra, monitor.Width, monitor.Height);
        }
        else
        {
            globalDiff = 1.0;
            maxTileDiff = 1.0;
            diffBounds = monitor.Rect;
        }

        long id = Interlocked.Increment(ref _nextFrameId);
        var frame = new HotFrame
        {
            Id = id,
            TimestampMs = now,
            Monitor = monitor,
            Width = monitor.Width,
            Height = monitor.Height,
            Bgra = bgra,
            AllBlack = allBlack,
            GlobalDiff = globalDiff,
            MaxTileDiff = maxTileDiff,
            DiffBounds = diffBounds
        };

        bool pushEvent = forceEvent || prev == null || maxTileDiff >= TileDiffTrigger || globalDiff >= GlobalDiffTrigger;
        EventKeyframe? keyframe = null;
        if (pushEvent)
        {
            PixelRect effective = cropRect.Intersect(monitor.Rect);
            if (effective.IsEmpty) effective = monitor.Rect;
            int relX = effective.Left - monitor.Left;
            int relY = effective.Top - monitor.Top;
            double scale = Math.Min(1.0, 1024.0 / Math.Max(effective.Width, effective.Height));
            int dw = Math.Max(1, (int)Math.Round(effective.Width * scale));
            int dh = Math.Max(1, (int)Math.Round(effective.Height * scale));
            using var srcBmp = CreateBitmapFromBgraRegion(bgra, monitor.Width, monitor.Height, relX, relY, effective.Width, effective.Height);
            using var dstBmp = new Bitmap(dw, dh, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(dstBmp))
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(srcBmp, 0, 0, dw, dh);
            }
            keyframe = new EventKeyframe
            {
                FrameId = id,
                TimestampMs = now,
                Monitor = monitor,
                CropRect = effective,
                JpegBytes = EncodeJpeg(dstBmp, 72),
                GlobalDiff = globalDiff,
                MaxTileDiff = maxTileDiff
            };
        }

        lock (_lock)
        {
            _hot.AddLast(frame);
            while (_hot.Count > HotMaxFrames || (_hot.First != null && now - _hot.First.Value.TimestampMs > HotMaxAgeMs && _hot.Count > 1))
            {
                _hot.RemoveFirst();
            }

            if (keyframe != null)
            {
                _events.AddLast(keyframe);
                while (_events.Count > EventMaxFrames || (_events.First != null && now - _events.First.Value.TimestampMs > EventMaxAgeMs))
                {
                    _events.RemoveFirst();
                }
            }
        }

        return frame;
    }

    private (byte[] bgra, bool allBlack) CaptureMonitorBgra(MonitorSnapshot mon)
    {
        int w = Math.Max(1, mon.Width);
        int h = Math.Max(1, mon.Height);
        IntPtr screenDc = NativeWin32.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) throw new InvalidOperationException("GetDC failed.");
        try
        {
            EnsureGdiSurface(screenDc, w, h);
            IntPtr old = NativeWin32.SelectObject(_memDc, _dibBitmap);
            try
            {
                NativeWin32.BitBlt(_memDc, 0, 0, w, h, screenDc, mon.Left, mon.Top, NativeWin32.SRCCOPY | NativeWin32.CAPTUREBLT);
            }
            finally
            {
                NativeWin32.SelectObject(_memDc, old);
            }

            int bytes = w * h * 4;
            byte[] buffer = new byte[bytes];
            Marshal.Copy(_dibBits, buffer, 0, bytes);

            // Fast sample check for all-black screen (DRM / Secure Desktop)
            bool allBlack = true;
            int step = Math.Max(4, (w * h / 512) * 4);
            for (int i = 0; i < bytes; i += step)
            {
                if (buffer[i] > 2 || buffer[i + 1] > 2 || buffer[i + 2] > 2)
                {
                    allBlack = false;
                    break;
                }
            }
            return (buffer, allBlack);
        }
        finally
        {
            NativeWin32.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void EnsureGdiSurface(IntPtr screenDc, int w, int h)
    {
        if (_memDc != IntPtr.Zero && _dibBitmap != IntPtr.Zero && _dibW == w && _dibH == h)
            return;

        ReleaseGdiSurface();
        _memDc = NativeWin32.CreateCompatibleDC(screenDc);
        var bmi = new NativeWin32.BITMAPINFO
        {
            bmiHeader = new NativeWin32.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<NativeWin32.BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = NativeWin32.BI_RGB
            }
        };
        _dibBitmap = NativeWin32.CreateDIBSection(screenDc, ref bmi, NativeWin32.DIB_RGB_COLORS, out _dibBits, IntPtr.Zero, 0);
        if (_dibBitmap == IntPtr.Zero || _dibBits == IntPtr.Zero)
            throw new InvalidOperationException("CreateDIBSection failed.");
        _dibW = w;
        _dibH = h;
    }

    private void ReleaseGdiSurface()
    {
        if (_dibBitmap != IntPtr.Zero)
        {
            NativeWin32.DeleteObject(_dibBitmap);
            _dibBitmap = IntPtr.Zero;
            _dibBits = IntPtr.Zero;
        }
        if (_memDc != IntPtr.Zero)
        {
            NativeWin32.DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
        _dibW = 0;
        _dibH = 0;
    }

    /// <summary>
    /// 16x16 Tile-Max Diff so even a small 16x16 icon color change or tiny toast triggers a keyframe.
    /// </summary>
    public static (double globalRatio, double maxTileRatio, PixelRect diffBounds) ComputeTileMaxDiff(byte[] a, byte[] b, int w, int h)
    {
        const int tiles = 16;
        int tileW = Math.Max(1, (w + tiles - 1) / tiles);
        int tileH = Math.Max(1, (h + tiles - 1) / tiles);

        int[] tileChanged = new int[tiles * tiles];
        int[] tileTotal = new int[tiles * tiles];

        int totalSampled = 0;
        int totalChanged = 0;
        int minTx = tiles, minTy = tiles, maxTx = -1, maxTy = -1;

        int stride = w * 4;
        for (int y = 0; y < h; y += 2)
        {
            int ty = Math.Min(tiles - 1, y / tileH);
            int row = y * stride;
            for (int x = 0; x < w; x += 2)
            {
                int tx = Math.Min(tiles - 1, x / tileW);
                int tIdx = ty * tiles + tx;
                tileTotal[tIdx]++;
                totalSampled++;

                int idx = row + x * 4;
                int delta = Math.Abs(a[idx] - b[idx]) +
                            Math.Abs(a[idx + 1] - b[idx + 1]) +
                            Math.Abs(a[idx + 2] - b[idx + 2]);
                if (delta > 42)
                {
                    tileChanged[tIdx]++;
                    totalChanged++;
                }
            }
        }

        double maxTile = 0;
        for (int ty = 0; ty < tiles; ty++)
        {
            for (int tx = 0; tx < tiles; tx++)
            {
                int i = ty * tiles + tx;
                if (tileTotal[i] == 0) continue;
                double ratio = (double)tileChanged[i] / tileTotal[i];
                if (ratio > maxTile) maxTile = ratio;
                if (ratio >= 0.04)
                {
                    if (tx < minTx) minTx = tx;
                    if (ty < minTy) minTy = ty;
                    if (tx > maxTx) maxTx = tx;
                    if (ty > maxTy) maxTy = ty;
                }
            }
        }

        PixelRect bounds = maxTx >= minTx && maxTy >= minTy
            ? new PixelRect(minTx * tileW, minTy * tileH, Math.Min(w, (maxTx + 1) * tileW), Math.Min(h, (maxTy + 1) * tileH))
            : default;

        double global = totalSampled > 0 ? (double)totalChanged / totalSampled : 0;
        return (global, maxTile, bounds);
    }

    private static Bitmap CreateBitmapFromBgraRegion(byte[] bgra, int fullW, int fullH, int rx, int ry, int rw, int rh)
    {
        var bmp = new Bitmap(rw, rh, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, rw, rh), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            int srcStride = fullW * 4;
            int copyBytes = rw * 4;
            for (int y = 0; y < rh; y++)
            {
                int srcOffset = (ry + y) * srcStride + rx * 4;
                IntPtr dstRow = IntPtr.Add(data.Scan0, y * data.Stride);
                Marshal.Copy(bgra, srcOffset, dstRow, copyBytes);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }

    private static void DrawCoordinateGrid(Graphics g, int w, int h)
    {
        using var pen = new Pen(Color.FromArgb(48, 0, 180, 255), 1f);
        using var labelBg = new SolidBrush(Color.FromArgb(145, 16, 20, 28));
        using var labelFg = new SolidBrush(Color.FromArgb(225, 130, 220, 255));
        using var font = new Font("Consolas", 8f, FontStyle.Bold);

        for (int v = 100; v <= 900; v += 100)
        {
            int px = (int)Math.Round(w * v / 1000.0);
            int py = (int)Math.Round(h * v / 1000.0);
            g.DrawLine(pen, px, 0, px, h);
            g.DrawLine(pen, 0, py, w, py);

            if (v % 200 == 0)
            {
                string tag = v.ToString();
                g.FillRectangle(labelBg, px + 2, 2, 24, 13);
                g.DrawString(tag, font, labelFg, px + 2, 2);
                g.FillRectangle(labelBg, 2, py + 2, 24, 13);
                g.DrawString(tag, font, labelFg, 2, py + 2);
            }
        }
    }

    private static void DrawControlBadges(Graphics g, int w, int h, IReadOnlyList<BadgeOverlay> badges)
    {
        using var bg = new SolidBrush(Color.FromArgb(215, 220, 38, 38));
        using var border = new Pen(Color.White, 1f);
        using var fg = new SolidBrush(Color.White);
        using var font = new Font("Consolas", 8.5f, FontStyle.Bold);

        var placed = new List<(int x, int y)>();
        foreach (var b in badges.Take(48))
        {
            int x = Math.Clamp((int)Math.Round(w * b.X0To1000 / 1000.0) - 2, 2, Math.Max(2, w - 26));
            int y = Math.Clamp((int)Math.Round(h * b.Y0To1000 / 1000.0) - 2, 2, Math.Max(2, h - 18));
            if (placed.Any(p => Math.Abs(p.x - x) < 22 && Math.Abs(p.y - y) < 16)) continue;
            placed.Add((x, y));

            string text = b.Number.ToString();
            int bw = text.Length > 1 ? 22 : 16;
            int bh = 15;
            g.FillRectangle(bg, x, y, bw, bh);
            g.DrawRectangle(border, x, y, bw, bh);
            g.DrawString(text, font, fg, x + 2, y + 1);
        }
    }

    private byte[] EncodeJpeg(Bitmap bmp, int quality)
    {
        using var ms = new MemoryStream();
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)Math.Clamp(quality, 40, 95));
        bmp.Save(ms, _jpegCodec, ep);
        return ms.ToArray();
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _captureThread.Join(1000); } catch { }
        _cts.Dispose();
    }
}
