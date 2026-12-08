using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ServerPoiNavigator;

internal sealed class NativeMapWindow(nint handle)
{
    internal static NativeMapWindow Find()
    {
        var windows = new List<nint>();
        foreach (var process in Process.GetProcessesByName("7DaysToDie"))
        {
            using (process)
            {
                if (process.MainWindowHandle != 0)
                    windows.Add(process.MainWindowHandle);
            }
        }
        if (windows.Count != 1)
            throw new InvalidOperationException("请保留一个已打开地图的七日杀窗口。");
        return new NativeMapWindow(windows[0]);
    }

    internal Rectangle Bounds
    {
        get
        {
            var origin = Point.Empty;
            if (!GetClientRect(handle, out var rect) || !ClientToScreen(handle, ref origin) || rect.Right < 400 || rect.Bottom < 300)
                throw new InvalidOperationException("无法读取七日杀窗口。");
            return new Rectangle(origin.X, origin.Y, rect.Right, rect.Bottom);
        }
    }

    internal async Task Activate()
    {
        if (IsIconic(handle))
            ShowWindow(handle, 9);
        SetForegroundWindow(handle);
        await Task.Delay(400);
        RequireForeground();
    }

    internal Bitmap Capture(Rectangle region)
    {
        RequireForeground();
        if (!Bounds.Contains(region))
            throw new InvalidOperationException("七日杀窗口尺寸已改变，请重新校准。");

        var image = new Bitmap(region.Width, region.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            graphics.CopyFromScreen(region.Location, Point.Empty, region.Size);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    internal void Move(Point point)
    {
        RequireForeground();
        if (!Bounds.Contains(point) || WindowFromPoint(point) != handle)
            throw new InvalidOperationException("游戏地图被另一个窗口遮挡。");
        if (!SetCursorPos(point.X, point.Y))
            throw new Win32Exception();
    }

    internal async Task Click(Point point, bool right = false)
    {
        Move(point);
        await Task.Delay(70);
        EnsureCursor(point);
        Mouse(right ? 0x0008u : 0x0002u);
        try
        {
            await Task.Delay(65);
        }
        finally
        {
            Mouse(right ? 0x0010u : 0x0004u);
        }
    }

    internal async Task Drag(Point from, Point to)
    {
        Move(from);
        await Task.Delay(70);
        EnsureCursor(from);
        Mouse(0x0002);
        try
        {
            await Task.Delay(70);
            for (int step = 1; step <= 6; step++)
            {
                Move(new Point(from.X + (to.X - from.X) * step / 6, from.Y + (to.Y - from.Y) * step / 6));
                await Task.Delay(35);
            }
        }
        finally
        {
            Mouse(0x0004);
        }
        await Task.Delay(180);
    }

    internal async Task ZoomOut(Point pixel)
    {
        Move(pixel);
        await Task.Delay(70);
        for (int i = 0; i < 4; i++)
        {
            EnsureCursor(pixel);
            Mouse(0x0800, unchecked((uint)-120));
            await Task.Delay(90);
        }
    }

    internal void EnsureCursor(Point expected)
    {
        RequireForeground();
        if (Cursor.Position != expected || WindowFromPoint(expected) != handle)
            throw new InvalidOperationException("检测到光标或窗口变化，已停止落点。");
        if ((GetAsyncKeyState(0x11) & 0x8000) != 0 || (GetAsyncKeyState(0x10) & 0x8000) != 0 ||
            (GetAsyncKeyState(0x12) & 0x8000) != 0 || (GetAsyncKeyState(1) & 0x8000) != 0 ||
            (GetAsyncKeyState(2) & 0x8000) != 0)
            throw new InvalidOperationException("请松开鼠标和修饰键后重试。");
    }

    internal async Task EnterName(Point field, string name)
    {
        EnsureCursor(field);
        foreach (char character in name)
        {
            RequireForeground();
            Key(0, character, 4);
            Key(0, character, 6);
            await Task.Delay(12);
        }
    }

    internal void SubmitName(Point field)
    {
        EnsureCursor(field);
        Key(13, 0, 0);
        Key(13, 0, 2);
    }

    private void RequireForeground()
    {
        if (GetForegroundWindow() != handle)
            throw new InvalidOperationException("请将七日杀切到前台并打开 M 地图。");
    }

    private static void Mouse(uint flags, uint data = 0)
    {
        var input = new Input { Pointer = new MouseInput { Flags = flags, Data = data } };
        Send(input);
    }

    private static void Key(ushort key, ushort scan, uint flags)
    {
        var input = new Input { Type = 1, Keyboard = new KeyboardInput { Key = key, Scan = scan, Flags = flags } };
        Send(input);
    }

    private static void Send(Input input)
    {
        if (SendInput(1, ref input, Marshal.SizeOf<Input>()) != 1)
            throw new InvalidOperationException("Windows 未能向游戏发送输入。");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)]
        public uint Type;
        [FieldOffset(8)]
        public MouseInput Pointer;
        [FieldOffset(8)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public nint Extra;
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ref Input input, int size);
}
