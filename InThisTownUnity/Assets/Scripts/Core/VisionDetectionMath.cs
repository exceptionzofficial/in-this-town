using System;
using System.Collections.Generic;

namespace InThisTown.Core
{
    public struct RgbPixel
    {
        public byte R;
        public byte G;
        public byte B;

        public RgbPixel(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }

        public float Luminance => (0.299f * R + 0.587f * G + 0.114f * B) * (1f / 255f);
    }

    public struct CalibratedTargetSignature
    {
        public byte R;
        public byte G;
        public byte B;
        public float MaxColorDistance;

        public CalibratedTargetSignature(byte r, byte g, byte b, float maxColorDistance = 0.24f)
        {
            R = r;
            G = g;
            B = b;
            MaxColorDistance = maxColorDistance;
        }
    }

    public struct DetectedPersonBox
    {
        public float NormX;
        public float NormY;
        public float NormWidth;
        public float NormHeight;
        public float Confidence;
        public float EstimatedDistanceMeters;

        public float MinX => NormX - NormWidth * 0.5f;
        public float MaxX => NormX + NormWidth * 0.5f;
        public float MinY => NormY - NormHeight * 0.5f;
        public float MaxY => NormY + NormHeight * 0.5f;
    }

    public struct CrosshairHitResult
    {
        public bool Hit;
        public HitZone Zone;
        public DetectedPersonBox Target;
    }

    /// <summary>
    /// Reusable pre-allocated scratch buffers so on-device person detection runs with zero per-frame GC allocations.
    /// </summary>
    public sealed class VisionScratchBuffers
    {
        public float[] ColEnergy = Array.Empty<float>();
        public int[] ColColorHits = Array.Empty<int>();
        public float[] ScoreMap = Array.Empty<float>();

        public void EnsureCapacity(int width, int height)
        {
            if (ColEnergy.Length < width) ColEnergy = new float[width];
            if (ColColorHits.Length < width) ColColorHits = new int[width];
            int total = width * height;
            if (ScoreMap.Length < total) ScoreMap = new float[total];

            Array.Clear(ColEnergy, 0, width);
            Array.Clear(ColColorHits, 0, width);
            Array.Clear(ScoreMap, 0, total);
        }
    }

    /// <summary>
    /// Fast, zero-allocation on-device computer vision person/silhouette detector.
    /// </summary>
    public static class VisionDetectionMath
    {
        public static List<DetectedPersonBox> DetectPlayers(
            RgbPixel[] frame,
            int width,
            int height,
            CalibratedTargetSignature? signature = null,
            byte[] prevLuma = null,
            byte[] nextLumaOut = null)
        {
            var results = new List<DetectedPersonBox>(8);
            DetectPlayersInto(frame, width, height, results, null, signature, prevLuma, nextLumaOut);
            return results;
        }

        public static bool IsLowLightFrame(float meanLuma)
        {
            return meanLuma < 0.24f;
        }

        public static void DetectPlayersInto(
            RgbPixel[] frame,
            int width,
            int height,
            List<DetectedPersonBox> results,
            VisionScratchBuffers scratch = null,
            CalibratedTargetSignature? signature = null,
            byte[] prevLuma = null,
            byte[] nextLumaOut = null)
        {
            if (results == null) return;
            results.Clear();

            if (frame == null || width < 16 || height < 16 || frame.Length < width * height)
            {
                return;
            }

            if (scratch == null) scratch = new VisionScratchBuffers();
            scratch.EnsureCapacity(width, height);

            float[] colEnergy = scratch.ColEnergy;
            int[] colColorHits = scratch.ColColorHits;
            float[] scoreMap = scratch.ScoreMap;

            float totalLuma = 0f;
            int pixelCount = width * height;
            for (int i = 0; i < pixelCount; i++)
            {
                totalLuma += frame[i].Luminance;
            }
            float meanLuma = totalLuma / pixelCount;
            bool lowLight = meanLuma < 0.24f;
            // Adaptive brightness gain for dusk / night frames while capping extreme dark noise amplification
            float lumaGain = lowLight ? Math.Min(5.0f, Math.Max(1.0f, 0.42f / Math.Max(meanLuma, 0.055f))) : 1.0f;
            float normMeanLuma = Math.Min(1f, meanLuma * lumaGain);
            float contrastFloor = lowLight ? 0.11f : 0.15f;

            bool hasSig = signature.HasValue;
            CalibratedTargetSignature sig = hasSig ? signature.Value : default;
            float invMaxDist = hasSig ? 1f / Math.Max(0.01f, sig.MaxColorDistance) : 0f;
            float sigSum = hasSig ? Math.Max(1f, (float)(sig.R + sig.G + sig.B)) : 1f;
            float sigChromaR = hasSig ? sig.R / sigSum : 0f;
            float sigChromaG = hasSig ? sig.G / sigSum : 0f;
            float sigChromaB = hasSig ? sig.B / sigSum : 0f;

            bool hasPrev = prevLuma != null && prevLuma.Length >= pixelCount;
            bool writeNext = nextLumaOut != null && nextLumaOut.Length >= pixelCount;

            for (int y = 1; y < height - 1; y++)
            {
                int row = y * width;
                for (int x = 1; x < width - 1; x++)
                {
                    int idx = row + x;
                    RgbPixel p = frame[idx];
                    float rawLuma = p.Luminance;
                    float luma = Math.Min(1f, rawLuma * lumaGain);

                    if (writeNext)
                    {
                        int b = (int)(luma * 255f);
                        nextLumaOut[idx] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
                    }

                    float lumaR = Math.Min(1f, frame[idx + 1].Luminance * lumaGain);
                    float lumaL = Math.Min(1f, frame[idx - 1].Luminance * lumaGain);
                    float edge = Math.Abs(lumaR - lumaL) * (lowLight ? 1.15f : 1.4f);
                    float motion = hasPrev ? Math.Abs(luma - prevLuma[idx] * (1f / 255f)) : 0f;
                    float skinScore = IsLikelySkinTone(p, lumaGain) ? 0.48f : 0f;
                    float contrast = Math.Abs(luma - normMeanLuma) > contrastFloor ? 0.42f : 0f;

                    float colorMatch = 0f;
                    if (hasSig)
                    {
                        float dr = (p.R - sig.R) * (1f / 255f);
                        float dg = (p.G - sig.G) * (1f / 255f);
                        float db = (p.B - sig.B) * (1f / 255f);
                        float distSq = dr * dr + dg * dg + db * db;
                        if (distSq <= sig.MaxColorDistance * sig.MaxColorDistance)
                        {
                            colorMatch = 1.0f - (float)Math.Sqrt(distSq) * invMaxDist;
                        }
                        else if (lowLight)
                        {
                            // In dim night lighting, match normalized hue/chromaticity so colored shirts stay trackable
                            float pSum = p.R + p.G + p.B;
                            if (pSum > 18f)
                            {
                                float cr = p.R / pSum - sigChromaR;
                                float cg = p.G / pSum - sigChromaG;
                                float cb = p.B / pSum - sigChromaB;
                                float cDistSq = cr * cr + cg * cg + cb * cb;
                                float maxChromaDist = Math.Min(0.22f, sig.MaxColorDistance * 0.72f);
                                if (cDistSq <= maxChromaDist * maxChromaDist)
                                {
                                    colorMatch = Math.Max(colorMatch, 0.85f * (1f - (float)Math.Sqrt(cDistSq) / maxChromaDist));
                                }
                            }
                        }
                    }

                    float combined = hasSig
                        ? (colorMatch * 0.85f + edge * 0.25f + skinScore * 0.85f + (lowLight ? contrast * 0.35f : 0f))
                        : (edge * 0.45f + motion * 0.55f + skinScore * 0.85f + contrast * 0.92f);

                    if (combined > (lowLight ? 0.34f : 0.36f))
                    {
                        scoreMap[idx] = combined;
                        colEnergy[x] += combined;
                        if (colorMatch > 0.25f) colColorHits[x]++;
                    }
                }
            }

            float colThreshold = height * (hasSig ? (lowLight ? 0.048f : 0.055f) : (lowLight ? 0.075f : 0.09f));
            int minSpanWidth = Math.Max(4, width / 26);

            int spanStart = -1;
            for (int x = 1; x < width - 1; x++)
            {
                bool active = colEnergy[x] >= colThreshold;
                if (active && spanStart < 0)
                {
                    spanStart = x;
                }
                else if ((!active || x == width - 2) && spanStart >= 0)
                {
                    int spanEnd = active ? x : x - 1;
                    int spanW = spanEnd - spanStart + 1;
                    bool hasSignatureSupport = !hasSig;
                    if (!hasSignatureSupport)
                    {
                        int hits = 0;
                        for (int sx = spanStart; sx <= spanEnd; sx++) hits += colColorHits[sx];
                        hasSignatureSupport = hits >= Math.Max(4, spanW);
                    }
                    if (hasSignatureSupport && spanW >= minSpanWidth && spanW <= width * 0.65f)
                    {
                        TryExtractVerticalBox(scoreMap, width, height, spanStart, spanEnd, results);
                    }
                    spanStart = -1;
                }
            }

            results.Sort((a, b) => b.Confidence.CompareTo(a.Confidence));
        }

        private static void TryExtractVerticalBox(
            float[] scoreMap,
            int width,
            int height,
            int minX,
            int maxX,
            List<DetectedPersonBox> results)
        {
            int spanW = maxX - minX + 1;
            int minY = height;
            int maxY = -1;
            float energySum = 0f;
            int activePixels = 0;
            int minRowHits = Math.Max(2, spanW / 6);

            for (int y = 1; y < height - 1; y++)
            {
                float rowScore = 0f;
                int rowHits = 0;
                int rowOffset = y * width;
                for (int x = minX; x <= maxX; x++)
                {
                    float s = scoreMap[rowOffset + x];
                    if (s > 0f)
                    {
                        rowScore += s;
                        rowHits++;
                    }
                }

                if (rowHits >= minRowHits)
                {
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    energySum += rowScore;
                    activePixels += rowHits;
                }
            }

            if (maxY <= minY) return;
            int spanH = maxY - minY + 1;
            if (spanH < Math.Max(8, height / 9)) return;
            if (spanH < spanW * 0.95f) return;

            float normW = spanW / (float)width;
            float normH = spanH / (float)height;
            float normX = (minX + maxX) * 0.5f / width;
            float normY = (minY + maxY) * 0.5f / height;

            float density = activePixels / (float)(spanW * spanH);
            if (density < 0.14f) return;

            float confidence = Math.Min(1f, (energySum / (spanW * spanH)) * 1.35f + density * 0.45f);
            float distanceMeters = Math.Max(1.2f, Math.Min(25f, 1.65f / Math.Max(0.06f, normH)));

            results.Add(new DetectedPersonBox
            {
                NormX = normX,
                NormY = normY,
                NormWidth = normW,
                NormHeight = normH,
                Confidence = confidence,
                EstimatedDistanceMeters = distanceMeters
            });
        }

        public static CrosshairHitResult EvaluateCrosshairHit(
            IReadOnlyList<DetectedPersonBox> detections,
            float aimX = 0.5f,
            float aimY = 0.5f,
            float forgiveness = 0.045f)
        {
            if (detections == null || detections.Count == 0)
            {
                return new CrosshairHitResult { Hit = false, Zone = HitZone.None };
            }

            for (int i = 0; i < detections.Count; i++)
            {
                DetectedPersonBox box = detections[i];
                if (aimX >= box.MinX - forgiveness &&
                    aimX <= box.MaxX + forgiveness &&
                    aimY >= box.MinY - forgiveness &&
                    aimY <= box.MaxY + forgiveness)
                {
                    float relativeFromBottom = (aimY - box.MinY) / Math.Max(0.001f, box.NormHeight);
                    HitZone zone = HitZone.Torso;
                    if (relativeFromBottom >= 0.76f) zone = HitZone.Head;
                    else if (relativeFromBottom <= 0.30f) zone = HitZone.Limb;

                    return new CrosshairHitResult
                    {
                        Hit = true,
                        Zone = zone,
                        Target = box
                    };
                }
            }

            return new CrosshairHitResult { Hit = false, Zone = HitZone.None };
        }

        public static CalibratedTargetSignature SampleCenterSignature(RgbPixel[] frame, int width, int height)
        {
            if (frame == null || width <= 4 || height <= 4)
            {
                return new CalibratedTargetSignature(200, 60, 60);
            }
            int cx = width / 2;
            int cy = height / 2;
            long sumR = 0, sumG = 0, sumB = 0;
            int count = 0;
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int idx = (cy + dy) * width + (cx + dx);
                    if (idx >= 0 && idx < frame.Length)
                    {
                        sumR += frame[idx].R;
                        sumG += frame[idx].G;
                        sumB += frame[idx].B;
                        count++;
                    }
                }
            }
            if (count == 0) return new CalibratedTargetSignature(200, 60, 60);
            return new CalibratedTargetSignature((byte)(sumR / count), (byte)(sumG / count), (byte)(sumB / count));
        }

        private static bool IsLikelySkinTone(RgbPixel p, float gain)
        {
            float r = p.R * gain;
            float g = p.G * gain;
            float b = p.B * gain;
            float maxC = Math.Max(r, Math.Max(g, b));
            float minC = Math.Min(r, Math.Min(g, b));
            return r > 75f && g > 34f && b > 16f &&
                   r > g && r > b &&
                   (r - g) > 10f &&
                   (maxC - minC) > 13f;
        }
    }
}
