using System.Runtime.InteropServices;
using KalganBridge.Core.Config;
using KalganBridge.Core.Input;

namespace KalganBridge.Infrastructure.Output;

/// <summary>
/// Sends optional PC keyboard keystrokes via Win32 SendInput when mapped physical wheel/shifter buttons are pressed.
/// Tracks held virtual keys and releases cleanly on suspend, unplug, or exit.
/// </summary>
public sealed class KeyboardMacroOutput : IDisposable
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const uint KeyEventFScanCode = 0x0008;
    private const uint MapVkToVsc = 0;

    private readonly HashSet<ushort> _heldKeys = new();
    private readonly HashSet<ushort> _desiredKeys = new();
    private readonly List<ushort> _toRelease = new();
    private readonly INPUT[] _inputBuf = new INPUT[1];

    public void Update(RawInputState raw, IReadOnlyList<KeyButtonBinding>? bindings, bool active)
    {
        if (!active || bindings is null || bindings.Count == 0)
        {
            ReleaseAll();
            return;
        }

        _desiredKeys.Clear();
        for (int i = 0; i < bindings.Count; i++)
        {
            var b = bindings[i];
            if (b.VirtualKey != 0 && raw.IsPressed(b.PhysicalButton))
                _desiredKeys.Add(b.VirtualKey);
        }

        if (_heldKeys.Count > 0)
        {
            _toRelease.Clear();
            foreach (ushort vk in _heldKeys)
            {
                if (!_desiredKeys.Contains(vk))
                    _toRelease.Add(vk);
            }
            for (int i = 0; i < _toRelease.Count; i++)
            {
                ushort vk = _toRelease[i];
                SendKey(vk, keyUp: true);
                _heldKeys.Remove(vk);
            }
        }

        foreach (ushort vk in _desiredKeys)
        {
            if (_heldKeys.Add(vk))
                SendKey(vk, keyUp: false);
        }
    }

    public void ReleaseAll()
    {
        if (_heldKeys.Count == 0)
            return;

        _toRelease.Clear();
        foreach (ushort vk in _heldKeys)
            _toRelease.Add(vk);
        for (int i = 0; i < _toRelease.Count; i++)
            SendKey(_toRelease[i], keyUp: true);
        _heldKeys.Clear();
    }

    public void Dispose() => ReleaseAll();

    private void SendKey(ushort vk, bool keyUp)
    {
        ushort scan = (ushort)MapVirtualKeyW(vk, MapVkToVsc);
        _inputBuf[0] = new INPUT
        {
            type = InputKeyboard,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = scan == 0 ? vk : (ushort)0,
                    wScan = scan,
                    dwFlags = (scan != 0 ? KeyEventFScanCode : 0u) | (keyUp ? KeyEventFKeyUp : 0u),
                },
            },
        };
        SendInput(1, _inputBuf, Marshal.SizeOf<INPUT>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;
        [FieldOffset(0)]
        public KEYBDINPUT ki;
        [FieldOffset(0)]
        public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);
}
