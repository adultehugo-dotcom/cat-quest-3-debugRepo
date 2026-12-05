using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Translates Godot keyboard (AZERTY ZQSD + QWERTY WASD + Arrows) & mouse input
/// into engine-agnostic Felingard.Core InputState each frame.
/// </summary>
public sealed class InputBridge
{
    private bool _prevAttack;
    private bool _prevDodge;
    private bool _prevInteract;
    private bool _prevInv;
    private bool _prevMap;
    private bool _prevPause;
    private bool _prevConfirm;
    private readonly Dictionary<string, bool> _prevSpells = new();

    private static readonly (string SpellId, Key KeyA, Key KeyB)[] SpellBindings =
    {
        ("flamepurr", Key.Key1, Key.Q),
        ("lightnyan", Key.Key2, Key.A),
        ("freezepaw", Key.Key3, Key.R),
        ("healing_paw", Key.Key4, Key.F),
        ("aegis_purr", Key.Key5, Key.C),
        ("pounce_dash", Key.Key6, Key.V),
        ("meteor_paw", Key.Key7, Key.X),
    };

    public InputState Poll(Camera3D? camera, Viewport viewport, bool uiBlockingPointer)
    {
        var state = new InputState();

        // Movement: ZQSD (AZERTY) + WASD (QWERTY) + Arrow keys
        double mx = 0;
        double mz = 0;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) mx += 1;
        if (Input.IsKeyPressed(Key.Q) || Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) mx -= 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) mz += 1;
        if (Input.IsKeyPressed(Key.Z) || Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) mz -= 1;

        // Avoid Q/A spell collision when moving: use number keys 1-7 primarily + F/R/C/V/X
        state.MoveX = mx;
        state.MoveZ = mz;

        bool attackDown = (!uiBlockingPointer && Input.IsMouseButtonPressed(MouseButton.Left)) || Input.IsKeyPressed(Key.J);
        bool dodgeDown = Input.IsKeyPressed(Key.Space) || Input.IsKeyPressed(Key.Shift);
        bool interactDown = Input.IsKeyPressed(Key.E) || Input.IsKeyPressed(Key.Enter);
        bool invDown = Input.IsKeyPressed(Key.I) || Input.IsKeyPressed(Key.Tab);
        bool mapDown = Input.IsKeyPressed(Key.M);
        bool pauseDown = Input.IsKeyPressed(Key.Escape);
        bool confirmDown = Input.IsKeyPressed(Key.Enter) || Input.IsKeyPressed(Key.Space);

        state.AttackHeld = attackDown;
        state.AttackPressed = attackDown && !_prevAttack;
        state.DodgePressed = dodgeDown && !_prevDodge;
        state.InteractPressed = interactDown && !_prevInteract;
        state.ToggleInventoryPressed = invDown && !_prevInv;
        state.ToggleMapPressed = mapDown && !_prevMap;
        state.PausePressed = pauseDown && !_prevPause;
        state.ConfirmPressed = confirmDown && !_prevConfirm;

        _prevAttack = attackDown;
        _prevDodge = dodgeDown;
        _prevInteract = interactDown;
        _prevInv = invDown;
        _prevMap = mapDown;
        _prevPause = pauseDown;
        _prevConfirm = confirmDown;

        foreach (var (spellId, keyNum, keyAlt) in SpellBindings)
        {
            // Only bind Q/A as spell if Shift/Ctrl isn't moving; prefer 1..7 + R/F/C/V/X
            bool useAlt = keyAlt is Key.R or Key.F or Key.C or Key.V or Key.X;
            bool down = Input.IsKeyPressed(keyNum) || (useAlt && Input.IsKeyPressed(keyAlt));
            bool wasDown = _prevSpells.GetValueOrDefault(spellId, false);
            state.SpellPressed[spellId] = down && !wasDown;
            _prevSpells[spellId] = down;
        }

        // Raycast mouse onto Y=0 ground plane for accurate pointer aim
        if (camera != null && !uiBlockingPointer)
        {
            Vector2 mousePos = viewport.GetMousePosition();
            Vector3 rayOrigin = camera.ProjectRayOrigin(mousePos);
            Vector3 rayDir = camera.ProjectRayNormal(mousePos);
            if (Mathf.Abs(rayDir.Y) > 0.001f)
            {
                float t = -rayOrigin.Y / rayDir.Y;
                if (t > 0 && t < 300f)
                {
                    Vector3 hit = rayOrigin + rayDir * t;
                    state.AimWorldPos = new Vec2(hit.X, hit.Z);
                    state.UsingPointerAim = true;
                }
            }
        }

        return state;
    }
}
