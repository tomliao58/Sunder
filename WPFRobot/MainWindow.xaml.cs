using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WPFRobot.Chat;

namespace WPFRobot;

/// <summary>Hosts the floating Sunder character and its collapsible chat panel.</summary>
public partial class MainWindow : Window
{
    private const double RobotWidth = 160;
    private const double RobotHeight = 278;
    private const double PanelGap = 8;
    private const double MinimumPanelWidth = 440;
    private const double MinimumPanelHeight = 410;
    private readonly DispatcherTimer singleClick = new();
    private readonly DispatcherTimer noticeTimeout = new() { Interval = TimeSpan.FromSeconds(12) };
    private readonly ChatSession session;
    private readonly ReminderTray reminders;
    private Point? pressedAt;
    private bool suppressClick;
    private Size panelSize = new(580, 660);
    private double? panelOffsetY;
    private bool? dockLeft;
    private ResizeGesture? resize;

    /// <summary>Records the pointer, panel geometry, and fixed edges at the start of a resize.</summary>
    private sealed record ResizeGesture(Point Pointer, Size Size, double Top, bool PanelOnLeft, bool FromTop);

    /// <summary>Connects the window to its chat session and starts the desktop interactions.</summary>
    internal MainWindow(IChatBackend backend, string mode, string? startupNotice)
    {
        InitializeComponent();
        session = new ChatSession(backend, new DesktopTools(StartTimer, ConfirmOpenAsync));
        reminders = new ReminderTray(TimerCards, TimerTray, CreateCard, ReminderFinished);
        ModeLabel.Text = mode;
        ModeLabel.ToolTip = mode;
        var isDemo = backend is DemoBackend;
        DemoPrompts.Visibility = isDemo ? Visibility.Visible : Visibility.Collapsed;
        welcome = isDemo
            ? "Hi, I’m Sunder. Pick a demo below to try C#, set a timer, or open an app."
            : "Hi, I’m Sunder. Ask me about C#, set a timer, or open Notepad or Calculator.";
        AddMessage("Sunder", greeting);
        if (startupNotice is not null)
        {
            AddSystemMessage(startupNotice);
        }

        singleClick.Interval = TimeSpan.FromMilliseconds(GetDoubleClickTime());
        singleClick.Tick += SingleClickElapsed;
        noticeTimeout.Tick += NoticeElapsed;
        Loaded += PlaceRobot;
        Closed += WindowClosed;
    }

    /// <summary>Places the robot near the bottom-right of the primary work area.</summary>
    private void PlaceRobot(object sender, RoutedEventArgs e)
    {
        var work = SystemParameters.WorkArea;
        Left = work.Right - RobotWidth - 26;
        Top = work.Bottom - RobotHeight - 45;
        SetWaiting(false);
    }

    /// <summary>Tracks a click or plays the salute when Windows reports a double click.</summary>
    private void RobotPressed(object sender, MouseButtonEventArgs e)
    {
        RobotHitArea.Focus();
        pressedAt = e.GetPosition(this);
        suppressClick = e.ClickCount > 1;
        RobotHitArea.CaptureMouse();
        if (suppressClick)
        {
            singleClick.Stop();
            ((Storyboard)Resources["Salute"]).Begin(this);
        }

        e.Handled = true;
    }

    /// <summary>Schedules a single click once the double-click interval expires.</summary>
    private void RobotReleased(object sender, MouseButtonEventArgs e)
    {
        RobotHitArea.ReleaseMouseCapture();
        if (pressedAt is not null && !suppressClick)
        {
            singleClick.Start();
        }

        pressedAt = null;
        e.Handled = true;
    }

    /// <summary>Moves the window when the pointer crosses the system drag threshold.</summary>
    private void RobotMoved(object sender, MouseEventArgs e)
    {
        if (pressedAt is not { } origin || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var movement = e.GetPosition(this) - origin;
        if (Math.Abs(movement.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(movement.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        pressedAt = null;
        singleClick.Stop();
        RobotHitArea.ReleaseMouseCapture();
        if (Mouse.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
            dockLeft = null;
            LayoutDesktop();
        }
    }

    /// <summary>Opens or hides chat via the focused robot.</summary>
    private void RobotKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            ToggleChat();
            e.Handled = true;
        }
    }

    /// <summary>Handles a completed single click on the robot.</summary>
    private void SingleClickElapsed(object? sender, EventArgs e)
    {
        singleClick.Stop();
        ToggleChat();
    }

    /// <summary>Handles the chat toggle from the context menu or header.</summary>
    private void ToggleChatClicked(object sender, RoutedEventArgs e) => ToggleChat();

    /// <summary>Shows or collapses the chat panel and moves keyboard focus appropriately.</summary>
    private void ToggleChat()
    {
        var show = ChatPanel.Visibility != Visibility.Visible;
        ChatPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ChatMenuItem.Header = show ? "Hide Chat" : "Show Chat";
        LayoutDesktop();
        if (show)
        {
            PromptBox.Focus();
            _ = TypeGreetingAsync();
        }
        else
        {
            RobotHitArea.Focus();
        }
    }

    /// <summary>Fits the floating robot and the optional chat panel within the current work area.</summary>
    /// <param name="fixedEdge">The vertical edge opposite the resize grip, in desktop coordinates.</param>
    private void LayoutDesktop(double? fixedEdge = null)
    {
        var work = GetWorkArea();
        RobotRail.Measure(new Size(RobotWidth, double.PositiveInfinity));
        var railHeight = Math.Min(work.Height, RobotRail.DesiredSize.Height);
        var robotX = Math.Clamp(Left + Canvas.GetLeft(RobotRail), work.Left, Math.Max(work.Left, work.Right - RobotWidth));
        var robotY = Math.Clamp(Top + Canvas.GetTop(RobotRail), work.Top, work.Bottom - railHeight);
        var robot = new Rect(robotX, robotY, RobotWidth, railHeight);
        var bounds = robot;
        var panel = Rect.Empty;

        if (ChatPanel.Visibility == Visibility.Visible)
        {
            var leftRoom = robot.Left - work.Left - PanelGap;
            var rightRoom = work.Right - robot.Right - PanelGap;
            var panelOnLeft = dockLeft ??= panelSize.Width > rightRoom && leftRoom > rightRoom;
            var minWidth = Math.Min(MinimumPanelWidth, Math.Max(1, work.Width - RobotWidth - PanelGap));
            var sideRoom = panelOnLeft ? leftRoom : rightRoom;
            var panelWidth = Math.Clamp(panelSize.Width, minWidth, Math.Max(minWidth, sideRoom));
            var panelHeight = Math.Clamp(panelSize.Height, Math.Min(MinimumPanelHeight, work.Height), work.Height);
            var panelY = robotY + (panelOffsetY ?? 0);
            if (fixedEdge.HasValue && resize is { } gesture)
            {
                panelY = gesture.FromTop ? fixedEdge.Value - panelHeight : fixedEdge.Value;
            }

            panelY = Math.Clamp(panelY, work.Top, work.Bottom - panelHeight);
            robot.X = panelOnLeft
                ? Math.Max(robot.Left, work.Left + panelWidth + PanelGap)
                : Math.Min(robot.Left, work.Right - RobotWidth - PanelGap - panelWidth);
            var panelX = panelOnLeft ? robot.Left - panelWidth - PanelGap : robot.Right + PanelGap;
            panel = new Rect(panelX, panelY, panelWidth, panelHeight);
            bounds = Rect.Union(robot, panel);
            if (resize is not null)
            {
                panelOffsetY = panelY - robotY;
            }

            var edge = panelOnLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            TopResizeGrip.HorizontalAlignment = BottomResizeGrip.HorizontalAlignment = edge;
            TopResizeGrip.Cursor = panelOnLeft ? Cursors.SizeNWSE : Cursors.SizeNESW;
            BottomResizeGrip.Cursor = panelOnLeft ? Cursors.SizeNESW : Cursors.SizeNWSE;
        }

        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
        Canvas.SetLeft(RobotRail, robot.Left - bounds.Left);
        Canvas.SetTop(RobotRail, robot.Top - bounds.Top);
        if (!panel.IsEmpty)
        {
            Canvas.SetLeft(ChatPanel, panel.Left - bounds.Left);
            Canvas.SetTop(ChatPanel, panel.Top - bounds.Top);
            ChatPanel.Width = panel.Width;
            ChatPanel.Height = panel.Height;
        }
    }

    /// <summary>Captures the starting panel size and corner so the robot stays anchored during a resize.</summary>
    private void PanelResizeStarted(object sender, DragStartedEventArgs e)
    {
        resize = new ResizeGesture(PointToScreen(Mouse.GetPosition(this)),
            new Size(ChatPanel.ActualWidth, ChatPanel.ActualHeight), Top + Canvas.GetTop(ChatPanel),
            Canvas.GetLeft(ChatPanel) < Canvas.GetLeft(RobotRail), sender == TopResizeGrip);
    }

    /// <summary>Uses desktop pointer movement to grow or shrink the panel from the dragged edge.</summary>
    private void PanelResizeDelta(object sender, DragDeltaEventArgs e)
    {
        if (resize is not { } gesture)
        {
            return;
        }

        var movement = Mouse.GetPosition(this) - PointFromScreen(gesture.Pointer);
        var width = gesture.Size.Width + (gesture.PanelOnLeft ? -movement.X : movement.X);
        var height = gesture.Size.Height + (gesture.FromTop ? -movement.Y : movement.Y);
        panelSize = new Size(Math.Max(MinimumPanelWidth, width), Math.Max(MinimumPanelHeight, height));
        LayoutDesktop(gesture.FromTop ? gesture.Top + gesture.Size.Height : gesture.Top);
    }

    /// <summary>Retains the selected panel dimensions after the resize gesture ends.</summary>
    private void PanelResizeCompleted(object sender, DragCompletedEventArgs e)
    {
        panelSize = new Size(ChatPanel.Width, ChatPanel.Height);
        resize = null;
    }

    /// <summary>Converts the current monitor's usable rectangle to WPF coordinates.</summary>
    private Rect GetWorkArea()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var monitor = MonitorFromWindow(handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return SystemParameters.WorkArea;
        }

        var topLeft = PointFromScreen(new Point(info.Work.Left, info.Work.Top));
        var bottomRight = PointFromScreen(new Point(info.Work.Right, info.Work.Bottom));
        return new Rect(topLeft + new Vector(Left, Top), bottomRight + new Vector(Left, Top));
    }

    /// <summary>Updates the pin setting from the chat header.</summary>
    private void PinClicked(object sender, RoutedEventArgs e) => SetPinned(!Topmost);

    /// <summary>Updates the pin setting from the floating robot menu.</summary>
    private void PinMenuClicked(object sender, RoutedEventArgs e) => SetPinned(PinMenuItem.IsChecked);

    /// <summary>Keeps the window and both pin controls in agreement.</summary>
    private void SetPinned(bool pinned)
    {
        Topmost = pinned;
        PinMenuItem.IsChecked = pinned;
        PinButton.Content = pinned ? "Pinned" : "Unpinned";
    }

    /// <summary>Switches between idle movement and the API activity light.</summary>
    private void SetWaiting(bool waiting)
    {
        var idle = (Storyboard)Resources["IdleFloat"];
        var eyes = (Storyboard)Resources["IdleEyes"];
        var light = (Storyboard)Resources["WaitingLight"];
        if (waiting)
        {
            idle.Remove(this);
            eyes.Remove(this);
            light.Begin(this, true);
        }
        else
        {
            light.Remove(this);
            idle.Begin(this, true);
            eyes.Begin(this, true);
        }
    }

    /// <summary>Plays a short chest-light signal for a completed reminder.</summary>
    private void FlashChest() => ((Storyboard)Resources["ChestFlash"]).Begin(this, true);

    /// <summary>Starts a reminder and returns the immediate local result.</summary>
    private ToolResult StartTimer(int seconds, string text) => reminders.Start(seconds, text);

    /// <summary>Shows a completed reminder beside Sunder, even while chat is hidden.</summary>
    private void ReminderFinished(string message, bool elapsed)
    {
        AddSystemMessage(elapsed ? $"Timer done · {message}" : $"Timer cancelled · {message}");
        if (!elapsed)
        {
            return;
        }

        FlashChest();
        NoticeText.Text = message;
        Notice.ToolTip = message;
        Notice.Visibility = Visibility.Visible;
        LayoutDesktop();
        noticeTimeout.Stop();
        noticeTimeout.Start();
    }

    /// <summary>Dismisses the temporary reminder bubble.</summary>
    private void NoticeElapsed(object? sender, EventArgs e)
    {
        noticeTimeout.Stop();
        Notice.Visibility = Visibility.Collapsed;
        LayoutDesktop();
    }

    /// <summary>Exits Sunder from the robot's context menu.</summary>
    private void ExitClicked(object sender, RoutedEventArgs e) => Close();

    /// <summary>Stops outstanding work as the window closes.</summary>
    private void WindowClosed(object? sender, EventArgs e)
    {
        closing = true;
        currentReply?.Cancel();
        greetingTyping?.Cancel();
        singleClick.Stop();
        noticeTimeout.Stop();
        reminders.Stop();
    }

    /// <summary>Finds the monitor nearest to the window.</summary>
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    /// <summary>Gets the monitor bounds and work area in device pixels.</summary>
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>Reads the user's Windows double-click interval in milliseconds.</summary>
    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    /// <summary>Receives Windows monitor information.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Bounds;
        public NativeRect Work;
        public uint Flags;
    }

    /// <summary>Represents a Windows rectangle in device pixels.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }
}
