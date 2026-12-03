using QNotch.Core;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace QNotch.Modules.Headphones;

/// <summary>
/// The Bluetooth LE scan for AirPods proximity-pairing broadcasts. The watcher's filter keeps only Apple manufacturer data starting with
/// message type 0x07, so other advertisements never reach managed code. The module decides when it runs; this class only starts, stops
/// and hands raw payloads over (thread pool). Starting twice or stopping a stopped scan does nothing.
/// </summary>
internal sealed class AirPodsScanner : IDisposable
{
    readonly object _gate = new();
    BluetoothLEAdvertisementWatcher? _w;

    /// <summary>Address, signal and the manufacturer payload after the company id. Thread pool.</summary>
    public event Action<ulong, short, byte[]>? Received;
    /// <summary>The OS stopped the scan by itself (radio off, an error). The next <see cref="Start"/> starts it again. Thread pool.</summary>
    public event Action? Aborted;

    public bool Running { get { lock (_gate) return _w is { Status: BluetoothLEAdvertisementWatcherStatus.Started or BluetoothLEAdvertisementWatcherStatus.Created }; } }

    public void Start()
    {
        lock (_gate)
        {
            if (_w is { Status: BluetoothLEAdvertisementWatcherStatus.Started or BluetoothLEAdvertisementWatcherStatus.Created }) return;
            if (_w is { } dead) { dead.Received -= OnReceived; _w = null; } // stopped or aborted on its own: start a new one
            try
            {
                var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
                var writer = new DataWriter();
                writer.WriteByte(ProximityPairing.MessageType);
                w.AdvertisementFilter.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData { CompanyId = ProximityPairing.AppleCompanyId, Data = writer.DetachBuffer() });
                w.Received += OnReceived;
                w.Stopped += OnStopped;
                w.Start();
                _w = w;
                Log.Info("Headphones: scan started");
            }
            catch (Exception ex) { Log.Warn("Headphones: the scan did not start", ex); }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_w is not { } w) return;
            _w = null;
            w.Received -= OnReceived;
            w.Stopped -= OnStopped;
            try { w.Stop(); } catch { }
            Log.Info("Headphones: scan stopped");
        }
    }

    void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs e)
    {
        lock (_gate)
        {
            if (_w != sender) return; // our own Stop
            sender.Received -= OnReceived;
            _w = null;
        }
        Log.Info($"Headphones: the scan stopped by itself ({e.Error})");
        Aborted?.Invoke();
    }

    void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        foreach (var m in e.Advertisement.GetManufacturerDataByCompanyId(ProximityPairing.AppleCompanyId))
        {
            if (m.Data.Length != 27) continue;
            var bytes = new byte[27];
            using (var r = DataReader.FromBuffer(m.Data)) r.ReadBytes(bytes);
            Received?.Invoke(e.BluetoothAddress, e.RawSignalStrengthInDBm, bytes);
        }
    }

    public void Dispose() => Stop();
}
