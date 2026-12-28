using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace InThisTown.Runtime
{
    /// <summary>
    /// Generates and caches crisp procedural 3D meshes (chamfered receivers, hollow-bore barrels,
    /// ducted fan shrouds, 3-blade rotors, spire-point bullets, brass casings) and procedural
    /// PBR detail textures (brushed gunmetal, stippled polymer grip, carbon weave).
    /// Zero per-frame allocation once cached.
    /// </summary>
    public static class ProceduralModelFactory
    {
        private static readonly Dictionary<string, Mesh> MeshCache = new Dictionary<string, Mesh>();
        private static Texture2D _brushedMetalTex;
        private static Texture2D _polymerGripTex;
        private static Texture2D _carbonWeaveTex;
        private static Texture2D _brassTex;
        private static Texture2D _gloveLeatherTex;
        private static Texture2D _tacticalFabricTex;

        public static void EnsureSafeBounds(Mesh mesh, float halfExtent = 1.15f)
        {
            if (mesh == null) return;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (halfExtent * 2f));
        }

        public static Texture2D GetGloveLeatherTexture()
        {
            if (_gloveLeatherTex != null) return _gloveLeatherTex;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float pebble = Mathf.Sin(x * 1.4f + Mathf.Cos(y * 1.2f) * 2f) * Mathf.Cos(y * 1.5f);
                    float grain = 0.72f + pebble * 0.14f;
                    byte v = (byte)(Mathf.Clamp01(grain) * 255f);
                    pixels[y * size + x] = new Color32(v, v, (byte)Mathf.Min(255, v + 5), 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            _gloveLeatherTex = tex;
            return tex;
        }

        public static Texture2D GetTacticalFabricTexture()
        {
            if (_tacticalFabricTex != null) return _tacticalFabricTex;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool ripH = (y & 7) == 0;
                    bool ripV = (x & 7) == 0;
                    float sheen = (ripH || ripV) ? 0.62f : (0.82f + 0.08f * (((x + y) & 1)));
                    byte v = (byte)(Mathf.Clamp01(sheen) * 255f);
                    pixels[y * size + x] = new Color32(v, (byte)Mathf.Min(255, v + 3), (byte)Mathf.Min(255, v + 10), 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            _tacticalFabricTex = tex;
            return tex;
        }

        public static Texture2D GetBrushedMetalTexture()
        {
            if (_brushedMetalTex != null) return _brushedMetalTex;
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float rowNoise = Mathf.Sin(y * 1.7f) * 0.04f + Mathf.Cos(y * 5.3f) * 0.03f;
                bool seam = (y % 64) == 0;
                for (int x = 0; x < size; x++)
                {
                    float fineGrain = Mathf.Sin(x * 0.45f + y * 0.9f) * 0.025f;
                    float v = Mathf.Clamp01(0.86f + rowNoise + fineGrain - (seam ? 0.14f : 0f));
                    byte b = (byte)(v * 255f);
                    pixels[y * size + x] = new Color32(b, b, (byte)Mathf.Min(255, b + 4), 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            _brushedMetalTex = tex;
            return tex;
        }

        public static Texture2D GetPolymerGripTexture()
        {
            if (_polymerGripTex != null) return _polymerGripTex;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int d1 = (x + y) & 7;
                    int d2 = (x - y + 64) & 7;
                    bool groove = (d1 == 0 || d2 == 0);
                    byte v = groove ? (byte)165 : (byte)238;
                    pixels[y * size + x] = new Color32(v, v, v, 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            _polymerGripTex = tex;
            return tex;
        }

        public static Texture2D GetCarbonWeaveTexture()
        {
            if (_carbonWeaveTex != null) return _carbonWeaveTex;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int cell = ((x / 4) + (y / 4)) & 1;
                    float sheen = cell == 0
                        ? 0.72f + 0.16f * ((x % 4) / 3f)
                        : 0.90f - 0.18f * ((y % 4) / 3f);
                    byte b = (byte)(Mathf.Clamp01(sheen) * 255f);
                    pixels[y * size + x] = new Color32(b, (byte)Mathf.Min(255, b + 2), (byte)Mathf.Min(255, b + 6), 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            _carbonWeaveTex = tex;
            return tex;
        }

        public static Texture2D GetBrassTexture()
        {
            if (_brassTex != null) return _brassTex;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float band = 0.88f + 0.10f * Mathf.Sin(y * 0.6f);
                for (int x = 0; x < size; x++)
                {
                    byte r = (byte)(Mathf.Clamp01(band) * 255f);
                    byte g = (byte)(Mathf.Clamp01(band * 0.86f) * 255f);
                    byte b = (byte)(Mathf.Clamp01(band * 0.54f) * 255f);
                    pixels[y * size + x] = new Color32(r, g, b, 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            _brassTex = tex;
            return tex;
        }

        public static Mesh GetBeveledBoxMesh(float bevel = 0.12f)
        {
            string key = $"bevel_box_{bevel:F2}";
            if (MeshCache.TryGetValue(key, out Mesh existing)) return existing;

            // Build a chamfered octo-prism along Z extruded from an octagonal (Z, Y) profile with X beveling
            float h = 0.5f;
            float b = Mathf.Clamp(bevel, 0.03f, 0.22f);
            Vector2[] oct =
            {
                new Vector2(-h + b, -h),
                new Vector2(h - b, -h),
                new Vector2(h, -h + b),
                new Vector2(h, h - b),
                new Vector2(h - b, h),
                new Vector2(-h + b, h),
                new Vector2(-h, h - b),
                new Vector2(-h, -h + b)
            };
            Mesh m = CreateExtrudedSideProfileMesh(key, oct, 1.0f, b * 0.72f);
            return m;
        }

        /// <summary>
        /// Extrudes a counter-clockwise 2D silhouette in (Z, Y) symmetrically across [-thicknessX/2, +thicknessX/2],
        /// with optional side-edge chamfer (bevelEdge) for crisp metallic specular edge highlights.
        /// </summary>
        public static Mesh CreateExtrudedSideProfileMesh(string key, Vector2[] polyZY, float thicknessX, float bevelEdge = 0.004f)
        {
            if (MeshCache.TryGetValue(key, out Mesh cached)) return cached;

            int n = polyZY.Length;
            float halfX = thicknessX * 0.5f;
            float bev = Mathf.Clamp(bevelEdge, 0f, halfX * 0.45f);
            float innerX = halfX - bev;

            Vector2 center = Vector2.zero;
            for (int i = 0; i < n; i++) center += polyZY[i];
            center /= n;

            // Shrink factor toward centroid for beveled caps
            Vector2[] outerZY = polyZY;
            Vector2[] innerZY = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 dir = outerZY[i] - center;
                float len = dir.magnitude;
                innerZY[i] = (bev > 0.0001f && len > bev * 1.5f)
                    ? outerZY[i] - (dir / len) * bev
                    : Vector2.Lerp(outerZY[i], center, bev > 0f ? 0.16f : 0f);
            }

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            void AddTri(Vector3 a, Vector3 b, Vector3 c, Vector2 uva, Vector2 uvb, Vector2 uvc)
            {
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                uvs.Add(uva); uvs.Add(uvb); uvs.Add(uvc);
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            }

            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                Vector2 uv0 = new Vector2(a.z + a.x, a.y);
                Vector2 uv1 = new Vector2(b.z + b.x, b.y);
                Vector2 uv2 = new Vector2(c.z + c.x, c.y);
                Vector2 uv3 = new Vector2(d.z + d.x, d.y);
                AddTri(a, b, c, uv0, uv1, uv2);
                AddTri(a, c, d, uv0, uv2, uv3);
            }

            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                Vector2 o0 = outerZY[i];
                Vector2 o1 = outerZY[next];
                Vector2 n0 = innerZY[i];
                Vector2 n1 = innerZY[next];

                // Right cap (+X) triangle fan from centroid (winding for +X outward normal in LHS)
                Vector3 cR = new Vector3(halfX, center.y, center.x);
                AddTri(cR,
                    new Vector3(halfX, n1.y, n1.x),
                    new Vector3(halfX, n0.y, n0.x),
                    center, n1, n0);

                // Left cap (-X) triangle fan
                Vector3 cL = new Vector3(-halfX, center.y, center.x);
                AddTri(cL,
                    new Vector3(-halfX, n0.y, n0.x),
                    new Vector3(-halfX, n1.y, n1.x),
                    center, n0, n1);

                // Chamfered transition strips & outer perimeter wall
                if (bev > 0.0001f)
                {
                    AddQuad(
                        new Vector3(halfX, n0.y, n0.x),
                        new Vector3(halfX, n1.y, n1.x),
                        new Vector3(innerX, o1.y, o1.x),
                        new Vector3(innerX, o0.y, o0.x));

                    AddQuad(
                        new Vector3(-innerX, o0.y, o0.x),
                        new Vector3(-innerX, o1.y, o1.x),
                        new Vector3(-halfX, n1.y, n1.x),
                        new Vector3(-halfX, n0.y, n0.x));
                }

                AddQuad(
                    new Vector3(innerX, o0.y, o0.x),
                    new Vector3(innerX, o1.y, o1.x),
                    new Vector3(-innerX, o1.y, o1.x),
                    new Vector3(-innerX, o0.y, o0.x));
            }

            var mesh = new Mesh { name = key };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            MeshCache[key] = mesh;
            return mesh;
        }

        /// <summary>
        /// Builds a true hollow open-ended tube / barrel / ducted shroud along the local Z axis [-len/2 .. +len/2].
        /// </summary>
        public static Mesh GetHollowTubeMesh(string key, float outerRadius, float innerRadius, float lengthZ, int segments = 18)
        {
            if (MeshCache.TryGetValue(key, out Mesh cached)) return cached;

            float hz = lengthZ * 0.5f;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                uvs.Add(new Vector2(a.x, a.z));
                uvs.Add(new Vector2(b.x, b.z));
                uvs.Add(new Vector2(c.x, c.z));
                uvs.Add(new Vector2(d.x, d.z));
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
            }

            for (int s = 0; s < segments; s++)
            {
                float a0 = (Mathf.PI * 2f * s) / segments;
                float a1 = (Mathf.PI * 2f * (s + 1)) / segments;
                float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);

                Vector3 ob0 = new Vector3(c0 * outerRadius, s0 * outerRadius, -hz);
                Vector3 ob1 = new Vector3(c1 * outerRadius, s1 * outerRadius, -hz);
                Vector3 of0 = new Vector3(c0 * outerRadius, s0 * outerRadius, hz);
                Vector3 of1 = new Vector3(c1 * outerRadius, s1 * outerRadius, hz);

                Vector3 ib0 = new Vector3(c0 * innerRadius, s0 * innerRadius, -hz);
                Vector3 ib1 = new Vector3(c1 * innerRadius, s1 * innerRadius, -hz);
                Vector3 if0 = new Vector3(c0 * innerRadius, s0 * innerRadius, hz);
                Vector3 if1 = new Vector3(c1 * innerRadius, s1 * innerRadius, hz);

                // Outer wall
                AddQuad(ob0, ob1, of1, of0);
                // Inner bore wall (normals facing inward into the hollow bore)
                AddQuad(ib0, if0, if1, ib1);
                // Front muzzle face (+Z)
                AddQuad(if0, of0, of1, if1);
                // Rear breech face (-Z)
                AddQuad(ob0, ib0, ib1, ob1);
            }

            var mesh = new Mesh { name = key };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            MeshCache[key] = mesh;
            return mesh;
        }

        public static Mesh GetBulletWarheadMesh()
        {
            const string key = "bullet_warhead";
            if (MeshCache.TryGetValue(key, out Mesh cached)) return cached;

            // Rotated lathed spire-point projectile pointing +Z
            int segs = 10;
            float[] zStations = { -0.045f, -0.015f, 0.018f, 0.045f };
            float[] radii = { 0.0045f, 0.008f, 0.0065f, 0.0012f };
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int ring = 0; ring < zStations.Length - 1; ring++)
            {
                float z0 = zStations[ring], z1 = zStations[ring + 1];
                float r0 = radii[ring], r1 = radii[ring + 1];
                for (int s = 0; s < segs; s++)
                {
                    float a0 = (Mathf.PI * 2f * s) / segs;
                    float a1 = (Mathf.PI * 2f * (s + 1)) / segs;
                    Vector3 p00 = new Vector3(Mathf.Cos(a0) * r0, Mathf.Sin(a0) * r0, z0);
                    Vector3 p01 = new Vector3(Mathf.Cos(a1) * r0, Mathf.Sin(a1) * r0, z0);
                    Vector3 p10 = new Vector3(Mathf.Cos(a0) * r1, Mathf.Sin(a0) * r1, z1);
                    Vector3 p11 = new Vector3(Mathf.Cos(a1) * r1, Mathf.Sin(a1) * r1, z1);

                    int idx = verts.Count;
                    verts.Add(p00); verts.Add(p01); verts.Add(p11); verts.Add(p10);
                    uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1));
                    uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
                    tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
                    tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
                }
            }

            var mesh = new Mesh { name = key };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            MeshCache[key] = mesh;
            return mesh;
        }

        public static Mesh GetShellCasingMesh()
        {
            return GetHollowTubeMesh("shell_casing", 0.0046f, 0.0022f, 0.022f, 8);
        }

        public static Mesh GetPropellerBladeMesh()
        {
            const string key = "drone_prop_3blade";
            if (MeshCache.TryGetValue(key, out Mesh cached)) return cached;

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1));
                uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
            }

            // 3 pitched rotor blades in XZ plane
            for (int b = 0; b < 3; b++)
            {
                float angle = (Mathf.PI * 2f * b) / 3f;
                Quaternion rot = Quaternion.Euler(0f, angle * Mathf.Rad2Deg, 0f) * Quaternion.Euler(0f, 0f, 16f);
                Vector3 rootL = rot * new Vector3(-0.014f, 0f, 0.016f);
                Vector3 rootR = rot * new Vector3(0.014f, 0f, 0.016f);
                Vector3 tipL = rot * new Vector3(-0.009f, 0f, 0.135f);
                Vector3 tipR = rot * new Vector3(0.009f, 0f, 0.135f);
                Vector3 up = new Vector3(0f, 0.0025f, 0f);

                AddQuad(rootL + up, tipL + up, tipR + up, rootR + up);
                AddQuad(rootR - up, tipR - up, tipL - up, rootL - up);
            }

            var mesh = new Mesh { name = key };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            MeshCache[key] = mesh;
            return mesh;
        }

        public static GameObject CreateMeshPart(
            Transform parent,
            string name,
            Mesh mesh,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            Quaternion? localRot = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            if (localRot.HasValue) go.transform.localRotation = localRot.Value;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }
    }
}
