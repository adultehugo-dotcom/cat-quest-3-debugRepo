using System.Text.Json;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

public sealed partial class AudioController : Node
{
    private AudioStreamPlayer _musicPlayer = null!;
    private readonly List<AudioStreamPlayer> _sfxPool = new();
    private int _sfxCursor;
    private string _currentTheme = "";
    private readonly Dictionary<string, string> _musicPaths = new();
    private readonly Dictionary<string, List<string>> _sfxPaths = new();

    public void Initialize()
    {
        EnsureBus("Music");
        EnsureBus("SFX");
        EnsureBus("Ambience");

        _musicPlayer = new AudioStreamPlayer { Name = "MusicPlayer", Bus = "Music", VolumeDb = -6f };
        AddChild(_musicPlayer);

        for (int i = 0; i < 10; i++)
        {
            var sfx = new AudioStreamPlayer { Name = $"Sfx_{i}", Bus = "SFX", VolumeDb = -4f };
            AddChild(sfx);
            _sfxPool.Add(sfx);
        }

        LoadManifest();
    }

    private static void EnsureBus(string busName)
    {
        if (AudioServer.GetBusIndex(busName) >= 0) return;
        int idx = AudioServer.BusCount;
        AudioServer.AddBus(idx);
        AudioServer.SetBusName(idx, busName);
        AudioServer.SetBusSend(idx, "Master");
    }

    private void LoadManifest()
    {
        const string manifestPath = "res://data/audio_manifest.json";
        if (!global::Godot.FileAccess.FileExists(manifestPath)) return;
        try
        {
            using var f = global::Godot.FileAccess.Open(manifestPath, global::Godot.FileAccess.ModeFlags.Read);
            string json = f.GetAsText();
            using var doc = JsonDocument.Parse(json);

            if (doc.RootElement.TryGetProperty("musicTracks", out var musicEl))
            {
                foreach (var prop in musicEl.EnumerateObject())
                {
                    if (prop.Value.TryGetProperty("path", out var pEl) && pEl.GetString() is string p)
                        _musicPaths[prop.Name] = $"res://{p}";
                }
            }

            if (doc.RootElement.TryGetProperty("sfxLibrary", out var sfxEl))
            {
                foreach (var prop in sfxEl.EnumerateObject())
                {
                    var list = new List<string>();
                    if (prop.Value.TryGetProperty("variants", out var varsEl) && varsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in varsEl.EnumerateArray())
                        {
                            if (item.TryGetProperty("path", out var pEl) && pEl.GetString() is string p)
                                list.Add($"res://{p}");
                        }
                    }
                    else if (prop.Value.TryGetProperty("path", out var pEl) && pEl.GetString() is string p)
                    {
                        list.Add($"res://{p}");
                    }
                    if (list.Count > 0) _sfxPaths[prop.Name] = list;
                }
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[AudioController] Failed reading audio manifest: {ex.Message}");
        }
    }

    public void UpdateMusic(string theme)
    {
        string mapped = theme switch
        {
            "title" => "menu",
            "ocean" => "maritime",
            "village" => "overworld",
            "defeat" => "menu",
            _ => theme,
        };
        if (mapped == _currentTheme) return;
        _currentTheme = mapped;

        if (!_musicPaths.TryGetValue(mapped, out string? resPath))
            resPath = _musicPaths.GetValueOrDefault("overworld");
        if (string.IsNullOrEmpty(resPath) || !ResourceLoader.Exists(resPath)) return;

        var stream = ResourceLoader.Load<AudioStream>(resPath);
        if (stream == null) return;
        _musicPlayer.Stream = stream;
        _musicPlayer.Play();
    }

    public void HandleEvents(List<GameEvent> events)
    {
        foreach (var ev in events)
        {
            if (string.IsNullOrEmpty(ev.SfxId)) continue;
            PlaySfx(ev.SfxId);
        }
    }

    public void PlaySfx(string sfxId)
    {
        if (!_sfxPaths.TryGetValue(sfxId, out var variants) || variants.Count == 0) return;
        string path = variants[0];
        if (!ResourceLoader.Exists(path)) return;

        var stream = ResourceLoader.Load<AudioStream>(path);
        if (stream == null) return;

        var player = _sfxPool[_sfxCursor];
        _sfxCursor = (_sfxCursor + 1) % _sfxPool.Count;
        player.Stream = stream;
        player.PitchScale = (float)GD.RandRange(0.95, 1.06);
        player.Play();
    }
}
