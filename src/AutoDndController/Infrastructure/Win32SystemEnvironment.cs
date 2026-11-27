using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using AutoDndController.Interfaces;

namespace AutoDndController.Infrastructure;

[SupportedOSPlatform("windows")]
public sealed class Win32SystemEnvironment : ISystemEnvironment
{
    private const int TitleBufferSize = 512;
    private const uint ClsCtxLocalServer = 4u;
    private const string ProfileUnrestricted =
        "Microsoft.QuietHoursProfile.Unrestricted";
    private const string ProfilePriorityOnly =
        "Microsoft.QuietHoursProfile.PriorityOnly";

    private static Guid _clsIdQuietHours =
        new("f53321fa-34f8-4b7f-b9a3-361877cb94cf");
    private static Guid _iidQuietHours =
        new("6bff4732-81ec-4ffb-ae67-b6c1bc29631f");
    private static ulong _wnfDndStateName = 0x0d83063ea3bf1c75UL;

    [ComImport]
    [Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IQuietHoursSettings
    {
        void GetUserSelectedProfile(
            [MarshalAs(UnmanagedType.LPWStr)] out string profileId);

        void SetUserSelectedProfile(
            [MarshalAs(UnmanagedType.LPWStr)] string profileId);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(
        IntPtr hWnd,
        StringBuilder text,
        int count);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(
        IntPtr hWnd,
        out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        ref Guid riid,
        out IntPtr ppv);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryWnfStateData(
        ref ulong stateName,
        IntPtr typeId,
        IntPtr explicitScope,
        out uint changeStamp,
        byte[] buffer,
        ref uint bufferSize);

    public DateTime Now => DateTime.Now;

    public (string ProcessName, string Title) GetForegroundWindowInfo()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return (string.Empty, string.Empty);
        }

        var titleBuilder = new StringBuilder(TitleBufferSize);
        int len = GetWindowText(hwnd, titleBuilder, TitleBufferSize);
        string title = len > 0 ? titleBuilder.ToString() : string.Empty;

        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return (string.Empty, title);
        }

        try
        {
            using Process proc = Process.GetProcessById((int)pid);
            return ($"{proc.ProcessName}.exe", title);
        }
        catch
        {
            return (string.Empty, title);
        }
    }

    public int GetIdleSeconds()
    {
        var info = new LastInputInfo
        {
            cbSize = (uint)Marshal.SizeOf<LastInputInfo>()
        };
        if (!GetLastInputInfo(ref info))
        {
            return 0;
        }

        uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return (int)(elapsedMs / 1000U);
    }

    public bool IsFullscreenAppActive()
    {
        int hr = SHQueryUserNotificationState(out int state);
        return hr == 0 && state is 2 or 3 or 4;
    }

    public bool SetOsDndState(bool enable)
    {
        string target = enable ? ProfilePriorityOnly : ProfileUnrestricted;
        return TryWithQuietHours(qh =>
        {
            qh.SetUserSelectedProfile(target);
            return true;
        }, out bool ok) && ok;
    }

    public bool GetOsDndState()
    {
        if (TryWithQuietHours(qh =>
        {
            qh.GetUserSelectedProfile(out string profile);
            return !string.Equals(
                profile,
                ProfileUnrestricted,
                StringComparison.OrdinalIgnoreCase);
        }, out bool enabled))
        {
            return enabled;
        }

        return QueryWnfDndFallback();
    }

    private static bool TryWithQuietHours<T>(
        Func<IQuietHoursSettings, T> action,
        out T result)
    {
        IntPtr ptr = IntPtr.Zero;
        object? rcw = null;
        try
        {
            int hr = CoCreateInstance(
                ref _clsIdQuietHours,
                IntPtr.Zero,
                ClsCtxLocalServer,
                ref _iidQuietHours,
                out ptr);
            if (hr != 0 || ptr == IntPtr.Zero)
            {
                result = default!;
                return false;
            }

            rcw = Marshal.GetTypedObjectForIUnknown(
                ptr, typeof(IQuietHoursSettings));
            result = action((IQuietHoursSettings)rcw);
            return true;
        }
        catch
        {
            result = default!;
            return false;
        }
        finally
        {
            if (rcw is not null && Marshal.IsComObject(rcw))
            {
                Marshal.FinalReleaseComObject(rcw);
            }
            if (ptr != IntPtr.Zero)
            {
                Marshal.Release(ptr);
            }
        }
    }

    private static bool QueryWnfDndFallback()
    {
        byte[] buf = new byte[4];
        uint size = (uint)buf.Length;
        int status = NtQueryWnfStateData(
            ref _wnfDndStateName,
            IntPtr.Zero,
            IntPtr.Zero,
            out _,
            buf,
            ref size);
        return status == 0 && size >= 4 && BitConverter.ToInt32(buf, 0) > 0;
    }
}
