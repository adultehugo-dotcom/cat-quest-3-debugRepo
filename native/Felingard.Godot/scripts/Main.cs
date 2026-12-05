using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

public partial class Main : Node3D
{
    private GameEngine _engine = null!;
    private Camera3D _camera = null!;
    private DirectionalLight3D _sunLight = null!;
    private WorldEnvironment _worldEnv = null!;
    private WorldRenderer _worldRenderer = null!;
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
    private bool _lastLightingDungeon;

    public override void _Ready()
    {
        var db = LoadGameDatabaseFromRes();
        _engine = new GameEngine(db, new FileSaveStorage());
        _inputBridge = new InputBridge();

        SetupEnvironmentAndLighting();
        SetupCamera();

        _worldRenderer = new WorldRenderer { Name = "WorldRenderer" };
        AddChild(_worldRenderer);
        _worldRenderer.Initialize(db, _engine.Shoreline);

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
        _ui.Initialize(_engine, _camera);

        // Snap camera immediately so startup never sweeps wildly from (0,0,0)
        UpdateCamera(0f, snap: true);
        _cameraSnappedZone = _engine.State.ZoneId;
        _lastScreenMode = _engine.State.ScreenMode;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb && mb.Pressed)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp)
                _cameraZoom = Mathf.Clamp(_cameraZoom - 0.1f, 0.65f, 1.8f);
            else if (mb.ButtonIndex == MouseButton.WheelDown)
                _cameraZoom = Mathf.Clamp(_cameraZoom + 0.1f, 0.65f, 1.8f);
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        string? queuedSpell = _ui.ConsumePendingSpell();
        var input = _inputBridge.Poll(_camera, GetViewport(), _ui.IsUiBlockingGameplay, queuedSpell);
        _engine.Step(delta, input);

        var events = _engine.ConsumeEvents();
        foreach (var ev in events)
        {
            if (ev.Type is "damage_player" or "telegraph_impact" or "boss_phase_two")
                _cameraShake = Mathf.Max(_cameraShake, 0.32f);
            else if (ev.Type == "damage_enemy" && ev.IsCrit)
                _cameraShake = Mathf.Max(_cameraShake, 0.14f);
        }

        bool snapCamera = _cameraSnappedZone != _engine.State.ZoneId || _lastScreenMode != _engine.State.ScreenMode;
        if (snapCamera)
        {
            _cameraSnappedZone = _engine.State.ZoneId;
            _lastScreenMode = _engine.State.ScreenMode;
        }

        UpdateLightingForZone();
        UpdateCamera(dt, snapCamera);

        _worldRenderer.SyncZone(_engine.State, _engine.Db);
        _shipRenderer.Sync(_engine.State);
        _entityRenderer.Sync(_engine.State, _engine.Db);
        _effectsRenderer.SpawnEventVfx(events);
        _effectsRenderer.Sync(_engine.State, _engine.Db, dt);
        _audio.UpdateMusic(_engine.GetRecommendedMusicTheme());
        _audio.HandleEvents(events);
        _ui.Sync(dt, events);
    }

    private void SetupEnvironmentAndLighting()
    {
        var skyMat = new ProceduralSkyMaterial
        {
            SkyTopColor = Color.FromHtml("#3b82f6"),
            SkyHorizonColor = Color.FromHtml("#bae6fd"),
            GroundBottomColor = Color.FromHtml("#1e3a5f"),
            GroundHorizonColor = Color.FromHtml("#7dd3fc"),
        };
        var env = new global::Godot.Environment
        {
            BackgroundMode = global::Godot.Environment.BGMode.Sky,
            BackgroundColor = Color.FromHtml("#0b0e18"),
            Sky = new Sky { SkyMaterial = skyMat },
            AmbientLightSource = global::Godot.Environment.AmbientSource.Sky,
            AmbientLightColor = Color.FromHtml("#64748b"),
            AmbientLightEnergy = 0.72f,
            TonemapMode = global::Godot.Environment.ToneMapper.Aces,
            GlowEnabled = true,
            GlowIntensity = 0.42f,
            GlowBloom = 0.14f,
        };
        _worldEnv = new WorldEnvironment { Name = "WorldEnvironment", Environment = env };
        AddChild(_worldEnv);

        _sunLight = new DirectionalLight3D
        {
            Name = "SunLight",
            LightColor = Color.FromHtml("#fff4dc"),
            LightEnergy = 1.42f,
            ShadowEnabled = true,
            RotationDegrees = new Vector3(-52f, 34f, 0f),
        };
        AddChild(_sunLight);
    }

    private void SetupCamera()
    {
        _camera = new Camera3D
        {
            Name = "DioramaCamera",
            Fov = 42f,
            Near = 0.5f,
            Far = 450f,
            Current = true,
        };
        AddChild(_camera);
    }

    private void UpdateLightingForZone()
    {
        bool isDungeon = _engine.State.ZoneId != "overworld";
        if (isDungeon == _lastLightingDungeon && _worldEnv.Environment != null) return;
        _lastLightingDungeon = isDungeon;

        _sunLight.LightEnergy = isDungeon ? 0.55f : 1.42f;
        _sunLight.LightColor = isDungeon ? Color.FromHtml("#c7d2fe") : Color.FromHtml("#fff4dc");

        var env = _worldEnv.Environment;
        if (env != null)
        {
            env.BackgroundMode = isDungeon
                ? global::Godot.Environment.BGMode.Color
                : global::Godot.Environment.BGMode.Sky;
            env.AmbientLightSource = isDungeon
                ? global::Godot.Environment.AmbientSource.Color
                : global::Godot.Environment.AmbientSource.Sky;
            env.AmbientLightEnergy = isDungeon ? 0.52f : 0.72f;
        }
    }

    private void UpdateCamera(float dt, bool snap = false)
    {
        var s = _engine.State;
        Vector3 focus = s.Ship.IsSailing
            ? new Vector3((float)s.Ship.X, 0.4f, (float)s.Ship.Z)
            : new Vector3((float)s.Player.X, (float)s.Player.ElevationY + 0.5f, (float)s.Player.Z);

        float sailMult = s.Ship.IsSailing ? 1.42f : 1.0f;
        float zoom = _cameraZoom * sailMult;
        Vector3 desiredPos = focus + new Vector3(0f, 15.5f * zoom, 15.0f * zoom);

        if (_cameraShake > 0f && !snap)
        {
            _cameraShake = Mathf.Max(0f, _cameraShake - dt * 1.8f);
            desiredPos += new Vector3(
                (float)GD.RandRange(-1.0, 1.0) * _cameraShake,
                (float)GD.RandRange(-0.6, 0.6) * _cameraShake,
                (float)GD.RandRange(-1.0, 1.0) * _cameraShake);
        }

        if (snap || dt <= 0f)
        {
            _camera.Position = desiredPos;
        }
        else
        {
            float smooth = 1f - Mathf.Exp(-7.5f * dt);
            _camera.Position = _camera.Position.Lerp(desiredPos, smooth);
        }

        if (_camera.Position.DistanceSquaredTo(focus) > 0.01f)
            _camera.LookAt(focus, Vector3.Up);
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
