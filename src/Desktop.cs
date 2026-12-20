using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("1.8.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.8.0.0")]

namespace HotBay
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseInput
        {
            public int X, Y;
            public uint Data, Flags, Time;
            public UIntPtr Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Input { public uint Type; public MouseInput Mouse; }

        [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window, uint flag);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
        [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll", SetLastError = true)] internal static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] internal static extern bool GetClipCursor(out NativeRect rectangle);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr handle, int id);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int kind, IntPtr buffer, int size, out int required);
        [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
        [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

        internal static int? ProcessIntegrity(int processId)
        {
            const uint ProcessQueryLimitedInformation = 0x1000;
            const uint TokenQuery = 0x0008;
            const int TokenIntegrityLevel = 25;
            IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (process == IntPtr.Zero) return null;
            try
            {
                IntPtr token;
                if (!OpenProcessToken(process, TokenQuery, out token)) return null;
                try
                {
                    int length;
                    GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out length);
                    if (length <= 0) return null;
                    IntPtr data = Marshal.AllocHGlobal(length);
                    try
                    {
                        if (!GetTokenInformation(token, TokenIntegrityLevel, data, length, out length)) return null;
                        IntPtr sid = Marshal.ReadIntPtr(data);
                        uint last = (uint)(Marshal.ReadByte(GetSidSubAuthorityCount(sid)) - 1);
                        return Marshal.ReadInt32(GetSidSubAuthority(sid, last));
                    }
                    finally { Marshal.FreeHGlobal(data); }
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(process); }
        }
    }

    enum ClickResult { Pending, Sent, TargetUnavailable, Interrupted, Drift, Hotkey, CursorClipped, CursorNotAtTarget }

    sealed class GameWindow : IDisposable
    {
        private const string GameProcessName = "SpeedGame-Win64-Shipping";
        private const int MouseLeft = 1;
        private const uint LeftDown = 0x0002;
        private const uint LeftUp = 0x0004;
        private static readonly int InputSize = Marshal.SizeOf(typeof(Native.Input));
        private static readonly int? AssistantIntegrity = ReadAssistantIntegrity();
        private readonly IntPtr handle;
        private readonly int processId;
        private Bitmap capture;
        private Rectangle lastBounds;

        private GameWindow(IntPtr handle, int processId)
        {
            this.handle = handle;
            this.processId = processId;
        }

        public bool SameWindow(GameWindow other) { return handle == other.handle && processId == other.processId; }
        public bool RequiresHigherIntegrity { get { return Native.ProcessIntegrity(processId) > AssistantIntegrity; } }

        private static int? ReadAssistantIntegrity()
        {
            using (Process assistant = Process.GetCurrentProcess()) return Native.ProcessIntegrity(assistant.Id);
        }


        public bool IsForeground
        {
            get
            {
                IntPtr foreground = Native.GetForegroundWindow();
                if (foreground != handle && Native.GetAncestor(foreground, 2) != handle) return false;
                int currentProcess;
                Native.GetWindowThreadProcessId(handle, out currentProcess);
                return currentProcess == processId && Native.IsWindow(handle) && !Native.IsIconic(handle);
            }
        }

        public static GameWindow FromForeground()
        {
            IntPtr foreground = Native.GetForegroundWindow();
            IntPtr root = Native.GetAncestor(foreground, 2);
            return FromWindow(root == IntPtr.Zero ? foreground : root);
        }

        internal static GameWindow FromWindow(IntPtr handle)
        {
            if (handle == IntPtr.Zero || !Native.IsWindow(handle)) return null;
            int processId;
            Native.GetWindowThreadProcessId(handle, out processId);
            try
            {
                using (Process process = Process.GetProcessById(processId))
                {
                    if (string.Equals(process.ProcessName, GameProcessName, StringComparison.OrdinalIgnoreCase))
                        return new GameWindow(handle, processId);
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            return null;
        }

        public bool Capture(Frame frame)
        {
            Rectangle bounds;
            if (!ClientBounds(out bounds)) return false;
            if (capture == null || capture.Size != bounds.Size)
            {
                if (capture != null) capture.Dispose();
                capture = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            }
            using (Graphics graphics = Graphics.FromImage(capture))
                graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            frame.Read(capture, true);
            lastBounds = bounds;
            return IsForeground;
        }

        public Rectangle Bounds { get { return lastBounds; } }

        private ClickResult Check(Motion plan)
        {
            Rectangle bounds;
            if (!ClientBounds(out bounds) || bounds != plan.Bounds || !IsGamePoint(plan.Target))
                return ClickResult.TargetUnavailable;
            if (ShortcutDown()) return ClickResult.Hotkey;
            if (MouseBusy()) return ClickResult.Interrupted;
            Native.NativeRect clip;
            if (Native.GetClipCursor(out clip) && !Rectangle.FromLTRB(clip.Left, clip.Top, clip.Right, clip.Bottom).Contains(plan.Target))
                return ClickResult.CursorClipped;
            Point cursor;
            if (!Native.GetCursorPos(out cursor)) return ClickResult.CursorNotAtTarget;
            return CompareCursor(cursor, plan.Expected);
        }

        internal static ClickResult CompareCursor(Point cursor, Point expected)
        {
            int delta = Math.Max(Math.Abs(cursor.X - expected.X), Math.Abs(cursor.Y - expected.Y));
            return delta <= 2 ? ClickResult.Pending : delta <= 10 ? ClickResult.Drift : ClickResult.Interrupted;
        }

        public ClickResult Move(Motion plan, long now)
        {
            ClickResult check = Check(plan);
            if (check != ClickResult.Pending) return check;
            Point previous = plan.Expected;
            Point next = plan.Advance(now);
            if (next != previous && !Native.SetCursorPos(next.X, next.Y))
                return ClickResult.CursorNotAtTarget;
            return ClickResult.Pending;
        }

        public ClickResult Press(Motion plan, long now)
        {
            if (!plan.Ready(now) || plan.Expired(now)) return ClickResult.TargetUnavailable;
            ClickResult check = Check(plan);
            if (check != ClickResult.Pending) return check;
            Point cursor;
            if (!Native.GetCursorPos(out cursor) || Math.Abs(cursor.X - plan.Target.X) > 2 ||
                Math.Abs(cursor.Y - plan.Target.Y) > 2) return ClickResult.CursorNotAtTarget;
            if (ShortcutDown()) return ClickResult.Hotkey;
            if (!IsGamePoint(cursor)) return ClickResult.TargetUnavailable;
            if (MouseBusy()) return ClickResult.Interrupted;
            SendMouseButton(LeftDown, "Windows 未能按下鼠标。");
            try
            {
                Stopwatch held = Stopwatch.StartNew();
                while (held.ElapsedMilliseconds < plan.Hold && IsForeground &&
                    !KeyDown((int)Keys.F8) && !KeyDown((int)Keys.F10))
                    System.Threading.Thread.Sleep(8);
            }
            finally
            {
                SendMouseButton(LeftUp, "Windows 未能松开鼠标。请手动点击一次鼠标左键。");
            }
            return ClickResult.Sent;
        }
        private bool IsGamePoint(Point location)
        {
            return Native.GetAncestor(Native.WindowFromPoint(location), 2) == handle && IsForeground;
        }

        private static bool MouseBusy() { return KeyDown(MouseLeft) || KeyDown(2) || KeyDown(4); }
        private static bool ShortcutDown() { return KeyDown((int)Keys.F8) || KeyDown((int)Keys.F10); }

        private static bool KeyDown(int key)
        {
            return (Native.GetAsyncKeyState(key) & 0x8000) != 0;
        }

        private static void SendMouseButton(uint flags, string error)
        {
            Native.Input input = new Native.Input { Mouse = new Native.MouseInput { Flags = flags } };
            if (Native.SendInput(1, new[] { input }, InputSize) != 1)
                throw new Win32Exception(Marshal.GetLastWin32Error(), error);
        }

        private bool ClientBounds(out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            Native.NativeRect rect;
            Point position = Point.Empty;
            if (!IsForeground || !Native.GetClientRect(handle, out rect) || !Native.ClientToScreen(handle, ref position)) return false;
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            bounds = ContentBounds(new Rectangle(position, new Size(width, height)));
            if (bounds.Width < 840 || bounds.Height < 430 || Math.Abs((double)bounds.Width / bounds.Height - 960.0 / 498) > .12)
                return false;
            foreach (Screen monitor in Screen.AllScreens)
                if (monitor.Bounds.Contains(bounds)) return true;
            return false;
        }

        internal static Rectangle ContentBounds(Rectangle client)
        {
            int header = (int)Math.Round(36.0 * client.Height / 1032);
            return new Rectangle(client.Left, client.Top + header, client.Width, client.Height - header);
        }

        public void Dispose() { if (capture != null) capture.Dispose(); }
    }

    sealed class ControlPanel : Form
    {
        private const int ToggleId = 1;
        private const int StopId = 2;
        private readonly CheckBox smooth = new CheckBox();
        private readonly Random random = new Random();
        private Motion pending;
        private static readonly string[] StageNames = {
            "未确认当前画面，继续等待。", "已识别休闲热湾和赛事入口。", "已识别赛事面板，检查匹配按钮。",
            "已识别匹配中。", "已识别发车画面。", "已识别比赛画面。", "已识别结算画面。", "已识别奖励页。", "匹配提示消失，已识别大厅的休闲热湾按钮。"
        };
        private static readonly string[] ActionNames = {
            "", "打开热湾淘汰赛", "开始匹配", "单击油门", "单击氮气", "卡住 2.5 秒后重置", "确认排名", "关闭奖励页", "点击休闲热湾以重新匹配"
        };

        private readonly Label status = new Label();
        private readonly Label detail = new Label();
        private readonly Label stats = new Label();
        private readonly Label logStatus = new Label();
        private readonly RunLog log;
        private readonly Stopwatch runtime = new Stopwatch();
        private readonly Watch watch = new Watch();
        private bool session, badLayout;
        private int priorLaps;
        private double nextStats, nextWaitLog, quietUntil;
        private int Laps { get { return priorLaps + (flow == null ? 0 : flow.Laps); } }
        private string Summary
        {
            get { return string.Format("已完成 {0} 轮    运行 {1:00}:{2:00}:{3:00}", Laps,
                (int)runtime.Elapsed.TotalHours, runtime.Elapsed.Minutes, runtime.Elapsed.Seconds); }
        }
        private void Record(string message)
        {
            stats.Text = Summary;
            log.Write(message + " | " + Summary);
            logStatus.Text = log.Error == null ? "运行日志已开启" : "日志写入失败  " + log.Error;
        }
        private readonly NumericUpDown timeout = new NumericUpDown();
        private readonly CheckBox nitro = new CheckBox();
        private readonly Timer timer = new Timer();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Frame frame = new Frame();
        private readonly Vision vision = new Vision(typeof(ControlPanel).Assembly.GetManifestResourceStream("HotBay.Cues"));
        private GameWindow game;
        private Flow flow;
        private bool armed;
        private bool waitingForGame;
        private bool shortcuts;
        private ActionKind lastAction;
        private bool lastActionConfirmed;
        private double lastActionAt;

        public ControlPanel() : this(new RunLog(System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HotBayAssistant", "Logs"))) {}

        internal ControlPanel(RunLog output)
        {
            log = output;
            Text = "热湾淘汰赛助手 1.8";
            Font = new Font("Microsoft YaHei UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(468, 355);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;

            Label instruction = new Label {
                Text = "F8 开始或暂停，F10 停止。\r\n切出游戏时等待，切回时自动接着识别。",
                Bounds = new Rectangle(20, 17, 427, 55)
            };
            status.Bounds = new Rectangle(20, 80, 426, 47);
            status.Text = "等待启动。可在任意窗口按 F8。";
            detail.Bounds = new Rectangle(20, 128, 426, 39);
            nitro.Bounds = new Rectangle(20, 174, 210, 27);
            nitro.Text = "氮气可用时单击";
            nitro.Checked = true;
            smooth.Bounds = new Rectangle(236, 174, 210, 27);
            smooth.Text = "自然移动与点击";
            smooth.Checked = true;
            Label retryLabel = new Label { Text = "匹配超时（秒）", Bounds = new Rectangle(20, 211, 150, 28) };
            timeout.Bounds = new Rectangle(170, 207, 86, 28);
            timeout.Minimum = 30;
            timeout.Maximum = 600;
            timeout.Increment = 10;
            timeout.Value = Flow.DefaultTimeout;
            timeout.ValueChanged += delegate { Record("匹配超时调整为 " + timeout.Value + " 秒"); };
            stats.Bounds = new Rectangle(20, 241, 426, 28);
            logStatus.Bounds = new Rectangle(20, 268, 426, 26);
            logStatus.AutoEllipsis = true;
            Button logs = new Button { Location = new Point(20, 305), Size = new Size(154, 32), Text = "打开日志文件夹" };
            logs.Click += delegate {
                try { Process.Start(new ProcessStartInfo(log.Folder) { UseShellExecute = true }); }
                catch (Exception e) { logStatus.Text = "无法打开日志目录  " + e.Message; }
            };
            Button stop = new Button { Location = new Point(354, 305), Size = new Size(92, 32), Text = "停止" };
            stop.Click += delegate { StopRun("已停止（停止按钮）。按 F8 重新开始。"); };
            Controls.AddRange(new Control[] { instruction, status, detail, nitro, stop, smooth, stats, logs, logStatus, retryLabel, timeout });
            Record("助手 1.8 启动");
            timer.Interval = 170;
            timer.Tick += Poll;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            shortcuts = Native.RegisterHotKey(Handle, ToggleId, 0x4000, (uint)Keys.F8)
                && Native.RegisterHotKey(Handle, StopId, 0x4000, (uint)Keys.F10);
            if (!shortcuts)
            {
                Native.UnregisterHotKey(Handle, ToggleId);
                Native.UnregisterHotKey(Handle, StopId);
                status.Text = "F8 或 F10 正被其他程序使用。释放热键后重新打开助手。";
                Record(status.Text);
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0312 && shortcuts)
            {
                if (message.WParam.ToInt32() == ToggleId) Toggle();
                if (message.WParam.ToInt32() == StopId) StopRun("已停止（F10）。按 F8 重新开始。");
            }
            base.WndProc(ref message);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (shortcuts)
            {
                Native.UnregisterHotKey(Handle, ToggleId);
                Native.UnregisterHotKey(Handle, StopId);
                shortcuts = false;
            }
            base.OnHandleDestroyed(e);
        }

        private void Toggle()
        {
            System.Media.SystemSounds.Asterisk.Play();
            if (armed) { Pause("已暂停（F8）。按 F8 继续。"); return; }
            bool resume = session;
            if (!session)
            {
                priorLaps = 0;
                runtime.Reset();
                detail.Text = "";
                session = true;
            }
            runtime.Start();
            Record((resume ? "F8 恢复" : "F8 开始") + " 氮气=" + nitro.Checked + " 自然移动=" + smooth.Checked + " 匹配超时=" + timeout.Value + " 秒");
            nextWaitLog = clock.Elapsed.TotalSeconds + 60;
            armed = true;
            waitingForGame = true;
            status.Text = "已收到 F8。切到游戏窗口即可开始识别。";
            timer.Start();
        }

        private bool AttachForegroundGame()
        {
            GameWindow foreground = GameWindow.FromForeground();
            if (foreground == null) return false;
            if (foreground.RequiresHigherIntegrity)
            {
                foreground.Dispose();
                Pause("游戏以管理员权限运行。请关闭助手，再右键选择「以管理员身份运行」。");
                return false;
            }
            if (game != null && game.SameWindow(foreground)) foreground.Dispose();
            else
            {
                if (game != null) { priorLaps += flow.Laps; game.Dispose(); }
                game = foreground;
                flow = new Flow();
                lastAction = ActionKind.None;
            }
            flow.Interrupted();
            watch.Clear();
            flow.RestartMatchClock(clock.Elapsed.TotalSeconds);
            Record("游戏已在前台，重新识别");
            waitingForGame = false;
            return true;
        }

        private void Pause(string message)
        {
            timer.Stop();
            runtime.Stop();
            CancelMotion();
            armed = false;
            waitingForGame = false;
            status.Text = message;
            Record(message);
        }

        private void WaitForGame()
        {
            waitingForGame = true;
            CancelMotion();
            status.Text = "游戏窗口暂时不在前台，切回后自动继续。";
            Record(status.Text);
            nextWaitLog = clock.Elapsed.TotalSeconds + 60;
        }

        private void StopRun(string message)
        {
            Pause(message);
            session = false;
            priorLaps = Laps;
            if (game != null) game.Dispose();
            game = null;
            flow = null;
            lastAction = ActionKind.None;
            detail.Text = "";
        }

        private void CancelMotion()
        {
            pending = null;
            timer.Interval = 170;
        }

        private void Reject(ClickResult result, ActionKind action, string reason = "")
        {
            if (result == ClickResult.Drift) reason = "鼠标轻微偏移，1.5 秒后重新识别";
            Record("取消 " + ActionNames[(int)action] + " 原因=" + result + " " + reason);
            CancelMotion();
            flow.Interrupted();
            // WM_HOTKEY handles pause/stop. Pausing here as well would toggle F8 back on.
            if (result == ClickResult.Hotkey) return;
            if (!game.IsForeground) WaitForGame();
            else if (result == ClickResult.Drift)
            {
                quietUntil = clock.Elapsed.TotalSeconds + 1.5;
                status.Text = "鼠标轻微偏移，已取消本次点击，稍后重新识别。";
            }
            else if (result == ClickResult.CursorClipped)
                Pause("鼠标活动范围未覆盖目标按钮。已暂停，按 F8 继续。");
            else if (result == ClickResult.CursorNotAtTarget)
                Pause("鼠标未到达「" + ActionNames[(int)action] + "」位置。已暂停，按 F8 继续。");
            else if (result == ClickResult.Interrupted)
                Pause("检测到鼠标接管或输入中断。已暂停，按 F8 继续。");
            else status.Text = "窗口或目标变化，已取消点击，正在重新识别。";
        }

        private void Poll(object sender, EventArgs e)
        {
            if (!armed) return;
            try
            {
                double tickTime = clock.Elapsed.TotalSeconds;
                if (tickTime >= nextStats) { stats.Text = Summary; nextStats = tickTime + 1; }
                if (waitingForGame && !AttachForegroundGame())
                {
                    if (armed && tickTime >= nextWaitLog)
                    {
                        Record("等待游戏回到前台");
                        nextWaitLog = tickTime + 60;
                    }
                    return;
                }
                if (!game.IsForeground) { WaitForGame(); return; }
                if (tickTime < quietUntil) return;
                if (pending != null)
                {
                    long tick = clock.ElapsedMilliseconds;
                    if (pending.Expired(tick)) { Reject(ClickResult.TargetUnavailable, pending.Action, "移动超时"); return; }
                    ClickResult moved = game.Move(pending, tick);
                    if (moved != ClickResult.Pending) { Reject(moved, pending.Action); return; }
                    if (!pending.Ready(tick)) return;
                }
                if (!game.Capture(frame))
                {
                    CancelMotion();
                    if (!game.IsForeground) WaitForGame();
                    else
                    {
                        flow.Interrupted();
                        status.Text = "无法识别当前窗口布局。等待游戏恢复到最大化窗口模式。";
                        if (!badLayout || tickTime >= nextWaitLog)
                        {
                            Record(status.Text);
                            nextWaitLog = tickTime + 60;
                            badLayout = true;
                            watch.Clear();
                        }
                    }
                    return;
                }
                double now = clock.Elapsed.TotalSeconds;
                if (badLayout) { badLayout = false; Record("窗口布局已恢复"); }
                vision.SetFrame(frame);
                ActionKind action = flow.Evaluate(vision, now, nitro.Checked, (int)timeout.Value);
                bool changed;
                bool timedOut = watch.Check(flow.Stage, now, out changed);
                if (changed) Record(StageNames[(int)flow.Stage]);
                if (timedOut)
                {
                    Record(string.Format("画面 {0} 持续 {1} 秒，{2}  排名={3:F2} 确认={4:F2} 奖励={5:F2} 返回={6:F2}",
                        flow.Stage, watch.Seconds(now), flow.Stage == Stage.Waiting || flow.Stage == Stage.Racing ?
                        "继续观察" : "重新采样", vision.Score(Cue.Ranking), vision.Score(Cue.Confirm),
                        vision.Score(Cue.Reward), vision.Score(Cue.Return)));
                    if (flow.TrackingMatch)
                        Record(string.Format("匹配计时 {0} 秒，提示={1:F2} 休闲热湾={2:F2} 恢复次数={3}",
                            flow.MatchSeconds(now), vision.Score(Cue.Queue), vision.Score(Cue.Leisure), flow.Recoveries));
                    if (pending == null && action == ActionKind.None && flow.Stage != Stage.Waiting && flow.Stage != Stage.Racing)
                    {
                        flow.Interrupted();
                        status.Text = "长时间未切换画面，正在重新确认按钮。";
                        return;
                    }
                }
                if (!lastActionConfirmed && ScreenConfirmed(lastAction, flow.Stage))
                {
                    lastActionConfirmed = true;
                    Record("画面确认 " + ActionNames[(int)lastAction]);
                }
                if (pending != null)
                {
                    Motion plan = pending;
                    CancelMotion();
                    if (!plan.Matches(action, flow.Stage, game.Bounds))
                    {
                        Reject(ClickResult.TargetUnavailable, plan.Action, "复查未通过，当前画面=" + flow.Stage + " 动作=" + action);
                        return;
                    }
                    ClickResult result = game.Press(plan, clock.ElapsedMilliseconds);
                    if (result != ClickResult.Sent) { Reject(result, action); return; }
                    lastActionAt = clock.Elapsed.TotalSeconds;
                    flow.Applied(action, lastActionAt);
                    lastAction = action;
                    lastActionConfirmed = false;
                    Record("已按下并松开 " + ActionNames[(int)action] + (flow.Attempts > 0 ?
                        string.Format(" 第 {0} 次，若未切换，至少 {1:F0} 秒后重试", flow.Attempts, flow.RetryAt - lastActionAt) : ""));
                }
                else if (action != ActionKind.None)
                {
                    Point start;
                    if (!Native.GetCursorPos(out start)) { Reject(ClickResult.CursorNotAtTarget, action); return; }
                    pending = new Motion(action, flow.Stage, game.Bounds, start, clock.ElapsedMilliseconds, random, smooth.Checked);
                    if (action == ActionKind.Requeue)
                        Record(string.Format("匹配超时 {0} 秒，第 {1} 次准备点击休闲热湾，按钮得分={2:F2}",
                            flow.MatchSeconds(now), flow.Recoveries + 1, vision.Score(Cue.Leisure)));
                    else Record((flow.Attempts > 0 ? "准备重试 " : "准备 ") + ActionNames[(int)action]);
                    timer.Interval = 15;
                    status.Text = "准备" + ActionNames[(int)action] + "，点击前将再次确认画面。";
                    return;
                }
                status.Text = StageNames[(int)flow.Stage];
                if (flow.TrackingMatch && (flow.Stage == Stage.Waiting || flow.Stage == Stage.Lobby || flow.Stage == Stage.Unknown))
                {
                    int elapsed = flow.MatchSeconds(now);
                    status.Text += elapsed < (int)timeout.Value ?
                        " 匹配计时 " + elapsed + " / " + timeout.Value + " 秒" :
                        (flow.Recoveries > 0 ? " 等待进入休闲热湾，30 秒后可重试。" : " 匹配超时，等待确认休闲热湾按钮。");
                }
                ShowClickResult(clock.Elapsed.TotalSeconds);
            }
            catch (Exception ex)
            {
                Record("异常 " + ex.ToString());
                StopRun("异常停止  " + ex.Message);
            }
        }

        private void ShowClickResult(double now)
        {
            if (lastAction == ActionKind.None) { detail.Text = ""; return; }

            string result = "已按下并松开";
            if (lastAction == ActionKind.Open || lastAction == ActionKind.Match ||
                lastAction == ActionKind.Confirm || lastAction == ActionKind.Return || lastAction == ActionKind.Requeue)
            {
                result = lastActionConfirmed ? "画面已确认"
                    : (now - lastActionAt < 2.5 ? "等待画面确认" : "游戏画面尚未确认");
                if (!lastActionConfirmed && flow.Attempts > 0 && now < flow.RetryAt)
                    result += "，" + Math.Ceiling(flow.RetryAt - now) + " 秒后复查";
            }
            detail.Text = ActionNames[(int)lastAction] + "    " + result;
        }

        private static bool ScreenConfirmed(ActionKind action, Stage stage)
        {
            switch (action)
            {
                case ActionKind.Open: return stage == Stage.Panel;
                case ActionKind.Match: return stage == Stage.Waiting || stage == Stage.Ready || stage == Stage.Racing;
                case ActionKind.Confirm: return stage == Stage.Reward;
                case ActionKind.Requeue:
                case ActionKind.Return: return stage == Stage.Menu || stage == Stage.Panel;
                default: return false;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            StopRun("关闭助手窗口");
            timer.Dispose();
            frame.Dispose();
            base.OnFormClosed(e);
        }
    }

    static class Program
    {
        [STAThread]
        public static void Main()
        {
            try { if (!Native.SetProcessDpiAwarenessContext(new IntPtr(-4))) Native.SetProcessDPIAware(); }
            catch (EntryPointNotFoundException) { Native.SetProcessDPIAware(); }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ControlPanel());
        }
    }
}

