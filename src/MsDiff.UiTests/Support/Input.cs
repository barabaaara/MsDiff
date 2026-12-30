using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace MsDiff.UiTests.Support;

/// <summary>マウスとキーボードの操作。利用者が操作したときと同じ経路で、Windowsに入力を送る。</summary>
internal static class Input
{
    private const uint LeftDown = 0x2, LeftUp = 0x4, RightDown = 0x8, RightUp = 0x10, WheelTurn = 0x800;
    private const uint ExtendedKey = 0x1, KeyRelease = 0x2;

    public static void MoveTo(Point point)
    {
        NativeMethods.UsePhysicalPixels();
        if (!NativeMethods.SetCursorPos((int)Math.Round(point.X), (int)Math.Round(point.Y))) throw CreateError();
        Thread.Sleep(15);
    }

    public static void Click(Point point)
    {
        MoveTo(point);
        SendMouse(LeftDown);
        SendMouse(LeftUp);
        Thread.Sleep(30);
    }

    public static void RightClick(Point point)
    {
        MoveTo(point);
        SendMouse(RightDown);
        Thread.Sleep(50);
        SendMouse(RightUp);
        Thread.Sleep(30);
    }

    public static void DoubleClick(Point point)
    {
        Click(point);
        SendMouse(LeftDown);
        SendMouse(LeftUp);
        Thread.Sleep(30);
    }

    public static void Drag(Point from, Point to)
    {
        const int steps = 12;
        MoveTo(from);
        SendMouse(LeftDown);
        try
        {
            Thread.Sleep(50);
            for (var i = 1; i <= steps; i++) MoveTo(from + (to - from) * i / steps);
            Thread.Sleep(100);
        }
        finally
        {
            SendMouse(LeftUp);
        }

        Thread.Sleep(30);
    }

    /// <param name="notches">回す量。正の値で奥（上）へ回す。</param>
    public static void Wheel(Point point, int notches, ModifierKeys modifiers = ModifierKeys.None)
    {
        MoveTo(point);
        WithModifiers(modifiers, () =>
        {
            for (var i = 0; i < Math.Abs(notches); i++)
            {
                SendMouse(WheelTurn, Math.Sign(notches) * 120);
                Thread.Sleep(20);
            }
        });
    }

    public static void Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => WithModifiers(modifiers, () =>
    {
        SendKey(key, isDown: true);
        SendKey(key, isDown: false);
    });

    private static void WithModifiers(ModifierKeys modifiers, Action action)
    {
        var keys = new[] { (ModifierKeys.Control, Key.LeftCtrl), (ModifierKeys.Shift, Key.LeftShift), (ModifierKeys.Alt, Key.LeftAlt) }
            .Where(k => modifiers.HasFlag(k.Item1)).Select(k => k.Item2).ToArray();
        try
        {
            foreach (var key in keys) SendKey(key, isDown: true);
            action();
            Thread.Sleep(30); // 相手が読み取る前に、修飾キーを離さない
        }
        finally
        {
            foreach (var key in keys.Reverse()) SendKey(key, isDown: false); // 失敗しても、押したままにしない
        }
    }

    private static void SendMouse(uint flags, int data = 0) =>
        Send(new NativeInput { Type = 0, Data = new NativeInputData { Mouse = new NativeMouseInput { Flags = flags, Data = data } } });

    private static void SendKey(Key key, bool isDown)
    {
        var code = (uint)KeyInterop.VirtualKeyFromKey(key);
        var isExtended = key is Key.Up or Key.Down or Key.Left or Key.Right or Key.PageUp or Key.PageDown or Key.Home or Key.End;
        Send(new NativeInput
        {
            Type = 1,
            Data = new NativeInputData
            {
                Key = new NativeKeyInput
                {
                    VirtualKey = (ushort)code,
                    ScanCode = (ushort)NativeMethods.MapVirtualKey(code, 0),
                    Flags = (isExtended ? ExtendedKey : 0) | (isDown ? 0 : KeyRelease),
                },
            },
        });
    }

    private static void Send(NativeInput input)
    {
        if (NativeMethods.SendInput(1, [input], Marshal.SizeOf<NativeInput>()) != 1) throw CreateError();
        Thread.Sleep(5);
    }

    private static InvalidOperationException CreateError() =>
        new("マウスとキーボードの操作を送れませんでした。画面のロックやリモートデスクトップの切断で起きることがあります。");
}
