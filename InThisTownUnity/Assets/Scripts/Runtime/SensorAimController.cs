using UnityEngine;
#if INPUT_SYSTEM_PRESENT
using UnityEngine.InputSystem;
#endif

namespace InThisTown.Runtime
{
    /// <summary>
    /// Handles zero-snap mobile AttitudeSensor / Gyroscope rotational aiming during dark night scenes
    /// (when ARCore visual tracking loses features) and desktop Editor mouse/WASD controls.
    /// Uses Unity's Input System exclusively on mobile builds.
    /// </summary>
    public sealed class SensorAimController : MonoBehaviour
    {
        public bool ArPoseActive { get; set; }
        public float MouseSensitivity = 2.0f;
        public float MoveSpeed = 3.5f;

        private readonly Quaternion _gyroBaseFix = Quaternion.Euler(90f, 0f, 0f);
        private float _yawOffsetDeg;
        private bool _pendingYawSync;
        private float _targetSyncYawDeg;
        private float _yaw;
        private float _pitch;

        private void OnEnable()
        {
#if INPUT_SYSTEM_PRESENT
            EnableMobileSensors();
#else
            if (SystemInfo.supportsGyroscope)
            {
                Input.gyro.enabled = true;
            }
#endif
            SyncEulerFromCurrent();
        }

        public void ActivateFromCurrentPose(Quaternion currentLocalRot)
        {
            Vector3 fwd = currentLocalRot * Vector3.forward;
            Vector3 flatFwd = Vector3.ProjectOnPlane(fwd, Vector3.up);
            _targetSyncYawDeg = flatFwd.sqrMagnitude > 0.001f
                ? Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg
                : currentLocalRot.eulerAngles.y;

            Vector3 euler = currentLocalRot.eulerAngles;
            _yaw = euler.y;
            _pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            _pendingYawSync = true;

#if INPUT_SYSTEM_PRESENT
            EnableMobileSensors();
#endif
        }

        private void SyncEulerFromCurrent()
        {
            Vector3 euler = transform.localEulerAngles;
            _yaw = euler.y;
            _pitch = euler.x > 180f ? euler.x - 360f : euler.x;
        }

#if INPUT_SYSTEM_PRESENT
        private static void EnableMobileSensors()
        {
            if (AttitudeSensor.current != null && !AttitudeSensor.current.enabled)
            {
                InputSystem.EnableDevice(AttitudeSensor.current);
            }
            if (UnityEngine.InputSystem.Gyroscope.current != null && !UnityEngine.InputSystem.Gyroscope.current.enabled)
            {
                InputSystem.EnableDevice(UnityEngine.InputSystem.Gyroscope.current);
            }
        }
#endif

        private void Update()
        {
            if (ArPoseActive) return;

#if INPUT_SYSTEM_PRESENT
            if (!Application.isEditor)
            {
                // Prefer relative Gyroscope rate integration FIRST so falling back from ARCore NEVER flips the horizon!
                if (UnityEngine.InputSystem.Gyroscope.current != null && UnityEngine.InputSystem.Gyroscope.current.enabled)
                {
                    if (_pendingYawSync)
                    {
                        _pendingYawSync = false;
                        SyncEulerFromCurrent();
                    }
                    Vector3 angVel = UnityEngine.InputSystem.Gyroscope.current.angularVelocity.ReadValue();
                    float dt = Time.deltaTime;
                    _pitch = Mathf.Clamp(_pitch - angVel.x * Mathf.Rad2Deg * dt, -82f, 82f);
                    _yaw -= angVel.y * Mathf.Rad2Deg * dt;
                    transform.localRotation = Quaternion.Euler(_pitch, _yaw, 0f);
                    return;
                }

                if (AttitudeSensor.current != null && AttitudeSensor.current.enabled)
                {
                    Quaternion q = AttitudeSensor.current.attitude.ReadValue();
                    if (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w > 0.001f)
                    {
                        Quaternion converted = new Quaternion(q.x, q.y, -q.z, -q.w);
                        Quaternion horizonRot = _gyroBaseFix * converted;

                        if (_pendingYawSync)
                        {
                            _pendingYawSync = false;
                            Vector3 rawFwd = Vector3.ProjectOnPlane(horizonRot * Vector3.forward, Vector3.up);
                            float rawYaw = rawFwd.sqrMagnitude > 0.001f
                                ? Mathf.Atan2(rawFwd.x, rawFwd.z) * Mathf.Rad2Deg
                                : horizonRot.eulerAngles.y;
                            _yawOffsetDeg = Mathf.DeltaAngle(rawYaw, _targetSyncYawDeg);
                        }

                        Quaternion target = Quaternion.Euler(0f, _yawOffsetDeg, 0f) * horizonRot;
                        transform.localRotation = Quaternion.Slerp(transform.localRotation, target, Time.deltaTime * 20f);
                        return;
                    }
                }
            }

            Mouse mouse = Mouse.current;
            Keyboard kb = Keyboard.current;

            bool lookHeld = (mouse != null && mouse.rightButton.isPressed) || (kb != null && kb.leftShiftKey.isPressed);
            if (lookHeld && mouse != null)
            {
                Vector2 delta = mouse.delta.ReadValue();
                _yaw += delta.x * MouseSensitivity * 0.12f;
                _pitch = Mathf.Clamp(_pitch - delta.y * MouseSensitivity * 0.12f, -75f, 75f);
                transform.localRotation = Quaternion.Euler(_pitch, _yaw, 0f);
            }
            else if (kb != null)
            {
                float keyYaw = 0f;
                if (kb.qKey.isPressed) keyYaw -= 75f * Time.deltaTime;
                if (kb.eKey.isPressed) keyYaw += 75f * Time.deltaTime;
                if (Mathf.Abs(keyYaw) > 0.001f)
                {
                    _yaw += keyYaw;
                    transform.localRotation = Quaternion.Euler(_pitch, _yaw, 0f);
                }
            }

            if (kb != null)
            {
                float h = (kb.dKey.isPressed || kb.rightArrowKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed || kb.leftArrowKey.isPressed ? 1f : 0f);
                float v = (kb.wKey.isPressed || kb.upArrowKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed || kb.downArrowKey.isPressed ? 1f : 0f);
                if (Mathf.Abs(h) > 0.01f || Mathf.Abs(v) > 0.01f)
                {
                    Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                    Vector3 right = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
                    transform.position += (fwd * v + right * h).normalized * (MoveSpeed * Time.deltaTime);
                }
            }
#else
            if (SystemInfo.supportsGyroscope && Input.gyro.enabled && !Application.isEditor)
            {
                Quaternion q = Input.gyro.attitude;
                Quaternion converted = new Quaternion(q.x, q.y, -q.z, -q.w);
                Quaternion horizonRot = _gyroBaseFix * converted;

                if (_pendingYawSync)
                {
                    _pendingYawSync = false;
                    Vector3 rawFwd = Vector3.ProjectOnPlane(horizonRot * Vector3.forward, Vector3.up);
                    float rawYaw = rawFwd.sqrMagnitude > 0.001f
                        ? Mathf.Atan2(rawFwd.x, rawFwd.z) * Mathf.Rad2Deg
                        : horizonRot.eulerAngles.y;
                    _yawOffsetDeg = Mathf.DeltaAngle(rawYaw, _targetSyncYawDeg);
                }

                Quaternion target = Quaternion.Euler(0f, _yawOffsetDeg, 0f) * horizonRot;
                transform.localRotation = Quaternion.Slerp(transform.localRotation, target, Time.deltaTime * 18f);
                return;
            }

            if (Input.GetMouseButton(1) || Input.GetKey(KeyCode.LeftShift))
            {
                _yaw += Input.GetAxis("Mouse X") * MouseSensitivity * 2.2f;
                _pitch = Mathf.Clamp(_pitch - Input.GetAxis("Mouse Y") * MouseSensitivity * 2.2f, -75f, 75f);
                transform.localRotation = Quaternion.Euler(_pitch, _yaw, 0f);
            }
            float h = Input.GetAxis("Horizontal");
            float v = Input.GetAxis("Vertical");
            if (Mathf.Abs(h) > 0.01f || Mathf.Abs(v) > 0.01f)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                Vector3 right = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
                transform.position += (fwd * v + right * h) * (MoveSpeed * Time.deltaTime);
            }
#endif
        }
    }
}
