using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace Prism;

internal sealed record ComputerResult(string Output, string Info);

internal sealed class ComputerNode {
    public int Id;
    public string RuntimeKey = "", Role = "?", Name = "", Value = "", AutomationId = "", ClassName = "";
    public Rect Bounds; public bool HasBounds, Enabled = true, Focused, Offscreen;
    public bool Invoke, ToggleAvail, ToggleKnown, ToggleOn, ValueAvail, ValueReadOnly, SelectionItemAvail,
        ExpandAvail, ExpandKnown, Expanded, ScrollAvail, RangeAvail, RangeKnown, TextAvail;
    public double RangeValue;
    public AutomationElement Element = null!;

    public bool Actionable => Invoke || ToggleAvail || SelectionItemAvail || ExpandAvail || RangeAvail || ValueAvail && !ValueReadOnly;

    public ComputerNode Copy() => (ComputerNode)MemberwiseClone();

    public string Core(bool bounds) {
        var s = new StringBuilder(Role);
        if (Name.Length > 0) s.Append(" \"").Append(Name).Append('"');
        if (Value.Length > 0 && Value != Name) s.Append(" value=\"").Append(Value).Append('"');
        var acts = new List<string>();
        if (Invoke) acts.Add("invoke");
        if (ToggleAvail) acts.Add(ToggleKnown ? (ToggleOn ? "toggle:on" : "toggle:off") : "toggle");
        if (ValueAvail && !ValueReadOnly) acts.Add("value");
        if (SelectionItemAvail) acts.Add("select");
        if (ExpandAvail) acts.Add(ExpandKnown ? (Expanded ? "expand:expanded" : "expand:collapsed") : "expand");
        if (RangeAvail) acts.Add(RangeKnown ? $"range:{RangeValue:0.##}" : "range");
        if (ScrollAvail) acts.Add("scroll");
        if (TextAvail) acts.Add("text");
        if (acts.Count > 0) s.Append(" [").Append(string.Join(",", acts)).Append(']');
        if (Focused) s.Append(" focus");
        if (!Enabled) s.Append(" disabled");
        if (bounds && HasBounds) s.Append(" @").Append((int)Math.Round(Bounds.X + Bounds.Width / 2)).Append(',').Append((int)Math.Round(Bounds.Y + Bounds.Height / 2));
        return s.ToString();
    }
}

internal sealed class RawSnapshot {
    public IntPtr Hwnd; public uint Pid; public string App = "", Title = "";
    public List<(ComputerNode Node, int Depth)> Entries = new();
    public bool Truncated;
    public string Signature() {
        var s = new StringBuilder();
        s.Append(Hwnd.ToInt64()).Append('|').Append(Title).Append('|');
        foreach (var (n, d) in Entries) s.Append(n.RuntimeKey).Append(':').Append(d).Append(':').Append(n.Core(false)).Append('\n');
        return s.ToString();
    }
}

internal sealed class ComputerSnapshot {
    public long Version; public IntPtr Hwnd; public uint Pid; public string App = "", Title = "";
    public List<(ComputerNode Node, int Depth)> Entries = new();
    public Dictionary<int, ComputerNode> ById = new();
    public Dictionary<string, ComputerNode> ByRuntime = new();
    public ComputerNode? Focus; public bool Truncated;

    public string Header => $"Window: {App} \"{Title}\" (pid {Pid})" + (Focus != null ? $" · focus: e{Focus.Id} {Focus.Core(false)}" : " · focus: none");

    public string Full(bool bounds) {
        var s = new StringBuilder(Header);
        if (Entries.Count == 0) { s.Append("\n(no accessible controls found in this window)"); return s.ToString(); }
        foreach (var (n, d) in Entries) s.Append('\n').Append(' ', Math.Min(d, 12) * 2).Append('e').Append(n.Id).Append(' ').Append(n.Core(bounds));
        if (Truncated) s.Append("\n…(tree truncated at ").Append(Entries.Count).Append(" nodes; narrow the task or raise max_nodes up to 400)");
        return s.ToString();
    }

    public string RawSignature = "";
    public string Signature() => RawSignature;

    public string Diff(ComputerSnapshot? prev, bool bounds) {
        if (prev == null || prev.Hwnd != Hwnd) return Full(bounds);
        var lines = new List<string>();
        foreach (var (n, _) in Entries) {
            if (!prev.ByRuntime.TryGetValue(n.RuntimeKey, out var old)) lines.Add($"+ e{n.Id} {n.Core(bounds)}");
            else if (old.Core(false) != n.Core(false)) lines.Add($"~ e{n.Id} {n.Core(bounds)}");
        }
        foreach (var (n, _) in prev.Entries)
            if (!ByRuntime.ContainsKey(n.RuntimeKey)) lines.Add($"- e{n.Id} {n.Core(false)}");
        var s = new StringBuilder(Header);
        if (lines.Count == 0) { s.Append("\n(no UI changes)"); return s.ToString(); }
        const int limit = 80;
        foreach (var line in lines.Take(limit)) s.Append('\n').Append(line);
        if (lines.Count > limit) s.Append("\n…(+").Append(lines.Count - limit).Append(" more changes)");
        return s.ToString();
    }
}

/// <summary>
/// Screen reader / operator built on Windows UI Automation. The model works from
/// the structured control tree (roles, names, values, states, ids) and never needs
/// screenshots. Element ids stay stable while a control remains in the tree.
/// </summary>
// One engine per assistant reply. Never reuse an observed window or a
// numbered element in another conversation or after revoking computer use.
internal sealed class ComputerEngine {
    internal Func<List<VisibleWindow>> Windows {get;init;} = ()=>ComputerInput.Windows(Environment.ProcessId);
    internal Func<IntPtr,bool> IsVisible {get;init;} = ComputerInput.IsAlive;
    public const int DefaultDepth = 10, DefaultNodes = 220;
    readonly object Gate = new();
    readonly Dictionary<string, int> Ids = new();
    ComputerSnapshot? current;
    static int nextId;
    long version;
    CancellationToken cancellation;

    public ComputerResult Run(Func<ComputerResult> action,CancellationToken ct) {
        lock(Gate) {
            ct.ThrowIfCancellationRequested();
            cancellation=ct;
            try { return action(); }
            finally { cancellation=default; }
        }
    }

    void Pause(int ms) {
        if(!cancellation.CanBeCanceled) Thread.Sleep(ms);
        else if(cancellation.WaitHandle.WaitOne(ms)) cancellation.ThrowIfCancellationRequested();
    }

    public string Describe(string id) {
        if(current==null)return "";
        string label=current.App+" · "+current.Title;
        if(id.Length>0){
            var node=Resolve(id);
            label+=" · "+node.Role+" "+node.Name;
        }
        return label+" — ";
    }

    [ThreadStatic] static CacheRequest? cache;

    static CacheRequest Cache() {
        if (cache != null) return cache;
        var c = new CacheRequest {
            TreeScope = TreeScope.Subtree,
            TreeFilter = Automation.ControlViewCondition,
            AutomationElementMode = AutomationElementMode.Full
        };
        AutomationProperty[] props = {
            AutomationElement.NameProperty, AutomationElement.AutomationIdProperty, AutomationElement.ControlTypeProperty,
            AutomationElement.BoundingRectangleProperty, AutomationElement.IsEnabledProperty, AutomationElement.IsOffscreenProperty,
            AutomationElement.HasKeyboardFocusProperty, AutomationElement.ClassNameProperty, AutomationElement.IsPasswordProperty,
            AutomationElement.IsInvokePatternAvailableProperty, AutomationElement.IsTogglePatternAvailableProperty,
            AutomationElement.IsValuePatternAvailableProperty, AutomationElement.IsSelectionItemPatternAvailableProperty,
            AutomationElement.IsExpandCollapsePatternAvailableProperty, AutomationElement.IsScrollPatternAvailableProperty,
            AutomationElement.IsRangeValuePatternAvailableProperty, AutomationElement.IsTextPatternAvailableProperty,
            ValuePattern.ValueProperty, ValuePattern.IsReadOnlyProperty, TogglePattern.ToggleStateProperty,
            ExpandCollapsePattern.ExpandCollapseStateProperty, RangeValuePattern.ValueProperty
        };
        foreach (var p in props) c.Add(p);
        return cache = c;
    }

    static object? Cached(AutomationElement e, AutomationProperty p) {
        try { return e.GetCachedPropertyValue(p, true); } catch { return null; }
    }
    static bool Flag(AutomationElement e, AutomationProperty p) => Cached(e, p) is true;

    static string Clean(string? text, int max) {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\t', ' ');
        var s = new StringBuilder(Math.Min(text.Length, max + 1));
        bool space = false;
        foreach (char ch in text) {
            if (ch == '\n') { if (s.Length > 0) s.Append("⏎"); space = false; continue; }
            if (char.IsControl(ch)) continue;
            if (ch == ' ') { if (space) continue; space = true; } else space = false;
            s.Append(ch);
            if (s.Length >= max) { s.Append('…'); break; }
        }
        return s.ToString().Trim();
    }

    static ComputerNode Read(AutomationElement e) {
        var n = new ComputerNode { Element = e };
        try { n.RuntimeKey = string.Join(".", e.GetRuntimeId()); } catch { n.RuntimeKey = "rk:" + Guid.NewGuid().ToString("N"); }
        n.Role = Cached(e, AutomationElement.ControlTypeProperty) is ControlType ct ? ct.ProgrammaticName.Replace("ControlType.", "") : "?";
        n.Name = Clean(Cached(e, AutomationElement.NameProperty) as string, 100);
        n.AutomationId = Clean(Cached(e, AutomationElement.AutomationIdProperty) as string, 60);
        n.ClassName = Clean(Cached(e, AutomationElement.ClassNameProperty) as string, 60);
        if (Cached(e, AutomationElement.BoundingRectangleProperty) is Rect r && !r.IsEmpty && double.IsFinite(r.X) && double.IsFinite(r.Y) && double.IsFinite(r.Width) && double.IsFinite(r.Height) && r.Width > 0 && r.Height > 0 && Math.Abs(r.X) < 100000 && Math.Abs(r.Y) < 100000) {
            n.Bounds = r; n.HasBounds = true;
        }
        n.Enabled = Cached(e, AutomationElement.IsEnabledProperty) is not bool en || en;
        n.Focused = Flag(e, AutomationElement.HasKeyboardFocusProperty);
        bool off = Flag(e, AutomationElement.IsOffscreenProperty);
        n.Offscreen = off || !n.HasBounds;
        n.Invoke = Flag(e, AutomationElement.IsInvokePatternAvailableProperty);
        n.ToggleAvail = Flag(e, AutomationElement.IsTogglePatternAvailableProperty);
        n.ValueAvail = Flag(e, AutomationElement.IsValuePatternAvailableProperty);
        n.SelectionItemAvail = Flag(e, AutomationElement.IsSelectionItemPatternAvailableProperty);
        n.ExpandAvail = Flag(e, AutomationElement.IsExpandCollapsePatternAvailableProperty);
        n.ScrollAvail = Flag(e, AutomationElement.IsScrollPatternAvailableProperty);
        n.RangeAvail = Flag(e, AutomationElement.IsRangeValuePatternAvailableProperty);
        n.TextAvail = Flag(e, AutomationElement.IsTextPatternAvailableProperty);
        if (n.ToggleAvail && Cached(e, TogglePattern.ToggleStateProperty) is ToggleState ts) { n.ToggleKnown = true; n.ToggleOn = ts == ToggleState.On; }
        if (n.ExpandAvail && Cached(e, ExpandCollapsePattern.ExpandCollapseStateProperty) is ExpandCollapseState ecs) { n.ExpandKnown = true; n.Expanded = ecs is ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded; }
        if (n.RangeAvail && Cached(e, RangeValuePattern.ValueProperty) is double rv) { n.RangeKnown = true; n.RangeValue = rv; }
        if (n.ValueAvail && !Flag(e,AutomationElement.IsPasswordProperty)) {
            n.ValueReadOnly = Cached(e, ValuePattern.IsReadOnlyProperty) is true;
            if (Cached(e, ValuePattern.ValueProperty) is string v) n.Value = Clean(v, 260);
        }
        return n;
    }

    RawSnapshot Grab(VisibleWindow win, int maxDepth, int maxNodes) {
        EnsureTarget(win);
        var hwnd=win.Handle;
        var raw = new RawSnapshot { Hwnd=hwnd, Pid=win.Pid, App=win.App, Title=win.Title };
        AutomationElement cachedRoot;
        try {
            var root = AutomationElement.FromHandle(hwnd);
            cachedRoot = root.GetUpdatedCache(Cache());
        } catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) {
            return raw;
        }
        var entries = raw.Entries;
        void Visit(AutomationElement el, int depth, int outDepth) {
            cancellation.ThrowIfCancellationRequested();
            if (entries.Count >= maxNodes) { raw.Truncated = true; return; }
            var node = Read(el);
            var kids = new List<AutomationElement>();
            if (depth < maxDepth) {
                try { AutomationElementCollection children = el.CachedChildren; if (children != null) foreach (AutomationElement k in children) if (k != null) kids.Add(k); } catch { }
            } else {
                try { AutomationElementCollection children = el.CachedChildren; if (children != null && children.Count > 0) raw.Truncated = true; } catch { }
            }
            int start = entries.Count;
            if (!Flag(el, AutomationElement.IsPasswordProperty)) {
                foreach (var k in kids) {
                    if (entries.Count >= maxNodes) {raw.Truncated=true;break;}
                    Visit(k, depth + 1, outDepth + 1);
                }
            }
            bool hasKids = entries.Count > start;
            bool structural = node.Role is "Pane" or "Group" or "Custom" or "TitleBar" or "List" or "Tree" or "Table" or "DataGrid" or "Tab" or "MenuBar" or "ToolBar" or "Header";
            bool valuable = node.Name.Length > 0 || node.Value.Length > 0 || node.Focused || node.Actionable;
            bool keep = depth == 0;
            if (!keep) {
                if (structural) {
                    keep = node.Name.Length > 0 && !node.Offscreen;
                    if (node.Offscreen && hasKids) keep = false; // flatten popup containers
                } else if (node.Offscreen) {
                    keep = false; // flatten offscreen containers, drop offscreen leaves
                } else {
                    keep = valuable || hasKids;
                    if (!valuable && !hasKids) keep = false;
                    // keep onscreen containers (lists, panes with names, etc.)
                }
                if (node.Role == "Text" && node.Name.Length == 0 && node.Value.Length == 0) keep = false;
            }
            bool insert = keep && entries.Count < maxNodes;
            if (keep && !insert) raw.Truncated = true;
            if (insert) {
                entries.Insert(start, (node, outDepth));
            } else {
                // Flatten: children move up to this node's output depth.
                for (int i = start; i < entries.Count; i++) entries[i] = (entries[i].Node, entries[i].Depth - 1);
            }
        }
        Visit(cachedRoot, 0, 0);
        EnsureTarget(win);
        return raw;
    }

    ComputerSnapshot Commit(RawSnapshot raw) {
        var snap = new ComputerSnapshot { Version = ++version, Hwnd = raw.Hwnd, Pid = raw.Pid, App = raw.App, Title = raw.Title, Truncated = raw.Truncated, RawSignature = raw.Signature() };
        if(current?.Hwnd!=raw.Hwnd||current.Pid!=raw.Pid)Ids.Clear();
        var next = new Dictionary<string, int>();
        foreach (var (r, depth) in raw.Entries) {
            if (!next.TryGetValue(r.RuntimeKey, out int id)) {
                id = Ids.TryGetValue(r.RuntimeKey, out int old) ? old : Interlocked.Increment(ref nextId);
                next[r.RuntimeKey] = id;
            }
            var n = r.Copy(); n.Id = id;
            snap.Entries.Add((n, depth));
            snap.ById[id] = n;
            snap.ByRuntime[n.RuntimeKey] = n;
        }
        Ids.Clear();
        foreach (var kv in next) Ids[kv.Key] = kv.Value;
        ComputerNode? focus = null; int score = -1;
        foreach (var (n, d) in snap.Entries) {
            if (!n.Focused) continue;
            int s = d * 2 + (n.Role is "Edit" or "Document" or "ComboBox" or "Button" or "MenuItem" or "ListItem" or "TreeItem" or "TabItem" or "CheckBox" or "RadioButton" or "Hyperlink" ? 3 : 0) + (n.Name.Length > 0 ? 1 : 0) + (n.Actionable ? 1 : 0);
            if (s >= score) { score = s; focus = n; }
        }
        snap.Focus = focus;
        current = snap;
        return snap;
    }

    VisibleWindow? FindWindow(IntPtr hwnd) {
        if (hwnd == IntPtr.Zero) return null;
        return Windows().FirstOrDefault(w => w.Handle == hwnd);
    }

    VisibleWindow? ResolveWindow(string? query, bool allowMinimized = false) {
        var windows = Windows();
        if (!string.IsNullOrWhiteSpace(query)) {
            var q = query.Trim();
            var exact = windows.Where(w=>w.Title.Equals(q,StringComparison.OrdinalIgnoreCase)).ToArray();
            var matches = exact.Length>0?exact:windows.Where(w => w.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || w.App.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
            if(matches.Length>1)throw new InvalidOperationException(T("多个窗口匹配，请指定完整窗口标题。","Multiple windows match. Specify the exact title."));
            var hit = matches.FirstOrDefault();
            if (hit == null)throw new InvalidOperationException(T("未找到匹配的窗口，请先查看窗口列表。","No matching window. Check the window list first."));
            return hit;
        }
        var fg = ComputerInput.Foreground;
        var f = windows.FirstOrDefault(w => w.Handle == fg && !w.Minimized);
        if (f != null) return f;
        return current==null?null:windows.FirstOrDefault(w=>w.Handle==current.Hwnd&&w.Pid==current.Pid&&(allowMinimized||!w.Minimized));
    }

    VisibleWindow RequireWindow() {
        cancellation.ThrowIfCancellationRequested();
        if(current==null)throw new InvalidOperationException(T("还没有读取窗口。请先调用 computer_tree。","Call computer_tree first."));
        var w=FindWindow(current.Hwnd);
        if(w==null||w.Pid!=current.Pid)throw new InvalidOperationException(T("目标窗口已变化，请重新读取。","The target window changed. Call computer_tree again."));
        return w;
    }

    ComputerNode Resolve(string? id) {
        var raw = (id ?? "").Trim();
        if (raw.Length > 1 && (raw[0] is 'e' or 'E' or '#')) raw = raw[1..];
        if (!int.TryParse(raw, out int n) || current == null || !current.ById.TryGetValue(n, out var node))
            throw new InvalidOperationException(T($"元素编号 {id} 不在最新界面中。请调用 computer_tree 重新读取界面，并使用新的编号。", $"Element id {id} is not in the latest UI tree. Call computer_tree and use a fresh id."));
        return node;
    }

    static InvalidOperationException ChangedTarget()=>new(T("目标窗口或控件已变化，请重新读取界面。","The target changed. Read the UI tree again."));

    void EnsureTarget(VisibleWindow win, bool foreground=false) {
        cancellation.ThrowIfCancellationRequested();
        if (!IsVisible(win.Handle) || Win32.PidOf(win.Handle)!=win.Pid ||
            (foreground && ComputerInput.Foreground!=win.Handle)) throw ChangedTarget();
    }

    void CheckPoint(VisibleWindow win,int x,int y) {
        EnsureTarget(win,true);
        if(!ComputerInput.InVirtualScreen(x,y)||ComputerInput.RootWindowAt(x,y)!=win.Handle)throw ChangedTarget();
    }

    void CheckNode(ComputerNode node, VisibleWindow win) {
        EnsureTarget(win);
        try {
            var live=node.Element.Current;
            if(!live.IsEnabled||live.IsOffscreen||string.Join(".",node.Element.GetRuntimeId())!=node.RuntimeKey||
                Clean(live.Name,100)!=node.Name)throw ChangedTarget();
        }catch(ElementNotAvailableException){throw ChangedTarget();}
    }

    (int x,int y) CenterOf(ComputerNode node, VisibleWindow win) {
        CheckNode(node,win);
        var rect=node.Element.Current.BoundingRectangle;
        if (rect.IsEmpty || rect.Width<=0 || rect.Height<=0)throw ChangedTarget();
        int x=(int)Math.Round(rect.X+rect.Width/2),y=(int)Math.Round(rect.Y+rect.Height/2);
        CheckPoint(win,x,y);
        return (x,y);
    }

    void MustForeground(VisibleWindow win) {
        EnsureTarget(win);
        if (!ComputerInput.EnsureForeground(win.Handle))
            throw new InvalidOperationException(T("无法将目标窗口切换到前台。", "Could not bring the target window to the foreground."));
        Pause(40);
        EnsureTarget(win,true);
    }

    // Never use an unrelated foreground window as the result of an action.
    ComputerSnapshot ObserveAfter(ComputerSnapshot? before, VisibleWindow target, int waitMs) {
        waitMs = Math.Clamp(waitMs, 0, 5000);
        RawSnapshot? Get() {
            cancellation.ThrowIfCancellationRequested();
            var fg=ComputerInput.Foreground;
            var w=fg!=target.Handle&&FindWindow(fg) is {} dialog&&dialog.Pid==target.Pid?dialog:FindWindow(target.Handle);
            return w==null||w.Pid!=target.Pid?null:Grab(w,DefaultDepth,DefaultNodes);
        }
        string baseSig = before?.Signature() ?? "";
        var sw = Stopwatch.StartNew();
        var raw = Get();
        bool changed = raw != null && raw.Signature() != baseSig;
        while (!changed && sw.ElapsedMilliseconds < waitMs) {
            Pause(70);
            raw = Get();
            if (raw == null) break;
            changed = raw.Signature() != baseSig;
        }
        if (raw == null) throw new InvalidOperationException(T("窗口已关闭，无法读取界面。", "The window closed; no UI is available."));
        if (changed) {
            string last = raw.Signature();
            for (int i = 0; i < 4; i++) {
                Pause(i == 0 ? 150 : 110);
                var next = Get();
                if (next == null) break;
                bool stable = next.Signature() == last;
                raw = next; last = raw.Signature();
                if (stable) break;
            }
        }
        return Commit(raw);
    }

    // ---------- Observation ----------

    public string Tree(string? window, bool full, int? maxDepth, int? maxNodes, bool bounds) {
        lock (Gate) {
            var w = ResolveWindow(window);
            if (w == null) return "No controllable window is available. The foreground window belongs to Prism, or no other visible window exists. Use computer_window with action \"list\" or \"open\".";
            int depth = Math.Clamp(maxDepth ?? DefaultDepth, 2, 14), nodes = Math.Clamp(maxNodes ?? DefaultNodes, 20, 400);
            var prev = current;
            var raw = Grab(w, depth, nodes);
            var snap = Commit(raw);
            bool showFull = full || prev == null || prev.Hwnd != snap.Hwnd;
            return showFull || bounds ? snap.Full(bounds) : snap.Diff(prev, bounds);
        }
    }

    // ---------- Actions ----------

    public ComputerResult Click(string target, bool dbl, string button) {
        lock (Gate) {
            var node = Resolve(target);
            var before = current!;
            var w = RequireWindow();
            CheckNode(node,w);
            string how = dbl ? "double click" : button == "right" ? "right click" : "mouse click";
            bool physical = dbl || button == "right";
            if (!physical) {
                try {
                    if (node.Invoke) {
                        ((InvokePattern)node.Element.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); how = "invoke";
                    } else if (node.ToggleAvail) {
                        ((TogglePattern)node.Element.GetCurrentPattern(TogglePattern.Pattern)).Toggle(); how = "toggle";
                    } else if (node.SelectionItemAvail) {
                        ((SelectionItemPattern)node.Element.GetCurrentPattern(SelectionItemPattern.Pattern)).Select(); how = "select";
                    } else if (node.ExpandAvail) {
                        var p = (ExpandCollapsePattern)node.Element.GetCurrentPattern(ExpandCollapsePattern.Pattern);
                        var st = p.Current.ExpandCollapseState;
                        if (st is ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded) { p.Collapse(); how = "collapse"; }
                        else { p.Expand(); how = "expand"; }
                    } else physical = true;
                } catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or NotSupportedException) {
                    // Retrying a failed invoke at cached screen coordinates risks a second click.
                    throw ChangedTarget();
                }
            }
            if (physical) {
                MustForeground(w);
                var (x, y) = CenterOf(node, w);
                ComputerInput.Click(x,y,dbl?2:1,button,()=>CheckPoint(w,x,y));
            }
            var snap = ObserveAfter(before,w,700);
            string label = $"{target.Trim()} {node.Role} \"{node.Name}\"";
            string output = $"Clicked {label} ({how}).\n" + snap.Diff(before, false);
            string info = T($"已点击 {label}（{ZhMethod(how)}）", $"Clicked {label} ({how})");
            return new ComputerResult(output, info);
        }
    }

    static string ZhMethod(string how) => how switch {
        "invoke" => "调用控件", "toggle" => "切换", "select" => "选中", "expand" => "展开", "collapse" => "折叠",
        "double click" => "双击", "right click" => "右键", "mouse click" => "鼠标点击", "value pattern" => "写入值",
        "keyboard" => "键盘输入", _ => how
    };

    public ComputerResult Type(string text, string? target, bool submit) {
        lock (Gate) {
            if (text.Length > 4000) throw new InvalidDataException(T("一次最多输入 4000 个字符。", "Text is limited to 4000 characters."));
            var w = RequireWindow();
            var before = current!;
            ComputerNode? node = string.IsNullOrWhiteSpace(target) ? null : Resolve(target);
            string how = "keyboard";
            if(node!=null) CheckNode(node,w);
            void CheckFocus(){
                EnsureTarget(w,true);
                if(node!=null&&!node.Element.Current.HasKeyboardFocus)throw ChangedTarget();
            }
            if(node!=null&&node.ValueAvail&&!node.ValueReadOnly){
                var vp=(ValuePattern)node.Element.GetCurrentPattern(ValuePattern.Pattern);
                if(vp.Current.IsReadOnly)throw ChangedTarget();
                cancellation.ThrowIfCancellationRequested();
                vp.SetValue(text);
                how="value pattern";
            }else{
                if(node!=null&&(node.ValueReadOnly||node.Role is not ("Edit" or "Document" or "ComboBox")))
                    throw new InvalidOperationException(T("该控件不可编辑。","This control is not editable."));
                MustForeground(w);
                if(node!=null){
                    node.Element.SetFocus();
                    Pause(60);
                    CheckFocus();
                    ComputerInput.PressCombo("ctrl+a");
                    Pause(30);
                }
                ComputerInput.TypeText(text,CheckFocus);
            }
            if(submit){
                MustForeground(w);
                if(node!=null){node.Element.SetFocus();Pause(60);}
                CheckFocus();
                ComputerInput.PressCombo("enter");
            }
            var snap = ObserveAfter(before,w,800);
            string label = node != null ? $"{target!.Trim()} {node.Role} \"{node.Name}\"" : "the focused element";
            string output = $"Typed {text.Length} character(s) into {label} ({how})" + (submit ? ", then pressed Enter" : "") + ".\n" + snap.Diff(before, false);
            string info = T($"已向 {label} 输入 {text.Length} 个字符{(submit ? "并回车" : "")}", $"Typed {text.Length} character(s) into {label}{(submit ? " and pressed Enter" : "")}");
            return new ComputerResult(output, info);
        }
    }

    public ComputerResult Key(string keys) {
        lock (Gate) {
            var w = RequireWindow();
            var before = current!;
            MustForeground(w);
            ComputerInput.PressCombo(keys);
            var snap = ObserveAfter(before,w,700);
            string output = $"Pressed {keys}.\n" + snap.Diff(before, false);
            string info = T($"已按键 {keys}", $"Pressed {keys}");
            return new ComputerResult(output, info);
        }
    }

    public ComputerResult Scroll(string? target, string direction, int amount, int waitMs) {
        lock (Gate) {
            var w = RequireWindow();
            var before = current!;
            ComputerNode? node = string.IsNullOrWhiteSpace(target) ? null : Resolve(target);
            MustForeground(w);
            int x, y;
            if (node != null) (x, y) = CenterOf(node, w);
            else (x, y) = ComputerInput.WindowCenter(w.Handle);
            int n = Math.Clamp(amount, 1, 20);
            bool horizontal = direction is "left" or "right";
            int notches = direction switch { "down" => -n, "up" => n, "right" => n, "left" => -n, _ => throw new InvalidDataException(T("滚动方向无效。", "Invalid scroll direction.")) };
            CheckPoint(w,x,y);
            ComputerInput.Wheel(x,y,notches,horizontal,()=>CheckPoint(w,x,y));
            var snap = ObserveAfter(before,w,waitMs);
            string where = node != null ? $"{target!.Trim()} {node.Role} \"{node.Name}\"" : "the active window";
            string output = $"Scrolled {direction} {n} notch(es) at {where}.\n" + snap.Diff(before, false);
            string info = T($"已在 {(node != null ? target!.Trim() : "当前窗口")} 向{ZhDirection(direction)}滚动 {n} 格", $"Scrolled {direction} {n} notch(es)" + (node != null ? $" at {target!.Trim()}" : ""));
            return new ComputerResult(output, info);
        }
    }
    static string ZhDirection(string d) => d switch { "down" => "下", "up" => "上", "left" => "左", _ => "右" };

    public ComputerResult Pointer(string action, int x, int y, int? toX, int? toY, int amount, int waitMs) {
        lock (Gate) {
            action = action.ToLowerInvariant();
            if (!ComputerInput.InVirtualScreen(x, y)) throw new InvalidDataException(T("坐标超出屏幕范围。", "Coordinates are outside the screen."));
            var before = current;
            var w=RequireWindow();
            MustForeground(w);
            CheckPoint(w,x,y);
            string output;
            switch(action){
                case "move":
                    ComputerInput.Move(x,y);
                    output=$"Moved pointer to ({x},{y}).";
                    break;
                case "click":case "right_click":case "double_click":
                    ComputerInput.Click(x,y,action=="double_click"?2:1,action=="right_click"?"right":"left",()=>CheckPoint(w,x,y));
                    output=$"{action} at ({x},{y})";
                    break;
                case "drag":
                    if(toX==null||toY==null)throw new InvalidDataException(T("拖动需要提供终点。","A drag needs an endpoint."));
                    CheckPoint(w,toX.Value,toY.Value);
                    ComputerInput.Drag(x,y,toX.Value,toY.Value,()=>{CheckPoint(w,x,y);CheckPoint(w,toX.Value,toY.Value);});
                    output=$"Dragged from ({x},{y}) to ({toX},{toY})";
                    break;
                case "scroll":
                    int n=Math.Clamp(amount==0?3:amount,-20,20);
                    ComputerInput.Wheel(x,y,n,false,()=>CheckPoint(w,x,y));
                    output=$"Scrolled mouse wheel by {n} notch(es) at ({x},{y})";
                    break;
                default: throw new InvalidDataException(T("未知的鼠标操作。", "Unknown pointer action."));
            }
            var snap=ObserveAfter(before,w,waitMs);
            string info = T($"鼠标{action} ({x}, {y})", $"Pointer {action} at ({x}, {y})");
            return new ComputerResult(output + ".\n" + snap.Diff(before, false), info);
        }
    }

    public ComputerResult WindowAction(string action, string? window) {
        lock (Gate) {
            action = (action ?? "").ToLowerInvariant();
            if (action == "list") {
                var all = Windows();
                var fg = ComputerInput.Foreground;
                var lines = all.Select(w => $"{(w.Handle == fg ? "* " : "  ")}{w.Title} — {w.App} (pid {w.Pid}){(w.Minimized ? " [minimized]" : w.Maximized ? " [maximized]" : "")}");
                return new ComputerResult("Visible windows (* = foreground):\n" + string.Join("\n", lines), T($"已列出 {all.Count} 个窗口", $"Listed {all.Count} windows"));
            }
            if (action == "open") {
                var name = (window ?? "").Trim();
                if (name.Length is 0 or > 260 || name.Any(char.IsControl) || name.StartsWith('-'))
                    throw new InvalidDataException(T("请提供要打开的应用名或文件路径。", "Provide an app name or file path to open."));
                // A shell launch can reuse an existing window. Unless we can prove
                // which process owns it, wait for an explicit request to read a window.
                if(name.StartsWith('\\')||name.Contains('/')&&!System.IO.Path.IsPathFullyQualified(name)||
                    name.Contains(':')&&!(name.Length>2&&char.IsAsciiLetter(name[0])&&name[1]==':'&&name[2] is '\\' or '/'))
                    throw new InvalidDataException(T("请提供本机应用名或文件路径。","Provide a local application name or file path."));
                cancellation.ThrowIfCancellationRequested();
                using var launched=Process.Start(new ProcessStartInfo(name) { UseShellExecute = true });
                current=null;
                Ids.Clear();
                VisibleWindow? target=null;
                var sw=Stopwatch.StartNew();
                while(launched!=null&&sw.ElapsedMilliseconds<2800){
                    Pause(160);
                    target=Windows().FirstOrDefault(w=>w.Pid==launched.Id&&!w.Minimized);
                    if(target!=null)break;
                }
                if(target==null)return new ComputerResult($"Launch requested for \"{name}\". Use computer_window list, then computer_tree to verify the window.",T("已请求打开应用，请检查窗口。","Launch requested. Check the window."));
                var raw=Grab(target,DefaultDepth,DefaultNodes);
                var openedSnap = Commit(raw);
                return new ComputerResult($"Opened \"{name}\".\n" + openedSnap.Full(false), T($"已打开 {name}", $"Opened {name}"));
            }
            if (action is not ("focus" or "minimize" or "maximize" or "restore"))
                throw new InvalidDataException(T("窗口操作无效。可用：list、focus、minimize、maximize、restore、open。", "Invalid window action. Use list, focus, minimize, maximize, restore or open."));
            VisibleWindow w;
            if (!string.IsNullOrWhiteSpace(window)) w = ResolveWindow(window, allowMinimized: true)!;
            else w = RequireWindow();
            var prev = current;
            EnsureTarget(w);
            switch (action) {
                case "focus":
                    if (w.Minimized) ComputerInput.Restore(w.Handle);
                    if (!ComputerInput.EnsureForeground(w.Handle)) throw new InvalidOperationException(T("无法切换到该窗口。", "Could not focus that window."));
                    Pause(140);
                    break;
                case "minimize": ComputerInput.Minimize(w.Handle); Pause(160); break;
                case "maximize": ComputerInput.Maximize(w.Handle); ComputerInput.EnsureForeground(w.Handle); Pause(140); break;
                case "restore": ComputerInput.Restore(w.Handle); Pause(120); break;
            }
            var snap = ObserveAfter(prev,w,450);
            string label = $"\"{w.Title}\" ({w.App})";
            string info = T($"已{ZhWindow(action)} {label}", $"{char.ToUpperInvariant(action[0])}{action[1..]} {label}");
            return new ComputerResult($"{char.ToUpperInvariant(action[0])}{action[1..]} window {label}.\n" + snap.Diff(prev, false), info);
        }
    }
    static string ZhWindow(string a) => a switch { "focus" => "切换到", "minimize" => "最小化", "maximize" => "最大化", "restore" => "还原", _ => a };

    public ComputerResult Wait(int ms, string? window) {
        lock (Gate) {
            ms = Math.Clamp(ms, 100, 5000);
            var before = current;
            var w = ResolveWindow(window);
            if (w == null) throw new InvalidOperationException(T("没有可读取的可见窗口。", "No visible window is available."));
            Pause(ms);
            var raw = Grab(w,DefaultDepth,DefaultNodes);
            var snap = Commit(raw);
            return new ComputerResult(snap.Diff(before, false), T($"已等待 {ms} 毫秒", $"Waited {ms} ms"));
        }
    }

    static class Win32 {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        public static uint PidOf(IntPtr hwnd) { GetWindowThreadProcessId(hwnd, out uint pid); return pid; }
    }
}
