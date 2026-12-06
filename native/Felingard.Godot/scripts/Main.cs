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
    private WildlifeRenderer _wildlifeRenderer = null!;
    private ShipRenderer _shipRenderer = null!;
    private EntityRenderer _entityRenderer = null!;
    private EffectsRenderer _effectsRenderer = null!;
    private AudioController _audio = null!;
    private UiController _ui = null!;
    private InputBridge _inputBridge = null!;

    private float _cameraZoom = 1.0f;
    private float _cameraShake;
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

        // Snap camera cleanly on startup
        UpdateCamera(0f, snap: true);
        _cameraSnappedZone = _engine.State.ZoneId;
        _lastScreenMode = _engine.State.ScreenMode;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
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
        float dt = Mathf.Clamp((float)delta, 0.0001f, 0.05f);
        string? queuedSpell = _ui.ConsumePendingSpell();
        var input = _inputBridge.Poll(_camera, GetViewport(), _ui.IsUiBlockingGameplay, queuedSpell);
        _engine.Step(delta, input);

        var events = _engine.ConsumeEvents();
        foreach (var ev in events)
        {
            if (ev.Type is "damage_player" or "telegraph_impact" or "boss_phase_two")
                _cameraShake = Mathf.Max(_cameraShake, 0.34f * _options.CameraShakeScale);
            else if (ev.Type == "meteor_impact")
                _cameraShake = Mathf.Max(_cameraShake, 0.20f * _options.CameraShakeScale);
            else if (ev.Type == "damage_enemy" && ev.IsCrit)
                _cameraShake = Mathf.Max(_cameraShake, 0.14f * _options.CameraShakeScale);
            else if (ev.Type == "spell_cast")
                _cameraShake = Mathf.Max(_cameraShake, 0.11f * _options.CameraShakeScale);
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

        _worldRenderer.SyncZone(_engine.State, _engine.Db, _weather, dt);
        _wildlifeRenderer.Sync(_engine.State, _weather, _options.WildlifeMultiplier, dt);
        _shipRenderer.Sync(_engine.State, _weather, dt);
        _entityRenderer.Sync(_engine.State, _engine.Db, _weather, dt);
        _effectsRenderer.SpawnEventVfx(events);
        _effectsRenderer.Sync(_engine.State, _engine.Db, dt);
        _audio.UpdateMusic(_engine.GetRecommendedMusicTheme());
        _audio.UpdateAmbienceAndFootsteps(_engine.State, _engine.Db, _engine.Shoreline, _weather, dt);
        _audio.HandleEvents(events);
        _ui.Sync(dt, events);
    }

    private Vector3 GetCameraFocusPoint()
    {
        var s = _engine.State;
        if (s.ScreenMode == "title")
            return new Vector3(0f, 0.6f, 22.0f);

        if (s.Ship.IsSailing)
        {
            float leadX = Mathf.Clamp((float)s.Ship.Vx * 0.28f, -3.6f, 3.6f);
            float leadZ = Mathf.Clamp((float)s.Ship.Vz * 0.28f, -3.6f, 3.6f);
            return new Vector3((float)s.Ship.X + leadX, 0.45f, (float)s.Ship.Z + leadZ);
        }

        return new Vector3((float)s.Player.X, (float)s.Player.ElevationY + 0.5f, (float)s.Player.Z - 0.8f);
    }

    private void SetupEnvironmentAndLighting()
    {
        _skyMat = new ProceduralSkyMaterial
        {
            SkyTopColor = Color.FromHtml("#2472c4"),
            SkyHorizonColor = Color.FromHtml("#a3defa"),
            GroundBottomColor = Color.FromHtml("#072e54"),
            GroundHorizonColor = Color.FromHtml("#29bab5"),
            SunAngleMax = 28f,
        };

        var env = new global::Godot.Environment
        {
            BackgroundMode = global::Godot.Environment.BGMode.Sky,
            BackgroundColor = Color.FromHtml("#161124"),
            Sky = new Sky { SkyMaterial = _skyMat },
            AmbientLightSource = global::Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Color.FromHtml("#f0e4d0"),
            AmbientLightEnergy = 0.30f,
            AmbientLightSkyContribution = 0.0f,
            FogEnabled = true,
            FogLightColor = Color.FromHtml("#3f8cb3"),
            FogDensity = 0.0020f,
            TonemapMode = global::Godot.Environment.ToneMapper.Filmic,
            TonemapExposure = 0.88f,
            AdjustmentEnabled = true,
            AdjustmentSaturation = 1.08f,
            AdjustmentContrast = 1.03f,
            GlowEnabled = true,
            GlowIntensity = 0.16f,
            GlowBloom = 0.04f,
            GlowHdrThreshold = 1.45f,
        };
        _worldEnv = new WorldEnvironment { Name = "WorldEnvironment", Environment = env };
        AddChild(_worldEnv);

        _sunLight = new DirectionalLight3D
        {
            Name = "SunLight",
            LightColor = Color.FromHtml("#fff0d4"),
            LightEnergy = 1.02f,
            ShadowEnabled = true,
            ShadowBias = 0.08f,
            ShadowBlur = 1.6f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowMaxDistance = 95f,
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
            env.AmbientLightSkyContribution = 0.0f;
            _skyMat.SkyTopColor = _weather.SkyTopColor;
            _skyMat.SkyHorizonColor = _weather.SkyHorizonColor;
            _skyMat.GroundHorizonColor = _weather.WaterMid;
            _skyMat.GroundBottomColor = _weather.WaterDeep;

            env.AmbientLightColor = _weather.AmbientColor;
            env.AmbientLightEnergy = Mathf.Clamp(_weather.AmbientEnergy, 0.20f, 0.44f);
            env.TonemapExposure = 0.88f;
            env.FogEnabled = true;
            env.FogLightColor = _weather.FogColor;
            env.FogDensity = _weather.FogDensity;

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
            env.TonemapExposure = 0.94f;
            env.FogEnabled = true;
            env.FogLightColor = atmo.Fog;
            env.FogDensity = 0.011f;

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
            _smoothedFocus = _smoothedFocus.Lerp(targetFocus, 1f - Mathf.Exp(-8.5f * dt));

        // Exact Cat Quest offset: (0, 19.0 * zoom, 17.5 * zoom)
        float sailMult = s.Ship.IsSailing ? 1.42f : 1.0f;
        float zoom = _cameraZoom * sailMult;
        Vector3 desiredPos = _smoothedFocus + new Vector3(0f, 19.0f * zoom, 17.5f * zoom);

        if (_cameraShake > 0f && !snap)
        {
            _cameraShake = Mathf.Max(0f, _cameraShake - dt * 1.9f);
            desiredPos += new Vector3(
                (float)GD.RandRange(-1.0, 1.0) * _cameraShake,
                (float)GD.RandRange(-0.55, 0.55) * _cameraShake,
                (float)GD.RandRange(-1.0, 1.0) * _cameraShake);
        }

        if (snap || dt <= 0f)
        {
            _camera.Position = desiredPos;
        }
        else
        {
            float smooth = 1f - Mathf.Exp(-8.0f * dt);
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
