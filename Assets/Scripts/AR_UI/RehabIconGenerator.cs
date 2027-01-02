using UnityEngine;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Procedural high-DPI anti-aliased icon generator for Rehab TrA.I.ner:
    /// - 8 anatomical body-silhouette icons highlighting each BodyArea muscle group
    /// - Camera flip icon (camera outline + circular swap arrows) for the Workout TopBar
    /// </summary>
    public static class RehabIconGenerator
    {
        private static readonly Color BaseSilhouetteNormal = new Color(0.55f, 0.68f, 0.73f, 0.65f);
        private static readonly Color HighlightNormal      = new Color(0.09f, 0.65f, 0.56f, 1.00f);

        private static readonly Color BaseSilhouetteSelected = new Color(1.00f, 1.00f, 1.00f, 0.40f);
        private static readonly Color HighlightSelected      = new Color(1.00f, 1.00f, 1.00f, 1.00f);

        /// <summary>
        /// Generates a 64x64 human body silhouette sprite with the target <paramref name="area"/> highlighted.
        /// </summary>
        public static Sprite CreateBodyAreaIcon(BodyArea area, bool forSelectedChip, out Texture2D texture)
        {
            const int size = 64;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            Color baseCol = forSelectedChip ? BaseSilhouetteSelected : BaseSilhouetteNormal;
            Color hiCol = forSelectedChip ? HighlightSelected : HighlightNormal;
            Color[] pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                // Normalized coordinates in [-1, 1] x [0, 1] (y=0 bottom feet, y=1 top of head)
                float ny = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((x + 0.5f) / size) * 2f - 1f;
                    float ax = Mathf.Abs(nx);

                    // Signed distance to clean human silhouette
                    float dHead = CircleSdf(nx, ny, 0f, 0.87f, 0.105f);
                    float dNeck = CapsuleSdf(nx, ny, 0f, 0.79f, 0f, 0.74f, 0.045f);
                    float dUpperTorso = CapsuleSdf(nx, ny, 0f, 0.70f, 0f, 0.54f, 0.165f);
                    float dWaist = CapsuleSdf(nx, ny, 0f, 0.56f, 0f, 0.44f, 0.145f);
                    float dShoulders = CapsuleSdf(nx, ny, -0.22f, 0.70f, 0.22f, 0.70f, 0.075f);
                    float dArmL = CapsuleSdf(nx, ny, -0.24f, 0.69f, -0.34f, 0.40f, 0.062f);
                    float dArmR = CapsuleSdf(nx, ny,  0.24f, 0.69f,  0.34f, 0.40f, 0.062f);
                    float dLegL = CapsuleSdf(nx, ny, -0.105f, 0.44f, -0.135f, 0.08f, 0.072f);
                    float dLegR = CapsuleSdf(nx, ny,  0.105f, 0.44f,  0.135f, 0.08f, 0.072f);

                    float dBody = Mathf.Min(dHead,
                                  Mathf.Min(dNeck,
                                  Mathf.Min(dUpperTorso,
                                  Mathf.Min(dWaist,
                                  Mathf.Min(dShoulders,
                                  Mathf.Min(Mathf.Min(dArmL, dArmR),
                                            Mathf.Min(dLegL, dLegR)))))));

                    float bodyAlpha = SmoothCoverage(dBody, 0.022f);
                    if (bodyAlpha <= 0.001f)
                    {
                        pixels[y * size + x] = Color.clear;
                        continue;
                    }

                    // Determine muscle highlight mask inside the silhouette
                    float dHighlight = 1f;
                    switch (area)
                    {
                        case BodyArea.Chest:
                            // Pectoral pads on upper chest
                            dHighlight = Mathf.Min(
                                CircleSdf(nx, ny, -0.085f, 0.66f, 0.085f),
                                CircleSdf(nx, ny,  0.085f, 0.66f, 0.085f));
                            break;

                        case BodyArea.Back:
                            // Spine / dorsal V-taper + lumbar zone
                            float dLats = CapsuleSdf(nx, ny, 0f, 0.69f, 0f, 0.49f, 0.14f);
                            float dSpineLine = CapsuleSdf(nx, ny, 0f, 0.72f, 0f, 0.45f, 0.045f);
                            dHighlight = Mathf.Min(dLats, dSpineLine);
                            break;

                        case BodyArea.Arms:
                            dHighlight = Mathf.Min(
                                CapsuleSdf(nx, ny, -0.25f, 0.65f, -0.34f, 0.41f, 0.072f),
                                CapsuleSdf(nx, ny,  0.25f, 0.65f,  0.34f, 0.41f, 0.072f));
                            break;

                        case BodyArea.Shoulders:
                            dHighlight = Mathf.Min(
                                CircleSdf(nx, ny, -0.22f, 0.70f, 0.095f),
                                CircleSdf(nx, ny,  0.22f, 0.70f, 0.095f));
                            break;

                        case BodyArea.Abs:
                            // Core / abdominal 6-pack rectangle
                            dHighlight = CapsuleSdf(nx, ny, 0f, 0.58f, 0f, 0.47f, 0.115f);
                            break;

                        case BodyArea.Legs:
                            dHighlight = Mathf.Min(
                                CapsuleSdf(nx, ny, -0.108f, 0.39f, -0.135f, 0.10f, 0.082f),
                                CapsuleSdf(nx, ny,  0.108f, 0.39f,  0.135f, 0.10f, 0.082f));
                            break;

                        case BodyArea.Glutes:
                            // Hips / glute region
                            dHighlight = Mathf.Min(
                                CircleSdf(nx, ny, -0.095f, 0.44f, 0.095f),
                                CircleSdf(nx, ny,  0.095f, 0.44f, 0.095f));
                            break;

                        case BodyArea.FullBody:
                            dHighlight = dBody;
                            break;
                    }

                    float hiMask = SmoothCoverage(dHighlight, 0.025f);
                    Color c = Color.Lerp(baseCol, hiCol, hiMask);
                    c.a *= bodyAlpha;

                    // Subtle spine accent line on Back icon to distinguish it visually from Chest
                    if (area == BodyArea.Back && ax < 0.022f && ny > 0.47f && ny < 0.71f)
                    {
                        c = Color.Lerp(c, forSelectedChip ? new Color(0.11f, 0.68f, 0.59f, 0.9f) : Color.white, 0.45f);
                    }

                    pixels[y * size + x] = c;
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        /// <summary>
        /// Generates a crisp 96x96 white "Flip Camera" icon (camera outline + inner circular swap arrows).
        /// </summary>
        public static Sprite CreateCameraFlipIcon(out Texture2D texture)
        {
            const int size = 96;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            Color[] pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                float ny = ((y + 0.5f) / size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((x + 0.5f) / size) * 2f - 1f;

                    // Camera body rounded box outline
                    float dBody = RoundedBoxSdf(nx, ny + 0.05f, 0.60f, 0.42f, 0.12f);
                    float dBodyStroke = Mathf.Abs(dBody) - 0.055f;

                    // Top camera viewfinder bump
                    float dBump = RoundedBoxSdf(nx, ny - 0.42f, 0.22f, 0.09f, 0.05f);
                    float dBumpStroke = Mathf.Abs(dBump) - 0.050f;
                    // Only keep top part of bump above body top edge
                    if (ny < 0.34f) dBumpStroke = 1f;

                    // Inner circular swap arrows (two 130° arcs + arrowheads)
                    float cy = ny + 0.05f;
                    float r = Mathf.Sqrt(nx * nx + cy * cy);
                    float ang = Mathf.Atan2(cy, nx) * Mathf.Rad2Deg; // -180..180
                    bool inUpperArc = ang >= 22f && ang <= 158f;
                    bool inLowerArc = ang <= -22f && ang >= -158f;

                    float dRing = (inUpperArc || inLowerArc) ? (Mathf.Abs(r - 0.22f) - 0.045f) : 1f;

                    // Arrowhead 1 (right end of upper arc, pointing down-right)
                    float dArrow1 = Mathf.Min(
                        CapsuleSdf(nx, cy, 0.20f, 0.08f, 0.29f, 0.14f, 0.036f),
                        CapsuleSdf(nx, cy, 0.20f, 0.08f, 0.13f, 0.16f, 0.036f));

                    // Arrowhead 2 (left end of lower arc, pointing up-left)
                    float dArrow2 = Mathf.Min(
                        CapsuleSdf(nx, cy, -0.20f, -0.08f, -0.29f, -0.14f, 0.036f),
                        CapsuleSdf(nx, cy, -0.20f, -0.08f, -0.13f, -0.16f, 0.036f));

                    float d = Mathf.Min(dBodyStroke,
                              Mathf.Min(dBumpStroke,
                              Mathf.Min(dRing, Mathf.Min(dArrow1, dArrow2))));

                    float alpha = SmoothCoverage(d, 0.032f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static float CircleSdf(float x, float y, float cx, float cy, float r)
        {
            float dx = x - cx;
            float dy = y - cy;
            return Mathf.Sqrt(dx * dx + dy * dy) - r;
        }

        private static float CapsuleSdf(float px, float py, float ax, float ay, float bx, float by, float r)
        {
            float pax = px - ax, pay = py - ay;
            float bax = bx - ax, bay = by - ay;
            float denom = bax * bax + bay * bay;
            float h = denom > 1e-6f ? Mathf.Clamp01((pax * bax + pay * bay) / denom) : 0f;
            float dx = pax - bax * h;
            float dy = pay - bay * h;
            return Mathf.Sqrt(dx * dx + dy * dy) - r;
        }

        private static float RoundedBoxSdf(float px, float py, float bx, float by, float r)
        {
            float qx = Mathf.Abs(px) - bx + r;
            float qy = Mathf.Abs(py) - by + r;
            float outLen = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f));
            float inDist = Mathf.Min(Mathf.Max(qx, qy), 0f);
            return outLen + inDist - r;
        }

        private static float SmoothCoverage(float sdf, float aaWidth)
        {
            return Mathf.Clamp01(0.5f - sdf / Mathf.Max(0.0001f, aaWidth));
        }
    }
}
