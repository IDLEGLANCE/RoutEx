using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace RoutEx;

/// <summary>An app that outputs sound (or is chosen but not running right now).</summary>
public record AppEntry(string Key, string Name, bool Playing, bool Running, string? Path);

/// <summary>Reads the apps that output sound on the default device (the source).</summary>
public static class AppSessions
{
    public static List<AppEntry> List()
    {
        var map = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var en = new MMDeviceEnumerator();
            using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessions = dev.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    var s = sessions[i];
                    if (s.IsSystemSoundsSession) continue;
                    int pid = (int)s.GetProcessID;
                    if (pid <= 0 || pid == Environment.ProcessId) continue;
                    var playing = s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive;

                    using var p = Process.GetProcessById(pid);
                    var key = p.ProcessName;
                    string? path = null, name = null;
                    try
                    {
                        path = p.MainModule?.FileName;
                        name = p.MainModule?.FileVersionInfo.FileDescription;
                    }
                    catch { } // protected processes deny access: then the process name is enough.
                    if (string.IsNullOrWhiteSpace(name)) name = key;

                    if (map.TryGetValue(key, out var old))
                        map[key] = old with { Playing = old.Playing || playing };
                    else
                        map[key] = new AppEntry(key, name.Trim(), playing, true, path);
                }
                catch { }
            }
        }
        catch { }
        return map.Values.ToList();
    }
}
