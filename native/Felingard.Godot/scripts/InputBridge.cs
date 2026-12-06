using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Translates Godot keyboard (physical WASD/ZQSD + Arrows + physical 1-7 for AZERTY/QWERTY)
/// and mouse input into engine-agnostic Felingard.Core InputState each frame.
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

    // Physical top-row keys (Key1..Key7) work identically on French AZERTY (&, é, ", ', (, -, è)
    // and US QWERTY (1..7), plus numpad Kp1..Kp7 and convenient combat alt keys.
    private static readonly (string SpellId, Key PhysicalNum, Key NumpadKey, Key AltKey)[] SpellBindings =
    {
        ("flamepurr", Key.Key1, Key.Kp1, Key.None),
        ("lightnyan", Key.Key2, Key.Kp2, Key.None),
        ("freezepaw", Key.Key3, Key.Kp3, Key.R),
        ("healing_paw", Key.Key4, Key.Kp4, Key.F),
        ("aegis_purr", Key.Key5, Key.Kp5, Key.C),
        ("pounce_dash", Key.Key6, Key.Kp6, Key.V),
        ("meteor_paw", Key.Key7, Key.Kp7, Key.X),
    };

    public InputState Poll(Camera3D? camera, Viewport viewport, bool uiBlockingPointer, string? queuedSpellId = null)
    {
        var state = new InputState();

        // Movement: physical W/A/S/D (matches ZQSD on AZERTY and WASD on QWERTY automatically) + Arrow keys
        double mx = 0;
        double mz = 0;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) mx += 1;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) mx -= 1;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) mz += 1;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) mz -= 1;

        state.MoveX = mx;
        state.MoveZ = mz;

        // Block world mouse clicks whenever a modal/dialogue is open OR pointer is hovering an interactive HUD button
        Control? hoveredUi = viewport.GuiGetHoveredControl();
        bool pointerOverUi = uiBlockingPointer || hoveredUi != null;

        bool attackDown = (!pointerOverUi && Input.IsMouseButtonPressed(MouseButton.Left))
            || Input.IsPhysicalKeyPressed(Key.J);
        bool dodgeDown = Input.IsPhysicalKeyPressed(Key.Space) || Input.IsKeyPressed(Key.Shift);
        bool interactDown = Input.IsPhysicalKeyPressed(Key.E) || Input.IsKeyPressed(Key.Enter) || Input.IsKeyPressed(Key.KpEnter);
        bool invDown = Input.IsPhysicalKeyPressed(Key.I) || Input.IsKeyPressed(Key.Tab);
        bool mapDown = Input.IsKeyPressed(Key.M); // Use logical M so French AZERTY 'M' key works where printed
        bool pauseDown = Input.IsKeyPressed(Key.Escape);
        bool confirmDown = Input.IsKeyPressed(Key.Enter) || Input.IsKeyPressed(Key.KpEnter) || Input.IsPhysicalKeyPressed(Key.Space);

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

        foreach (var (spellId, physicalNum, numpadKey, altKey) in SpellBindings)
        {
            bool down = Input.IsPhysicalKeyPressed(physicalNum)
                || Input.IsKeyPressed(numpadKey)
                || (altKey != Key.None && Input.IsPhysicalKeyPressed(altKey));
            bool wasDown = _prevSpells.GetValueOrDefault(spellId, false);
            bool pressed = (down && !wasDown) || string.Equals(queuedSpellId, spellId, StringComparison.Ordinal);
            state.SpellPressed[spellId] = pressed;
            _prevSpells[spellId] = down;
        }

        // Raycast mouse onto Y=0 ground plane for accurate pointer aim (stays active when grazing HUD corners)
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
