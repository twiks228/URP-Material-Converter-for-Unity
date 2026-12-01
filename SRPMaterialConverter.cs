using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.IO;
using System.Collections.Generic;

/// <summary>
/// Universal SRP Material Converter for URP and HDRP.
/// Safely converts Meshes, Vegetation, Particles, and Terrains.
/// Excludes Terrains from standard Lit conversion to prevent breaking Splatmaps.
/// </summary>
public class SRPMaterialConverter : EditorWindow
{
    private enum PipelineType { BuiltIn, URP, HDRP, Unknown }

    private PipelineType currentPipeline = PipelineType.Unknown;
    private string detectedShaderName = "";
    private Shader targetLitShader;
    private Shader targetParticlesUnlitShader;
    private Shader targetTerrainShader;

    // Options
    private bool convertInPlace = true;
    private bool forceReprocessURP = true;
    private bool fixPinkMaterials = true;
    private bool convertLegacyShaders = true;
    private bool smartParticles = true;
    private bool smartVegetation = true;
    private bool includeInactive = true;
    private bool includeProject = false;
    private string copySuffix = "_SRP";

    // UI
    private Vector2 scrollPos;
    private readonly List<string> logs = new List<string>();
    private bool showLog = true;
    private bool showOptions = true;

    [MenuItem("Tools/SRP Material Converter")]
    public static void ShowWindow()
    {
        GetWindow<SRPMaterialConverter>("SRP Converter");
    }

    private void OnEnable()
    {
        DetectPipeline();
    }

    private void DetectPipeline()
    {
        var rp = GraphicsSettings.currentRenderPipeline;

        if (rp == null)
        {
            if (Shader.Find("Universal Render Pipeline/Lit") != null)
            {
                currentPipeline = PipelineType.URP;
                detectedShaderName = "Universal Render Pipeline/Lit";
            }
            else if (Shader.Find("HDRP/Lit") != null)
            {
                currentPipeline = PipelineType.HDRP;
                detectedShaderName = "HDRP/Lit";
            }
            else
            {
                currentPipeline = PipelineType.BuiltIn;
                detectedShaderName = "Standard";
            }
        }
        else
        {
            string typeName = rp.GetType().ToString();
            if (typeName.Contains("Universal"))
            {
                currentPipeline = PipelineType.URP;
                detectedShaderName = "Universal Render Pipeline/Lit";
            }
            else if (typeName.Contains("HD") || typeName.Contains("HighDefinition"))
            {
                currentPipeline = PipelineType.HDRP;
                detectedShaderName = "HDRP/Lit";
            }
            else
            {
                currentPipeline = PipelineType.Unknown;
                detectedShaderName = rp.defaultMaterial != null && rp.defaultMaterial.shader != null
                    ? rp.defaultMaterial.shader.name
                    : "Standard";
            }
        }

        targetLitShader = Shader.Find(detectedShaderName);
        targetParticlesUnlitShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        targetTerrainShader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
    }

    private void OnGUI()
    {
        GUILayout.Label("SRP Material Converter", EditorStyles.boldLabel);
        GUILayout.Label("Smart repair for meshes, foliage, particles and terrain", EditorStyles.miniLabel);

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        {
            Color c = currentPipeline == PipelineType.BuiltIn
                ? Color.yellow
                : (targetLitShader != null ? Color.green : Color.red);

            GUI.color = c;
            EditorGUILayout.LabelField("Pipeline: " + currentPipeline + "  |  Target: " + detectedShaderName, EditorStyles.boldLabel);
            GUI.color = Color.white;

            if (targetLitShader == null && currentPipeline != PipelineType.BuiltIn)
            {
                EditorGUILayout.HelpBox("Target shader not found! Ensure URP/HDRP is installed.", MessageType.Error);
            }
        }
        EditorGUILayout.EndVertical();

        GUILayout.Space(6);

        if (GUILayout.Button("Re-detect Pipeline"))
        {
            DetectPipeline();
            AddLog("Pipeline re-detected.");
        }

        GUILayout.Space(8);

        showOptions = EditorGUILayout.Foldout(showOptions, "Conversion Options", true);
        if (showOptions)
        {
            EditorGUI.indentLevel++;

            forceReprocessURP = EditorGUILayout.Toggle(
                new GUIContent("Force Re-process Materials",
                    "Re-applies smart fixes (alpha clip, double-sided, transparency)."),
                forceReprocessURP);

            convertInPlace = EditorGUILayout.Toggle(
                new GUIContent("Convert In-Place",
                    "Overwrite shader inside existing .mat files."),
                convertInPlace);

            if (!convertInPlace)
            {
                copySuffix = EditorGUILayout.TextField("Copy Suffix", copySuffix);
            }

            fixPinkMaterials = EditorGUILayout.Toggle(
                new GUIContent("Fix Pink Materials",
                    "Convert materials using Hidden/InternalErrorShader."),
                fixPinkMaterials);

            convertLegacyShaders = EditorGUILayout.Toggle(
                new GUIContent("Convert All Non-SRP",
                    "Convert every material whose shader is not URP/HDRP."),
                convertLegacyShaders);

            smartParticles = EditorGUILayout.Toggle(
                new GUIContent("Smart Particles / FX",
                    "Convert particles/smoke to Particles/Unlit + Transparent."),
                smartParticles);

            smartVegetation = EditorGUILayout.Toggle(
                new GUIContent("Smart Vegetation",
                    "Enable Alpha Cutout + Double-Sided (Cull Off) for foliage."),
                smartVegetation);

            includeInactive = EditorGUILayout.Toggle(
                new GUIContent("Include Inactive Objects",
                    "Process renderers on inactive GameObjects."),
                includeInactive);

            includeProject = EditorGUILayout.Toggle(
                new GUIContent("Include Project Assets",
                    "Process material files in Project window."),
                includeProject);

            EditorGUI.indentLevel--;
        }

        GUILayout.Space(10);

        if (currentPipeline == PipelineType.BuiltIn)
        {
            EditorGUILayout.HelpBox("Active pipeline is Built-in. Conversion not required.", MessageType.Info);
        }
        else
        {
            GUIStyle bigBtn = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                fixedHeight = 38
            };

            if (GUILayout.Button("⚡ FIX ALL MESHES & PARTICLES IN SCENE", bigBtn))
            {
                RunSceneConversion();
            }

            GUILayout.Space(4);

            if (GUILayout.Button("🌾 FIX TERRAIN MATERIALS NOW", bigBtn))
            {
                FixTerrainsInScene();
            }

            GUILayout.Space(4);

            if (includeProject && GUILayout.Button("Convert All Project Materials", bigBtn))
            {
                RunProjectConversion();
            }

            GUILayout.Space(4);

            if (GUILayout.Button("🧹 Clear Old Lightmaps (Fix Ground Spots)", GUILayout.Height(28)))
            {
                Lightmapping.Clear();
                AddLog("Baked lightmaps cleared.", "!");
                EditorUtility.DisplayDialog("SRP Converter", "Old lightmaps cleared.\nRe-bake lighting via Window > Rendering > Lighting.", "OK");
            }

            GUILayout.Space(4);

            if (GUILayout.Button("Refresh Scene & Assets", GUILayout.Height(28)))
            {
                RefreshEverything();
            }
        }

        GUILayout.Space(12);

        showLog = EditorGUILayout.Foldout(showLog, "Log (" + logs.Count + ")", true);
        if (showLog)
        {
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos, GUILayout.Height(220));
            GUIStyle logStyle = new GUIStyle(EditorStyles.miniLabel) { richText = true, wordWrap = true };
            for (int i = logs.Count - 1; i >= 0; i--)
            {
                GUILayout.Label(logs[i], logStyle);
            }
            EditorGUILayout.EndScrollView();

            if (GUILayout.Button("Clear Log", GUILayout.Width(100)))
            {
                logs.Clear();
            }
        }
    }

    private void AddLog(string msg, string icon = "+")
    {
        string entry = "<color=gray>[" + System.DateTime.Now.ToString("HH:mm:ss") + "]</color> " + icon + " " + msg;
        logs.Add(entry);
        Debug.Log("[SRP Converter] " + msg);
        Repaint();
    }

    // ──────────────────── Type Detection Helpers ──────────────────
    private static bool IsTerrainMaterial(Material mat)
    {
        if (mat == null) return false;
        string s = mat.shader != null ? mat.shader.name.ToLowerInvariant() : "";
        string n = mat.name.ToLowerInvariant();

        return s.Contains("terrain") || s.Contains("splatmap") ||
               n.Contains("terrain") || n.Contains("splatmap") ||
               n.Contains("ground_blend") || n.Contains("landscape");
    }

    private static bool IsParticleMaterial(Renderer renderer, Material mat)
    {
        if (renderer is ParticleSystemRenderer) return true;

        string s = mat.shader != null ? mat.shader.name.ToLowerInvariant() : "";
        string n = mat.name.ToLowerInvariant();
        return s.Contains("particle") || s.Contains("fx") ||
               n.Contains("particle") || n.Contains("fx_") || n.Contains("_fx") ||
               n.Contains("smoke") || n.Contains("fire") || n.Contains("flame") ||
               n.Contains("spark") || n.Contains("bonfire") || n.Contains("ember") ||
               n.Contains("dust") || n.Contains("light_");
    }

    private static bool IsVegetationMaterial(Material mat)
    {
        string s = mat.shader != null ? mat.shader.name.ToLowerInvariant() : "";
        string n = mat.name.ToLowerInvariant();
        return s.Contains("tree") || s.Contains("leaf") || s.Contains("leaves") ||
               s.Contains("foliage") || s.Contains("plant") || s.Contains("grass") ||
               s.Contains("vegetation") ||
               n.Contains("tree") || n.Contains("leaf") || n.Contains("leaves") ||
               n.Contains("foliage") || n.Contains("plant") || n.Contains("grass") ||
               n.Contains("cypress") || n.Contains("bush") || n.Contains("ivy") ||
               n.Contains("flower") || n.Contains("branch") || n.Contains("bark") ||
               n.Contains("dec_");
    }

    // ──────────────────── Filter Check ────────────────────────────
    private bool NeedsConversion(Material mat)
    {
        if (mat == null || mat.shader == null) return false;

        // SKIP TERRAINS! Terrains are handled separately by FixTerrainsInScene()
        if (IsTerrainMaterial(mat)) return false;

        string shaderName = mat.shader.name;

        // Never touch system shaders
        if (shaderName.StartsWith("Skybox/") ||
            shaderName.StartsWith("Sprites/") ||
            shaderName.StartsWith("UI/") ||
            shaderName.StartsWith("GUI/") ||
            shaderName.StartsWith("Video/") ||
            shaderName.StartsWith("TextMeshPro/"))
        {
            return false;
        }

        if (forceReprocessURP) return true;

        bool isAlreadySRP =
            shaderName.Contains("Universal Render Pipeline") ||
            shaderName.Contains("URP/") ||
            shaderName.Contains("HDRP/") ||
            shaderName.Contains("High Definition");

        if (isAlreadySRP && mat.shader.isSupported) return false;

        bool isPink = shaderName == "Hidden/InternalErrorShader" || !mat.shader.isSupported;
        if (fixPinkMaterials && isPink) return true;

        if (convertLegacyShaders) return true;

        return false;
    }

    // ──────────────────── Dedicated Terrain Fixer ─────────────────
    private void FixTerrainsInScene()
    {
        if (targetTerrainShader == null)
        {
            targetTerrainShader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
            if (targetTerrainShader == null)
            {
                EditorUtility.DisplayDialog("Error", "Shader 'Universal Render Pipeline/Terrain/Lit' not found!", "OK");
                return;
            }
        }

        Terrain[] terrains = Terrain.activeTerrains;
        AddLog("Found active terrains in scene: " + terrains.Length);

        int fixedCount = 0;

        foreach (Terrain terrain in terrains)
        {
            if (terrain == null) continue;

            // Fix terrain materialTemplate if assigned
            if (terrain.materialTemplate != null)
            {
                Undo.RecordObject(terrain.materialTemplate, "Fix Terrain Material");
                terrain.materialTemplate.shader = targetTerrainShader;
                EditorUtility.SetDirty(terrain.materialTemplate);
                fixedCount++;
                AddLog("Fixed custom terrain material on: " + terrain.name);
            }
            else
            {
                // Reset to default URP Terrain Shader
                terrain.materialType = Terrain.MaterialType.Custom;
                Material defaultTerrainMat = new Material(targetTerrainShader);
                terrain.materialTemplate = defaultTerrainMat;
                EditorUtility.SetDirty(terrain);
                fixedCount++;
                AddLog("Assigned new URP Terrain shader to: " + terrain.name);
            }
        }

        // Also search for mesh-based terrain objects in Scene
        Renderer[] renderers = Object.FindObjectsOfType<Renderer>(true);
        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            Material[] mats = r.sharedMaterials;
            bool changed = false;

            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null && IsTerrainMaterial(mats[i]))
                {
                    Undo.RecordObject(mats[i], "Fix Terrain Mesh Material");
                    mats[i].shader = targetTerrainShader;
                    EditorUtility.SetDirty(mats[i]);
                    changed = true;
                    fixedCount++;
                    AddLog("Fixed terrain mesh material: " + mats[i].name + " on " + r.name);
                }
            }

            if (changed)
            {
                r.sharedMaterials = mats;
                EditorUtility.SetDirty(r);
            }
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();

        AddLog("Terrain conversion complete! Fixed " + fixedCount + " terrain material(s).", "*");
        EditorUtility.DisplayDialog("Success", "Fixed " + fixedCount + " Terrain material(s).\nTerrain textures restored!", "OK");
    }

    // ──────────────────── Scene Conversion ────────────────────────
    private void RunSceneConversion()
    {
        if (targetLitShader == null)
        {
            EditorUtility.DisplayDialog("Error", "Target URP/HDRP shader not found!", "OK");
            return;
        }

        AddLog("=== Scene conversion started ===", ">");

        Renderer[] renderers = includeInactive
            ? Object.FindObjectsOfType<Renderer>(true)
            : Object.FindObjectsOfType<Renderer>();

        AddLog("Renderers found in scene: " + renderers.Length);

        int convertedCount = 0;
        int skippedCount = 0;

        try
        {
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer renderer = renderers[r];
                if (renderer == null || renderer is Terrain) continue; // Skip Terrain component renderers

                if (r % 30 == 0)
                {
                    float progress = (float)r / renderers.Length;
                    if (EditorUtility.DisplayCancelableProgressBar(
                        "Converting materials...",
                        renderer.name + " (" + r + "/" + renderers.Length + ")",
                        progress))
                    {
                        AddLog("Conversion cancelled by user.", "!");
                        break;
                    }
                }

                Material[] mats = renderer.sharedMaterials;
                bool changed = false;

                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;

                    if (NeedsConversion(mats[i]))
                    {
                        string oldShader = mats[i].shader != null ? mats[i].shader.name : "Null";

                        bool isParticle = smartParticles && IsParticleMaterial(renderer, mats[i]);
                        bool isVeg = smartVegetation && IsVegetationMaterial(mats[i]);

                        Material result = ConvertSingleMaterial(mats[i], isParticle, isVeg);
                        if (result != null)
                        {
                            mats[i] = result;
                            changed = true;
                            convertedCount++;

                            if (convertedCount <= 25)
                            {
                                string tag = isParticle ? " [Particle]" : (isVeg ? " [Vegetation]" : "");
                                AddLog("Fixed [" + result.name + "]" + tag + "  (" + oldShader + " -> " + result.shader.name + ")");
                            }
                        }
                    }
                    else
                    {
                        skippedCount++;
                    }
                }

                if (changed)
                {
                    renderer.sharedMaterials = mats;
                    EditorUtility.SetDirty(renderer);
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        Scene activeScene = EditorSceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(activeScene);
        AssetDatabase.SaveAssets();

        AddLog("Done! Converted/Fixed: " + convertedCount + ", skipped: " + skippedCount + ".", "*");
        EditorUtility.DisplayDialog("SRP Converter", "Successfully processed " + convertedCount + " material(s).", "OK");
    }

    // ──────────────────── Project Conversion ──────────────────────
    private void RunProjectConversion()
    {
        if (targetLitShader == null) return;

        if (!EditorUtility.DisplayDialog("Confirm", "Convert all matching materials in Project?", "Yes", "Cancel"))
            return;

        AddLog("=== Project conversion started ===", ">");

        string[] guids = AssetDatabase.FindAssets("t:Material");
        int converted = 0;

        try
        {
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!path.EndsWith(".mat")) continue;

                if (i % 50 == 0)
                {
                    float p = (float)i / guids.Length;
                    if (EditorUtility.DisplayCancelableProgressBar("Scanning project...", path, p))
                    {
                        AddLog("Cancelled.", "!");
                        break;
                    }
                }

                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat != null && NeedsConversion(mat))
                {
                    bool isVeg = smartVegetation && IsVegetationMaterial(mat);
                    bool isParticle = smartParticles && IsParticleMaterial(null, mat);

                    ConvertSingleMaterial(mat, isParticle, isVeg);
                    converted++;
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        AddLog("Project conversion finished: " + converted + " material(s).", "*");
    }

    // ──────────────────── Core Material Converter ─────────────────
    private Material ConvertSingleMaterial(Material source, bool isParticle, bool isVegetation)
    {
        if (source == null) return null;

        if (convertInPlace)
        {
            Undo.RecordObject(source, "Convert Material to SRP");
            RemapAndApply(source, isParticle, isVegetation);
            EditorUtility.SetDirty(source);
            return source;
        }

        string oldPath = AssetDatabase.GetAssetPath(source);
        if (string.IsNullOrEmpty(oldPath))
        {
            RemapAndApply(source, isParticle, isVegetation);
            return source;
        }

        string newPath = oldPath.Replace(".mat", copySuffix + ".mat");
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(newPath);
        if (existing != null) return existing;

        Shader baseShader = targetLitShader;
        if (isParticle && targetParticlesUnlitShader != null)
            baseShader = targetParticlesUnlitShader;

        Material copy = new Material(baseShader);
        copy.name = source.name + copySuffix;
        copy.CopyPropertiesFromMaterial(source);
        RemapAndApply(copy, isParticle, isVegetation);

        AssetDatabase.CreateAsset(copy, newPath);
        return copy;
    }

    // ──────────────── Smart Remap + Keywords ──────────────────────
    private void RemapAndApply(Material mat, bool isParticle, bool isVegetation)
    {
        Texture mainTex = GetTexFallback(mat, "_MainTex", "_BaseMap", "_Albedo", "_ColorMap", "_BaseColorMap");
        Vector2 scale = mat.HasProperty("_MainTex") ? mat.GetTextureScale("_MainTex")
                      : mat.HasProperty("_BaseMap") ? mat.GetTextureScale("_BaseMap")
                      : Vector2.one;
        Vector2 offset = mat.HasProperty("_MainTex") ? mat.GetTextureOffset("_MainTex")
                       : mat.HasProperty("_BaseMap") ? mat.GetTextureOffset("_BaseMap")
                       : Vector2.zero;

        Color baseColor = GetColorFallback(mat, Color.white, "_Color", "_BaseColor", "_Tint", "_TintColor");
        Texture bumpMap = GetTexFallback(mat, "_BumpMap", "_NormalMap", "_DetailNormalMap");
        float bumpScale = GetFloatFallback(mat, 1f, "_BumpScale", "_NormalScale");

        Texture metallicGlossMap = GetTexFallback(mat, "_MetallicGlossMap", "_SpecGlossMap", "_MetallicMap", "_MaskMap");
        float metallic = GetFloatFallback(mat, 0f, "_Metallic", "_Metalness");
        float smoothness = GetFloatFallback(mat, 0.5f, "_Glossiness", "_Smoothness", "_GlossMapScale");

        Texture occlusionMap = GetTexFallback(mat, "_OcclusionMap", "_AOMap");
        float occlusionStrength = GetFloatFallback(mat, 1f, "_OcclusionStrength", "_AOStrength");

        Texture emissionMap = GetTexFallback(mat, "_EmissionMap", "_EmissiveColorMap");
        Color emissionColor = GetColorFallback(mat, Color.black, "_EmissionColor", "_EmissiveColor");

        float cutoff = GetFloatFallback(mat, 0.3f, "_Cutoff", "_AlphaCutoff");
        float mode = GetFloatFallback(mat, 0f, "_Mode", "_Surface");

        // 1) PARTICLES / FX
        if (isParticle && currentPipeline == PipelineType.URP)
        {
            mat.shader = targetParticlesUnlitShader != null ? targetParticlesUnlitShader : targetLitShader;

            SetTexSafe(mat, "_BaseMap", mainTex);
            if (mainTex != null)
            {
                mat.SetTextureScale("_BaseMap", scale);
                mat.SetTextureOffset("_BaseMap", offset);
            }
            SetColorSafe(mat, "_BaseColor", baseColor);

            SetFloatSafe(mat, "_Surface", 1f); // Transparent
            SetFloatSafe(mat, "_Blend", 0f);   // Alpha
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            return;
        }

        // 2) VEGETATION / LEAVES / TREES
        if (isVegetation && currentPipeline == PipelineType.URP)
        {
            mat.shader = targetLitShader;

            SetTexSafe(mat, "_BaseMap", mainTex);
            if (mainTex != null)
            {
                mat.SetTextureScale("_BaseMap", scale);
                mat.SetTextureOffset("_BaseMap", offset);
            }
            SetColorSafe(mat, "_BaseColor", baseColor);
            SetTexSafe(mat, "_BumpMap", bumpMap);
            SetFloatSafe(mat, "_BumpScale", bumpScale);
            if (bumpMap != null) mat.EnableKeyword("_NORMALMAP");

            // Alpha Cutout
            SetFloatSafe(mat, "_AlphaClip", 1f);
            SetFloatSafe(mat, "_Cutoff", cutoff > 0.01f ? cutoff : 0.3f);
            mat.EnableKeyword("_ALPHATEST_ON");

            // Double-Sided
            SetFloatSafe(mat, "_Cull", 0f); // Both sides

            SetFloatSafe(mat, "_Smoothness", Mathf.Min(smoothness, 0.2f));
            SetFloatSafe(mat, "_Metallic", 0f);
            mat.renderQueue = (int)RenderQueue.AlphaTest;
            return;
        }

        // 3) REGULAR MESHES
        mat.shader = targetLitShader;

        if (currentPipeline == PipelineType.URP)
        {
            SetTexSafe(mat, "_BaseMap", mainTex);
            if (mainTex != null)
            {
                mat.SetTextureScale("_BaseMap", scale);
                mat.SetTextureOffset("_BaseMap", offset);
            }
            SetColorSafe(mat, "_BaseColor", baseColor);

            SetTexSafe(mat, "_BumpMap", bumpMap);
            SetFloatSafe(mat, "_BumpScale", bumpScale);
            if (bumpMap != null) mat.EnableKeyword("_NORMALMAP");

            SetTexSafe(mat, "_MetallicGlossMap", metallicGlossMap);
            SetFloatSafe(mat, "_Metallic", metallic);
            SetFloatSafe(mat, "_Smoothness", smoothness);

            SetTexSafe(mat, "_OcclusionMap", occlusionMap);
            SetFloatSafe(mat, "_OcclusionStrength", occlusionStrength);

            SetTexSafe(mat, "_EmissionMap", emissionMap);
            SetColorSafe(mat, "_EmissionColor", emissionColor);
            if (emissionMap != null || emissionColor.maxColorComponent > 0.01f)
            {
                mat.EnableKeyword("_EMISSION");
            }

            SetFloatSafe(mat, "_Cutoff", cutoff);

            bool transparent = mode >= 2f;
            SetFloatSafe(mat, "_Surface", transparent ? 1f : 0f);
            if (transparent)
            {
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.renderQueue = (int)RenderQueue.Transparent;
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            else
            {
                mat.SetInt("_SrcBlend", (int)BlendMode.One);
                mat.SetInt("_DstBlend", (int)BlendMode.Zero);
                mat.SetInt("_ZWrite", 1);
                mat.renderQueue = (int)RenderQueue.Geometry;
                mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
        }
    }

    private static Texture GetTexFallback(Material m, params string[] props)
    {
        foreach (string p in props)
        {
            if (m.HasProperty(p))
            {
                Texture t = m.GetTexture(p);
                if (t != null) return t;
            }
        }
        return null;
    }

    private static Color GetColorFallback(Material m, Color fallback, params string[] props)
    {
        foreach (string p in props)
        {
            if (m.HasProperty(p)) return m.GetColor(p);
        }
        return fallback;
    }

    private static float GetFloatFallback(Material m, float fallback, params string[] props)
    {
        foreach (string p in props)
        {
            if (m.HasProperty(p)) return m.GetFloat(p);
        }
        return fallback;
    }

    private static void SetTexSafe(Material m, string prop, Texture tex)
    {
        if (tex != null && m.HasProperty(prop)) m.SetTexture(prop, tex);
    }

    private static void SetColorSafe(Material m, string prop, Color col)
    {
        if (m.HasProperty(prop)) m.SetColor(prop, col);
    }

    private static void SetFloatSafe(Material m, string prop, float val)
    {
        if (m.HasProperty(prop)) m.SetFloat(prop, val);
    }

    private void RefreshEverything()
    {
        AddLog("Refreshing scene...", "~");
        Scene scene = EditorSceneManager.GetActiveScene();
        if (scene.isDirty) EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (!string.IsNullOrEmpty(scene.path)) EditorSceneManager.OpenScene(scene.path);
        AddLog("Scene refreshed.");
        EditorUtility.DisplayDialog("SRP Converter", "Scene reloaded.", "OK");
    }
}