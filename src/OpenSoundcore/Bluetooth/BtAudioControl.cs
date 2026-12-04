using System.Runtime.InteropServices;
using OpenSoundcore.Services;

namespace OpenSoundcore.Bluetooth;

/// <summary>
/// Connects / disconnects a Bluetooth audio device the same way the Windows volume flyout does:
/// via KSPROPERTY_ONESHOT_RECONNECT / KSPROPERTY_ONESHOT_DISCONNECT on the Bluetooth audio KS filter.
/// No third-party tools are required.
/// </summary>
public static class BtAudioControl
{
    private static readonly Guid KsPropSetIdBtAudio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
    private const uint KsPropertyOneshotReconnect = 0;
    private const uint KsPropertyOneshotDisconnect = 1;
    private const uint KsPropertyTypeGet = 0x00000001;

    public static Task<int> ConnectAsync(ulong address, string name) => Task.Run(() => Invoke(address, name, KsPropertyOneshotReconnect));
    public static Task<int> DisconnectAsync(ulong address, string name) => Task.Run(() => Invoke(address, name, KsPropertyOneshotDisconnect));

    /// <summary>Returns the KS filter ids that belong to the given device (diagnostics).</summary>
    public static List<string> FindFilters(ulong address, string name)
    {
        var result = new List<string>();
        RunSta(() => result = FindFiltersCore(address, name).Select(f => f.Id).ToList());
        return result;
    }

    private static int Invoke(ulong address, string name, uint property)
    {
        int count = 0;
        RunSta(() =>
        {
            foreach (var filter in FindFiltersCore(address, name))
            {
                try
                {
                    var iid = typeof(IKsControl).GUID;
                    filter.Device.Activate(ref iid, 0x17 /* CLSCTX_ALL */, IntPtr.Zero, out var obj);
                    var ks = (IKsControl)obj;
                    var prop = new KsProperty { Set = KsPropSetIdBtAudio, Id = property, Flags = KsPropertyTypeGet };
                    int size = Marshal.SizeOf<KsProperty>();
                    var ptr = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.StructureToPtr(prop, ptr, false);
                        int hr = ks.KsProperty(ptr, (uint)size, IntPtr.Zero, 0, out _);
                        Log.Info($"KS {(property == 0 ? "reconnect" : "disconnect")} on {filter.Id}: hr=0x{hr:X8}");
                        if (hr >= 0) count++;
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(ptr);
                        Marshal.ReleaseComObject(ks);
                    }
                }
                catch (Exception e)
                {
                    Log.Warn($"KS property call failed on {filter.Id}: {e.Message}");
                }
            }
        });
        return count;
    }

    private sealed record Filter(string Id, IMMDevice Device);

    private static List<Filter> FindFiltersCore(ulong address, string name)
    {
        var result = new List<Filter>();
        var mac = address.ToString("x12");
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        try
        {
            foreach (var flow in new[] { 0 /* render */, 1 /* capture */ })
            {
                if (enumerator.EnumAudioEndpoints(flow, 0x0F /* all states */, out var collection) != 0) continue;
                collection.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    try
                    {
                        collection.Item(i, out var endpoint);
                        var friendly = GetFriendlyName(endpoint);
                        var topologyIid = typeof(IDeviceTopology).GUID;
                        endpoint.Activate(ref topologyIid, 0x17, IntPtr.Zero, out var topoObj);
                        var topology = (IDeviceTopology)topoObj;
                        topology.GetConnector(0, out var connector);
                        connector.GetDeviceIdConnectedTo(out var filterId);
                        if (string.IsNullOrEmpty(filterId)) continue;

                        bool isBluetooth = filterId.Contains("bthenum", StringComparison.OrdinalIgnoreCase)
                                           || filterId.Contains("bthhfenum", StringComparison.OrdinalIgnoreCase)
                                           || filterId.Contains("bthle", StringComparison.OrdinalIgnoreCase);
                        bool matches = filterId.Contains(mac, StringComparison.OrdinalIgnoreCase)
                                       || (isBluetooth && !string.IsNullOrEmpty(name) && friendly != null
                                           && friendly.Contains(name, StringComparison.OrdinalIgnoreCase));
                        if (!matches || result.Any(f => f.Id.Equals(filterId, StringComparison.OrdinalIgnoreCase))) continue;
                        if (enumerator.GetDevice(filterId, out var filterDevice) == 0)
                            result.Add(new Filter(filterId, filterDevice));
                    }
                    catch (Exception e)
                    {
                        Log.Info("Audio endpoint inspection failed: " + e.Message);
                    }
                }
            }
        }
        catch (Exception e)
        {
            Log.Warn("Audio endpoint enumeration failed: " + e.Message);
        }
        return result;
    }

    private static string? GetFriendlyName(IMMDevice device)
    {
        try
        {
            if (device.OpenPropertyStore(0 /* STGM_READ */, out var store) != 0) return null;
            var key = new PropertyKey { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try
            {
                return pv.Vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(pv.Pointer) : null;
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }
        catch
        {
            return null;
        }
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();
        if (error != null) throw error;
    }

    // ------------------------------------------------------------------ COM interop

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [StructLayout(LayoutKind.Sequential)]
    private struct KsProperty
    {
        public Guid Set;
        public uint Id;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Fmtid;
        public uint Pid;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceTopology
    {
        [PreserveSig] int GetConnectorCount(out uint count);
        [PreserveSig] int GetConnector(uint index, out IConnector connector);
        [PreserveSig] int GetSubunitCount(out uint count);
        [PreserveSig] int GetSubunit(uint index, out IntPtr subunit);
        [PreserveSig] int GetPartById(uint id, out IntPtr part);
        [PreserveSig] int GetDeviceId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSignalPath(IntPtr from, IntPtr to, [MarshalAs(UnmanagedType.Bool)] bool rejectMixedPaths, out IntPtr parts);
    }

    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IConnector
    {
        [PreserveSig] int GetType(out int type);
        [PreserveSig] int GetDataFlow(out int flow);
        [PreserveSig] int ConnectTo(IConnector connectTo);
        [PreserveSig] int Disconnect();
        [PreserveSig] int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);
        [PreserveSig] int GetConnectedTo(out IConnector connectedTo);
        [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IKsControl
    {
        [PreserveSig] int KsProperty(IntPtr property, uint propertyLength, IntPtr data, uint dataLength, out uint bytesReturned);
        [PreserveSig] int KsMethod(IntPtr method, uint methodLength, IntPtr data, uint dataLength, out uint bytesReturned);
        [PreserveSig] int KsEvent(IntPtr evt, uint eventLength, IntPtr data, uint dataLength, out uint bytesReturned);
    }
}
