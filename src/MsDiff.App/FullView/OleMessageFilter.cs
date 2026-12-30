using System.Runtime.InteropServices;

namespace MsDiff.App.FullView;

/// <summary>起動した直後など、Officeが忙しくて呼び出しを断ったときに、少し待ってからやり直す。</summary>
internal sealed class OleMessageFilter : OleMessageFilter.IOleMessageFilter
{
    private const int RetryInterval = 200;

    /// <summary>この時間を過ぎても断られるときは、確認画面などが出ているとみなして、エラーにする。</summary>
    private const int MaxWait = 30_000;

    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IOleMessageFilter
    {
        [PreserveSig]
        int HandleInComingCall(int callType, nint task, int tickCount, nint interfaceInfo);

        [PreserveSig]
        int RetryRejectedCall(nint task, int tickCount, int rejectType);

        [PreserveSig]
        int MessagePending(nint task, int tickCount, int pendingType);
    }

    /// <summary>今のスレッドで有効にする。スレッドが終わるまで続く。</summary>
    public static void Register() => _ = CoRegisterMessageFilter(new OleMessageFilter(), out _);

    int IOleMessageFilter.HandleInComingCall(int callType, nint task, int tickCount, nint interfaceInfo) => 0; // SERVERCALL_ISHANDLED

    /// <param name="tickCount">最初に呼び出してからの時間（ミリ秒）。</param>
    /// <returns>やり直すまでの時間。-1でやめる。</returns>
    int IOleMessageFilter.RetryRejectedCall(nint task, int tickCount, int rejectType) => tickCount < MaxWait ? RetryInterval : -1;

    int IOleMessageFilter.MessagePending(nint task, int tickCount, int pendingType) => 2; // PENDINGMSG_WAITDEFPROCESS

    [DllImport("ole32.dll")]
    private static extern int CoRegisterMessageFilter(IOleMessageFilter filter, out IOleMessageFilter previous);
}
