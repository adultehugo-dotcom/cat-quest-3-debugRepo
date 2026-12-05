namespace Felingard.Godot;

/// <summary>
/// Runtime user preferences shared between Main, WeatherController, WildlifeRenderer, AudioController, and UiController.
/// </summary>
public sealed class GameRuntimeOptions
{
    public string WeatherOverride { get; set; } = "auto"; // auto | clear | fog | storm
    public float CameraShakeScale { get; set; } = 1.0f;   // 0.0 .. 1.5
    public bool ShowDamageNumbers { get; set; } = true;
    public string WildlifeDensity { get; set; } = "normal"; // low | normal | high

    public float WildlifeMultiplier => WildlifeDensity switch
    {
        "low" => 0.4f,
        "high" => 1.5f,
        _ => 1.0f,
    };
}
