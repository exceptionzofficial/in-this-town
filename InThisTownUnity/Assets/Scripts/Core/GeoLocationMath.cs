using System;

namespace InThisTown.Core
{
    /// <summary>
    /// Pure geodesic (GPS Haversine distance, compass bearing, angular cone check) and
    /// illumination-invariant color-matching helpers for multiplayer enemy identification.
    /// </summary>
    public static class GeoLocationMath
    {
        private const double EarthRadiusMeters = 6371000.0;

        public static double ComputeDistanceMeters(double lat1, double lon1, double lat2, double lon2)
        {
            double rLat1 = lat1 * (Math.PI / 180.0);
            double rLat2 = lat2 * (Math.PI / 180.0);
            double dLat = (lat2 - lat1) * (Math.PI / 180.0);
            double dLon = (lon2 - lon1) * (Math.PI / 180.0);

            double sinDLat = Math.Sin(dLat * 0.5);
            double sinDLon = Math.Sin(dLon * 0.5);
            double a = sinDLat * sinDLat + Math.Cos(rLat1) * Math.Cos(rLat2) * sinDLon * sinDLon;
            double c = 2.0 * Math.Atan2(Math.Sqrt(Math.Max(0.0, a)), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
            return EarthRadiusMeters * c;
        }

        /// <summary>
        /// Returns compass bearing in degrees [0, 360) from (lat1, lon1) toward (lat2, lon2).
        /// 0 = North, 90 = East, 180 = South, 270 = West.
        /// </summary>
        public static float ComputeBearingDegrees(double lat1, double lon1, double lat2, double lon2)
        {
            double rLat1 = lat1 * (Math.PI / 180.0);
            double rLat2 = lat2 * (Math.PI / 180.0);
            double dLon = (lon2 - lon1) * (Math.PI / 180.0);

            double y = Math.Sin(dLon) * Math.Cos(rLat2);
            double x = Math.Cos(rLat1) * Math.Sin(rLat2) - Math.Sin(rLat1) * Math.Cos(rLat2) * Math.Cos(dLon);
            double deg = Math.Atan2(y, x) * (180.0 / Math.PI);
            double norm = deg % 360.0;
            if (norm < 0.0) norm += 360.0;
            return (float)norm;
        }

        /// <summary>
        /// Signed shortest angular delta from viewerHeadingDeg to targetHeadingDeg in [-180, +180].
        /// Positive means target is to the viewer's right; negative means left.
        /// </summary>
        public static float NormalizeAngleDeltaDeg(float targetHeadingDeg, float viewerHeadingDeg)
        {
            float delta = (targetHeadingDeg - viewerHeadingDeg) % 360f;
            if (delta > 180f) delta -= 360f;
            if (delta < -180f) delta += 360f;
            return delta;
        }

        public static bool IsBearingInCameraCone(float targetBearingDeg, float viewerHeadingDeg, float halfConeDeg = 42f)
        {
            return Math.Abs(NormalizeAngleDeltaDeg(targetBearingDeg, viewerHeadingDeg)) <= halfConeDeg;
        }

        /// <summary>
        /// Computes normalized similarity score [0..1] between two RGB samples (higher = closer match).
        /// Uses both direct RGB distance and normalized chromaticity in dim light.
        /// </summary>
        public static float ComputeColorSimilarity01(
            byte r1, byte g1, byte b1,
            byte r2, byte g2, byte b2,
            float maxDistance = 0.25f,
            bool lowLight = false)
        {
            float invScale = 1f / 255f;
            float dr = (r1 - r2) * invScale;
            float dg = (g1 - g2) * invScale;
            float db = (b1 - b2) * invScale;
            float dist = (float)Math.Sqrt(dr * dr + dg * dg + db * db);
            float rgbScore = dist <= maxDistance ? 1f - dist / Math.Max(0.01f, maxDistance) : 0f;

            if (!lowLight) return rgbScore;

            float s1 = r1 + g1 + b1;
            float s2 = r2 + g2 + b2;
            if (s1 < 20f || s2 < 20f) return rgbScore;

            float cr = r1 / s1 - r2 / s2;
            float cg = g1 / s1 - g2 / s2;
            float cb = b1 / s1 - b2 / s2;
            float cDist = (float)Math.Sqrt(cr * cr + cg * cg + cb * cb);
            float maxChroma = Math.Min(0.22f, maxDistance * 0.78f);
            float chromaScore = cDist <= maxChroma ? 0.88f * (1f - cDist / Math.Max(0.01f, maxChroma)) : 0f;
            return Math.Max(rgbScore, chromaScore);
        }
    }
}
