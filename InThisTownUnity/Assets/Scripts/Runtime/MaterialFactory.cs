using UnityEngine;
using UnityEngine.Rendering;

namespace InThisTown.Runtime
{
    /// <summary>
    /// Creates URP-compatible materials safely across Editor and Android/iOS player builds
    /// with support for metallic brushed textures, emissives, and clean transparency.
    /// </summary>
    public static class MaterialFactory
    {
        private static Material _cachedTemplate;

        public static Material Create(
            Color color,
            float smoothness = 0.35f,
            bool emissive = false,
            float emissionIntensity = 1.6f,
            Texture2D mainTex = null,
            float metallic = 0f,
            bool transparent = false)
        {
            Material mat = InstantiateBaseMaterial();
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);

            if (mainTex != null)
            {
                mat.mainTexture = mainTex;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mainTex);
            }

            if (emissive && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * emissionIntensity);
            }

            if (transparent)
            {
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }
            return mat;
        }

        private static Material InstantiateBaseMaterial()
        {
            if (_cachedTemplate == null)
            {
                _cachedTemplate = Resources.Load<Material>("Materials/InThisTownLit");
            }

            if (_cachedTemplate != null)
            {
                return new Material(_cachedTemplate);
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            if (shader != null)
            {
                return new Material(shader);
            }

            // Fallback to the active render pipeline's default material (never stripped from builds)
            if (GraphicsSettings.currentRenderPipeline != null && GraphicsSettings.currentRenderPipeline.defaultMaterial != null)
            {
                return new Material(GraphicsSettings.currentRenderPipeline.defaultMaterial);
            }

            var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var fallback = new Material(temp.GetComponent<Renderer>().sharedMaterial);
            Object.Destroy(temp);
            return fallback;
        }
    }
}
