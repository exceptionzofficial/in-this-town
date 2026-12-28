using UnityEngine;
using UnityEngine.Rendering;

namespace InThisTown.Runtime
{
    /// <summary>
    /// First-person lower-body tactical rig (cargo pants, knee pads, and matte black combat boots)
    /// anchored beneath the player camera on FloorHeightY. Appears smoothly whenever the player
    /// tilts the camera downward to inspect the floor, matching the reference AR shooter feel.
    /// </summary>
    public sealed class FirstPersonAvatarLegs : MonoBehaviour
    {
        private ARCameraAndFloorManager _arManager;
        private GameObject _legsRoot;
        private Transform _leftLeg;
        private Transform _rightLeg;
        private Vector3 _lastCamFlatPos;
        private float _walkPhase;
        private float _smoothedYawDeg;
        private bool _initialized;

        public void Initialize(ARCameraAndFloorManager arManager)
        {
            _arManager = arManager;
            if (_legsRoot != null) Destroy(_legsRoot);

            _legsRoot = new GameObject("FirstPersonLegs");
            _legsRoot.transform.SetParent(transform, false);

            Texture2D fabricTex = ProceduralModelFactory.GetTacticalFabricTexture();
            Texture2D leatherTex = ProceduralModelFactory.GetGloveLeatherTexture();
            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.20f);

            Material pantMat = MaterialFactory.Create(new Color(0.11f, 0.14f, 0.19f), 0.18f, false, 0f, fabricTex, 0.05f);
            Material kneePadMat = MaterialFactory.Create(new Color(0.08f, 0.09f, 0.11f), 0.36f, false, 0f, leatherTex, 0.18f);
            Material bootMat = MaterialFactory.Create(new Color(0.06f, 0.07f, 0.09f), 0.44f, false, 0f, leatherTex, 0.14f);
            Material soleMat = MaterialFactory.Create(new Color(0.03f, 0.03f, 0.04f), 0.16f, false, 0f, null, 0.02f);
            Material copperTrimMat = MaterialFactory.Create(new Color(0.84f, 0.50f, 0.22f), 0.65f, false, 0f, ProceduralModelFactory.GetBrassTexture(), 0.78f);

            // Pelvis / Belt Bridge (positioned out of sight behind lower chest)
            ProceduralModelFactory.CreateMeshPart(_legsRoot.transform, "BeltBridge", bevel, new Vector3(0f, 0.88f, -0.04f), new Vector3(0.32f, 0.09f, 0.20f), kneePadMat);
            ProceduralModelFactory.CreateMeshPart(_legsRoot.transform, "BeltBuckle", bevel, new Vector3(0f, 0.88f, 0.065f), new Vector3(0.06f, 0.05f, 0.02f), copperTrimMat);

            _leftLeg = BuildLeg(_legsRoot.transform, "LeftLeg", -0.105f, bevel, pantMat, kneePadMat, bootMat, soleMat, copperTrimMat);
            _rightLeg = BuildLeg(_legsRoot.transform, "RightLeg", 0.105f, bevel, pantMat, kneePadMat, bootMat, soleMat, copperTrimMat);

            _legsRoot.SetActive(false);
            if (_arManager != null && _arManager.MainCamera != null)
            {
                Vector3 p = _arManager.MainCamera.transform.position;
                _lastCamFlatPos = new Vector3(p.x, 0f, p.z);
                _smoothedYawDeg = _arManager.MainCamera.transform.eulerAngles.y;
            }
            _initialized = true;
        }

        private static Transform BuildLeg(
            Transform parent,
            string name,
            float offsetX,
            Mesh bevel,
            Material pantMat,
            Material kneePadMat,
            Material bootMat,
            Material soleMat,
            Material copperTrimMat)
        {
            var leg = new GameObject(name).transform;
            leg.SetParent(parent, false);
            leg.localPosition = new Vector3(offsetX, 0f, 0f);

            // Thigh
            ProceduralModelFactory.CreateMeshPart(leg, "Thigh", bevel, new Vector3(0f, 0.66f, 0.01f), new Vector3(0.145f, 0.44f, 0.155f), pantMat, Quaternion.Euler(4f, 0f, 0f));
            // Cargo pocket flap on outer thigh
            float side = offsetX < 0f ? -1f : 1f;
            ProceduralModelFactory.CreateMeshPart(leg, "CargoPocket", bevel, new Vector3(side * 0.072f, 0.66f, 0.02f), new Vector3(0.028f, 0.14f, 0.10f), pantMat);

            // Knee pad
            ProceduralModelFactory.CreateMeshPart(leg, "KneePad", bevel, new Vector3(0f, 0.45f, 0.075f), new Vector3(0.115f, 0.12f, 0.045f), kneePadMat);

            // Calf / Shin pant cuff
            ProceduralModelFactory.CreateMeshPart(leg, "Shin", bevel, new Vector3(0f, 0.27f, -0.005f), new Vector3(0.122f, 0.36f, 0.130f), pantMat, Quaternion.Euler(-2f, 0f, 0f));
            ProceduralModelFactory.CreateMeshPart(leg, "PantCuff", bevel, new Vector3(0f, 0.12f, 0f), new Vector3(0.128f, 0.06f, 0.135f), pantMat);

            // Tactical Combat Boot (collar, laced tongue, sculpted toe box, treaded sole)
            var boot = new GameObject("Boot").transform;
            boot.SetParent(leg, false);
            boot.localPosition = new Vector3(0f, 0.04f, 0.04f);
            boot.localRotation = Quaternion.Euler(0f, side * 7f, 0f);

            ProceduralModelFactory.CreateMeshPart(boot, "AnkleShaft", bevel, new Vector3(0f, 0.065f, -0.035f), new Vector3(0.102f, 0.11f, 0.11f), bootMat);
            ProceduralModelFactory.CreateMeshPart(boot, "Upper", bevel, new Vector3(0f, 0.022f, 0.04f), new Vector3(0.104f, 0.068f, 0.21f), bootMat);
            ProceduralModelFactory.CreateMeshPart(boot, "ToeCap", bevel, new Vector3(0f, 0.015f, 0.145f), new Vector3(0.098f, 0.055f, 0.085f), kneePadMat);
            ProceduralModelFactory.CreateMeshPart(boot, "LaceEyeletL", bevel, new Vector3(-0.036f, 0.055f, 0.035f), new Vector3(0.012f, 0.010f, 0.075f), copperTrimMat);
            ProceduralModelFactory.CreateMeshPart(boot, "LaceEyeletR", bevel, new Vector3(0.036f, 0.055f, 0.035f), new Vector3(0.012f, 0.010f, 0.075f), copperTrimMat);
            ProceduralModelFactory.CreateMeshPart(boot, "RubberSole", bevel, new Vector3(0f, -0.022f, 0.045f), new Vector3(0.110f, 0.028f, 0.265f), soleMat);
            ProceduralModelFactory.CreateMeshPart(boot, "HeelLug", bevel, new Vector3(0f, -0.032f, -0.055f), new Vector3(0.106f, 0.022f, 0.080f), soleMat);

            return leg;
        }

        public void SetVisible(bool visible)
        {
            if (_legsRoot != null && !visible && _legsRoot.activeSelf)
            {
                _legsRoot.SetActive(false);
            }
        }

        public void UpdateLegs(bool inMatch)
        {
            if (!_initialized || _legsRoot == null || _arManager == null || _arManager.MainCamera == null) return;
            if (!inMatch)
            {
                if (_legsRoot.activeSelf) _legsRoot.SetActive(false);
                return;
            }

            Camera cam = _arManager.MainCamera;
            float pitchX = cam.transform.eulerAngles.x;
            if (pitchX > 180f) pitchX -= 360f;

            // Show lower body only when actually looking downward (pitch >= 16 deg) so legs never intrude during normal aiming
            bool lookingDown = pitchX >= 16f;
            if (_legsRoot.activeSelf != lookingDown)
            {
                _legsRoot.SetActive(lookingDown);
            }
            if (!lookingDown) return;

            Vector3 camPos = cam.transform.position;
            Vector3 flatFwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            float targetYaw = flatFwd.sqrMagnitude > 0.001f
                ? Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg
                : _smoothedYawDeg;
            _smoothedYawDeg = Mathf.LerpAngle(_smoothedYawDeg, targetYaw, Time.deltaTime * 10f);

            Quaternion bodyYaw = Quaternion.Euler(0f, _smoothedYawDeg, 0f);
            // Offset legs slightly behind camera eye center so feet look naturally beneath you!
            Vector3 flatOrigin = new Vector3(camPos.x, _arManager.FloorHeightY, camPos.z) - (bodyYaw * Vector3.forward) * 0.14f;
            _legsRoot.transform.position = flatOrigin;
            _legsRoot.transform.rotation = bodyYaw;

            // Subtle walk-stride swing when player physically steps around the room
            Vector3 curFlat = new Vector3(camPos.x, 0f, camPos.z);
            float speed = Vector3.Distance(curFlat, _lastCamFlatPos) / Mathf.Max(0.001f, Time.deltaTime);
            _lastCamFlatPos = curFlat;

            if (speed > 0.18f)
            {
                _walkPhase += Time.deltaTime * Mathf.Clamp(speed * 6.5f, 4f, 12f);
                float swing = Mathf.Sin(_walkPhase) * 14f;
                _leftLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
                _rightLeg.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            }
            else
            {
                _leftLeg.localRotation = Quaternion.Slerp(_leftLeg.localRotation, Quaternion.identity, Time.deltaTime * 8f);
                _rightLeg.localRotation = Quaternion.Slerp(_rightLeg.localRotation, Quaternion.identity, Time.deltaTime * 8f);
            }
        }
    }
}
