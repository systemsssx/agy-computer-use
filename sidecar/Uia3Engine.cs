using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Interop.UIAutomationClient;

namespace AgyDesktopSidecar;

public sealed record UiaControlItem(
    int Number,
    string Id,
    string Role,
    string Name,
    int X,
    int Y,
    int Left,
    int Top,
    int Width,
    int Height,
    double RawX,
    double RawY,
    double RawW,
    double RawH,
    string[] Patterns,
    string? State
);

public sealed record UiaSnapshotResult(
    string WindowToken,
    string HwndHex,
    bool IsDiff,
    int TotalCount,
    List<UiaControlItem> Controls,
    List<UiaControlItem> Added,
    List<string> RemovedIds,
    List<UiaControlItem> Changed,
    long ElapsedMs
);

public sealed record UiaActionResult(
    bool Ok,
    string Action,
    string? Message,
    bool ModalLikelyOpened = false,
    bool FallbackRecommended = false,
    string? NewState = null
);

/// <summary>
/// Dedicated MTA worker running native Windows COM UIA3 (CUIAutomation8).
/// Combines OpenSky's strict privacy & occlusion rules with Skydive-style silent patterns & incremental diffs.
/// </summary>
public sealed class Uia3Engine : IDisposable
{
    private const int MaxControls = 64;
    private const int MaxVisitedNodes = 700;
    private const int MaxDepth = 24;
    private const int WalkBudgetMs = 1400;

    // Exact OpenSky cleanName privacy filter from app/controls/map.js
    private static readonly Regex ControlCharsRegex = new(@"[\p{Cc}\p{Cf}]", RegexOptions.Compiled);
    private static readonly Regex SecretPrefixRegex = new(@"\b(?:sk-|gh[pousr]_|xox[baprs]-|bearer\b|otp\b)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SensitiveTextRegex = new(@"(?:@|://|www\.|\b(?:password|passcode|secret|token|api[ _-]?key|verification code)\b|[\w-]{26}|(?:\d[ -]?){6})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly BlockingCollection<Action> _mtaQueue = new();
    private readonly Thread _mtaThread;
    private readonly int _selfPid = Environment.ProcessId;

    private CUIAutomation8? _uia;
    private IUIAutomationTreeWalker? _walker;

    // Cached snapshot state for incremental diff + exact control re-verification
    private string _lastWindowToken = string.Empty;
    private IntPtr _lastHwnd = IntPtr.Zero;
    private int _lastPid = 0;
    private Dictionary<string, UiaControlItem> _lastControls = new();
    private Dictionary<string, IUIAutomationElement> _liveElements = new();

    public Uia3Engine()
    {
        _mtaThread = new Thread(MtaLoop)
        {
            IsBackground = true,
            Name = "AgyUia3MtaThread"
        };
        _mtaThread.SetApartmentState(ApartmentState.MTA);
        _mtaThread.Start();
    }

    private void MtaLoop()
    {
        NativeWin32.EnablePerMonitorDpiV2();
        try
        {
            _uia = new CUIAutomation8();
            _walker = _uia.ControlViewWalker;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sidecar/uia3] COM init error: {ex.Message}");
        }

        foreach (var work in _mtaQueue.GetConsumingEnumerable())
        {
            try { work(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[sidecar/uia3] worker error: {ex.Message}");
            }
        }
    }

    private Task<T> RunOnMta<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mtaQueue.Add(() =>
        {
            try { tcs.TrySetResult(func()); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });
        return tcs.Task;
    }

    public Task<UiaSnapshotResult> SnapshotAsync(WindowSummary fg, bool forceFullTree = false)
    {
        return RunOnMta(() => CaptureSnapshotInternal(fg, forceFullTree));
    }

    public Task<UiaActionResult> ActAsync(string controlId, string action, string? value, string? expectedWindowToken)
    {
        return RunOnMta(() => ActInternal(controlId, action, value, expectedWindowToken));
    }

    public Task<bool> MatchesControlAsync(string controlId, string expectedWindowToken)
    {
        return RunOnMta(() => MatchesInternal(controlId, expectedWindowToken));
    }

    private UiaSnapshotResult CaptureSnapshotInternal(WindowSummary fg, bool forceFullTree)
    {
        var sw = Stopwatch.StartNew();
        if (_uia == null || _walker == null || fg.HwndLong == 0 || fg.Minimized || fg.SecureDesktop)
        {
            return new UiaSnapshotResult(fg.WindowToken, fg.HwndHex, false, 0, new(), new(), new(), new(), sw.ElapsedMilliseconds);
        }

        IntPtr hwnd = new IntPtr(fg.HwndLong);
        if (fg.IsChromiumLike)
        {
            NativeWin32.WakeAccessibility(hwnd);
        }

        IUIAutomationElement root;
        try
        {
            root = _uia.ElementFromHandle(hwnd);
            if (root == null) return new UiaSnapshotResult(fg.WindowToken, fg.HwndHex, false, 0, new(), new(), new(), new(), sw.ElapsedMilliseconds);
        }
        catch
        {
            return new UiaSnapshotResult(fg.WindowToken, fg.HwndHex, false, 0, new(), new(), new(), new(), sw.ElapsedMilliseconds);
        }

        var cacheReq = BuildCacheRequest(_uia);
        var items = new List<UiaControlItem>();
        var liveMap = new Dictionary<string, IUIAutomationElement>();
        var seenIds = new HashSet<string>();

        int visited = 0;
        var crop = fg.CropRect;

        void Visit(IUIAutomationElement parent, int depth)
        {
            if (depth >= MaxDepth || visited >= MaxVisitedNodes || items.Count >= MaxControls || sw.ElapsedMilliseconds >= WalkBudgetMs)
                return;

            IUIAutomationElement? child;
            try { child = _walker.GetFirstChildElementBuildCache(parent, cacheReq); }
            catch { return; }

            while (child != null && visited < MaxVisitedNodes && items.Count < MaxControls && sw.ElapsedMilliseconds < WalkBudgetMs)
            {
                visited++;
                bool allowed = IsAllowed(child);
                if (allowed)
                {
                    var parsed = TryExtractControl(child, hwnd, fg.Pid, crop, items.Count + 1);
                    if (parsed != null && seenIds.Add(parsed.Id))
                    {
                        items.Add(parsed);
                        liveMap[parsed.Id] = child;
                    }
                    Visit(child, depth + 1);
                }

                try { child = _walker.GetNextSiblingElementBuildCache(child, cacheReq); }
                catch { break; }
            }
        }

        Visit(root, 0);

        // Compute incremental diff if same window and not forced full
        bool canDiff = !forceFullTree && _lastWindowToken == fg.WindowToken && _lastControls.Count > 0;
        var added = new List<UiaControlItem>();
        var removed = new List<string>();
        var changed = new List<UiaControlItem>();

        var nextMap = items.ToDictionary(i => i.Id, i => i);
        if (canDiff)
        {
            foreach (var it in items)
            {
                if (!_lastControls.TryGetValue(it.Id, out var prev))
                {
                    added.Add(it);
                }
                else if (prev.Name != it.Name || prev.State != it.State ||
                         Math.Abs(prev.X - it.X) > 4 || Math.Abs(prev.Y - it.Y) > 4)
                {
                    changed.Add(it);
                }
            }
            foreach (var prevId in _lastControls.Keys)
            {
                if (!nextMap.ContainsKey(prevId)) removed.Add(prevId);
            }
        }

        _lastWindowToken = fg.WindowToken;
        _lastHwnd = hwnd;
        _lastPid = fg.Pid;
        _lastControls = nextMap;
        _liveElements = liveMap;

        return new UiaSnapshotResult(
            fg.WindowToken,
            fg.HwndHex,
            canDiff,
            items.Count,
            items,
            added,
            removed,
            changed,
            sw.ElapsedMilliseconds
        );
    }

    private bool MatchesInternal(string controlId, string expectedWindowToken)
    {
        if (string.IsNullOrEmpty(controlId) || _lastWindowToken != expectedWindowToken) return false;
        if (!_liveElements.TryGetValue(controlId, out var el) || !_lastControls.TryGetValue(controlId, out var expected))
            return false;

        var fg = NativeWin32.GetForegroundSummary();
        if (fg.WindowToken != expectedWindowToken) return false;

        try
        {
            if (el.CurrentIsEnabled == 0 || el.CurrentIsOffscreen != 0 || el.CurrentIsPassword != 0) return false;
            var rect = el.CurrentBoundingRectangle;
            int w = rect.right - rect.left;
            int h = rect.bottom - rect.top;
            if (w < 2 || h < 2) return false;
            return Math.Abs(rect.left - expected.RawX) <= 4 &&
                   Math.Abs(rect.top - expected.RawY) <= 4 &&
                   Math.Abs(w - expected.RawW) <= 4 &&
                   Math.Abs(h - expected.RawH) <= 4;
        }
        catch
        {
            return false;
        }
    }

    private UiaActionResult ActInternal(string controlId, string action, string? value, string? expectedWindowToken)
    {
        if (_uia == null) return new UiaActionResult(false, action, "UIA3 not initialized.");
        var fg = NativeWin32.GetForegroundSummary();
        if (fg.Elevated)
            return new UiaActionResult(false, action, "Blocked by Windows UIPI: target window is running as Administrator.");
        if (fg.SecureDesktop)
            return new UiaActionResult(false, action, "Blocked: Windows secure desktop (UAC/lock screen) is active.");

        if (!string.IsNullOrEmpty(expectedWindowToken) && fg.WindowToken != expectedWindowToken)
            return new UiaActionResult(false, action, "Paused · The target window changed before action.");

        // Allow lookup by numeric badge "#3" or "3" as well as full controlId
        string resolvedId = controlId.Trim();
        if (resolvedId.StartsWith("#")) resolvedId = resolvedId[1..];
        if (int.TryParse(resolvedId, out int num))
        {
            var matchByNum = _lastControls.Values.FirstOrDefault(c => c.Number == num);
            if (matchByNum != null) resolvedId = matchByNum.Id;
        }

        if (!_liveElements.TryGetValue(resolvedId, out var el) || !_lastControls.TryGetValue(resolvedId, out var meta))
            return new UiaActionResult(false, action, "Paused · Control reference expired or not found. Run desktop_observe again.");

        // Re-verify control identity & unobstructed state immediately prior to firing
        try
        {
            if (el.CurrentIsEnabled == 0 || el.CurrentIsOffscreen != 0 || el.CurrentIsPassword != 0)
                return new UiaActionResult(false, action, "Paused · Control is disabled, offscreen, or password-protected.");
        }
        catch
        {
            return new UiaActionResult(false, action, "Paused · Control became stale. Run desktop_observe again.");
        }

        string act = action.Trim().ToLowerInvariant();
        try
        {
            switch (act)
            {
                case "invoke":
                {
                    var patObj = el.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId);
                    if (patObj is not IUIAutomationInvokePattern invokePat)
                        return new UiaActionResult(false, act, "Control does not support InvokePattern.", FallbackRecommended: true);

                    IntPtr beforeHwnd = NativeWin32.GetForegroundWindow();
                    // Run Invoke asynchronously with a 400ms timeout to guard against modal dialog deadlock!
                    var invokeTask = Task.Run(() => invokePat.Invoke());
                    bool finished = invokeTask.Wait(400);
                    if (!finished)
                    {
                        IntPtr afterHwnd = NativeWin32.GetForegroundWindow();
                        bool modalOpened = afterHwnd != beforeHwnd;
                        return new UiaActionResult(
                            true,
                            act,
                            modalOpened
                                ? "Invoked button; a modal dialog or new window opened (non-blocking return)."
                                : "Invoked button (app still processing after 400ms; inspect next frame, do not double-click).",
                            ModalLikelyOpened: modalOpened
                        );
                    }
                    if (invokeTask.IsFaulted)
                        return new UiaActionResult(false, act, invokeTask.Exception?.InnerException?.Message ?? "Invoke failed.", FallbackRecommended: true);

                    return new UiaActionResult(true, act, $"Silently invoked '{meta.Name}'.");
                }

                case "set_value":
                {
                    if (value == null) return new UiaActionResult(false, act, "Missing value for set_value.");
                    var patObj = el.GetCurrentPattern(UIA_PatternIds.UIA_ValuePatternId);
                    if (patObj is not IUIAutomationValuePattern valPat)
                        return new UiaActionResult(false, act, "Control does not support ValuePattern.", FallbackRecommended: true);
                    if (valPat.CurrentIsReadOnly != 0)
                        return new UiaActionResult(false, act, "Control is read-only.");

                    try { el.SetFocus(); } catch { }
                    valPat.SetValue(value);
                    Thread.Sleep(35);

                    // Verify readback (especially for React / Electron inputs that sometimes ignore UIA ValuePattern)
                    bool readbackOk = false;
                    try
                    {
                        string current = valPat.CurrentValue ?? string.Empty;
                        readbackOk = current == value || current.EndsWith(value, StringComparison.Ordinal);
                    }
                    catch { }

                    if (!readbackOk)
                    {
                        return new UiaActionResult(
                            false,
                            act,
                            "ValuePattern readback did not match (likely custom React/Electron input); fallback to clipboard paste recommended.",
                            FallbackRecommended: true
                        );
                    }

                    return new UiaActionResult(
                        true,
                        act,
                        fg.IsChromiumLike
                            ? $"Value set on '{meta.Name}' (Chromium input: verify submission state)."
                            : $"Silently set value on '{meta.Name}'."
                    );
                }

                case "toggle":
                {
                    var patObj = el.GetCurrentPattern(UIA_PatternIds.UIA_TogglePatternId);
                    if (patObj is not IUIAutomationTogglePattern togglePat)
                        return new UiaActionResult(false, act, "Control does not support TogglePattern.", FallbackRecommended: true);
                    togglePat.Toggle();
                    string nextState = togglePat.CurrentToggleState.ToString();
                    return new UiaActionResult(true, act, $"Silently toggled '{meta.Name}' -> {nextState}.", NewState: nextState);
                }

                case "select":
                {
                    var patObj = el.GetCurrentPattern(UIA_PatternIds.UIA_SelectionItemPatternId);
                    if (patObj is not IUIAutomationSelectionItemPattern selPat)
                        return new UiaActionResult(false, act, "Control does not support SelectionItemPattern.", FallbackRecommended: true);
                    selPat.Select();
                    return new UiaActionResult(true, act, $"Silently selected '{meta.Name}'.", NewState: "selected");
                }

                case "expand":
                case "collapse":
                {
                    var patObj = el.GetCurrentPattern(UIA_PatternIds.UIA_ExpandCollapsePatternId);
                    if (patObj is not IUIAutomationExpandCollapsePattern ecPat)
                        return new UiaActionResult(false, act, "Control does not support ExpandCollapsePattern.", FallbackRecommended: true);
                    if (act == "expand") ecPat.Expand();
                    else ecPat.Collapse();
                    string nextState = ecPat.CurrentExpandCollapseState.ToString();
                    return new UiaActionResult(true, act, $"Silently {act}ed '{meta.Name}' -> {nextState}.", NewState: nextState);
                }

                case "scroll_into_view":
                {
                    var patObj = el.GetCurrentPattern(UIA_PatternIds.UIA_ScrollItemPatternId);
                    if (patObj is not IUIAutomationScrollItemPattern scrollPat)
                        return new UiaActionResult(false, act, "Control does not support ScrollItemPattern.", FallbackRecommended: true);
                    scrollPat.ScrollIntoView();
                    return new UiaActionResult(true, act, $"Scrolled '{meta.Name}' into view.");
                }

                case "focus":
                {
                    el.SetFocus();
                    return new UiaActionResult(true, act, $"Focused '{meta.Name}'.");
                }

                default:
                    return new UiaActionResult(false, act, $"Unsupported UIA action '{action}'.");
            }
        }
        catch (Exception ex)
        {
            return new UiaActionResult(false, act, $"UIA action failed: {ex.Message}", FallbackRecommended: true);
        }
    }

    private static IUIAutomationCacheRequest BuildCacheRequest(CUIAutomation8 uia)
    {
        var req = uia.CreateCacheRequest();
        req.AddProperty(UIA_PropertyIds.UIA_ControlTypePropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_ProcessIdPropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsPasswordPropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsOffscreenPropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsEnabledPropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_NamePropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsInvokePatternAvailablePropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsValuePatternAvailablePropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsTogglePatternAvailablePropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsSelectionItemPatternAvailablePropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsExpandCollapsePatternAvailablePropertyId);
        req.AddProperty(UIA_PropertyIds.UIA_IsScrollItemPatternAvailablePropertyId);
        return req;
    }

    private bool IsAllowed(IUIAutomationElement el)
    {
        try
        {
            int pid = el.CachedProcessId;
            if (pid <= 0 || pid == _selfPid) return false;
            if (el.CachedIsEnabled == 0 || el.CachedIsPassword != 0 || el.CachedIsOffscreen != 0) return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private UiaControlItem? TryExtractControl(IUIAutomationElement el, IntPtr rootHwnd, int ownerPid, PixelRect crop, int number)
    {
        try
        {
            string? role = MapRole(el.CachedControlType);
            if (role == null) return null;

            var rect = el.CachedBoundingRectangle;
            int rw = rect.right - rect.left;
            int rh = rect.bottom - rect.top;
            if (rw < 4 || rh < 4 || crop.Width <= 0 || crop.Height <= 0) return null;
            if (rect.left < crop.Left - 2 || rect.top < crop.Top - 2 ||
                rect.right > crop.Right + 2 || rect.bottom > crop.Bottom + 2)
                return null;

            // Occlusion check via WindowFromPoint (same owner process or root window)
            int cx = rect.left + rw / 2;
            int cy = rect.top + rh / 2;
            IntPtr hitHwnd = NativeWin32.WindowFromPoint(new NativeWin32.POINT { X = cx, Y = cy });
            if (hitHwnd == IntPtr.Zero) return null;
            IntPtr hitRoot = NativeWin32.GetAncestor(hitHwnd, NativeWin32.GA_ROOT);
            if (hitRoot != rootHwnd)
            {
                NativeWin32.GetWindowThreadProcessId(hitRoot, out uint hitPid);
                if ((int)hitPid != ownerPid) return null;
            }

            string rawName = el.CachedName ?? string.Empty;
            string clean = CleanName(rawName);
            // Allow unnamed Edit controls with a role label so models can still target input boxes
            if (string.IsNullOrEmpty(clean))
            {
                if (role == "edit" || role == "combobox") clean = $"({role})";
                else return null;
            }

            var patterns = new List<string>();
            if (IsPropTrue(el, UIA_PropertyIds.UIA_IsInvokePatternAvailablePropertyId)) patterns.Add("invoke");
            if (role == "edit" || role == "combobox")
            {
                if (IsPropTrue(el, UIA_PropertyIds.UIA_IsValuePatternAvailablePropertyId)) patterns.Add("set_value");
            }
            if (IsPropTrue(el, UIA_PropertyIds.UIA_IsTogglePatternAvailablePropertyId))
            {
                patterns.Add("toggle");
                if (role == "button") role = "switch";
            }
            if (IsPropTrue(el, UIA_PropertyIds.UIA_IsSelectionItemPatternAvailablePropertyId)) patterns.Add("select");
            if (IsPropTrue(el, UIA_PropertyIds.UIA_IsExpandCollapsePatternAvailablePropertyId)) patterns.Add("expand");
            if (IsPropTrue(el, UIA_PropertyIds.UIA_IsScrollItemPatternAvailablePropertyId)) patterns.Add("scroll_into_view");

            if (patterns.Count == 0 && role != "edit" && role != "link")
                return null;

            string? state = ReadSafeState(el, patterns);
            string id = ComputeElementId(el, ownerPid, role, clean, rect.left, rect.top);

            int normLeft = Math.Clamp((int)Math.Round((rect.left - crop.Left) * 1000.0 / crop.Width), 0, 1000);
            int normTop = Math.Clamp((int)Math.Round((rect.top - crop.Top) * 1000.0 / crop.Height), 0, 1000);
            int normW = Math.Clamp((int)Math.Round(rw * 1000.0 / crop.Width), 1, 1000);
            int normH = Math.Clamp((int)Math.Round(rh * 1000.0 / crop.Height), 1, 1000);
            int normX = Math.Clamp((int)Math.Round((cx - crop.Left) * 1000.0 / crop.Width), 0, 1000);
            int normY = Math.Clamp((int)Math.Round((cy - crop.Top) * 1000.0 / crop.Height), 0, 1000);

            return new UiaControlItem(
                number, id, role, clean,
                normX, normY, normLeft, normTop, normW, normH,
                rect.left, rect.top, rw, rh,
                patterns.ToArray(), state
            );
        }
        catch
        {
            return null;
        }
    }

    private static bool IsPropTrue(IUIAutomationElement el, int propId)
    {
        try
        {
            object? val = el.GetCachedPropertyValue(propId);
            return val is bool b && b;
        }
        catch { return false; }
    }

    private static string? ReadSafeState(IUIAutomationElement el, List<string> patterns)
    {
        try
        {
            if (patterns.Contains("toggle"))
            {
                if (el.GetCurrentPattern(UIA_PatternIds.UIA_TogglePatternId) is IUIAutomationTogglePattern tp)
                    return tp.CurrentToggleState.ToString().ToLowerInvariant();
            }
            if (patterns.Contains("select"))
            {
                if (el.GetCurrentPattern(UIA_PatternIds.UIA_SelectionItemPatternId) is IUIAutomationSelectionItemPattern sp)
                    return sp.CurrentIsSelected != 0 ? "selected" : null;
            }
            if (patterns.Contains("expand"))
            {
                if (el.GetCurrentPattern(UIA_PatternIds.UIA_ExpandCollapsePatternId) is IUIAutomationExpandCollapsePattern ep)
                    return ep.CurrentExpandCollapseState.ToString().ToLowerInvariant();
            }
        }
        catch { }
        return null;
    }

    private static string ComputeElementId(IUIAutomationElement el, int pid, string role, string name, int left, int top)
    {
        string raw;
        try
        {
            Array? rtid = el.GetRuntimeId();
            if (rtid != null && rtid.Length > 0)
            {
                var parts = new string[rtid.Length];
                for (int i = 0; i < rtid.Length; i++) parts[i] = rtid.GetValue(i)?.ToString() ?? "0";
                raw = $"{pid}:{string.Join(".", parts)}";
            }
            else
            {
                raw = $"{pid}:{role}:{name}:{left}:{top}";
            }
        }
        catch
        {
            raw = $"{pid}:{role}:{name}:{left}:{top}";
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant()[..24];
    }

    private static string? MapRole(int controlType) => controlType switch
    {
        UIA_ControlTypeIds.UIA_ButtonControlTypeId => "button",
        UIA_ControlTypeIds.UIA_HyperlinkControlTypeId => "link",
        UIA_ControlTypeIds.UIA_CheckBoxControlTypeId => "checkbox",
        UIA_ControlTypeIds.UIA_TabItemControlTypeId => "tab",
        UIA_ControlTypeIds.UIA_RadioButtonControlTypeId => "radio",
        UIA_ControlTypeIds.UIA_MenuItemControlTypeId => "menuitem",
        UIA_ControlTypeIds.UIA_EditControlTypeId => "edit",
        UIA_ControlTypeIds.UIA_ComboBoxControlTypeId => "combobox",
        UIA_ControlTypeIds.UIA_ListItemControlTypeId => "listitem",
        UIA_ControlTypeIds.UIA_TreeItemControlTypeId => "treeitem",
        _ => null
    };

    public static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 96) return string.Empty;
        if (ControlCharsRegex.IsMatch(name)) return string.Empty;
        if (SecretPrefixRegex.IsMatch(name)) return string.Empty;
        if (SensitiveTextRegex.IsMatch(name)) return string.Empty;
        return Regex.Replace(name.Trim(), @"\s+", " ");
    }

    public void Dispose()
    {
        _mtaQueue.CompleteAdding();
        try { _mtaThread.Join(500); } catch { }
        _mtaQueue.Dispose();
    }
}
