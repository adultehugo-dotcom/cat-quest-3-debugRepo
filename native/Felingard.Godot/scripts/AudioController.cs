using System.Text.Json;
using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Complete audio engine driven by res://data/audio_manifest.json:
/// - Music streaming with theme transitions (menu, overworld, maritime, dungeon, combat, boss, boss_phase2, victory)
/// - Full ambient & weather soundscape layers on the Ambience bus
///   (birds_day, ocean_waves, wind_gale, rain_storm, thunder_clap, ambient_shore_surf,
///    ambient_seagulls, ambient_forge_hearth, ambient_torch_fire, ambient_crystal_hum)
/// - Surface-aware hero footsteps (grass, sand, snow_ice, rock, water_shore, dungeon_stone)
/// - Exact weapon/material/monster/spell/loot/UI SFX routing with pitch jitter and cooldown throttling
/// </summary>
public partial class AudioController : Node
{
    private sealed class TrackEntry
    {
        public required string Path { get; init; }
        public bool Loop { get; init; } = true;
        public float DefaultGain { get; init; } = 0.85f;
    }

    private sealed class SfxGroupEntry
    {
        public required List<string> Variants { get; init; }
        public float DefaultGain { get; init; } = 0.78f;
        public float PitchJitter { get; init; } = 0.04f;
        public int MinIntervalMs { get; init; } = 40;
    }

    private sealed class AmbientChannel
    {
        public required AudioStreamPlayer Player { get; init; }
        public required string Key { get; init; }
        public float CurrentGain { get; set; }
    }

    private AudioStreamPlayer _musicPlayer = null!;
    private readonly List<AudioStreamPlayer> _sfxPool = new();
    private readonly Dictionary<string, AmbientChannel> _ambientChannels = new(StringComparer.Ordinal);
    private int _sfxCursor;
    private string _currentTheme = "";

    private readonly Dictionary<string, TrackEntry> _musicTracks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TrackEntry> _weatherTracks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SfxGroupEntry> _sfxGroups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _lastPlayedMs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AudioStream> _streamCache = new(StringComparer.Ordinal);

    private float _footstepTimer;
    private float _seagullTimer = 9.0f;

    // Maps legacy/core SfxIds cleanly onto exact audio_manifest.json sfxGroups
    private static readonly Dictionary<string, string> CoreSfxAliases = new(StringComparer.Ordinal)
    {
        ["hit_melee"] = "impact_generic",
        ["hit_crit"] = "impact_crit",
        ["dodge_roll"] = "combat_dodge_whoosh",
        ["perfect_dodge"] = "combat_perfect_dodge",
        ["player_hit"] = "combat_player_hurt",
        ["defeat"] = "combat_hero_death",
        ["enemy_death"] = "monster_death",
        ["swing_bow"] = "weapon_bow_release",
        ["swing_wood"] = "weapon_swing_wood",
        ["swing_steel"] = "weapon_swing_steel",
        ["swing_dragon"] = "weapon_swing_draconic",
        ["swing_staff"] = "weapon_staff_cast",
        ["forge_hammer"] = "ui_forge_upgrade",
        ["stagger_break"] = "boss_stagger_break",
        ["telegraph_impact"] = "impact_stone_ice",
        ["heal"] = "combat_spell_healing_paw",
        ["quest_accept"] = "ui_special_interact",
        ["quest_step"] = "ui_interact",
        ["quest_complete"] = "loot_victory_fanfare",
        ["boss_defeated"] = "loot_victory_fanfare",
        ["chest_open"] = "loot_chest_open",
        ["chest_creak"] = "loot_chest_creak",
        ["coin_pickup"] = "loot_coin_pickup",
        ["level_up"] = "loot_level_up",
        ["boss_roar"] = "boss_dragon_roar",
    };

    private static readonly string[] LoopingAmbientKeys =
    {
        "birds_day",
        "ocean_waves",
        "wind_gale",
        "rain_storm",
        "ambient_shore_surf",
        "ambient_forge_hearth",
        "ambient_torch_fire",
        "ambient_crystal_hum",
    };

    public void Initialize()
    {
        EnsureBus("Music");
        EnsureBus("SFX");
        EnsureBus("Ambience");

        _musicPlayer = new AudioStreamPlayer { Name = "MusicPlayer", Bus = "Music", VolumeDb = -6f };
        AddChild(_musicPlayer);

        for (int i = 0; i < 20; i++)
        {
            var sfx = new AudioStreamPlayer { Name = $"Sfx_{i}", Bus = "SFX", VolumeDb = -3f };
            AddChild(sfx);
            _sfxPool.Add(sfx);
        }

        LoadManifest();
        BuildAmbientChannels();
        ApplyBusVolumes();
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

            ParseTrackDict(doc.RootElement, "musicTracks", _musicTracks);
            ParseTrackDict(doc.RootElement, "weatherTracks", _weatherTracks);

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

    private static void ParseTrackDict(JsonElement root, string propName, Dictionary<string, TrackEntry> target)
    {
        if (!root.TryGetProperty(propName, out var dictEl)) return;
        foreach (var prop in dictEl.EnumerateObject())
        {
            if (!prop.Value.TryGetProperty("path", out var pEl) || pEl.GetString() is not string p) continue;
            bool loop = !prop.Value.TryGetProperty("loop", out var lEl) || lEl.GetBoolean();
            float gain = prop.Value.TryGetProperty("defaultGain", out var gEl) ? (float)gEl.GetDouble() : 0.85f;
            target[prop.Name] = new TrackEntry
            {
                Path = $"res://{p}",
                Loop = loop,
                DefaultGain = gain,
            };
        }
    }

    private void BuildAmbientChannels()
    {
        foreach (string key in LoopingAmbientKeys)
        {
            string? path = null;
            if (_weatherTracks.TryGetValue(key, out var wt))
                path = wt.Path;
            else if (_sfxGroups.TryGetValue(key, out var sg) && sg.Variants.Count > 0)
                path = sg.Variants[0];

            if (string.IsNullOrEmpty(path)) continue;
            var stream = LoadStreamCached(path);
            if (stream == null) continue;

            if (stream is AudioStreamOggVorbis ogg)
                ogg.Loop = true;
            else if (stream is AudioStreamWav wav)
                wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;

            var player = new AudioStreamPlayer
            {
                Name = $"Amb_{key}",
                Bus = "Ambience",
                Stream = stream,
                VolumeDb = -60f,
            };
            AddChild(player);
            _ambientChannels[key] = new AmbientChannel { Player = player, Key = key, CurrentGain = 0f };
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
        _musicPlayer.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(track.DefaultGain * 0.48f, 0.05f, 1.0f));
        _musicPlayer.Play();
    }

    /// <summary>
    /// Continuously mixes environmental weather/biome/village/dungeon ambient loops,
    /// triggers storm thunderclaps & coastal seagulls, and plays surface-aware hero footsteps!
    /// </summary>
    public void UpdateAmbienceAndFootsteps(GameState state, GameDatabase db, ShorelineNavigation shoreline, WeatherController weather, float dt)
    {
        bool isOverworld = state.ZoneId == "overworld";
        bool isTitle = state.ScreenMode == "title";
        var p = state.Player;

        float px = state.Ship.IsSailing ? (float)state.Ship.X : (float)p.X;
        float pz = state.Ship.IsSailing ? (float)state.Ship.Z : (float)p.Z;

        float targetBirds = 0f;
        float targetOcean = 0f;
        float targetShore = 0f;
        float targetWind = 0f;
        float targetRain = 0f;
        float targetForge = 0f;
        float targetTorch = 0f;
        float targetCrystal = 0f;

        if (isOverworld)
        {
            var shoreSample = shoreline.SampleShorelineField(px, pz);
            float absShore = Mathf.Abs((float)shoreSample.SignedDistance);
            float nearCoast = 1f - Mathf.Clamp(absShore / 18f, 0f, 1f);
            bool harshBiome = state.IslandId is "volcanic" or "desert" or "mountain";

            // Daytime meadow birdsong (fades out at night, in storms, or on harsh volcanic/desert islands)
            float dayFactor = 1f - weather.NightFactor;
            if (!state.Ship.IsSailing && !harshBiome)
                targetBirds = 0.28f * dayFactor * (1f - weather.StormIntensity * 0.85f);

            // Ocean waves & shoreline surf (dynamically louder as the grand galleon slices through waves!)
            float wakeBoost = state.Ship.IsSailing ? (float)state.Ship.WakeIntensity * 0.24f : 0f;
            targetOcean = state.Ship.IsSailing
                ? 0.36f + wakeBoost + weather.StormIntensity * 0.16f
                : 0.10f + nearCoast * 0.20f + weather.StormIntensity * 0.08f;
            targetShore = state.Ship.IsSailing ? 0.16f + wakeBoost * 0.65f : nearCoast * 0.24f;

            // Wind breeze (stronger on mountain/desert/volcanic/sea and during storms)
            float biomeWindBoost = state.IslandId is "mountain" or "desert" or "volcanic" ? 0.18f : 0f;
            float seaWindBoost = state.Ship.IsSailing ? (float)state.Ship.WindStrength * 0.16f : 0f;
            targetWind = 0.08f + weather.WindIntensity * 0.16f + biomeWindBoost + seaWindBoost + weather.StormIntensity * 0.22f;

            // Rain storm
            targetRain = weather.StormIntensity * 0.44f;

            // Miaou-bourg Forge hearth & village campfire warmth
            if (state.IslandId == "felingard")
            {
                float forgeDist = Mathf.Sqrt((px - 8.5f) * (px - 8.5f) + (pz - 18.5f) * (pz - 18.5f));
                if (forgeDist < 15f)
                    targetForge = (1f - forgeDist / 15f) * 0.32f;

                float villageDist = Mathf.Sqrt(px * px + (pz - 22f) * (pz - 22f));
                if (villageDist < 16f && weather.NightFactor > 0.25f)
                    targetTorch = (1f - villageDist / 16f) * 0.22f * weather.NightFactor;
            }

            if (state.IslandId == "mystic")
                targetCrystal = 0.18f;

            // Storm thunderclap one-shot synced to WeatherController lightning!
            if (weather.ThunderJustTriggered && _weatherTracks.TryGetValue("thunder_clap", out var thunder))
                PlayDirectStream(thunder.Path, 0.78f, 0.08f);

            // Occasional coastal seagulls on sunny daytime shores/ocean
            if (!isTitle && dayFactor > 0.5f && weather.StormIntensity < 0.2f && (nearCoast > 0.35f || state.Ship.IsSailing))
            {
                _seagullTimer -= dt;
                if (_seagullTimer <= 0f)
                {
                    _seagullTimer = (float)GD.RandRange(14.0, 26.0);
                    PlaySfx("ambient_seagulls");
                }
            }
        }
        else
        {
            // Inside dungeon: flickering torches + eerie subterranean draft + glowing healing crystal hum (only while an unused crystal is nearby!)
            targetTorch = 0.26f;
            targetWind = 0.12f;
            bool nearCrystal = state.HealingCrystals.Any(c => !c.Used && Mathf.Sqrt((float)((c.X - p.X) * (c.X - p.X) + (c.Z - p.Z) * (c.Z - p.Z))) < 14f);
            targetCrystal = nearCrystal ? 0.26f : 0.0f;
        }

        // Slightly soften ambience on Title Screen so menu music leads
        float titleMult = isTitle ? 0.55f : 1.0f;
        FadeAmbient("birds_day", targetBirds * titleMult, dt);
        FadeAmbient("ocean_waves", targetOcean * titleMult, dt);
        FadeAmbient("ambient_shore_surf", targetShore * titleMult, dt);
        FadeAmbient("wind_gale", targetWind * titleMult, dt);
        FadeAmbient("rain_storm", targetRain * titleMult, dt);
        FadeAmbient("ambient_forge_hearth", targetForge * titleMult, dt);
        FadeAmbient("ambient_torch_fire", targetTorch * titleMult, dt);
        FadeAmbient("ambient_crystal_hum", targetCrystal * titleMult, dt);

        // Surface-aware Hero Footsteps while walking on foot!
        if (state.ScreenMode == "playing" && !state.Ship.IsSailing && p.DodgeTimer <= 0.01 && !state.Dialogue.Active && state.ActiveModal == "none")
        {
            float moveSpeed = Mathf.Sqrt((float)(p.Vx * p.Vx + p.Vz * p.Vz));
            if (moveSpeed > 1.25f)
            {
                _footstepTimer -= dt;
                if (_footstepTimer <= 0f)
                {
                    _footstepTimer = 0.29f;
                    string stepSfx = ResolveFootstepSfx(state, shoreline, px, pz);
                    PlaySfx(stepSfx);
                }
            }
            else
            {
                _footstepTimer = Mathf.Min(_footstepTimer, 0.08f);
            }
        }
    }

    private static string ResolveFootstepSfx(GameState state, ShorelineNavigation shoreline, float px, float pz)
    {
        if (state.ZoneId != "overworld")
            return "footstep_dungeon_stone";

        var sample = shoreline.SampleShorelineField(px, pz);
        if (sample.SignedDistance > -0.6) return "footstep_water_shore";
        if (sample.SignedDistance > -2.4) return "footstep_sand";

        return state.IslandId switch
        {
            "mountain" => "footstep_snow_ice",
            "desert" or "tropical" => "footstep_sand",
            "volcanic" => "footstep_rock",
            "felingard" when pz < -25f => "footstep_snow_ice",
            _ => "footstep_grass",
        };
    }

    private void FadeAmbient(string key, float targetGain, float dt)
    {
        if (!_ambientChannels.TryGetValue(key, out var ch)) return;
        if (key == "ambient_crystal_hum" && targetGain <= 0.001f)
        {
            ch.CurrentGain = 0f;
            if (ch.Player.Playing)
                ch.Player.Stop();
            return;
        }
        float smooth = 1f - Mathf.Exp(-2.2f * dt);
        ch.CurrentGain = Mathf.Lerp(ch.CurrentGain, Mathf.Clamp(targetGain, 0f, 1f), smooth);

        if (ch.CurrentGain > 0.008f)
        {
            if (!ch.Player.Playing)
                ch.Player.Play();
            ch.Player.VolumeDb = Mathf.LinearToDb(ch.CurrentGain);
        }
        else if (ch.Player.Playing)
        {
            ch.Player.Stop();
        }
    }

    public void HandleEvents(List<GameEvent> events)
    {
        foreach (var ev in events)
        {
            if (!string.IsNullOrEmpty(ev.SfxId))
                PlaySfx(ev.SfxId);

            // Also layer monster hurt grunt on non-lethal enemy damage hits!
            if (ev.Type == "damage_enemy" && GD.Randf() < 0.45f)
                PlaySfx("monster_hurt");

            // Authentic grand galleon wooden hull creaking under sea swell & canvas sail snapping!
            if (ev.Type == "ship_hull_creak" && _sfxGroups.TryGetValue("loot_chest_creak", out var creakGrp) && creakGrp.Variants.Count > 0)
            {
                PlayDirectStream(creakGrp.Variants[0], 0.34f + (float)ev.Value * 0.18f, 0.08f, basePitch: 0.62f);
            }
            else if (ev.Type == "ship_sail_snap" && _sfxGroups.TryGetValue("combat_dodge_whoosh", out var snapGrp) && snapGrp.Variants.Count > 0)
            {
                PlayDirectStream(snapGrp.Variants[0], 0.42f, 0.12f, basePitch: 0.76f);
            }
            else if (ev.Type is "dungeon_transition_start" or "dungeon_transition_exit")
            {
                // Layer crackling runic lightning over the portal vortex!
                PlaySfx("combat_spell_lightnyan");
            }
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
        PlayDirectStream(group.Variants[variantIdx], group.DefaultGain * 0.85f, group.PitchJitter);
    }

    private void PlayDirectStream(string path, float gain, float pitchJitter, float basePitch = 1.0f)
    {
        var stream = LoadStreamCached(path);
        if (stream == null) return;

        var player = _sfxPool[_sfxCursor];
        _sfxCursor = (_sfxCursor + 1) % _sfxPool.Count;
        player.Stream = stream;
        player.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(gain, 0.04f, 1.0f));
        float jitter = Mathf.Max(0f, pitchJitter);
        player.PitchScale = basePitch * (jitter > 0.001f ? (float)GD.RandRange(1.0 - jitter, 1.0 + jitter) : 1.0f);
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
        SetBus("Ambience", SfxVolume * 0.80f, Muted);
    }

    private static void SetBus(string busName, float linear, bool muted)
    {
        int idx = AudioServer.GetBusIndex(busName);
        if (idx < 0) return;
        AudioServer.SetBusMute(idx, muted || linear <= 0.001f);
        AudioServer.SetBusVolumeDb(idx, Mathf.LinearToDb(Mathf.Clamp(linear, 0.001f, 1f)));
    }
}
