using System.Diagnostics;
using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

public partial class Main : Node3D
{
    private GameEngine _engine = null!;
    private GameRuntimeOptions _options = null!;
    private Camera3D _camera = null!;
    private DirectionalLight3D _sunLight = null!;
    private WorldEnvironment _worldEnv = null!;
    private ProceduralSkyMaterial _skyMat = null!;
    private WeatherController _weather = null!;
    private WorldRenderer _worldRenderer = null!;
    private UnderwaterLifeRenderer _underwaterRenderer = null!;
    private WildlifeRenderer _wildlifeRenderer = null!;
    private ShipRenderer _shipRenderer = null!;
    private EntityRenderer _entityRenderer = null!;
    private EffectsRenderer _effectsRenderer = null!;
    private AudioController _audio = null!;
    private UiController _ui = null!;
    private InputBridge _inputBridge = null!;
    private RendererBenchmarkHarness _benchmarkHarness = null!;
    private bool _isForwardPlus;

    private float _cameraZoom = 1.0f;
    private float _cameraShake;
    private float _impactFovKick;
    private Vector3 _shakeImpulseDir = Vector3.Zero;
    private string _cameraSnappedZone = "";
    private string _lastScreenMode = "";
    private float _titleOrbitAngle;
    private Vector3 _smoothedFocus = new(0f, 0.5f, 22f);

    private readonly struct DungeonAtmosphere
    {
        public readonly Color Bg;
        public readonly Color Fog;
        public readonly Color Sun;
        public readonly float SunEnergy;
        public readonly Color Amb;
        public readonly float AmbEnergy;

        public DungeonAtmosphere(string bg, string fog, string sun, float sunE, string amb, float ambE)
        {
            Bg = Color.FromHtml(bg);
            Fog = Color.FromHtml(fog);
            Sun = Color.FromHtml(sun);
            SunEnergy = sunE;
            Amb = Color.FromHtml(amb);
            AmbEnergy = ambE;
        }
    }

    private static readonly Dictionary<string, DungeonAtmosphere> DungeonAtmospheres = new()
    {
        ["ghost_cave"] = new("#161124", "#1d1633", "#9b8cff", 0.56f, "#382c5c", 0.62f),
        ["corsair_cove"] = new("#121a24", "#182430", "#76e4d5", 0.62f, "#2b3d4a", 0.64f),
        ["sunken_sanctum"] = new("#0d1c1a", "#132926", "#74f2a6", 0.58f, "#23453d", 0.62f),
        ["sphinx_tomb"] = new("#1f160c", "#2b1f10", "#ffca73", 0.68f, "#543f22", 0.66f),
        ["frost_forge"] = new("#0e1a28", "#15273b", "#8fdcff", 0.64f, "#2c4863", 0.68f),
        ["dragon_lair"] = new("#1a0e14", "#28131b", "#ff8d5c", 0.64f, "#4a222b", 0.62f),
    };

    public override void _Ready()
    {
        var db = LoadGameDatabaseFromRes();
        _engine = new GameEngine(db, new FileSaveStorage());
        _options = new GameRuntimeOptions();
        _inputBridge = new InputBridge();

        SetupEnvironmentAndLighting();
        SetupCamera();

        _weather = new WeatherController { Name = "WeatherController" };
        AddChild(_weather);
        _weather.Initialize();

        _worldRenderer = new WorldRenderer { Name = "WorldRenderer" };
        AddChild(_worldRenderer);
        _worldRenderer.Initialize(db, _engine.Shoreline);

        _underwaterRenderer = new UnderwaterLifeRenderer { Name = "UnderwaterLifeRenderer" };
        AddChild(_underwaterRenderer);
        _underwaterRenderer.Initialize(db, _engine.Shoreline);

        _wildlifeRenderer = new WildlifeRenderer { Name = "WildlifeRenderer" };
        AddChild(_wildlifeRenderer);
        _wildlifeRenderer.Initialize(db, _engine.Shoreline);

        _shipRenderer = new ShipRenderer { Name = "ShipRenderer" };
        AddChild(_shipRenderer);
        _shipRenderer.Initialize();

        _entityRenderer = new EntityRenderer { Name = "EntityRenderer" };
        AddChild(_entityRenderer);
        _entityRenderer.Initialize(db);

        _effectsRenderer = new EffectsRenderer { Name = "EffectsRenderer" };
        AddChild(_effectsRenderer);
        _effectsRenderer.Initialize();

        _audio = new AudioController { Name = "AudioController" };
        AddChild(_audio);
        _audio.Initialize();

        _ui = new UiController { Name = "UiController" };
        AddChild(_ui);
        _ui.Initialize(_engine, _camera, _audio, _options);

        _benchmarkHarness = new RendererBenchmarkHarness { Name = "RendererBenchmarkHarness" };
        AddChild(_benchmarkHarness);
        _benchmarkHarness.Initialize(GetViewport());

        // Snap camera cleanly on startup
        UpdateCamera(0f, snap: true);
        _cameraSnappedZone = _engine.State.ZoneId;
        _lastScreenMode = _engine.State.ScreenMode;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey keyEv && keyEv.Pressed && !keyEv.Echo)
        {
            if (keyEv.Keycode == Key.F10)
            {
                _benchmarkHarness.SetRendererTestActive(!_benchmarkHarness.RendererTestActive);
                GetViewport().SetInputAsHandled();
                return;
            }
            if (keyEv.Keycode == Key.F11)
            {
                _benchmarkHarness.SetClothRigActive(!_benchmarkHarness.ClothRigActive);
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (@event is InputEventMouseButton mb && mb.Pressed && _engine.State.ScreenMode == "playing" && !_ui.IsUiBlockingGameplay)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp)
                _cameraZoom = Mathf.Clamp(_cameraZoom - 0.08f, 0.70f, 1.55f);
            else if (mb.ButtonIndex == MouseButton.WheelDown)
                _cameraZoom = Mathf.Clamp(_cameraZoom + 0.08f, 0.70f, 1.55f);
        }
    }

    public override void _Process(double delta)
    {
        long processStartTicks = Stopwatch.GetTimestamp();
        float dt = Mathf.Clamp((float)delta, 0.0001f, 0.05f);
        string? queuedSpell = _ui.ConsumePendingSpell();
        var input = _inputBridge.Poll(_camera, GetViewport(), _ui.IsUiBlockingGameplay, queuedSpell);
        _engine.Step(delta, input);

        var events = _engine.ConsumeEvents();
        float shakeScale = _options.CameraShakeScale;
        foreach (var ev in events)
        {
            switch (ev.Type)
            {
                case "boss_phase_two":
                    _cameraShake = Mathf.Max(_cameraShake, 0.72f * shakeScale);
                    _impactFovKick = Mathf.Max(_impactFovKick, 3.6f);
                    break;
                case "damage_player":
                case "telegraph_impact":
                    _cameraShake = Mathf.Max(_cameraShake, 0.56f * shakeScale);
                    _impactFovKick = Mathf.Max(_impactFovKick, 2.5f);
                    break;
                case "enemy_staggered":
                    _cameraShake = Mathf.Max(_cameraShake, 0.52f * shakeScale);
                    _impactFovKick = Mathf.Max(_impactFovKick, 3.2f);
                    break;
                case "meteor_impact":
                    _cameraShake = Mathf.Max(_cameraShake, 0.44f * shakeScale);
                    _impactFovKick = Mathf.Max(_impactFovKick, 2.2f);
                    break;
                case "enemy_death":
                case "enemy_killed":
                    _cameraShake = Mathf.Max(_cameraShake, 0.30f * shakeScale);
                    _impactFovKick = Mathf.Max(_impactFovKick, 1.8f);
                    break;
                case "damage_enemy":
                    if (ev.IsCrit)
                    {
                        _cameraShake = Mathf.Max(_cameraShake, 0.42f * shakeScale);
                        _impactFovKick = Mathf.Max(_impactFovKick, 2.6f);
                    }
                    else
                    {
                        _cameraShake = Mathf.Max(_cameraShake, 0.16f * shakeScale);
                        _impactFovKick = Mathf.Max(_impactFovKick, 0.85f);
                    }
                    _shakeImpulseDir = new Vector3(
                        Mathf.Clamp((float)(ev.X - _engine.State.Player.X), -1f, 1f),
                        0f,
                        Mathf.Clamp((float)(ev.Z - _engine.State.Player.Z), -1f, 1f));
                    break;
                case "player_attack":
                case "melee_swing":
                    if (ev.ComboStep >= 3)
                    {
                        _cameraShake = Mathf.Max(_cameraShake, 0.24f * shakeScale);
                        _impactFovKick = Mathf.Max(_impactFovKick, 1.35f);
                    }
                    break;
                case "perfect_dodge":
                    _impactFovKick = Mathf.Max(_impactFovKick, 2.4f);
                    break;
                case "spell_cast":
                    _cameraShake = Mathf.Max(_cameraShake, 0.24f * shakeScale);
                    _impactFovKick = Mathf.Max(_impactFovKick, 1.65f);
                    break;
                case "dungeon_transition_start":
                case "dungeon_transition_exit":
                    _cameraShake = Mathf.Max(_cameraShake, 0.36f * shakeScale);
                    _impactFovKick = Mathf.Max(_impactFovKick, 2.2f);
                    break;
            }
        }

        bool snapCamera = _cameraSnappedZone != _engine.State.ZoneId || _lastScreenMode != _engine.State.ScreenMode;
        if (snapCamera)
        {
            _cameraSnappedZone = _engine.State.ZoneId;
            _lastScreenMode = _engine.State.ScreenMode;
        }

        _weather.WeatherOverride = _options.WeatherOverride;
        bool isOverworld = _engine.State.ZoneId == "overworld";
        bool isTitle = _engine.State.ScreenMode == "title";

        Vector3 focus = GetCameraFocusPoint();
        _weather.UpdateWeather(dt, focus, isOverworld, isTitle);
        ApplyLightingAndEnvironment(isOverworld);
        UpdateCamera(dt, snapCamera);

        _shipRenderer.Sync(_engine.State, _weather, dt);
        _worldRenderer.SyncZone(_engine.State, _engine.Db, _weather, _shipRenderer, dt);
        _underwaterRenderer.Sync(_engine.State, _weather, dt);
        _wildlifeRenderer.Sync(_engine.State, _weather, _options.WildlifeMultiplier, dt);
        _entityRenderer.Sync(_engine.State, _engine.Db, _weather, dt);
        _effectsRenderer.SpawnEventVfx(events);
        _effectsRenderer.Sync(_engine.State, _engine.Db, dt);
        _audio.UpdateMusic(_engine.GetRecommendedMusicTheme());
        _audio.UpdateAmbienceAndFootsteps(_engine.State, _engine.Db, _engine.Shoreline, _weather, dt);
        _audio.HandleEvents(events);
        _ui.Sync(dt, events);

        long processEndTicks = Stopwatch.GetTimestamp();
        double mainThreadMs = (processEndTicks - processStartTicks) * 1000.0 / Stopwatch.Frequency;
        _benchmarkHarness.UpdateHarness(dt, focus, mainThreadMs);
    }

    private Vector3 GetCameraFocusPoint()
    {
        var s = _engine.State;
        if (s.ScreenMode == "title")
            return new Vector3(0f, 0.6f, 22.0f);

        if (s.DungeonTransition != null)
        {
            float tr = Mathf.Clamp((float)(s.DungeonTransition.Elapsed / System.Math.Max(0.05, s.DungeonTransition.Duration)), 0f, 1f);
            float portalBlend = s.DungeonTransition.Phase == "entering" ? tr * 0.65f : (1f - tr) * 0.45f;
            float fx = Mathf.Lerp((float)s.Player.X, (float)s.DungeonTransition.PortalX, portalBlend);
            float fz = Mathf.Lerp((float)s.Player.Z, (float)s.DungeonTransition.PortalZ, portalBlend);
            return new Vector3(fx, 0.85f, fz - 0.35f);
        }

        if (s.Ship.IsSailing)
        {
            float leadX = Mathf.Clamp((float)s.Ship.Vx * 0.38f, -5.4f, 5.4f);
            float leadZ = Mathf.Clamp((float)s.Ship.Vz * 0.38f, -5.4f, 5.4f);
            // Horizon-stabilized vertical tracking (gentle 0.22 bob coupling avoids seasick camera bounce)
            return new Vector3((float)s.Ship.X + leadX, 0.95f + (float)s.Ship.BobY * 0.22f, (float)s.Ship.Z + leadZ);
        }

        return new Vector3((float)s.Player.X, (float)s.Player.ElevationY + 0.5f, (float)s.Player.Z - 0.8f);
    }

    private void SetupEnvironmentAndLighting()
    {
        _isForwardPlus = RenderingServer.GetCurrentRenderingMethod() == "forward_plus";

        _skyMat = new ProceduralSkyMaterial
        {
            SkyTopColor = Color.FromHtml("#2472c4"),
            SkyHorizonColor = Color.FromHtml("#a3defa"),
            GroundBottomColor = Color.FromHtml("#072e54"),
            GroundHorizonColor = Color.FromHtml("#29bab5"),
            SunAngleMax = 24f,
            SunCurve = 0.08f,
        };

        var env = new global::Godot.Environment
        {
            BackgroundMode = global::Godot.Environment.BGMode.Sky,
            BackgroundColor = Color.FromHtml("#161124"),
            Sky = new Sky { SkyMaterial = _skyMat },
            AmbientLightSource = global::Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Color.FromHtml("#f0e4d0"),
            AmbientLightEnergy = 0.32f,
            AmbientLightSkyContribution = _isForwardPlus ? 0.34f : 0.0f,
            FogEnabled = true,
            FogLightColor = Color.FromHtml("#3f8cb3"),
            FogDensity = 0.0018f,
            FogAerialPerspective = _isForwardPlus ? 0.42f : 0.20f,
            TonemapMode = global::Godot.Environment.ToneMapper.Filmic,
            TonemapExposure = _isForwardPlus ? 0.96f : 0.93f,
            AdjustmentEnabled = true,
            // Natural cinematic realism: rich but believable colors without artificial oversaturation
            AdjustmentSaturation = 1.03f,
            AdjustmentContrast = 1.04f,
            GlowEnabled = true,
            GlowIntensity = 0.16f,
            GlowBloom = 0.03f,
            GlowHdrThreshold = 1.38f,
            SsaoEnabled = _isForwardPlus,
            SsaoRadius = 0.95f,
            SsaoIntensity = 1.25f,
            SsilEnabled = _isForwardPlus,
            SsilRadius = 2.4f,
            SsilIntensity = 0.55f,
            SsrEnabled = _isForwardPlus,
            SsrMaxSteps = 56,
            SsrFadeIn = 0.15f,
            SsrFadeOut = 2.0f,
            VolumetricFogEnabled = _isForwardPlus,
            VolumetricFogDensity = 0.0032f,
            VolumetricFogAlbedo = Color.FromHtml("#9ed8f5"),
        };
        _worldEnv = new WorldEnvironment { Name = "WorldEnvironment", Environment = env };
        AddChild(_worldEnv);

        _sunLight = new DirectionalLight3D
        {
            Name = "SunLight",
            LightColor = Color.FromHtml("#fff2db"),
            LightEnergy = 1.06f,
            ShadowEnabled = true,
            ShadowBias = _isForwardPlus ? 0.032f : 0.06f,
            ShadowNormalBias = _isForwardPlus ? 1.35f : 1.0f,
            ShadowBlur = _isForwardPlus ? 1.10f : 1.8f,
            LightAngularDistance = _isForwardPlus ? 0.50f : 0.0f,
            DirectionalShadowMode = _isForwardPlus
                ? DirectionalLight3D.ShadowMode.Parallel4Splits
                : DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowSplit1 = 0.08f,
            DirectionalShadowSplit2 = 0.22f,
            DirectionalShadowSplit3 = 0.50f,
            DirectionalShadowBlendSplits = _isForwardPlus,
            DirectionalShadowMaxDistance = _isForwardPlus ? 105f : 115f,
            RotationDegrees = new Vector3(-54f, 30f, 0f),
        };
        AddChild(_sunLight);
    }

    private void SetupCamera()
    {
        // Exact Cat Quest diorama FOV = 38 degrees
        _camera = new Camera3D
        {
            Name = "DioramaCamera",
            Fov = 38f,
            Near = 0.4f,
            Far = 480f,
            Current = true,
        };
        AddChild(_camera);
    }

    private void ApplyLightingAndEnvironment(bool isOverworld)
    {
        var env = _worldEnv.Environment;
        if (env == null) return;

        if (isOverworld)
        {
            env.BackgroundMode = global::Godot.Environment.BGMode.Sky;
            env.AmbientLightSource = global::Godot.Environment.AmbientSource.Color;
            env.AmbientLightSkyContribution = _isForwardPlus ? 0.34f : 0.0f;
            _skyMat.SkyTopColor = _weather.SkyTopColor;
            _skyMat.SkyHorizonColor = _weather.SkyHorizonColor;
            _skyMat.GroundHorizonColor = _weather.WaterMid;
            _skyMat.GroundBottomColor = _weather.WaterDeep;

            env.AmbientLightColor = _weather.AmbientColor;
            env.AmbientLightEnergy = Mathf.Clamp(_weather.AmbientEnergy, 0.22f, 0.42f);
            env.TonemapExposure = _isForwardPlus ? 0.95f : 0.90f;
            env.FogEnabled = true;
            env.FogLightColor = _weather.FogColor;
            env.FogDensity = _weather.FogDensity;

            if (_isForwardPlus)
            {
                env.VolumetricFogEnabled = true;
                env.VolumetricFogAlbedo = _weather.FogColor;
                env.VolumetricFogDensity = 0.0024f + _weather.FogIntensity * 0.013f + _weather.StormIntensity * 0.0080f;
            }

            _sunLight.LightColor = _weather.SunColor;
            _sunLight.LightEnergy = _weather.SunEnergy;
            _sunLight.ShadowEnabled = true;

            // Point directional light along SunDirection
            Vector3 sunTarget = -_weather.SunDirection;
            if (sunTarget.LengthSquared() > 0.001f)
                _sunLight.LookAt(_sunLight.GlobalPosition + sunTarget, Vector3.Up);
        }
        else
        {
            string theme = "ghost_cave";
            if (_engine.Db.DungeonsFile.Dungeons.TryGetValue(_engine.State.ZoneId, out var d))
                theme = d.Theme;
            if (!DungeonAtmospheres.TryGetValue(theme, out var atmo))
                atmo = DungeonAtmospheres["ghost_cave"];

            env.BackgroundMode = global::Godot.Environment.BGMode.Color;
            env.BackgroundColor = atmo.Bg;
            env.AmbientLightSource = global::Godot.Environment.AmbientSource.Color;
            env.AmbientLightSkyContribution = 0.0f;
            env.AmbientLightColor = atmo.Amb;
            env.AmbientLightEnergy = atmo.AmbEnergy * 0.72f;
            env.TonemapExposure = _isForwardPlus ? 0.96f : 0.94f;
            env.FogEnabled = true;
            env.FogLightColor = atmo.Fog;
            env.FogDensity = 0.011f;

            if (_isForwardPlus)
            {
                env.VolumetricFogEnabled = true;
                env.VolumetricFogAlbedo = atmo.Fog;
                env.VolumetricFogDensity = 0.012f;
            }

            _sunLight.LightColor = atmo.Sun;
            _sunLight.LightEnergy = atmo.SunEnergy * 0.85f;
            _sunLight.ShadowEnabled = true;
            _sunLight.RotationDegrees = new Vector3(-62f, 22f, 0f);
        }
    }

    private void UpdateCamera(float dt, bool snap = false)
    {
        var s = _engine.State;

        // Live sunlit orbiting diorama over Miaou-bourg on the Title Screen!
        if (s.ScreenMode == "title")
        {
            _camera.Fov = 38f;
            _titleOrbitAngle += dt * 0.14f;
            Vector3 center = new(0f, 1.2f, 22.0f);
            float radius = 24.0f;
            float camX = center.X + Mathf.Sin(_titleOrbitAngle) * radius;
            float camZ = center.Z + Mathf.Cos(_titleOrbitAngle) * radius;
            Vector3 orbitPos = new(camX, 17.5f + Mathf.Sin(_titleOrbitAngle * 0.7f) * 1.4f, camZ);
            _camera.Position = snap ? orbitPos : _camera.Position.Lerp(orbitPos, 1f - Mathf.Exp(-3.0f * dt));
            if (_camera.Position.DistanceSquaredTo(center) > 0.01f)
                _camera.LookAt(center, Vector3.Up);
            return;
        }

        Vector3 targetFocus = GetCameraFocusPoint();
        if (snap || dt <= 0f)
            _smoothedFocus = targetFocus;
        else
            _smoothedFocus = _smoothedFocus.Lerp(targetFocus, 1f - Mathf.Exp(-9.2f * dt));

        // Dynamic sailing framing (grand galleon + long foam wake + Nessie horizon)
        float sailSpeedNorm = s.Ship.IsSailing ? Mathf.Clamp((float)s.Ship.SpeedKnots / 18f, 0f, 1f) : 0f;
        float sailMult = s.Ship.IsSailing ? (1.56f + sailSpeedNorm * 0.24f) : 1.0f;
        float zoom = _cameraZoom * sailMult;
        float heightScale = 19.0f;
        float distScale = 17.5f;

        // Cinematic heroic dungeon descent / exit camera dive & sweep!
        if (s.DungeonTransition != null)
        {
            float tr = Mathf.Clamp((float)(s.DungeonTransition.Elapsed / System.Math.Max(0.05, s.DungeonTransition.Duration)), 0f, 1f);
            if (s.DungeonTransition.Phase == "entering")
            {
                float dive = tr * tr;
                zoom = Mathf.Lerp(zoom, 0.56f, dive);
                heightScale = Mathf.Lerp(19.0f, 12.2f, dive);
                distScale = Mathf.Lerp(17.5f, 14.5f, dive);
                _cameraShake = Mathf.Max(_cameraShake, 0.12f * tr * _options.CameraShakeScale);
            }
            else
            {
                float sweep = 1f - Mathf.Pow(1f - tr, 3f);
                zoom = Mathf.Lerp(0.62f, zoom, sweep);
                heightScale = Mathf.Lerp(13.0f, 19.0f, sweep);
                distScale = Mathf.Lerp(14.8f, 17.5f, sweep);
            }
        }

        Vector3 desiredPos = _smoothedFocus + new Vector3(0f, heightScale * zoom, distScale * zoom);

        // Very spectacular AAA directional camera shake & crisp FOV impact zoom-punch!
        if (_impactFovKick > 0.01f && !snap)
            _impactFovKick = Mathf.Lerp(_impactFovKick, 0f, 1f - Mathf.Exp(-14f * dt));
        else if (snap)
            _impactFovKick = 0f;

        float baseFov = s.Ship.IsSailing ? (39.5f + sailSpeedNorm * 2.5f) : 38.0f;
        _camera.Fov = Mathf.Clamp(baseFov - _impactFovKick, 32.5f, 44.0f);

        if (_cameraShake > 0f && !snap)
        {
            _cameraShake = Mathf.Max(0f, _cameraShake - dt * 2.4f);
            desiredPos += _shakeImpulseDir * (_cameraShake * 0.55f);
            desiredPos += new Vector3(
                (float)GD.RandRange(-1.0, 1.0) * _cameraShake,
                (float)GD.RandRange(-0.60, 0.60) * _cameraShake,
                (float)GD.RandRange(-1.0, 1.0) * _cameraShake);
            _shakeImpulseDir = _shakeImpulseDir.Lerp(Vector3.Zero, 1f - Mathf.Exp(-16f * dt));
        }

        if (snap || dt <= 0f)
        {
            _camera.Position = desiredPos;
        }
        else
        {
            float smooth = 1f - Mathf.Exp(-9.5f * dt);
            _camera.Position = _camera.Position.Lerp(desiredPos, smooth);
        }

        if (_camera.Position.DistanceSquaredTo(_smoothedFocus) > 0.01f)
            _camera.LookAt(_smoothedFocus, Vector3.Up);
    }

    private static GameDatabase LoadGameDatabaseFromRes()
    {
        static string ReadRes(string fileName)
        {
            string path = $"res://data/{fileName}";
            using var file = global::Godot.FileAccess.Open(path, global::Godot.FileAccess.ModeFlags.Read);
            if (file == null)
                throw new FileNotFoundException($"Missing Godot resource data file: {path}");
            return file.GetAsText();
        }

        return GameDatabase.LoadFromJsonStrings(
            ReadRes("overworld.json"),
            ReadRes("islands.json"),
            ReadRes("dungeons.json"),
            ReadRes("enemies.json"),
            ReadRes("equipment.json"),
            ReadRes("spells.json"),
            ReadRes("quests.json"));
    }
}
