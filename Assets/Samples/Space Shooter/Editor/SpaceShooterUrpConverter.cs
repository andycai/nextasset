using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace SpaceShooter.Editor
{
    /// <summary>
    /// Converts the ported Space Shooter materials from built-in pipeline shaders to URP shaders.
    /// The project runs URP, so a straight copy of the built-in materials would render incorrectly.
    /// </summary>
    public static class SpaceShooterUrpConverter
    {
        private const string SampleFolder = "Assets/Samples/Space Shooter";

        private const string LitShader = "Universal Render Pipeline/Lit";
        private const string UnlitShader = "Universal Render Pipeline/Unlit";
        private const string ParticleShader = "Universal Render Pipeline/Particles/Unlit";

        /// <summary>Batch-mode entry: converts every sample material and writes a report.</summary>
        public static void ConvertAll()
        {
            var report = new StringBuilder();
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { SampleFolder });
            int converted = 0;
            int skipped = 0;
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null || material.shader == null)
                {
                    continue;
                }

                string original = material.shader.name;
                string target = TargetShaderFor(original);
                if (string.IsNullOrEmpty(target))
                {
                    skipped++;
                    report.AppendLine("SKIP  " + path + "  shader=" + original);
                    continue;
                }

                if (material.shader.name == target)
                {
                    skipped++;
                    report.AppendLine("KEEP  " + path + "  shader=" + original);
                    continue;
                }

                Convert(material, target, original);
                EditorUtility.SetDirty(material);
                converted++;
                report.AppendLine("CONV  " + path + "  " + original + " -> " + target);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            report.AppendLine();
            report.AppendLine("converted=" + converted + " skipped=" + skipped);
            string reportPath = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "space-shooter-urp-report.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath) ?? ".");
            File.WriteAllText(reportPath, report.ToString());
            Debug.Log("[SpaceShooterUrp] converted=" + converted + " skipped=" + skipped + " report=" + reportPath);
        }

        private static string TargetShaderFor(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName))
            {
                return null;
            }

            if (shaderName.IndexOf("Particles", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ParticleShader;
            }

            if (shaderName.StartsWith("Standard", StringComparison.Ordinal)
                || shaderName.StartsWith("Legacy Shaders/Diffuse", StringComparison.Ordinal)
                || shaderName.StartsWith("Legacy Shaders/Specular", StringComparison.Ordinal)
                || shaderName.StartsWith("Mobile/Diffuse", StringComparison.Ordinal)
                || shaderName.StartsWith("Mobile/Bumped", StringComparison.Ordinal))
            {
                return LitShader;
            }

            if (shaderName.StartsWith("Unlit/", StringComparison.Ordinal)
                || shaderName.StartsWith("Mobile/Unlit", StringComparison.Ordinal))
            {
                return UnlitShader;
            }

            return null;
        }

        private static void Convert(Material material, string targetShaderName, string originalShaderName)
        {
            bool isParticle = targetShaderName == ParticleShader;
            bool isLit = targetShaderName == LitShader;

            Texture mainTexture = material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") : null;
            Vector2 mainScale = material.HasProperty("_MainTex") ? material.GetTextureScale("_MainTex") : Vector2.one;
            Vector2 mainOffset = material.HasProperty("_MainTex") ? material.GetTextureOffset("_MainTex") : Vector2.zero;
            Color color = material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white;
            Color tint = material.HasProperty("_TintColor") ? material.GetColor("_TintColor") : color;

            bool transparent = IsTransparent(originalShaderName, material);
            bool alphaClip = !transparent && material.HasProperty("_Mode") && Mathf.Approximately(material.GetFloat("_Mode"), 1f);
            float cutoff = material.HasProperty("_Cutoff") ? material.GetFloat("_Cutoff") : 0.5f;
            Texture bumpMap = material.HasProperty("_BumpMap") ? material.GetTexture("_BumpMap") : null;
            float bumpScale = material.HasProperty("_BumpScale") ? material.GetFloat("_BumpScale") : 1f;
            float metallic = material.HasProperty("_Metallic") ? material.GetFloat("_Metallic") : 0f;
            float smoothness = material.HasProperty("_Glossiness")
                ? material.GetFloat("_Glossiness")
                : (material.HasProperty("_Shininess") ? material.GetFloat("_Shininess") : 0.5f);
            Texture emissionMap = material.HasProperty("_EmissionMap") ? material.GetTexture("_EmissionMap") : null;
            Color emissionColor = material.HasProperty("_EmissionColor") ? material.GetColor("_EmissionColor") : Color.black;
            bool emissive = material.IsKeywordEnabled("_EMISSION") || emissionColor.maxColorComponent > 0f;

            var shader = Shader.Find(targetShaderName);
            if (shader == null)
            {
                Debug.LogWarning("[SpaceShooterUrp] shader not found: " + targetShaderName);
                return;
            }

            material.shader = shader;

            if (mainTexture != null)
            {
                material.SetTexture("_BaseMap", mainTexture);
                material.SetTextureScale("_BaseMap", mainScale);
                material.SetTextureOffset("_BaseMap", mainOffset);
            }

            material.SetColor("_BaseColor", isParticle ? tint : color);

            if (isLit)
            {
                material.SetFloat("_Metallic", metallic);
                material.SetFloat("_Smoothness", smoothness);

                if (bumpMap != null)
                {
                    material.SetTexture("_BumpMap", bumpMap);
                    material.SetFloat("_BumpScale", bumpScale);
                    material.EnableKeyword("_NORMALMAP");
                }
                else
                {
                    material.DisableKeyword("_NORMALMAP");
                }

                if (emissive)
                {
                    if (emissionMap != null)
                    {
                        material.SetTexture("_EmissionMap", emissionMap);
                    }

                    material.SetColor("_EmissionColor", emissionColor);
                    material.EnableKeyword("_EMISSION");
                    material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
                else
                {
                    material.SetColor("_EmissionColor", Color.black);
                    material.DisableKeyword("_EMISSION");
                }
            }

            if (transparent)
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_AlphaClip", 0f);
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.DisableKeyword("_ALPHATEST_ON");
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetOverrideTag("IgnoreProjector", "True");
            }
            else if (alphaClip)
            {
                material.SetFloat("_Surface", 0f);
                material.SetFloat("_AlphaClip", 1f);
                material.SetFloat("_Cutoff", cutoff);
                material.EnableKeyword("_ALPHATEST_ON");
                material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = 2450;
                material.SetOverrideTag("RenderType", "TransparentCutout");
            }
            else
            {
                material.SetFloat("_Surface", 0f);
                material.SetFloat("_AlphaClip", 0f);
                material.DisableKeyword("_ALPHATEST_ON");
                material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = -1;
                material.SetOverrideTag("RenderType", "Opaque");
            }
        }

        private static bool IsTransparent(string shaderName, Material material)
        {
            if (shaderName.IndexOf("Particles", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (shaderName.IndexOf("Transparent/", StringComparison.Ordinal) >= 0
                && shaderName.IndexOf("Cutout", StringComparison.Ordinal) < 0)
            {
                return true;
            }

            if (material.HasProperty("_Mode"))
            {
                float mode = material.GetFloat("_Mode");
                if (Mathf.Approximately(mode, 2f) || Mathf.Approximately(mode, 3f))
                {
                    return true;
                }
            }

            return material.renderQueue >= 3000;
        }
    }
}
