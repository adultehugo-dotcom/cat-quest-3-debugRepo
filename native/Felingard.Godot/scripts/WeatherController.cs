using Godot;

namespace Felingard.Godot;

/// <summary>
/// Full 30-minute day/night cycle + automatic/manual weather (Clear, Fog, Storm)
/// matching src/render/weatherSystem.ts with 520-drop slanted rain MultiMesh & lightning flashes.
/// </summary>
public partial class WeatherController : Node3D
{
    public const float DayLengthSec = 1800f; // 30 real minutes = 1 full cycle
    private const int RainDropCount = 520;

    public string WeatherOverride { get; set; } = "auto"; // auto | clear | fog | storm
    public float TimeOfDay { get; set; } = 0.48f; // Start at vibrant sunlit noon

    // Computed frame state consumed by Main, WorldRenderer, EntityRenderer, WildlifeRenderer
    public Vector3 SunDirection { get; private set; } = new Vector3(20f, 44f, -14f).Normalized();
    public Color SunColor { get; private set; } = Color.FromHtml("#fff0d4");
    public float SunEnergy { get; private set; } = 1.04f;
    public Color AmbientColor { get; private set; } = Color.FromHtml("#f0e4d0");
    public float AmbientEnergy { get; private set; } = 0.30f;
    public Color SkyTopColor { get; private set; } = Color.FromHtml("#2a78c2");
    public Color SkyHorizonColor { get; private set; } = Color.FromHtml("#9ed8f5");
    public Color FogColor { get; private set; } = Color.FromHtml("#3f8cb3");
    public float FogDensity { get; private set; } = 0.0022f;
    public Color WaterShallow { get; private set; } = Color.FromHtml("#29bab5");
    public Color WaterMid { get; private set; } = Color.FromHtml("#126e9e");
    public Color WaterDeep { get; private set; } = Color.FromHtml("#072e54");
    public Color WaterFoam { get; private set; } = Color.FromHtml("#d5e6ec");
    public float WaveAmplitude { get; private set; } = 1.0f;
    public float NightFactor { get; private set; }
    public float LanternBoost { get; private set; }
    public float StormIntensity { get; private set; }
    public float FogIntensity { get; private set; }
    public float LightningFlash { get; private set; }
    public bool ThunderJustTriggered { get; private set; }
    public Vector2 WindDir { get; private set; } = new Vector2(0.82f, 0.57f);
    public float WindIntensity { get; private set; } = 0.35f;
    public float Wetness { get; private set; }
    public string ActiveWeatherKind { get; private set; } = "clear";

    private const int SplashRingCount = 72;
    private MultiMeshInstance3D _splashMesh = null!;
    private MultiMesh _splashMm = null!;
    private readonly Vector3[] _splashOffsets = new Vector3[SplashRingCount];
    private readonly float[] _splashPhases = new float[SplashRingCount];
    private StandardMaterial3D _splashMat = null!;

    private readonly struct SkyKeyframe
    {
        public readonly float T;
        public readonly Vector3 Dir;
        public readonly Color SunCol;
        public readonly float SunInt;
        public readonly Color AmbCol;
        public readonly float AmbInt;
        public readonly Color SkyTop;
        public readonly Color SkyHor;
        public readonly Color FogCol;
        public readonly Color WShallow;
        public readonly Color WMid;
        public readonly Color WDeep;
        public readonly Color WFoam;
        public readonly float Night;

        public SkyKeyframe(
            float t, Vector3 dir, string sunHex, float sunInt,
            string ambHex, float ambInt, string skyTop, string skyHor, string fogHex,
            string ws, string wm, string wd, string wf, float night)
        {
            T = t;
            Dir = dir.Normalized();
            SunCol = Color.FromHtml(sunHex);
            SunInt = sunInt;
            AmbCol = Color.FromHtml(ambHex);
            AmbInt = ambInt;
            SkyTop = Color.FromHtml(skyTop);
            SkyHor = Color.FromHtml(skyHor);
            FogCol = Color.FromHtml(fogHex);
            WShallow = Color.FromHtml(ws);
            WMid = Color.FromHtml(wm);
            WDeep = Color.FromHtml(wd);
            WFoam = Color.FromHtml(wf);
            Night = night;
        }
    }

    private static readonly SkyKeyframe[] Keyframes =
    {
        new(0.00f, new(-18, 34, -26), "#6b8fd6", 0.44f, "#2a457d", 0.24f, "#08142b", "#182d52", "#0c1a33", "#1a566b", "#0d2f4d", "#06162b", "#6f8fa8", 1.0f),
        new(0.20f, new(-12, 26, -24), "#7a98d8", 0.48f, "#334d85", 0.26f, "#0d1b36", "#253e66", "#142442", "#1e5e73", "#103759", "#071b33", "#7d9db5", 0.92f),
        new(0.26f, new(34, 17, -24),  "#ffb985", 0.84f, "#d9a896", 0.30f, "#2e5c94", "#f0b48c", "#68829e", "#269ea0", "#145d85", "#082947", "#cfdce3", 0.25f),
        new(0.36f, new(28, 34, -18),  "#ffecd0", 0.98f, "#e6eef8", 0.30f, "#2674bf", "#9ad6f5", "#4c96bd", "#2ab8b4", "#136c9c", "#072d52", "#d6e7ed", 0.0f),
        new(0.50f, new(20, 44, -14),  "#ffebd0", 1.04f, "#f0e6d6", 0.32f, "#2472c4", "#a3defa", "#3f8cb3", "#29bab5", "#126e9e", "#072e54", "#d5e6ec", 0.0f),
        new(0.66f, new(-20, 32, -18), "#ffe0b0", 0.96f, "#ecdac6", 0.30f, "#2969b0", "#b8daf0", "#4f89a8", "#27a8a6", "#126391", "#072a4d", "#d0e1e8", 0.0f),
        new(0.745f,new(-35, 16, -24), "#ffa652", 0.92f, "#e0986c", 0.30f, "#384c82", "#f09965", "#8c5e54", "#24878f", "#144f75", "#092340", "#d4c3b6", 0.32f),
        new(0.805f,new(-28, 22, -26), "#c97b7a", 0.58f, "#544c7a", 0.26f, "#182347", "#59486b", "#2c3457", "#1d6578", "#0f3b5e", "#071d38", "#8da2b8", 0.78f),
        new(0.88f, new(-20, 30, -26), "#7693d4", 0.46f, "#2c4578", 0.24f, "#0a1630", "#1c3159", "#101f3d", "#1a566b", "#0d2f4d", "#06162b", "#7292ab", 0.98f),
        new(1.00f, new(-18, 34, -26), "#6b8fd6", 0.44f, "#2a457d", 0.24f, "#08142b", "#182d52", "#0c1a33", "#1a566b", "#0d2f4d", "#06162b", "#6f8fa8", 1.0f),
    };

    // Weather scheduler
    private float _autoWeatherTimer = 180f;
    private string _autoWeatherTarget = "clear";
    private float _lightningCooldown = 7.5f;
    private float _lightningElapsed;
    private bool _lightningActive;

    // 520-drop rain MultiMesh
    private MultiMeshInstance3D _rainMesh = null!;
    private MultiMesh _rainMm = null!;
    private readonly Vector3[] _rainOffsets = new Vector3[RainDropCount];
    private readonly float[] _rainSpeeds = new float[RainDropCount];
    private StandardMaterial3D _rainMat = null!;
    private float _elapsed;

    public void Initialize()
    {
        var box = new BoxMesh { Size = new Vector3(0.032f, 1.35f, 0.032f) };
        _rainMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.76f, 0.89f, 1.0f, 0.42f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = false,
        };
        box.Material = _rainMat;

        _rainMm = new MultiMesh
        {
            Mesh = box,
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            InstanceCount = RainDropCount,
        };

        var rng = new RandomNumberGenerator { Seed = 7731 };
        for (int i = 0; i < RainDropCount; i++)
        {
            _rainOffsets[i] = new Vector3(
                rng.RandfRange(-28f, 28f),
                rng.RandfRange(0.5f, 24f),
                rng.RandfRange(-26f, 26f));
            _rainSpeeds[i] = rng.RandfRange(25f, 36f);
        }

        _rainMesh = new MultiMeshInstance3D
        {
            Name = "RainDrops",
            Multimesh = _rainMm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_rainMesh);

        // Ground splash rings when raindrops hit wet terrain
        var splashRingMesh = new TorusMesh { InnerRadius = 0.08f, OuterRadius = 0.12f, Rings = 12, RingSegments = 6 };
        _splashMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.84f, 0.94f, 1.0f, 0.55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = false,
        };
        splashRingMesh.Material = _splashMat;
        _splashMm = new MultiMesh
        {
            Mesh = splashRingMesh,
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            InstanceCount = SplashRingCount,
        };
        for (int i = 0; i < SplashRingCount; i++)
        {
            _splashOffsets[i] = new Vector3(
                rng.RandfRange(-18f, 18f),
                0.08f,
                rng.RandfRange(-16f, 16f));
            _splashPhases[i] = rng.RandfRange(0f, 1.0f);
        }
        _splashMesh = new MultiMeshInstance3D
        {
            Name = "RainGroundSplashes",
            Multimesh = _splashMm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_splashMesh);
    }

    public void UpdateWeather(float dt, Vector3 focusPos, bool isOverworld, bool isTitle)
    {
        _elapsed += dt;

        // Advance day/night slowly during gameplay (freeze at golden noon on title screen for best look)
        if (!isTitle)
        {
            TimeOfDay = (TimeOfDay + dt / DayLengthSec) % 1.0f;
            _autoWeatherTimer -= dt;
            if (_autoWeatherTimer <= 0f)
            {
                float r = (float)GD.Randf();
                _autoWeatherTarget = r < 0.62f ? "clear" : (r < 0.83f ? "fog" : "storm");
                _autoWeatherTimer = (float)GD.RandRange(140.0, 260.0);
            }
        }
        else
        {
            TimeOfDay = 0.48f;
            _autoWeatherTarget = "clear";
        }

        string desired = isTitle
            ? "clear"
            : (WeatherOverride == "auto" ? _autoWeatherTarget : WeatherOverride);
        ActiveWeatherKind = desired;

        float targetFog = desired == "fog" ? 1f : 0f;
        float targetStorm = desired == "storm" ? 1f : 0f;
        float blend = 1f - Mathf.Exp(-0.65f * dt);
        FogIntensity = Mathf.Lerp(FogIntensity, targetFog, blend);
        StormIntensity = Mathf.Lerp(StormIntensity, targetStorm, blend);

        // Progressive ground wetness accumulation during rain/storm and gradual solar drying when clear
        if (StormIntensity > 0.15f)
        {
            Wetness = Mathf.Clamp(Wetness + StormIntensity * 0.14f * dt, 0f, 1f);
        }
        else if (FogIntensity > 0.25f)
        {
            Wetness = Mathf.Lerp(Wetness, 0.28f, 1f - Mathf.Exp(-0.18f * dt));
        }
        else
        {
            Wetness = Mathf.Max(0f, Wetness - 0.045f * dt);
        }

        // Sample day/night keyframes
        int idx = 0;
        for (int i = 0; i < Keyframes.Length - 1; i++)
        {
            if (TimeOfDay >= Keyframes[i].T && TimeOfDay <= Keyframes[i + 1].T)
            {
                idx = i;
                break;
            }
        }
        var a = Keyframes[idx];
        var b = Keyframes[idx + 1];
        float span = Mathf.Max(0.0001f, b.T - a.T);
        float u = Mathf.Clamp((TimeOfDay - a.T) / span, 0f, 1f);
        // Smoothstep
        float s = u * u * (3f - 2f * u);

        SunDirection = a.Dir.Lerp(b.Dir, s).Normalized();
        SunColor = a.SunCol.Lerp(b.SunCol, s);
        SunEnergy = Mathf.Lerp(a.SunInt, b.SunInt, s);
        AmbientColor = a.AmbCol.Lerp(b.AmbCol, s);
        AmbientEnergy = Mathf.Lerp(a.AmbInt, b.AmbInt, s);
        SkyTopColor = a.SkyTop.Lerp(b.SkyTop, s);
        SkyHorizonColor = a.SkyHor.Lerp(b.SkyHor, s);
        FogColor = a.FogCol.Lerp(b.FogCol, s);
        WaterShallow = a.WShallow.Lerp(b.WShallow, s);
        WaterMid = a.WMid.Lerp(b.WMid, s);
        WaterDeep = a.WDeep.Lerp(b.WDeep, s);
        WaterFoam = a.WFoam.Lerp(b.WFoam, s);
        NightFactor = Mathf.Lerp(a.Night, b.Night, s);

        // Apply Fog weather modulation
        if (FogIntensity > 0.001f)
        {
            FogColor = FogColor.Lerp(Color.FromHtml("#9ab0bd"), FogIntensity * 0.85f);
            SkyHorizonColor = SkyHorizonColor.Lerp(Color.FromHtml("#b4c6d0"), FogIntensity * 0.85f);
            SkyTopColor = SkyTopColor.Lerp(Color.FromHtml("#6a8294"), FogIntensity * 0.72f);
            SunEnergy *= Mathf.Lerp(1f, 0.58f, FogIntensity);
            AmbientEnergy *= Mathf.Lerp(1f, 0.85f, FogIntensity);
        }

        // Apply Storm weather modulation + lightning double-flash
        if (StormIntensity > 0.001f)
        {
            FogColor = FogColor.Lerp(Color.FromHtml("#162230"), StormIntensity * 0.90f);
            SkyTopColor = SkyTopColor.Lerp(Color.FromHtml("#0f1a29"), StormIntensity * 0.88f);
            SkyHorizonColor = SkyHorizonColor.Lerp(Color.FromHtml("#25374a"), StormIntensity * 0.88f);
            WaterShallow = WaterShallow.Lerp(Color.FromHtml("#133c48"), StormIntensity * 0.82f);
            WaterMid = WaterMid.Lerp(Color.FromHtml("#092130"), StormIntensity * 0.85f);
            WaterDeep = WaterDeep.Lerp(Color.FromHtml("#040f19"), StormIntensity * 0.88f);
            WaterFoam = WaterFoam.Lerp(Color.FromHtml("#8da5b5"), StormIntensity * 0.5f);
            SunEnergy *= Mathf.Lerp(1f, 0.42f, StormIntensity);
            AmbientColor = AmbientColor.Lerp(Color.FromHtml("#3c506b"), StormIntensity * 0.7f);

            ThunderJustTriggered = false;
            if (isOverworld && StormIntensity > 0.45f)
            {
                _lightningCooldown -= dt;
                if (_lightningCooldown <= 0f && !_lightningActive)
                {
                    _lightningActive = true;
                    _lightningElapsed = 0f;
                    _lightningCooldown = (float)GD.RandRange(6.5, 15.0);
                    ThunderJustTriggered = true;
                }
            }
        }
        else
        {
            ThunderJustTriggered = false;
        }

        // Double-flash lightning pulse
        LightningFlash = 0f;
        if (_lightningActive)
        {
            _lightningElapsed += dt;
            if (_lightningElapsed < 0.09f)
                LightningFlash = 1.0f;
            else if (_lightningElapsed < 0.16f)
                LightningFlash = 0.18f;
            else if (_lightningElapsed < 0.25f)
                LightningFlash = 0.82f;
            else if (_lightningElapsed < 0.45f)
                LightningFlash = Mathf.Max(0f, 1f - (_lightningElapsed - 0.25f) / 0.20f) * 0.55f;
            else
                _lightningActive = false;
        }

        if (LightningFlash > 0.01f)
        {
            SunEnergy += LightningFlash * 1.45f;
            SunColor = SunColor.Lerp(Color.FromHtml("#d8ecff"), LightningFlash * 0.85f);
            AmbientEnergy += LightningFlash * 0.35f;
        }

        FogDensity = 0.0022f + FogIntensity * 0.0115f + StormIntensity * 0.0062f;
        WaveAmplitude = 1.0f + StormIntensity * 1.15f + FogIntensity * 0.15f;
        LanternBoost = Mathf.Clamp(NightFactor * 1.1f + StormIntensity * 0.75f + FogIntensity * 0.55f, 0f, 1.25f);
        WindIntensity = 0.28f + 0.12f * Mathf.Sin(_elapsed * 0.45f) + StormIntensity * 0.85f;
        WindDir = new Vector2(Mathf.Cos(0.55f + Mathf.Sin(_elapsed * 0.14f) * 0.25f), Mathf.Sin(0.55f + Mathf.Sin(_elapsed * 0.14f) * 0.25f)).Normalized();

        // Update 520 slanted rain streaks + 72 ground splash rings
        bool showRain = isOverworld && StormIntensity > 0.12f;
        _rainMesh.Visible = showRain;
        _splashMesh.Visible = showRain;
        if (showRain)
        {
            _rainMat.AlbedoColor = new Color(0.76f, 0.89f, 1.0f, 0.42f * StormIntensity);
            _splashMat.AlbedoColor = new Color(0.84f, 0.94f, 1.0f, 0.48f * StormIntensity);
            Basis slant = Basis.FromEuler(new Vector3(0.18f, 0f, -0.22f));
            for (int i = 0; i < RainDropCount; i++)
            {
                Vector3 o = _rainOffsets[i];
                o.Y -= _rainSpeeds[i] * dt;
                o.X += WindDir.X * 6.5f * dt;
                o.Z += WindDir.Y * 4.5f * dt;
                if (o.Y < -0.5f)
                {
                    o.Y = 23.5f + (i % 7) * 0.4f;
                    o.X = ((i * 73) % 56) - 28f;
                    o.Z = ((i * 41) % 52) - 26f;
                }
                _rainOffsets[i] = o;
                _rainMm.SetInstanceTransform(i, new Transform3D(slant, focusPos + o));
            }

            for (int i = 0; i < SplashRingCount; i++)
            {
                float ph = (_splashPhases[i] + dt * 2.8f) % 1.0f;
                _splashPhases[i] = ph;
                float ringScale = 0.35f + ph * 1.45f;
                Basis sb = Basis.Identity.Scaled(new Vector3(ringScale, 0.35f, ringScale));
                Vector3 sp = new(focusPos.X + _splashOffsets[i].X, Mathf.Max(0.05f, focusPos.Y + 0.05f), focusPos.Z + _splashOffsets[i].Z);
                _splashMm.SetInstanceTransform(i, new Transform3D(sb, sp));
            }
        }
    }
}
