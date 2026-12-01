using System.Runtime.InteropServices;
using VeilWindow.Native;

namespace VeilWindow.Services;

public static class AudioService
{
    private static readonly Guid SessionManager2Iid = new("7ab33678-9761-4acd-9782-6dc42975e9ae");

    public static void SetMute(IEnumerable<uint> pids, bool muted)
    {
        var target = new HashSet<uint>(pids);
        if (target.Count == 0) return;

        var context = Guid.Empty;
        object? managerObj = null;
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessions = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            enumerator.GetDefaultAudioEndpoint((int)EDataFlow.Render, (int)ERole.Multimedia, out device);
            var iid = SessionManager2Iid;
            device.Activate(ref iid, 1, IntPtr.Zero, out managerObj);
            manager = (IAudioSessionManager2)managerObj;
            manager.GetSessionEnumerator(out sessions);
            sessions.GetCount(out var count);

            for (var i = 0; i < count; i++)
            {
                IAudioSessionControl2? session = null;
                try
                {
                    sessions.GetSession(i, out session);
                    session.GetProcessId(out var pid);
                    if (!target.Contains(pid)) continue;
                    if (session is ISimpleAudioVolume volume)
                        volume.SetMute(muted, ref context);
                }
                catch
                {
                    // A session may disappear between enumeration and mutation; ignore.
                }
                finally
                {
                    if (session is not null) Marshal.ReleaseComObject(session);
                }
            }
        }
        catch
        {
            // Audio endpoint may be unavailable (no sound device); silently skip.
        }
        finally
        {
            if (sessions is not null) Marshal.ReleaseComObject(sessions);
            if (manager is not null) Marshal.ReleaseComObject(manager);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
            if (managerObj is not null && !ReferenceEquals(managerObj, manager)) Marshal.ReleaseComObject(managerObj);
        }
    }

    public static void UnmuteAllTracked(IEnumerable<uint> pids) => SetMute(pids, false);
}
