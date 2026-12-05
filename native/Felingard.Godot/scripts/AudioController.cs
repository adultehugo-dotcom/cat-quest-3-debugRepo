using System.Text.Json;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

public partial class AudioController : Node
{
    private sealed class MusicEntry
    {
        public required string Path { get; init; }
        public bool Loop { get; init; } = true;
        public float DefaultGain { get; init; } = 0.9f;
    }

    private sealed class SfxGroupEntry
    {
        public required List<string> Variants { get; init; }
        public float DefaultGain { get; init; } = 0.78f;
        public float PitchJitter { get; init; } = 0.04f;
        public int MinIntervalMs { get; init; } = 40;
    }

    private AudioStreamPlayer _musicPlayer = null!;
    private readonly List<AudioStreamPlayer> _sfxPool = new();
    private int _sfxCursor;
    private string _currentTheme = "";

    private readonly Dictionary<string, MusicEntry> _musicTracks = new();
    private readonly Dictionary<string, SfxGroupEntry> _sfxGroups = new();
    private readonly Dictionary<string, string> _aliases = new();
    private readonly Dictionary<string, ulong> _lastPlayedMs = new();
    private readonly Dictionary<string, AudioStream> _streamCache = new();

    // Maps every SfxId emitted by Felingard.Core simulation onto real audio_manifest.json sfxGroups
    private static readonly Dictionary<string, string> CoreSfxAliases = new()
    {
        ["hit_melee"] = "impact_generic",
        ["hit_crit"] = "impact_crit",
        ["dodge_roll"] = "combat_dodge_whoosh",
        ["perfect_dodge"] = "combat_perfect_dodge",
        ["player_hit"] = "combat_player_hurt",
        ["defeat"] = "combat_hero_death",
        ["enemy_death"] = "monster_death",
        ["swing_bow"] = "weapon_bow_release",
        ["forge_hammer"] = "ui_forge_upgrade",
        ["stagger_break"] = "boss_stagger_break",
        ["telegraph_impact"] = "impact_stone_ice",
        ["heal"] = "combat_spell_healing_paw",
        ["quest_accept"] = "ui_special_interact",
        ["quest_step"] = "ui_interact",
        ["quest_complete"] = "loot_victory_fanfare",
        ["boss_defeated"] = "loot_victory_fanfare",
    };

    public void Initialize()
    {
        EnsureBus("Music");
        EnsureBus("SFX");
        EnsureBus("Ambience");

        _musicPlayer = new AudioStreamPlayer { Name = "MusicPlayer", Bus = "Music", VolumeDb = -6f };
        AddChild(_musicPlayer);

        for (int i = 0; i < 16; i++)
        {
            var sfx = new AudioStreamPlayer { Name = $"Sfx_{i}", Bus = "SFX", VolumeDb = -3f };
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
        foreach (var kv in CoreSfxAliases)
            _aliases[kv.Key] = kv.Value;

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
                    if (!prop.Value.TryGetProperty("path", out var pEl) || pEl.GetString() is not string p) continue;
                    bool loop = !prop.Value.TryGetProperty("loop", out var lEl) || lEl.GetBoolean();
                    float gain = prop.Value.TryGetProperty("defaultGain", out var gEl) ? (float)gEl.GetDouble() : 0.9f;
                    _musicTracks[prop.Name] = new MusicEntry
                    {
                        Path = $"res://{p}",
                        Loop = loop,
                        DefaultGain = gain,
                    };
                }
            }

            // Parse the actual "sfxGroups" object from audio_manifest.json
            if (doc.RootElement.TryGetProperty("sfxGroups", out var groupsEl))
            {
                foreach (var prop in groupsEl.EnumerateObject())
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

                    if (list.Count > 0)
                    {
                        float gain = prop.Value.TryGetProperty("defaultGain", out var gEl) ? (float)gEl.GetDouble() : 0.78f;
                        float pitchJitter = prop.Value.TryGetProperty("pitchJitter", out var pjEl) ? (float)pjEl.GetDouble() : 0.04f;
                        int minInterval = prop.Value.TryGetProperty("minIntervalMs", out var miEl) ? miEl.GetInt32() : 40;
                        _sfxGroups[prop.Name] = new SfxGroupEntry
                        {
                            Variants = list,
                            DefaultGain = gain,
                            PitchJitter = pitchJitter,
                            MinIntervalMs = minInterval,
                        };
                    }
                }
            }

            if (doc.RootElement.TryGetProperty("legacySfxToGroup", out var legacyEl))
            {
                foreach (var prop in legacyEl.EnumerateObject())
                {
                    if (prop.Value.GetString() is string groupName && !string.IsNullOrEmpty(groupName))
                        _aliases[prop.Name] = groupName;
                }
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[AudioController] Failed reading audio manifest: {ex.Message}");
        }
    }

    private AudioStream? LoadStreamCached(string resPath)
    {
        if (_streamCache.TryGetValue(resPath, out var cached)) return cached;
        if (!ResourceLoader.Exists(resPath)) return null;
        var stream = ResourceLoader.Load<AudioStream>(resPath);
        if (stream != null) _streamCache[resPath] = stream;
        return stream;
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

        if (!_musicTracks.TryGetValue(mapped, out var track))
            _musicTracks.TryGetValue("overworld", out track);
        if (track == null) return;

        var stream = LoadStreamCached(track.Path);
        if (stream == null) return;

        if (stream is AudioStreamOggVorbis ogg)
            ogg.Loop = track.Loop;

        _musicPlayer.Stream = stream;
        _musicPlayer.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(track.DefaultGain * 0.52f, 0.05f, 1.0f));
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
        string resolved = sfxId;
        if (!_sfxGroups.ContainsKey(resolved) && _aliases.TryGetValue(sfxId, out string? mapped))
            resolved = mapped;

        if (!_sfxGroups.TryGetValue(resolved, out var group) || group.Variants.Count == 0) return;

        ulong nowMs = Time.GetTicksMsec();
        if (group.MinIntervalMs > 0
            && _lastPlayedMs.TryGetValue(resolved, out ulong prevMs)
            && (nowMs - prevMs) < (ulong)group.MinIntervalMs)
        {
            return;
        }
        _lastPlayedMs[resolved] = nowMs;

        int variantIdx = group.Variants.Count == 1 ? 0 : (int)(GD.Randi() % (uint)group.Variants.Count);
        string path = group.Variants[variantIdx];
        var stream = LoadStreamCached(path);
        if (stream == null) return;

        var player = _sfxPool[_sfxCursor];
        _sfxCursor = (_sfxCursor + 1) % _sfxPool.Count;
        player.Stream = stream;
        player.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(group.DefaultGain * 0.85f, 0.05f, 1.0f));
        float jitter = Mathf.Max(0f, group.PitchJitter);
        player.PitchScale = jitter > 0.001f ? (float)GD.RandRange(1.0 - jitter, 1.0 + jitter) : 1.0f;
        player.Play();
    }

    public float MasterVolume { get; private set; } = 0.85f;
    public float MusicVolume { get; private set; } = 0.72f;
    public float SfxVolume { get; private set; } = 0.85f;
    public bool Muted { get; private set; }

    public void SetVolumes(float master, float music, float sfx, bool muted)
    {
        MasterVolume = Mathf.Clamp(master, 0f, 1f);
        MusicVolume = Mathf.Clamp(music, 0f, 1f);
        SfxVolume = Mathf.Clamp(sfx, 0f, 1f);
        Muted = muted;
        ApplyBusVolumes();
    }

    public bool ToggleMute()
    {
        Muted = !Muted;
        ApplyBusVolumes();
        return Muted;
    }

    private void ApplyBusVolumes()
    {
        SetBus("Master", MasterVolume, Muted);
        SetBus("Music", MusicVolume, Muted);
        SetBus("SFX", SfxVolume, Muted);
    }

    private static void SetBus(string busName, float linear, bool muted)
    {
        int idx = AudioServer.GetBusIndex(busName);
        if (idx < 0) return;
        AudioServer.SetBusMute(idx, muted || linear <= 0.001f);
        AudioServer.SetBusVolumeDb(idx, Mathf.LinearToDb(Mathf.Clamp(linear, 0.001f, 1f)));
    }
}

