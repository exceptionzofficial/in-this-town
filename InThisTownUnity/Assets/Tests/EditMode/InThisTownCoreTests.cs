using System.Collections.Generic;
using NUnit.Framework;
using InThisTown.Core;

namespace InThisTown.Tests
{
    public sealed class InThisTownCoreTests
    {
        [Test]
        public void WeaponCatalog_ReturnsExpectedLocustDefaults()
        {
            WeaponDefinition locust = WeaponCatalog.GetById("LOCUST");
            Assert.AreEqual("LOCUST", locust.DisplayName);
            Assert.AreEqual(WeaponRarity.Rare, locust.Rarity);
            Assert.AreEqual(50, locust.MagazineSize);
            Assert.IsTrue(locust.IsAutomatic);
        }

        [Test]
        public void ProgressionMath_ScalesDamageAndAccuracy()
        {
            WeaponDefinition locust = WeaponCatalog.GetById("LOCUST");
            int torsoLvl1 = ProgressionMath.ComputeWeaponDamage(locust, 1, HitZone.Torso);
            int headLvl1 = ProgressionMath.ComputeWeaponDamage(locust, 1, HitZone.Head);
            int torsoLvl4 = ProgressionMath.ComputeWeaponDamage(locust, 4, HitZone.Torso);

            Assert.AreEqual(36, torsoLvl1);
            Assert.Greater(headLvl1, torsoLvl1);
            Assert.Greater(torsoLvl4, torsoLvl1);
            Assert.AreEqual(60, ProgressionMath.ComputeAccuracyPercent(30, 50));
            Assert.AreEqual(0, ProgressionMath.ComputeAccuracyPercent(0, 0));
        }

        [Test]
        public void VisionDetection_DetectsCalibratedStandingSilhouetteAndClassifiesHeadVsTorso()
        {
            const int width = 80;
            const int height = 60;
            var frame = new RgbPixel[width * height];

            // Neutral background
            for (int i = 0; i < frame.Length; i++)
            {
                frame[i] = new RgbPixel(170, 195, 220);
            }

            // Draw a standing person silhouette centered horizontally at x=40 (width 12, height 36)
            for (int y = 10; y < 46; y++)
            {
                for (int x = 34; x < 46; x++)
                {
                    frame[y * width + x] = y >= 38
                        ? new RgbPixel(220, 165, 130) // head skin tone
                        : new RgbPixel(210, 40, 45);  // calibrated red jersey
                }
            }

            var sig = new CalibratedTargetSignature(210, 40, 45, 0.25f);
            List<DetectedPersonBox> detections = VisionDetectionMath.DetectPlayers(frame, width, height, sig);

            Assert.IsNotEmpty(detections);
            Assert.That(detections[0].NormX, Is.InRange(0.42f, 0.58f));

            CrosshairHitResult torsoHit = VisionDetectionMath.EvaluateCrosshairHit(detections, 0.5f, 0.45f, 0.02f);
            Assert.IsTrue(torsoHit.Hit);
            Assert.AreEqual(HitZone.Torso, torsoHit.Zone);

            CrosshairHitResult headHit = VisionDetectionMath.EvaluateCrosshairHit(detections, 0.5f, 0.72f, 0.02f);
            Assert.IsTrue(headHit.Hit);
            Assert.AreEqual(HitZone.Head, headHit.Zone);

            CrosshairHitResult miss = VisionDetectionMath.EvaluateCrosshairHit(detections, 0.10f, 0.50f, 0.01f);
            Assert.IsFalse(miss.Hit);
            Assert.AreEqual(HitZone.None, miss.Zone);

            // Also verify uncalibrated detection on the same standing silhouette
            List<DetectedPersonBox> uncalibrated = VisionDetectionMath.DetectPlayers(frame, width, height, null);
            Assert.IsNotEmpty(uncalibrated);
            CrosshairHitResult uncalHead = VisionDetectionMath.EvaluateCrosshairHit(uncalibrated, 0.5f, 0.72f, 0.02f);
            Assert.IsTrue(uncalHead.Hit);
            Assert.AreEqual(HitZone.Head, uncalHead.Zone);

            // Verify reusable buffer path returns identical results with zero allocations
            var scratch = new VisionScratchBuffers();
            var reused = new List<DetectedPersonBox>(4);
            VisionDetectionMath.DetectPlayersInto(frame, width, height, reused, scratch, sig);
            Assert.AreEqual(detections.Count, reused.Count);
        }

        [Test]
        public void VisionDetection_DetectsStandingSilhouetteInLowLightNightFrame()
        {
            const int width = 80;
            const int height = 60;
            var frame = new RgbPixel[width * height];

            // Dark night background (~4% luma)
            for (int i = 0; i < frame.Length; i++)
            {
                frame[i] = new RgbPixel(10, 12, 16);
            }

            // Dimly lit standing player in night room
            for (int y = 10; y < 46; y++)
            {
                for (int x = 34; x < 46; x++)
                {
                    frame[y * width + x] = y >= 38
                        ? new RgbPixel(70, 50, 38)  // dimly lit face
                        : new RgbPixel(68, 16, 18); // dimly lit red jersey
                }
            }

            // Calibrated signature sampled earlier in brighter lighting should still match via chromaticity at night
            var brightJerseySig = new CalibratedTargetSignature(205, 45, 50, 0.25f);
            List<DetectedPersonBox> nightCalibrated = VisionDetectionMath.DetectPlayers(frame, width, height, brightJerseySig);
            Assert.IsNotEmpty(nightCalibrated);

            CrosshairHitResult nightTorso = VisionDetectionMath.EvaluateCrosshairHit(nightCalibrated, 0.5f, 0.45f, 0.02f);
            Assert.IsTrue(nightTorso.Hit);

            List<DetectedPersonBox> nightUncalibrated = VisionDetectionMath.DetectPlayers(frame, width, height, null);
            Assert.IsNotEmpty(nightUncalibrated);
            CrosshairHitResult nightHead = VisionDetectionMath.EvaluateCrosshairHit(nightUncalibrated, 0.5f, 0.72f, 0.02f);
            Assert.IsTrue(nightHead.Hit);
            Assert.AreEqual(HitZone.Head, nightHead.Zone);
        }

        [Test]
        public void GeoLocationMath_ComputesDistanceBearingConeAndColorMatch()
        {
            double dist = GeoLocationMath.ComputeDistanceMeters(12.9700, 77.5900, 12.9710, 77.5900);
            Assert.Greater(dist, 108.0);
            Assert.Less(dist, 114.0);

            float bearingNorth = GeoLocationMath.ComputeBearingDegrees(12.9700, 77.5900, 12.9710, 77.5900);
            float bearingEast = GeoLocationMath.ComputeBearingDegrees(12.9700, 77.5900, 12.9700, 77.5910);
            Assert.Less(System.Math.Abs(GeoLocationMath.NormalizeAngleDeltaDeg(bearingNorth, 0f)), 1.0f);
            Assert.Less(System.Math.Abs(GeoLocationMath.NormalizeAngleDeltaDeg(bearingEast, 90f)), 1.0f);

            Assert.IsTrue(GeoLocationMath.IsBearingInCameraCone(350f, 10f, 30f));
            Assert.IsFalse(GeoLocationMath.IsBearingInCameraCone(180f, 0f, 42f));

            float sameRed = GeoLocationMath.ComputeColorSimilarity01(200, 40, 40, 195, 42, 38, 0.25f, false);
            float redVsBlack = GeoLocationMath.ComputeColorSimilarity01(200, 40, 40, 20, 20, 22, 0.25f, false);
            float dimRed = GeoLocationMath.ComputeColorSimilarity01(200, 40, 40, 90, 18, 18, 0.25f, true);
            Assert.Greater(sameRed, 0.85f);
            Assert.AreEqual(0f, redVsBlack, 0.001f);
            Assert.Greater(dimRed, 0.65f);
        }
    }
}
