using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace TouchThatDial;

/// <summary>An active playback device.</summary>
internal sealed record OutputDevice(string Id, string Name);

/// <summary>Lists the playback devices and changes which one is the Windows default.</summary>
internal static class OutputSwitcher
{
    // Reading a device's name takes around 60 ms, too slow to repeat on every use, so names are remembered by id.
    private static readonly ConcurrentDictionary<string, string> Names = new();

    /// <summary>Reads every output's name in the background, so later calls don't wait and renames are picked up.</summary>
    public static void RefreshNames() => Task.Run(() =>
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    try { Names[device.ID] = device.FriendlyName; }
                    catch (COMException) { } // unplugged mid-enumeration
                }
            }
        }
        catch (Exception ex) { Log.Write("Reading output device names failed", ex); }
    });

    private static string NameOf(MMDevice device) => Names.GetOrAdd(device.ID, _ => device.FriendlyName);

    /// <summary>Active outputs sorted by name, and the index of the current default (-1 if there is none).</summary>
    public static (IReadOnlyList<OutputDevice> Devices, int Current) List()
    {
        var devices = new List<OutputDevice>();
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                try { devices.Add(new OutputDevice(device.ID, NameOf(device))); }
                catch (COMException) { } // unplugged mid-enumeration
            }
        }
        devices.Sort((a, b) =>
        {
            int byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : string.CompareOrdinal(a.Id, b.Id);
        });
        string? current = DefaultId(enumerator, Role.Multimedia);
        return (devices, devices.FindIndex(d => d.Id == current));
    }

    /// <summary>Name of the default output, or null if there is none.</summary>
    public static string? CurrentName()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return NameOf(device);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes the device the default output. The separate "default communications device" moves along only if it
    /// was the same device as the old default, so a headset set aside for voice chat stays where it is.
    /// Throws if Windows refuses, e.g. because the device was unplugged.
    /// </summary>
    public static void SetDefault(string id)
    {
        using var enumerator = new MMDeviceEnumerator();
        string? communications = DefaultId(enumerator, Role.Communications);
        bool moveCommunications = communications is null || communications == DefaultId(enumerator, Role.Multimedia);

        object client = new PolicyConfigClient();
        try
        {
            var policy = (IPolicyConfig)client;
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, Role.Multimedia));
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, Role.Console));
            if (moveCommunications) Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, Role.Communications));
        }
        finally
        {
            Marshal.ReleaseComObject(client);
        }
    }

    private static string? DefaultId(MMDeviceEnumerator enumerator, Role role)
    {
        try
        {
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, role);
            return device.ID;
        }
        catch (COMException)
        {
            return null;
        }
    }

    // Windows has no documented call for changing the default device. This is the interface its own Sound control
    // panel uses, unchanged since Windows 7. Only SetDefaultEndpoint is called; the rest just hold its vtable slot.
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, Role role);
    }
}
