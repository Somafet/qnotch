using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace QNotch.Modules.Devices;

internal interface IDeviceDiscovery
{
    IDisposable Start(string id, string name, int port, Action<DevicePeer[]> changed);
}

internal static class DeviceAddresses
{
    /// <summary>This computer's IPv4 networks. Virtual adapters (WSL, Hyper-V) have no gateway.</summary>
    internal static (IPAddress Address, int Prefix, bool Gateway)[] Networks() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up).Select(n => n.GetIPProperties())
        .SelectMany(p => p.UnicastAddresses.Where(a => DeviceProtocol.LocalAddress(a.Address.ToString()) && !IPAddress.IsLoopback(a.Address))
            .Select(a => (a.Address, a.PrefixLength, p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork)))).ToArray();

    /// <summary>The addresses worth typing on another computer: real networks and Tailscale, or everything when there are none.</summary>
    internal static string[] Reachable((IPAddress Address, int Prefix, bool Gateway)[] own)
    {
        var useful = own.Where(n => n.Gateway || Overlay(n.Address)).ToArray();
        return (useful.Length > 0 ? useful : own).OrderBy(n => Overlay(n.Address)).Select(n => n.Address.ToString()).Distinct().ToArray();
    }

    /// <summary>A computer often has several addresses, and most of them only work on that computer.</summary>
    internal static string? Best(IEnumerable<IPAddress> addresses, (IPAddress Address, int Prefix, bool Gateway)[] own) =>
        addresses.Where(a => DeviceProtocol.LocalAddress(a.ToString())).OrderBy(a =>
            own.Any(n => n.Address.Equals(a)) ? 4
            : own.Any(n => n.Gateway && new IPNetwork(Network(n.Address, n.Prefix), n.Prefix).Contains(a)) ? 0
            : Overlay(a) ? 2 : a.GetAddressBytes() is [169, 254, ..] ? 3 : 1).FirstOrDefault()?.ToString();

    static bool Overlay(IPAddress address) => address.GetAddressBytes() is [100, >= 64 and <= 127, ..];
    static IPAddress Network(IPAddress address, int prefix)
    {
        var bits = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
        var bytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, prefix == 0 ? 0 : bits & uint.MaxValue << 32 - prefix);
        return new(bytes);
    }

    /// <summary>The DNS-SD answer holds one address of possibly many, so ask for all of them.</summary>
    internal static async Task Find(string? host, IPAddress answer, Action<string?> found)
    {
        IPAddress[] all = [];
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            if (!string.IsNullOrEmpty(host))
                all = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException) { }
        found(Best(all.Append(answer), Networks()));
    }
}

internal sealed unsafe partial class DeviceDiscovery : IDeviceDiscovery
{
    const string Service = "_qnotch._tcp.local";
    const int Pending = 9506;
    public IDisposable Start(string id, string name, int port, Action<DevicePeer[]> changed) =>
        new Session(id, name, port, changed);

    internal static string Label(string name)
    {
        var result = new StringBuilder();
        int bytes = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            if (Rune.IsControl(rune) || rune.Value is 0x2028 or 0x2029 ||
                Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.Format) continue;
            if (result.Length + rune.Utf16SequenceLength > 80 || (bytes += rune.Utf8SequenceLength) > 200) break;
            result.Append(rune);
        }
        return result.ToString().Trim();
    }

    // Static entry points remain callable even after cancellation. A late callback
    // can release its own answer without ever dereferencing a stale managed handle.
    static readonly ConcurrentDictionary<nint, Query> queries = new();
    static long next;
    sealed class Query(Session owner, string name)
    {
        public readonly Session Owner = owner;
        public readonly string Name = name;
        public readonly nint Token = (nint)Interlocked.Increment(ref next);
        public readonly nint Cancel = (nint)NativeMemory.AllocZeroed((nuint)sizeof(nint));
        public void Free()
        {
            if (queries.TryRemove(Token, out _)) NativeMemory.Free((void*)Cancel);
        }
    }

    sealed class Session : IDisposable
    {
        readonly string id;
        readonly Action<DevicePeer[]> changed;
        readonly Dictionary<string, DevicePeer> found = [];
        readonly Dictionary<string, Query> resolving = [];
        readonly Dictionary<string, Query> locating = [];
        readonly HashSet<string> listed = [];
        readonly Query browse, registration;
        nint registered;
        bool closed;

        public Session(string id, string name, int port, Action<DevicePeer[]> changed)
        {
            this.id = id;
            this.changed = changed;
            browse = new(this, Service);
            registration = new(this, id + "." + Service);
            queries[browse.Token] = browse;
            queries[registration.Token] = registration;
            fixed (char* v = "v", n = "n", version = "1", label = Label(name))
            {
                char** keys = stackalloc char*[2] { v, n };
                char** values = stackalloc char*[2] { version, label };
                var instance = DnsServiceConstructInstance(registration.Name, Dns.GetHostName() + ".local", 0, 0,
                    (ushort)port, 0, 0, 2, keys, values);
                var request = new Register { Version = 1, Instance = instance, Callback = &Registered, Context = registration.Token };
                if (instance == 0 || DnsServiceRegister(ref request, 0) != Pending) registration.Free();
                if (instance != 0) DnsServiceFreeInstance(instance);
            }
            fixed (char* service = Service)
            {
                var request = new Request { Version = 1, Name = service, Callback = &Browsed, Context = browse.Token };
                if (DnsServiceBrowse(ref request, browse.Cancel) != Pending) browse.Free();
            }
        }

        public void RegisteredInstance(int status, nint instance)
        {
            lock (found)
            {
                if (status != 0 || instance == 0)
                {
                    if (instance != 0) DnsServiceFreeInstance(instance);
                    registration.Free();
                    return;
                }
                registered = instance;
                if (closed) Deregister();
            }
        }

        void Deregister()
        {
            var request = new Register { Version = 1, Instance = registered, Callback = &Released };
            DnsServiceDeRegister(ref request, 0);
            DnsServiceFreeInstance(registered);
            registered = 0;
            registration.Free();
        }

        public void Browse(string full, bool removed)
        {
            full = full.TrimEnd('.');
            if (!full.EndsWith("." + Service, StringComparison.OrdinalIgnoreCase)) return;
            var peer = full.Split('.')[0];
            if (id == peer || !DeviceProtocol.ValidId(peer) || full.Length != peer.Length + Service.Length + 1) return;
            if (removed)
            {
                Query? pending;
                lock (found)
                {
                    if (closed) return;
                    resolving.Remove(peer, out pending);
                    locating.Remove(peer);
                    listed.Remove(peer);
                    if (found.Remove(peer)) Publish();
                }
                if (pending != null) Cancel(pending);
                return;
            }
            lock (found)
            {
                if (closed) return;
                if (listed.Count < 256) listed.Add(peer);
                if (found.ContainsKey(peer) || resolving.Count + locating.Count >= 64 || resolving.ContainsKey(peer) || locating.ContainsKey(peer)) return;
                var query = resolving[peer] = new(this, peer);
                queries[query.Token] = query;
                fixed (char* name = full)
                {
                    var request = new Request { Version = 1, Name = name, Callback = &Resolved, Context = query.Token };
                    if (DnsServiceResolve(ref request, query.Cancel) != Pending)
                    {
                        resolving.Remove(peer);
                        query.Free();
                    }
                }
            }
        }

        public void Resolve(Query query, Instance* instance)
        {
            lock (found)
            {
                if (closed || resolving.GetValueOrDefault(query.Name) != query) return;
                resolving.Remove(query.Name);
                query.Free();
                if (instance == null) Retry(query.Name);
                if (instance == null || instance->Ip4 == null || instance->Port == 0 || instance->Count > 128 ||
                    instance->Keys == null || instance->Values == null) return;
                var address = new IPAddress(new ReadOnlySpan<byte>(instance->Ip4, 4));
                var host = Marshal.PtrToStringUni(instance->Host);
                string? version = null, name = null;
                for (int i = 0; i < instance->Count; i++)
                {
                    var value = Marshal.PtrToStringUni(instance->Values[i]);
                    switch (Marshal.PtrToStringUni(instance->Keys[i]))
                    {
                        case "v": version = value; break;
                        case "n": name = Label(value ?? ""); break;
                    }
                }
                if (version != "1" || string.IsNullOrEmpty(name)) return;
                locating[query.Name] = query;
                var peer = new DevicePeer(query.Name, name, "", instance->Port);
                _ = DeviceAddresses.Find(host, address, best => Located(query, peer, best));
            }
        }

        void Retry(string peer) => Task.Delay(2000).ContinueWith(_ =>
        {
            lock (found) if (closed || !listed.Contains(peer)) return;
            Browse(peer + "." + Service, false);
        }, TaskScheduler.Default);

        void Located(Query query, DevicePeer peer, string? best)
        {
            lock (found)
            {
                if (closed || locating.GetValueOrDefault(query.Name) != query) return;
                locating.Remove(query.Name);
                if (best == null) return;
                found[query.Name] = peer with { Host = best };
                Publish();
            }
        }

        void Publish() => changed(found.Values.OrderBy(p => p.Name).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray());

        static void Cancel(Query query)
        {
            DnsServiceResolveCancel(query.Cancel);
            query.Free();
        }

        public void Dispose()
        {
            Query[] pending;
            lock (found)
            {
                if (closed) return;
                closed = true;
                if (registered != 0) Deregister();
                pending = resolving.Values.ToArray();
                resolving.Clear();
                locating.Clear();
            }
            if (queries.ContainsKey(browse.Token)) { DnsServiceBrowseCancel(browse.Cancel); browse.Free(); }
            foreach (var query in pending) Cancel(query);
        }
    }

    [UnmanagedCallersOnly]
    static void Registered(int status, nint context, nint instance)
    {
        if (queries.TryGetValue(context, out var query)) query.Owner.RegisteredInstance(status, instance);
        else if (instance != 0) DnsServiceFreeInstance(instance);
    }

    [UnmanagedCallersOnly]
    static void Released(int status, nint context, nint instance)
    {
        if (instance != 0) DnsServiceFreeInstance(instance);
    }

    [UnmanagedCallersOnly]
    static void Browsed(int status, nint context, nint records)
    {
        try
        {
            if (status != 0 || !queries.TryGetValue(context, out var query)) return;
            for (var record = (Record*)records; record != null; record = record->Next)
                if (record->Type == 12 && record->Target != 0)
                    query.Owner.Browse(Marshal.PtrToStringUni(record->Target)!, record->Ttl == 0 || (record->Flags & 4) != 0);
        }
        finally { if (records != 0) DnsFree(records, 1); }
    }

    [UnmanagedCallersOnly]
    static void Resolved(int status, nint context, nint instance)
    {
        try
        {
            if (queries.TryGetValue(context, out var query)) query.Owner.Resolve(query, status == 0 ? (Instance*)instance : null);
        }
        finally { if (instance != 0) DnsServiceFreeInstance(instance); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Request
    {
        public uint Version, Interface;
        public char* Name;
        public delegate* unmanaged<int, nint, nint, void> Callback;
        public nint Context;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Register
    {
        public uint Version, Interface;
        public nint Instance;
        public delegate* unmanaged<int, nint, nint, void> Callback;
        public nint Context, Credentials;
        public int Unicast;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Record
    {
        public Record* Next;
        public nint Name;
        public ushort Type, Size;
        public uint Flags, Ttl, Reserved;
        public nint Target;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Instance
    {
        public nint Name, Host;
        public byte* Ip4;
        public nint Ip6;
        public ushort Port, Priority, Weight;
        public uint Count;
        public nint* Keys, Values;
        public uint Interface;
    }

    const string DnsApi = "dnsapi.dll";
    [LibraryImport(DnsApi, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint DnsServiceConstructInstance(string service, string host, nint ip4, nint ip6,
        ushort port, ushort priority, ushort weight, uint count, char** keys, char** values);
    [LibraryImport(DnsApi)] private static partial int DnsServiceRegister(ref Register request, nint cancel);
    [LibraryImport(DnsApi)] private static partial int DnsServiceDeRegister(ref Register request, nint cancel);
    [LibraryImport(DnsApi)] private static partial int DnsServiceBrowse(ref Request request, nint cancel);
    [LibraryImport(DnsApi)] private static partial int DnsServiceBrowseCancel(nint cancel);
    [LibraryImport(DnsApi)] private static partial int DnsServiceResolve(ref Request request, nint cancel);
    [LibraryImport(DnsApi)] private static partial int DnsServiceResolveCancel(nint cancel);
    [LibraryImport(DnsApi)] private static partial void DnsServiceFreeInstance(nint instance);
    [LibraryImport(DnsApi)] private static partial void DnsFree(nint records, int type);
}
