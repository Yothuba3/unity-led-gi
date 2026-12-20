using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Suiro
{
    /// <summary>Optional media controls for a single walkthrough. Only the Suiro/LED shader reads these values.</summary>
    [DisallowMultipleComponent]
    public sealed class SuiroPlayback : MonoBehaviour
    {
        static readonly int Params = Shader.PropertyToID("_SuiroPlayback");
        static readonly int Offset = Shader.PropertyToID("_SuiroTimeOffset");

        [Tooltip("Keyboard shortcuts for the supplied display shader. These never change Time.timeScale.")]
        public bool keyboardShortcuts = true;
        public bool Blackout { get; private set; }
        public bool Frozen { get; private set; }
        public bool BypassMask { get; private set; }
        float hold, offset;

        void Apply()
        {
            // XY: blackout, bypass panel mask. ZW: hold, held shader time.
            Shader.SetGlobalVector(Params, new Vector4(Blackout ? 1f : 0f, BypassMask ? 1f : 0f,
                Frozen ? 1f : 0f, hold));
            Shader.SetGlobalFloat(Offset, offset);
        }

        public void SetBlackout(bool value) { Blackout = value; Apply(); }
        public void SetBypassMask(bool value) { BypassMask = value; Apply(); }

        public void SetFrozen(bool value)
        {
            if (Frozen == value) return;
            if (value) hold = Time.time - offset;
            else offset = Time.time - hold;
            Frozen = value;
            Apply();
        }

        void OnEnable() => Apply();

        void OnDisable()
        {
            Shader.SetGlobalVector(Params, Vector4.zero);
            Shader.SetGlobalFloat(Offset, 0f);
        }

        void Update()
        {
            if (!Application.isFocused || !keyboardShortcuts) return;
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            if (k == null) return;
            if (k.bKey.wasPressedThisFrame) SetBlackout(!Blackout);
            if (k.tKey.wasPressedThisFrame) SetFrozen(!Frozen);
            if (k.pKey.wasPressedThisFrame) SetBypassMask(!BypassMask);
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.B)) SetBlackout(!Blackout);
            if (Input.GetKeyDown(KeyCode.T)) SetFrozen(!Frozen);
            if (Input.GetKeyDown(KeyCode.P)) SetBypassMask(!BypassMask);
#endif
        }
    }
}
