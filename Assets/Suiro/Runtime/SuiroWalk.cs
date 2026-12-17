using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Suiro
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController))]
    public sealed class SuiroWalk : MonoBehaviour
    {
        [Tooltip("Direct child at eye height. The root pivot is at the feet.")]
        public Transform eye;
        [Tooltip("World-space eye poses. Keys 1–8 recall these in order.")]
        public Transform[] viewpoints;

        [Min(0.1f)] public float walkSpeed = 2.6f;
        [Min(1f)] public float boost = 2.2f;
        [Min(0.01f)] public float sensitivity = 0.095f;

        CharacterController body;
        Pose startPose, returnPose;
        Vector3 velocity;
        float yaw, pitch, verticalSpeed;
        bool captured, flying;
        int current = -1;

        void Awake()
        {
            body = GetComponent<CharacterController>();
            if (!eye || eye.parent != transform)
            {
                Debug.LogError("SuiroWalk requires an eye transform directly under the controller.", this);
                enabled = false;
                return;
            }
            startPose = new Pose(eye.position, eye.rotation);
            if (!WarpTo(0)) Place(startPose);
        }

        /// <summary>Snap to a zero-based exhibit index and return to walking.</summary>
        public bool WarpTo(int index)
        {
            if (!body || !eye || viewpoints == null || index < 0 ||
                index >= viewpoints.Length || !viewpoints[index]) return false;
            current = index;
            Transform target = viewpoints[index];
            Place(new Pose(target.position, target.rotation));
            return true;
        }

        void Place(Pose pose)
        {
            body.enabled = false;
            flying = false;
            velocity = Vector3.zero;
            verticalSpeed = 0f;
            yaw = pose.rotation.eulerAngles.y;
            pitch = Mathf.DeltaAngle(0f, pose.rotation.eulerAngles.x);
            Orient();
            transform.position = pose.position - transform.TransformVector(eye.localPosition);
            body.enabled = true;
        }

        void Orient()
        {
            pitch = Mathf.Clamp(pitch, -89f, 89f);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            eye.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        void Update()
        {
            if (!Application.isFocused) return;
            Controls input = ReadControls();
            if (input.release || (captured && Cursor.lockState != CursorLockMode.Locked))
            {
                Release();
                return;
            }
            if (input.destination > 0) WarpTo(input.destination - 1);
            else if (input.reset && !WarpTo(current)) Place(startPose);
            if (!captured)
            {
                if (input.capture)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                    captured = true;
                }
                return;
            }
            if (input.flight)
            {
                // Never re-enable the capsule inside arbitrary scenery.
                if (flying) Place(returnPose);
                else
                {
                    returnPose = new Pose(eye.position, eye.rotation);
                    body.enabled = false;
                    velocity = Vector3.zero;
                    flying = true;
                }
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            // Mouse delta is already accumulated over the frame.
            Vector2 turn = input.mouse * sensitivity + input.arrows * (75f * dt);
            yaw += turn.x;
            pitch -= turn.y;
            Orient();

            Vector3 direction = transform.right * input.move.x +
                (flying ? eye.forward : transform.forward) * input.move.y;
            if (flying) direction += Vector3.up * input.lift;
            float speed = walkSpeed * (input.fast ? boost : 1f);
            Vector3 goal = Vector3.ClampMagnitude(direction, 1f) * speed;
            velocity = Vector3.MoveTowards(velocity, goal, 24f * dt);
            if (flying) transform.position += velocity * dt;
            else
            {
                verticalSpeed = body.isGrounded ? -2f : Mathf.Max(-25f, verticalSpeed - 20f * dt);
                body.Move((velocity + Vector3.up * verticalSpeed) * dt);
            }
        }

        void Release()
        {
            if (!captured) return;
            captured = false;
            velocity = Vector3.zero;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void OnApplicationFocus(bool focused) { if (!focused) Release(); }
        void OnApplicationPause(bool paused) { if (paused) Release(); }
        void OnDisable()
        {
            Release();
            if (flying && body && eye) Place(returnPose);
        }

        struct Controls
        {
            public Vector2 mouse, arrows, move;
            public float lift;
            public int destination;
            public bool capture, release, flight, fast, reset;
        }

        static int Axis(bool positive, bool negative) => (positive ? 1 : 0) - (negative ? 1 : 0);

#if !ENABLE_INPUT_SYSTEM && ENABLE_LEGACY_INPUT_MANAGER
        bool legacyMouse = true;
#endif

        Controls ReadControls()
        {
            Controls c = default;
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                c.capture = mouse.leftButton.wasPressedThisFrame;
                c.mouse = mouse.delta.ReadValue();
            }
            Keyboard k = Keyboard.current;
            if (k == null) return c;
            c.capture |= k.enterKey.wasPressedThisFrame;
            c.release = k.escapeKey.wasPressedThisFrame;
            c.move.x = Axis(k.dKey.isPressed, k.aKey.isPressed);
            c.move.y = Axis(k.wKey.isPressed, k.sKey.isPressed);
            c.arrows.x = Axis(k.rightArrowKey.isPressed, k.leftArrowKey.isPressed);
            c.arrows.y = Axis(k.upArrowKey.isPressed, k.downArrowKey.isPressed);
            c.lift = Axis(k.eKey.isPressed, k.qKey.isPressed);
            c.fast = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
            c.flight = k.fKey.wasPressedThisFrame;
            c.reset = k.rKey.wasPressedThisFrame;
            c.destination = k.digit1Key.wasPressedThisFrame ? 1 : k.digit2Key.wasPressedThisFrame ? 2 :
                k.digit3Key.wasPressedThisFrame ? 3 : k.digit4Key.wasPressedThisFrame ? 4 :
                k.digit5Key.wasPressedThisFrame ? 5 : k.digit6Key.wasPressedThisFrame ? 6 :
                k.digit7Key.wasPressedThisFrame ? 7 : k.digit8Key.wasPressedThisFrame ? 8 : 0;
#elif ENABLE_LEGACY_INPUT_MANAGER
            bool Held(KeyCode key) => Input.GetKey(key);
            bool Down(KeyCode key) => Input.GetKeyDown(key);
            c.capture = Input.GetMouseButtonDown(0) || Down(KeyCode.Return);
            c.release = Down(KeyCode.Escape);
            c.move.x = Axis(Held(KeyCode.D), Held(KeyCode.A));
            c.move.y = Axis(Held(KeyCode.W), Held(KeyCode.S));
            c.arrows.x = Axis(Held(KeyCode.RightArrow), Held(KeyCode.LeftArrow));
            c.arrows.y = Axis(Held(KeyCode.UpArrow), Held(KeyCode.DownArrow));
            c.lift = Axis(Held(KeyCode.E), Held(KeyCode.Q));
            c.fast = Held(KeyCode.LeftShift) || Held(KeyCode.RightShift);
            c.flight = Down(KeyCode.F);
            c.reset = Down(KeyCode.R);
            c.destination = Down(KeyCode.Alpha1) ? 1 : Down(KeyCode.Alpha2) ? 2 :
                Down(KeyCode.Alpha3) ? 3 : Down(KeyCode.Alpha4) ? 4 :
                Down(KeyCode.Alpha5) ? 5 : Down(KeyCode.Alpha6) ? 6 :
                Down(KeyCode.Alpha7) ? 7 : Down(KeyCode.Alpha8) ? 8 : 0;
            if (captured && legacyMouse)
            {
                // The default legacy axes have a gain of 0.1. Custom projects
                // may remove them entirely, in which case arrows still work.
                try { c.mouse = 10f * new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")); }
                catch (System.ArgumentException) { legacyMouse = false; }
                catch (UnityException) { legacyMouse = false; }
            }
#endif
            return c;
        }
    }
}
