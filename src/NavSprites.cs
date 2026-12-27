using System;
using TMPro;
using UnityEngine;

namespace QuestNavHud
{
    /// <summary>
    /// Generates and caches high-resolution antialiased pure-white sprites once on demand.
    /// Splitting the radar indicator into separate layers allows real-time opacity and color
    /// adjustments via Image.color without rebuilding textures.
    /// </summary>
    internal static class NavSprites
    {
        private static Sprite _radarSquare;
        private static Sprite _radarOuterRing;
        private static Sprite _radarInnerRing;
        private static Sprite _radarBgDisc;
        private static Sprite _navArrow;
        private static Sprite _sunHorizon;
        private static Sprite _dotSolid;
        private static Sprite _dotRing;
        private static TMP_FontAsset _cachedFont;

        public static Sprite RadarSquare => _radarSquare ??= BuildDashedSquareSprite();
        public static Sprite RadarOuterRing => _radarOuterRing ??= BuildCircleLineSprite(256, 84f, 3.6f);
        public static Sprite RadarInnerRing => _radarInnerRing ??= BuildCircleLineSprite(256, 50f, 2.8f);
        public static Sprite RadarBgDisc => _radarBgDisc ??= BuildDiscSprite(256, 84f);
        public static Sprite NavArrow => _navArrow ??= BuildNavArrowSprite();
        public static Sprite SunHorizon => _sunHorizon ??= BuildSunHorizonSprite();
        public static Sprite DotSolid => _dotSolid ??= BuildDiscSprite(64, 28.5f);
        public static Sprite DotRing => _dotRing ??= BuildCircleLineSprite(64, 29f, 4.5f);

        /// <summary>
        /// Captures the game's localized TMP font asset from an active UI label so all client
        /// languages render quest names cleanly without scanning loaded resources.
        /// </summary>
        public static void CaptureFontFrom(TextMeshProUGUI sample)
        {
            if (_cachedFont != null || sample == null) return;
            try
            {
                if (sample.font != null)
                {
                    _cachedFont = sample.font;
                    QuestNavHudBehaviour.SyncFont(_cachedFont);
                }
            }
            catch { }
        }

        public static TMP_FontAsset GetFont()
        {
            if (_cachedFont != null) return _cachedFont;
            try
            {
                if (TMP_Settings.defaultFontAsset != null)
                    return TMP_Settings.defaultFontAsset;
            }
            catch { }
            return null;
        }

        private static Sprite BuildDashedSquareSprite()
        {
            const int size = 256;
            var px = new Color32[size * size];

            float center = (size - 1) * 0.5f;
            float minB = 12f;
            float maxB = size - 13f;
            float stroke = 4.6f;
            float cornerLen = 28f;
            float midHalf = 12f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float cov = ComputeDashedSquareCoverage(x, y, minB, maxB, center, center, stroke, cornerLen, midHalf);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(cov * 255f), 0, 255));
                }
            }

            return MakeSprite(size, size, px);
        }

        private static Sprite BuildCircleLineSprite(int size, float radius, float stroke)
        {
            var px = new Color32[size * size];
            float c = (size - 1) * 0.5f;
            float halfS = stroke * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    float dist = Mathf.Abs(d - radius);
                    float cov = Mathf.Clamp01((halfS + 0.9f - dist) / 1.8f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(cov * 255f), 0, 255));
                }
            }

            return MakeSprite(size, size, px);
        }

        private static Sprite BuildDiscSprite(int size, float radius)
        {
            var px = new Color32[size * size];
            float c = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    float cov = Mathf.Clamp01((radius - d + 0.7f) / 1.4f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(cov * 255f), 0, 255));
                }
            }

            return MakeSprite(size, size, px);
        }

        private static float ComputeDashedSquareCoverage(
            float x, float y, float minB, float maxB, float cx, float cy,
            float stroke, float cornerLen, float midHalf)
        {
            float halfS = stroke * 0.5f;
            float maxCov = 0f;

            float dyH = Mathf.Min(Mathf.Abs(y - maxB), Mathf.Abs(y - minB));
            if (dyH <= halfS + 1.2f)
            {
                bool inLeft = x >= minB - halfS && x <= minB + cornerLen;
                bool inRight = x >= maxB - cornerLen && x <= maxB + halfS;
                bool inMid = Mathf.Abs(x - cx) <= midHalf;
                if (inLeft || inRight || inMid)
                {
                    float covY = Mathf.Clamp01((halfS + 0.8f - dyH) / 1.6f);
                    float covX = inLeft
                        ? Mathf.Min(Mathf.Clamp01((x - (minB - halfS) + 0.8f) / 1.6f), Mathf.Clamp01(((minB + cornerLen) - x + 0.8f) / 1.6f))
                        : inRight
                            ? Mathf.Min(Mathf.Clamp01((x - (maxB - cornerLen) + 0.8f) / 1.6f), Mathf.Clamp01(((maxB + halfS) - x + 0.8f) / 1.6f))
                            : Mathf.Clamp01((midHalf - Mathf.Abs(x - cx) + 0.8f) / 1.6f);
                    maxCov = Mathf.Max(maxCov, covX * covY);
                }
            }

            float dxV = Mathf.Min(Mathf.Abs(x - minB), Mathf.Abs(x - maxB));
            if (dxV <= halfS + 1.2f)
            {
                bool inBot = y >= minB - halfS && y <= minB + cornerLen;
                bool inTop = y >= maxB - cornerLen && y <= maxB + halfS;
                bool inMid = Mathf.Abs(y - cy) <= midHalf;
                if (inBot || inTop || inMid)
                {
                    float covX = Mathf.Clamp01((halfS + 0.8f - dxV) / 1.6f);
                    float covY = inBot
                        ? Mathf.Min(Mathf.Clamp01((y - (minB - halfS) + 0.8f) / 1.6f), Mathf.Clamp01(((minB + cornerLen) - y + 0.8f) / 1.6f))
                        : inTop
                            ? Mathf.Min(Mathf.Clamp01((y - (maxB - cornerLen) + 0.8f) / 1.6f), Mathf.Clamp01(((maxB + halfS) - y + 0.8f) / 1.6f))
                            : Mathf.Clamp01((midHalf - Mathf.Abs(y - cy) + 0.8f) / 1.6f);
                    maxCov = Mathf.Max(maxCov, covX * covY);
                }
            }

            return maxCov;
        }

        private static Sprite BuildNavArrowSprite()
        {
            const int size = 128;
            const int ss = 4;
            const float inv = 1f / (ss * ss);

            var px = new Color32[size * size];
            Vector2 tip = new Vector2(0f, 0.82f);
            Vector2 leftWing = new Vector2(-0.56f, -0.68f);
            Vector2 notch = new Vector2(0f, -0.34f);
            Vector2 rightWing = new Vector2(0.56f, -0.68f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < ss; sy++)
                    {
                        float ny = ((y + (sy + 0.5f) / ss) / size) * 2f - 1f;
                        for (int sx = 0; sx < ss; sx++)
                        {
                            float nx = ((x + (sx + 0.5f) / ss) / size) * 2f - 1f;
                            var p = new Vector2(nx, ny);
                            if (PointInTriangle(p, tip, leftWing, notch) ||
                                PointInTriangle(p, tip, notch, rightWing))
                            {
                                hits++;
                            }
                        }
                    }

                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(hits * inv * 255f), 0, 255));
                }
            }

            return MakeSprite(size, size, px);
        }

        private static Sprite BuildSunHorizonSprite()
        {
            const int w = 128;
            const int h = 88;
            const int ss = 3;
            const float inv = 1f / (ss * ss);

            var px = new Color32[w * h];
            float cx = w * 0.5f;
            float horizonY = 26f;
            float arcR = 132f;
            float arcCy = horizonY - arcR;
            float arcHalfWidth = 54f;
            float sunR = 24f;
            float sunCy = horizonY - 3f;

            float rayDist = 38f;
            float rayDotR = 5.4f;
            float[] rayAnglesDeg = { 154f, 126f, 90f, 54f, 26f };
            var rayCenters = new Vector2[rayAnglesDeg.Length];
            for (int i = 0; i < rayAnglesDeg.Length; i++)
            {
                float rad = rayAnglesDeg[i] * Mathf.Deg2Rad;
                rayCenters[i] = new Vector2(cx + Mathf.Cos(rad) * rayDist, sunCy + Mathf.Sin(rad) * rayDist);
            }

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < ss; sy++)
                    {
                        float py = y + (sy + 0.5f) / ss;
                        for (int sx = 0; sx < ss; sx++)
                        {
                            float pxF = x + (sx + 0.5f) / ss;
                            bool hit = false;

                            float dxArc = pxF - cx;
                            if (Mathf.Abs(dxArc) <= arcHalfWidth)
                            {
                                float topArcY = arcCy + Mathf.Sqrt(Mathf.Max(0f, arcR * arcR - dxArc * dxArc));
                                float taper = 1f - Mathf.Pow(Mathf.Abs(dxArc) / arcHalfWidth, 2f) * 0.55f;
                                if (py <= topArcY && py >= topArcY - 6.0f * taper)
                                    hit = true;
                            }

                            if (!hit)
                            {
                                float dxS = pxF - cx;
                                float dyS = py - sunCy;
                                if (dxS * dxS + dyS * dyS <= sunR * sunR)
                                {
                                    float gapArcY = arcCy + Mathf.Sqrt(Mathf.Max(0f, arcR * arcR - dxS * dxS)) + 4.5f;
                                    if (py >= gapArcY)
                                        hit = true;
                                }
                            }

                            if (!hit)
                            {
                                for (int i = 0; i < rayCenters.Length; i++)
                                {
                                    float rx = pxF - rayCenters[i].x;
                                    float ry = py - rayCenters[i].y;
                                    if (rx * rx + ry * ry <= rayDotR * rayDotR)
                                    {
                                        hit = true;
                                        break;
                                    }
                                }
                            }

                            if (hit) hits++;
                        }
                    }

                    px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(hits * inv * 255f), 0, 255));
                }
            }

            return MakeSprite(w, h, px);
        }

        private static Sprite MakeSprite(int w, int h, Color32[] pixels)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            UnityEngine.Object.DontDestroyOnLoad(tex);

            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
            UnityEngine.Object.DontDestroyOnLoad(sprite);
            return sprite;
        }

        private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(p, a, b);
            float d2 = Cross(p, b, c);
            float d3 = Cross(p, c, a);
            bool hasNeg = (d1 < 0f) || (d2 < 0f) || (d3 < 0f);
            bool hasPos = (d1 > 0f) || (d2 > 0f) || (d3 > 0f);
            return !(hasNeg && hasPos);
        }

        private static float Cross(Vector2 p1, Vector2 p2, Vector2 p3)
        {
            return (p1.x - p3.x) * (p2.y - p3.y) - (p2.x - p3.x) * (p1.y - p3.y);
        }
    }
}
