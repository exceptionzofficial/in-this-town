using System;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace InThisTown.Runtime
{
    /// <summary>
    /// Reads device GPS location (Input.location) and compass heading (Input.compass)
    /// to broadcast real-world player positions/bearings for multiplayer enemy radar
    /// and outdoor line-of-sight filtering. Degrades gracefully indoors without GPS.
    /// </summary>
    public sealed class MobileLocationCompassService : MonoBehaviour
    {
        public bool HasGpsFix { get; private set; }
        public double Latitude { get; private set; }
        public double Longitude { get; private set; }
        public float AccuracyMeters { get; private set; } = 999f;
        public bool HasHeading { get; private set; }
        public float HeadingDeg { get; private set; }
        public string StatusLabel { get; private set; } = "INDOOR · COLOR LOCK";

        private bool _started;
        private float _nextUpdateAt;
        private bool _hasSmoothedHeading;

        public void Initialize()
        {
#if UNITY_ANDROID
            if (!Application.isEditor)
            {
                if (!Permission.HasUserAuthorizedPermission(Permission.FineLocation))
                {
                    Permission.RequestUserPermission(Permission.FineLocation);
                }
                if (!Permission.HasUserAuthorizedPermission(Permission.CoarseLocation))
                {
                    Permission.RequestUserPermission(Permission.CoarseLocation);
                }
            }
#endif
            TryStartSensors();
        }

        private void TryStartSensors()
        {
            if (_started) return;
            _started = true;
            try
            {
                Input.compass.enabled = true;
                if (Input.location.isEnabledByUser && !Application.isEditor)
                {
                    Input.location.Start(5f, 1f);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[InThisTown] Location/compass start warning: {ex.Message}");
            }
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextUpdateAt) return;
            _nextUpdateAt = Time.unscaledTime + 0.12f;

            try
            {
                if (!Application.isEditor && Input.location.isEnabledByUser)
                {
                    if (Input.location.status == LocationServiceStatus.Stopped)
                    {
                        Input.location.Start(5f, 1f);
                    }
                    else if (Input.location.status == LocationServiceStatus.Running)
                    {
                        LocationInfo info = Input.location.lastData;
                        HasGpsFix = info.horizontalAccuracy > 0f && info.horizontalAccuracy <= 120f;
                        if (HasGpsFix)
                        {
                            Latitude = info.latitude;
                            Longitude = info.longitude;
                            AccuracyMeters = info.horizontalAccuracy;
                        }
                    }
                }
                else
                {
                    HasGpsFix = false;
                }

                if (Input.compass.enabled && !Application.isEditor)
                {
                    float raw = (HasGpsFix && Input.compass.trueHeading > 0.01f)
                        ? Input.compass.trueHeading
                        : Input.compass.magneticHeading;
                    if (!float.IsNaN(raw) && !float.IsInfinity(raw) && (raw > 0.01f || Input.compass.headingAccuracy >= 0f))
                    {
                        float norm = ((raw % 360f) + 360f) % 360f;
                        HeadingDeg = _hasSmoothedHeading ? Mathf.LerpAngle(HeadingDeg, norm, 0.35f) : norm;
                        HeadingDeg = ((HeadingDeg % 360f) + 360f) % 360f;
                        _hasSmoothedHeading = true;
                        HasHeading = true;
                    }
                }
            }
            catch
            {
                // Ignore transient platform sensor errors
            }

            if (HasGpsFix)
            {
                StatusLabel = $"GPS ±{Mathf.RoundToInt(AccuracyMeters)}M";
            }
            else if (HasHeading)
            {
                StatusLabel = "COMPASS · LOCK";
            }
            else
            {
                StatusLabel = "INDOOR · LOCK";
            }
        }

        private void OnDestroy()
        {
            try
            {
                if (Input.location.status != LocationServiceStatus.Stopped)
                {
                    Input.location.Stop();
                }
                Input.compass.enabled = false;
            }
            catch
            {
                // Ignore shutdown exceptions
            }
        }
    }
}
