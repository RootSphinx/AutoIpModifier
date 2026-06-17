using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace AutoIpChanger;

/// <summary>
/// 浮窗模式
/// </summary>
public enum FloatingMode
{
    /// <summary>方案一：纯 WPF 置顶半透明窗口，可交互</summary>
    Standard,

    /// <summary>方案三：Win32 分层窗口 + 鼠标点击穿透</summary>
    ClickThrough
}

public partial class FloatingWindow : Window
{
    // ═══════════════════════════════════════════════
    // Win32 P/Invoke
    // ═══════════════════════════════════════════════
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    // ═══════════════════════════════════════════════
    // 外观画笔
    // ═══════════════════════════════════════════════
    private static readonly SolidColorBrush StandardBg = new(Color.FromArgb(0xCC, 0x1A, 0x1A, 0x2E));
    private static readonly SolidColorBrush StandardFg = new(Color.FromArgb(0xFF, 0xEE, 0xEE, 0xEE));

    private static readonly SolidColorBrush ClickThroughBg = new(Color.FromArgb(0x66, 0x1A, 0x1A, 0x2E));
    private static readonly SolidColorBrush ClickThroughFg = new(Color.FromArgb(0xEE, 0xEE, 0xEE, 0xEE));
    private static readonly SolidColorBrush ClickThroughFgDim = new(Color.FromArgb(0x66, 0xEE, 0xEE, 0xEE));

    // 鼠标悬停时更透明
    private static readonly SolidColorBrush ClickThroughBgHover = new(Color.FromArgb(0x28, 0x1A, 0x1A, 0x2E));
    private static readonly SolidColorBrush ClickThroughFgHover = new(Color.FromArgb(0x44, 0xEE, 0xEE, 0xEE));
    private static readonly SolidColorBrush ClickThroughFgDimHover = new(Color.FromArgb(0x33, 0xEE, 0xEE, 0xEE));

    // ═══════════════════════════════════════════════
    // 字段
    // ═══════════════════════════════════════════════
    private FloatingMode _mode;
    private readonly DispatcherTimer _hoverTimer;
    private bool _mouseWasInside;

    public FloatingWindow(FloatingMode mode)
    {
        InitializeComponent();

        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _hoverTimer.Tick += OnHoverTick;
        Closed += (_, _) => _hoverTimer.Stop();

        ApplyMode(mode);
    }

    // ═══════════════════════════════════════════════
    // 模式管理
    // ═══════════════════════════════════════════════
    public FloatingMode CurrentMode => _mode;

    public void SwitchMode(FloatingMode newMode)
    {
        ApplyMode(newMode);
    }

    private void ApplyMode(FloatingMode mode)
    {
        SourceInitialized -= OnSourceInitialized;
        _hoverTimer.Stop();
        _mode = mode;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            ApplyExStyle(hwnd, mode);
            ApplyVisualMode(mode);
        }
        else
        {
            SourceInitialized += OnSourceInitialized;
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        ApplyExStyle(hwnd, _mode);
        ApplyVisualMode(_mode);
    }

    private void ApplyVisualMode(FloatingMode mode)
    {
        switch (mode)
        {
            case FloatingMode.Standard:
                OverlayBorder.Background = StandardBg;
                IpText.Foreground = StandardFg;
                PingLabel.Foreground = StandardFg;
                LossLabel.Foreground = StandardFg;
                PositionAt(SystemParameters.WorkArea.Right - Width - 20,
                           SystemParameters.WorkArea.Bottom - Height - 20);
                break;

            case FloatingMode.ClickThrough:
                _mouseWasInside = false;
                ApplyClickThroughAppearance(isHovered: false);
                PositionAt(20, 60);
                _hoverTimer.Start();
                break;
        }
    }

    // ═══════════════════════════════════════════════
    // 鼠标悬停检测（穿透模式下 MouseEnter 不触发，用定时器轮询）
    // ═══════════════════════════════════════════════
    private void OnHoverTick(object? sender, EventArgs e)
    {
        if (_mode != FloatingMode.ClickThrough) return;

        // 窗口关闭/隐藏中 Visual 会断开，跳过本次轮询
        var source = PresentationSource.FromVisual(this);
        if (source == null) return;

        GetCursorPos(out POINT pt);

        Point borderOriginWpf = OverlayBorder.PointToScreen(new Point(0, 0));
        double dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
        double dpiScaleY = source.CompositionTarget.TransformToDevice.M22;

        double left = borderOriginWpf.X * dpiScaleX;
        double top = borderOriginWpf.Y * dpiScaleY;
        double right = left + OverlayBorder.ActualWidth * dpiScaleX;
        double bottom = top + OverlayBorder.ActualHeight * dpiScaleY;

        bool inside = pt.X >= left && pt.X <= right
                      && pt.Y >= top && pt.Y <= bottom;

        if (inside != _mouseWasInside)
        {
            _mouseWasInside = inside;
            ApplyClickThroughAppearance(inside);
        }
    }

    private void ApplyClickThroughAppearance(bool isHovered)
    {
        if (isHovered)
        {
            OverlayBorder.Background = ClickThroughBgHover;
            IpText.Foreground = ClickThroughFgHover;
            PingLabel.Foreground = ClickThroughFgDimHover;
            LossLabel.Foreground = ClickThroughFgDimHover;
        }
        else
        {
            OverlayBorder.Background = ClickThroughBg;
            IpText.Foreground = ClickThroughFg;
            PingLabel.Foreground = ClickThroughFgDim;
            LossLabel.Foreground = ClickThroughFgDim;
        }
    }

    private void PositionAt(double left, double top)
    {
        Left = left;
        Top = top;
    }

    /// <summary>
    /// 核心：设置/清除 WS_EX_TRANSPARENT。
    /// </summary>
    private static void ApplyExStyle(IntPtr hwnd, FloatingMode mode)
    {
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);

        if (mode == FloatingMode.ClickThrough)
            exStyle |= WS_EX_TRANSPARENT;
        else
            exStyle &= ~WS_EX_TRANSPARENT;

        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
    }

    // ═══════════════════════════════════════════════
    // 更新显示内容
    // ═══════════════════════════════════════════════
    public void UpdateInfo(string ip, string latency, string lossRate)
    {
        Dispatcher.Invoke(() =>
        {
            IpText.Text = $"IP: {ip}";
            PingLabel.Text = $"延迟: {latency}";
            LossLabel.Text = $"丢包: {lossRate}";
        });
    }

    // ═══════════════════════════════════════════════
    // 鼠标事件
    // ═══════════════════════════════════════════════
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode == FloatingMode.Standard)
            DragMove();
    }

    private void OverlayBorder_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode == FloatingMode.Standard)
            Close();
    }
}
