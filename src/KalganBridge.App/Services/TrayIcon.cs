using System.Runtime.InteropServices;
using System.Windows.Interop;
using KalganBridge.Core.Config;
using KalganBridge.Infrastructure;

namespace KalganBridge.App.Services;

/// <summary>
/// Lightweight native Win32 system tray icon + context menu using Shell_NotifyIconW,
/// eliminating the entire System.Windows.Forms / System.Drawing runtime dependency.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WmTrayIcon = 0x8001;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;
    private const int WmNull = 0x0000;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;

    private const uint NiifWarning = 0x00000002;

    private const uint MfString = 0x00000000;
    private const uint MfChecked = 0x00000008;
    private const uint MfSeparator = 0x00000800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmNonotify = 0x0080;

    private const int CmdOpen = 1;
    private const int CmdToggleVirtual = 2;
    private const int CmdResyncGear = 3;
    private const int CmdExit = 4;
    private const int CmdAngle270 = 10;
    private const int CmdAngle540 = 11;
    private const int CmdAngle900 = 12;
    private const int CmdAngle1080 = 13;
    private const int CmdTransHShifter = 20;
    private const int CmdTransPaddles = 21;
    private const int CmdTransBoth = 22;

    private readonly App _app;
    private readonly HwndSource _hwndSource;
    private readonly IntPtr _iconHandle;
    private readonly bool _ownsIconHandle;
    private readonly uint _taskbarCreatedMsg;
    private string _currentTip = "Kalgan Bridge";
    private bool _disposed;

    public TrayIcon(App app)
    {
        _app = app;
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

        IntPtr extracted = IntPtr.Zero;
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
                extracted = ExtractIconW(IntPtr.Zero, exePath, 0);
        }
        catch { }

        if (extracted != IntPtr.Zero && extracted != new IntPtr(1))
        {
            _iconHandle = extracted;
            _ownsIconHandle = true;
        }
        else
        {
            _iconHandle = LoadIconW(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION fallback
            _ownsIconHandle = false;
        }

        var parameters = new HwndSourceParameters("KalganBridgeTrayHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        AddOrModifyIcon(NimAdd, _currentTip);
    }

    public void SetStatus(BridgeStatus status)
    {
        if (_disposed)
            return;

        string text = status switch
        {
            BridgeStatus.Active => "Kalgan Bridge — ativo",
            BridgeStatus.WaitingForWheel => "Kalgan Bridge — aguardando volante",
            BridgeStatus.VirtualUnplugged => "Kalgan Bridge — virtual desplugado",
            BridgeStatus.BusMissing => "Kalgan Bridge — driver de saída ausente",
            BridgeStatus.Error => "Kalgan Bridge — erro",
            _ => "Kalgan Bridge",
        };
        _currentTip = text;

        bool warn = status is BridgeStatus.BusMissing or BridgeStatus.Error;
        var nid = CreateBaseNotifyIconData(text, NifTip | (warn ? NifInfo : 0u));
        if (warn)
        {
            nid.szInfoTitle = "Kalgan Bridge";
            nid.szInfo = text;
            nid.dwInfoFlags = NiifWarning;
        }
        Shell_NotifyIconW(NimModify, ref nid);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try
        {
            var nid = CreateBaseNotifyIconData(string.Empty, 0);
            Shell_NotifyIconW(NimDelete, ref nid);
        }
        catch { }

        try
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
        }
        catch { }

        if (_ownsIconHandle && _iconHandle != IntPtr.Zero)
        {
            try { DestroyIcon(_iconHandle); } catch { }
        }
    }

    private void AddOrModifyIcon(uint message, string tip)
    {
        var nid = CreateBaseNotifyIconData(tip, NifMessage | NifIcon | NifTip);
        Shell_NotifyIconW(message, ref nid);
    }

    private NOTIFYICONDATAW CreateBaseNotifyIconData(string tip, uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwndSource.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WmTrayIcon,
        hIcon = _iconHandle,
        szTip = tip.Length > 127 ? tip[..127] : tip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed)
            return IntPtr.Zero;

        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            AddOrModifyIcon(NimAdd, _currentTip);
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WmTrayIcon)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WmLButtonDblClk)
            {
                _app.ShowMain();
                handled = true;
            }
            else if (mouseMsg is WmRButtonUp or WmContextMenu)
            {
                ShowContextMenu();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
            return;

        try
        {
            bool plugged = _app.Bridge?.VirtualDevicePlugged ?? true;
            var active = _app.Workspace?.GetActiveProfile();
            double angle = active?.Steering.EffectiveAngleDegrees ?? 270;
            var trans = active?.TransmissionMode ?? TransmissionInputMode.Both;

            uint Checked(bool cond) => MfString | (cond ? MfChecked : 0u);

            AppendMenuW(menu, MfString, new UIntPtr(CmdOpen), "Abrir");
            AppendMenuW(menu, MfString, new UIntPtr(CmdToggleVirtual),
                plugged ? "Desplugar Volante Virtual" : "Plugar Volante Virtual");
            AppendMenuW(menu, MfSeparator, UIntPtr.Zero, null);
            AppendMenuW(menu, Checked(Math.Abs(angle - 270) < 1), new UIntPtr(CmdAngle270), "Ângulo: 270° (Arcade / F1)");
            AppendMenuW(menu, Checked(Math.Abs(angle - 540) < 1), new UIntPtr(CmdAngle540), "Ângulo: 540° (Rally)");
            AppendMenuW(menu, Checked(Math.Abs(angle - 900) < 1), new UIntPtr(CmdAngle900), "Ângulo: 900° (G29 / Rua)");
            AppendMenuW(menu, Checked(Math.Abs(angle - 1080) < 1), new UIntPtr(CmdAngle1080), "Ângulo: 1080° (Caminhão / Real)");
            AppendMenuW(menu, MfSeparator, UIntPtr.Zero, null);
            AppendMenuW(menu, Checked(trans == TransmissionInputMode.HShifterOnly), new UIntPtr(CmdTransHShifter), "Troca: Somente Câmbio H");
            AppendMenuW(menu, Checked(trans == TransmissionInputMode.PaddlesOnly), new UIntPtr(CmdTransPaddles), "Troca: Somente Borboletas");
            AppendMenuW(menu, Checked(trans == TransmissionInputMode.Both), new UIntPtr(CmdTransBoth), "Troca: Ambos (Câmbio + Borboletas)");
            AppendMenuW(menu, MfSeparator, UIntPtr.Zero, null);
            AppendMenuW(menu, MfString, new UIntPtr(CmdResyncGear), "Câmbio H: assumir 1ª marcha");
            AppendMenuW(menu, MfSeparator, UIntPtr.Zero, null);
            AppendMenuW(menu, MfString, new UIntPtr(CmdExit), "Sair");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwndSource.Handle);
            uint cmd = TrackPopupMenuEx(
                menu,
                TpmRightButton | TpmReturnCmd | TpmNonotify,
                pt.X,
                pt.Y,
                _hwndSource.Handle,
                IntPtr.Zero);
            PostMessageW(_hwndSource.Handle, WmNull, IntPtr.Zero, IntPtr.Zero);

            switch ((int)cmd)
            {
                case CmdOpen:
                    _app.ShowMain();
                    break;
                case CmdToggleVirtual:
                    _app.SetVirtualPlugged(!plugged);
                    break;
                case CmdAngle270:
                    _app.SetEffectiveAngle(270);
                    break;
                case CmdAngle540:
                    _app.SetEffectiveAngle(540);
                    break;
                case CmdAngle900:
                    _app.SetEffectiveAngle(900);
                    break;
                case CmdAngle1080:
                    _app.SetEffectiveAngle(1080);
                    break;
                case CmdTransHShifter:
                    _app.SetTransmissionMode(TransmissionInputMode.HShifterOnly);
                    break;
                case CmdTransPaddles:
                    _app.SetTransmissionMode(TransmissionInputMode.PaddlesOnly);
                    break;
                case CmdTransBoth:
                    _app.SetTransmissionMode(TransmissionInputMode.Both);
                    break;
                case CmdResyncGear:
                    _app.Bridge?.SetAssumedGear(1);
                    break;
                case CmdExit:
                    _app.ExitApp();
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIconW(IntPtr hInst, string lpszExeFileName, uint nIconIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
}
