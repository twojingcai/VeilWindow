using VeilWindow.Native;

namespace VeilWindow.Services;

public static class ProcessPriorityService
{
    public static void SetPriority(IEnumerable<uint> pids, bool high)
    {
        var priority = high ? Win32.HIGH_PRIORITY_CLASS : Win32.NORMAL_PRIORITY_CLASS;
        foreach (var pid in pids.Distinct())
        {
            var handle = Win32.OpenProcess(Win32.PROCESS_SET_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) continue;
            try
            {
                Win32.SetPriorityClass(handle, priority);
            }
            finally
            {
                Win32.CloseHandle(handle);
            }
        }
    }
}
