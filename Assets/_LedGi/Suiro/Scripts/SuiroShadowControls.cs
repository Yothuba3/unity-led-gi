using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Keys of the Suiro gallery for the shadows of the walking people (LedGiTracedShadows on the same object), and how the
/// shadows are shown. J: on / off. L: as they are / darker / only the shadows. K: the walking people on / off.
/// M: the shadows of the building by rays instead of the baked weights.
/// </summary>
[DefaultExecutionOrder(99)] // before the shadows
[RequireComponent(typeof(LedGiTracedShadows))]
[DisallowMultipleComponent]
public sealed class SuiroShadowControls : MonoBehaviour
{
    public enum Look { Real, Strong, Only }

    [Tooltip("Keys in play mode. J: the shadows on / off. L: as they are / darker / only the shadows. K: the walking people on / off. M: the building by rays.")]
    public bool keyboardShortcut = true;

    /// <summary>How the shadows are shown (key L). Strong: darker than they are. Only: white surfaces with nothing but the shadows.</summary>
    public Look View { get; set; }

    private static readonly int LookId = Shader.PropertyToID("_SuiroTracedLook");
    private LedGiTracedShadows shadows;

    private void OnEnable() => shadows = GetComponent<LedGiTracedShadows>();

    private void OnDisable() => Shader.SetGlobalFloat(LookId, 0f);

    private void Update()
    {
        Shader.SetGlobalFloat(LookId, shadows.Shown ? (float)View : 0f);
        if (!keyboardShortcut || !Application.isFocused)
            return;
#if ENABLE_INPUT_SYSTEM
        bool on = Keyboard.current != null && Keyboard.current.jKey.wasPressedThisFrame, people = Keyboard.current != null && Keyboard.current.kKey.wasPressedThisFrame;
        bool look = Keyboard.current != null && Keyboard.current.lKey.wasPressedThisFrame, bake = Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        bool on = Input.GetKeyDown(KeyCode.J), people = Input.GetKeyDown(KeyCode.K), look = Input.GetKeyDown(KeyCode.L), bake = Input.GetKeyDown(KeyCode.M);
#else
        bool on = false, people = false, look = false, bake = false;
#endif
        if (on)
            shadows.Shown = !shadows.Shown;
        if (bake)
            shadows.building = !shadows.building;
        if (look)
            View = (Look)(((int)View + 1) % 3);
        if (people && TryGetComponent(out SuiroWalkers walkers))
            walkers.enabled = !walkers.enabled;
    }
}
