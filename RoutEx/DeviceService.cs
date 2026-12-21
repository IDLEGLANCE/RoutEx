using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace RoutEx;

public record DeviceInfo(string Id, string Name, bool IsDefault, string Glyph);

public record DeviceSnapshot(string SourceInfo, List<DeviceInfo> Devices);

/// <summary>Reads the active output devices and reports when something changes.</summary>
public sealed class DeviceService : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();

    public event Action? Changed;

    public DeviceService()
    {
        _enumerator.RegisterEndpointNotificationCallback(this);
    }

    public DeviceSnapshot Read()
    {
        string? defaultId = null;
        string sourceInfo = "No default device";
        try
        {
            using var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            defaultId = def.ID;
            var fmt = def.AudioClient.MixFormat;
            sourceInfo = $"{fmt.SampleRate} Hz · {ChannelName(fmt.Channels)}";
        }
        catch { }

        var list = new List<DeviceInfo>();
        foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (d)
            {
                var name = d.FriendlyName;
                list.Add(new DeviceInfo(d.ID, name, d.ID == defaultId, GlyphFor(name)));
            }
        }
        return new DeviceSnapshot(sourceInfo, list);
    }

    private static string ChannelName(int ch) => ch switch
    {
        1 => "Mono",
        2 => "Stereo",
        _ => $"{ch} channels"
    };

    private static string GlyphFor(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("head") || n.Contains("kopf") || n.Contains("airpods") || n.Contains("buds"))
            return "\uE7F6";
        if (n.Contains("monitor") || n.Contains("hdmi") || n.Contains("lg ") || n.Contains("display") || n.Contains("nvidia"))
            return "\uE7F4";
        return "\uE767";
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Changed?.Invoke();
    public void OnDeviceAdded(string pwstrDeviceId) => Changed?.Invoke();
    public void OnDeviceRemoved(string deviceId) => Changed?.Invoke();
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => Changed?.Invoke();
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
        _enumerator.Dispose();
    }
}
