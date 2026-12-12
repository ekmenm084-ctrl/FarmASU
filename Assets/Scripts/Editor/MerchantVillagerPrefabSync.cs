#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using FarmASU.Environment;
using FarmASU.Farming;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace FarmASU.Editor
{
    /// <summary>
    /// Builds all URP Lit materials from the 2K Cycles-baked Albedo & Normal textures for the custom
    /// Merchant Villager ("Köylü Tüccar"), creates Assets/Prefabs/Characters/merchant_villager_custom.prefab
    /// with exact 1:1 visual fidelity and 5-bone rig + MerchantShopkeeperAnimator, wires
    /// Assets/Resources/Environment/MerchantVillagerAssetConfig.asset, and also embeds the shopkeeper
    /// inside Assets/Prefabs/Buildings/merchant_shop.prefab so both scene-placed and BuildMenuUI-placed
    /// Merchant Shops include the villager immediately.
    /// </summary>
    public static class MerchantVillagerPrefabSync
    {
        public const string SharedFolder = "Assets/ortak asset/koylu_tuccar";
        public const string FbxAssetPath = SharedFolder + "/koylu_tuccar.fbx";
        public const string TexturesFolder = SharedFolder + "/Textures";
        public const string MaterialsFolder = SharedFolder + "/Materials";
        public const string AlbedoPath = TexturesFolder + "/Villager_Albedo.png";
        public const string NormalPath = TexturesFolder + "/Villager_Normal.png";

        public const string PrefabFolder = "Assets/Prefabs/Characters";
        public const string PrefabAssetPath = PrefabFolder + "/merchant_villager_custom.prefab";
        public const string ConfigFolder = "Assets/Resources/Environment";
        public const string ConfigAssetPath = ConfigFolder + "/MerchantVillagerAssetConfig.asset";
        public const string MerchantShopPrefabPath = "Assets/Prefabs/Buildings/merchant_shop.prefab";

        private static readonly Vector3 DefaultShopLocalPos = new Vector3(0f, 0.25f, 0.42f);
        private static readonly Vector3 DefaultShopLocalEuler = Vector3.zero;
        private const float DefaultShopLocalScale = 1.08f;

        private const int PrefabVersion = 2;
        private const string VersionPrefKey = "FarmASU_MerchantVillagerPrefabVersion";

        [InitializeOnLoadMethod]
        private static void AutoSyncOnEditorLoad()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.delayCall += EnsureSyncedIfNeeded;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredEditMode)
            {
                EnsureSyncedIfNeeded();
            }
        }

        private static void EnsureSyncedIfNeeded()
        {
            if (Application.isPlaying) return;
            bool needsRebuild = EditorPrefs.GetInt(VersionPrefKey, 0) < PrefabVersion;
            if (needsRebuild ||
                AssetDatabase.LoadAssetAtPath<GameObject>(PrefabAssetPath) == null ||
                AssetDatabase.LoadAssetAtPath<MerchantVillagerAssetConfig>(ConfigAssetPath) == null)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(FbxAssetPath) == null) return;
                BuildAll(logAlways: true);
                EditorPrefs.SetInt(VersionPrefKey, PrefabVersion);
            }
        }

        [MenuItem("FarmASU/Sync Merchant Villager Prefab")]
        public static void BuildAllMenu()
        {
            BuildAll(logAlways: true);
            EditorPrefs.SetInt(VersionPrefKey, PrefabVersion);
        }

        public static void BuildAll(bool logAlways)
        {
            ConfigureFbxImporter(FbxAssetPath);
            ConfigureTextureImporter(AlbedoPath, isNormal: false, maxSize: 2048);
            ConfigureTextureImporter(NormalPath, isNormal: true, maxSize: 2048);

            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxAssetPath);
            if (fbxAsset == null)
            {
                if (logAlways) Debug.LogError($"[MerchantVillagerPrefabSync] FBX not found at: {FbxAssetPath}");
                return;
            }

            EnsureFolder(MaterialsFolder);
            EnsureFolder(PrefabFolder);
            EnsureFolder(ConfigFolder);

            Dictionary<string, Material> matMap = BuildUrpMaterials();
            GameObject savedPrefab = BuildVillagerPrefab(fbxAsset, matMap);
            if (savedPrefab == null) return;

            MerchantVillagerAssetConfig cfg = AssetDatabase.LoadAssetAtPath<MerchantVillagerAssetConfig>(ConfigAssetPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<MerchantVillagerAssetConfig>();
                AssetDatabase.CreateAsset(cfg, ConfigAssetPath);
            }
            cfg.VillagerPrefab = savedPrefab;
            cfg.ShopLocalPosition = DefaultShopLocalPos;
            cfg.ShopLocalEuler = DefaultShopLocalEuler;
            cfg.ShopLocalScale = DefaultShopLocalScale;
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssets();

            EmbedShopkeeperInMerchantShopPrefab(savedPrefab);

            Debug.Log($"[MerchantVillagerPrefabSync] Built 1:1 rigged {PrefabAssetPath}, wired {ConfigAssetPath}, and synced {MerchantShopPrefabPath}.");
        }

        private static GameObject BuildVillagerPrefab(GameObject fbxAsset, Dictionary<string, Material> matMap)
        {
            GameObject root = new GameObject("merchant_villager_custom");
            try
            {
                GameObject visual = Object.Instantiate(fbxAsset);
                visual.name = "Visual";
                visual.transform.SetParent(root.transform, false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one;

                // Remove any auto-added Animator without controller so procedural bone animator drives cleanly
                Animator autoAnim = visual.GetComponent<Animator>();
                if (autoAnim != null) Object.DestroyImmediate(autoAnim);

                // Assign all 6 Cycles-baked URP Lit materials
                Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
                float minY = float.MaxValue;
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    Material[] src = r.sharedMaterials;
                    Material[] dst = new Material[src.Length];
                    for (int m = 0; m < src.Length; m++)
                    {
                        string rawName = src[m] != null ? src[m].name : string.Empty;
                        Material mapped = ResolveMat(rawName, matMap);
                        dst[m] = mapped != null ? mapped : matMap["Mat_Villager_Cloth"];
                    }
                    r.sharedMaterials = dst;
                    r.shadowCastingMode = ShadowCastingMode.On;
                    r.receiveShadows = true;

                    if (r is SkinnedMeshRenderer smr)
                    {
                        smr.updateWhenOffscreen = true;
                    }
                    minY = Mathf.Min(minY, r.bounds.min.y);
                }

                // Seat boots exactly flush on local Y = 0
                if (minY < float.MaxValue && Mathf.Abs(minY) > 0.002f)
                {
                    visual.transform.localPosition -= new Vector3(0f, minY, 0f);
                }

                root.AddComponent<MerchantShopkeeperAnimator>();
                return PrefabUtility.SaveAsPrefabAsset(root, PrefabAssetPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void EmbedShopkeeperInMerchantShopPrefab(GameObject villagerPrefab)
        {
            if (villagerPrefab == null || AssetDatabase.LoadAssetAtPath<GameObject>(MerchantShopPrefabPath) == null)
            {
                return;
            }

            GameObject shopRoot = PrefabUtility.LoadPrefabContents(MerchantShopPrefabPath);
            try
            {
                Transform existing = shopRoot.transform.Find(MerchantShopkeeperAnimator.ShopkeeperChildName);
                if (existing != null)
                {
                    Object.DestroyImmediate(existing.gameObject);
                }

                GameObject keeper = (GameObject)PrefabUtility.InstantiatePrefab(villagerPrefab, shopRoot.transform);
                keeper.name = MerchantShopkeeperAnimator.ShopkeeperChildName;
                keeper.transform.localPosition = DefaultShopLocalPos;
                keeper.transform.localRotation = Quaternion.Euler(DefaultShopLocalEuler);
                keeper.transform.localScale = Vector3.one * DefaultShopLocalScale;

                Transform existingLight = shopRoot.transform.Find("MerchantInteriorFillLight");
                Light fill;
                if (existingLight == null)
                {
                    GameObject lightGo = new GameObject("MerchantInteriorFillLight");
                    lightGo.transform.SetParent(shopRoot.transform, false);
                    lightGo.transform.localPosition = new Vector3(0f, 2.25f, 0.55f);
                    fill = lightGo.AddComponent<Light>();
                }
                else
                {
                    existingLight.localPosition = new Vector3(0f, 2.25f, 0.55f);
                    fill = existingLight.GetComponent<Light>() ?? existingLight.gameObject.AddComponent<Light>();
                }
                fill.type = LightType.Point;
                fill.color = new Color(1.00f, 0.90f, 0.72f, 1f);
                fill.intensity = 1.85f;
                fill.range = 4.8f;
                fill.shadows = LightShadows.None;

                PrefabUtility.SaveAsPrefabAsset(shopRoot, MerchantShopPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(shopRoot);
            }
        }

        private static Dictionary<string, Material> BuildUrpMaterials()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(AlbedoPath);
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);

            var map = new Dictionary<string, Material>(System.StringComparer.OrdinalIgnoreCase);
            map["Mat_Villager_Skin"]       = SaveLitMat(urpLit, "Mat_Villager_Skin",       Color.white, albedo, normal, 0.00f, 0.44f, 0.70f);
            map["Mat_Villager_Cloth"]      = SaveLitMat(urpLit, "Mat_Villager_Cloth",      Color.white, albedo, normal, 0.00f, 0.16f, 0.85f);
            map["Mat_Villager_Leather"]    = SaveLitMat(urpLit, "Mat_Villager_Leather",    Color.white, albedo, normal, 0.00f, 0.42f, 0.80f);
            map["Mat_Villager_Brass"]      = SaveLitMat(urpLit, "Mat_Villager_Brass",      Color.white, albedo, normal, 0.86f, 0.64f, 0.60f);
            map["Mat_Villager_Eye"]        = SaveLitMat(urpLit, "Mat_Villager_Eye",        Color.white, albedo, normal, 0.00f, 0.88f, 0.35f);
            map["Mat_Villager_EyeCornea"]  = SaveTransparentMat(urpLit, "Mat_Villager_EyeCornea", new Color(0.95f, 0.98f, 1.0f, 0.14f), 0.96f);
            return map;
        }

        private static Material ResolveMat(string rawName, Dictionary<string, Material> map)
        {
            if (string.IsNullOrEmpty(rawName)) return null;
            if (map.TryGetValue(rawName, out Material exact)) return exact;
            foreach (var kv in map)
            {
                if (rawName.StartsWith(kv.Key, System.StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            }
            return null;
        }

        private static Material SaveLitMat(
            Shader shader,
            string name,
            Color baseCol,
            Texture2D albedo,
            Texture2D normal,
            float metallic,
            float smoothness,
            float bumpScale)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
            else mat.color = baseCol;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
            if (normal != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normal);
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material SaveTransparentMat(Shader shader, string name, Color col, float smoothness)
        {
            Material mat = SaveLitMat(shader, name, col, null, null, 0f, smoothness, 0f);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ConfigureFbxImporter(string assetPath)
        {
            ModelImporter importer = AssetImporter.GetAtPath(assetPath) as ModelImporter;
            if (importer == null) return;
            bool changed = false;
            if (importer.importAnimation) { importer.importAnimation = false; changed = true; }
            if (importer.animationType != ModelImporterAnimationType.Generic) { importer.animationType = ModelImporterAnimationType.Generic; changed = true; }
            if (changed) importer.SaveAndReimport();
        }

        private static void ConfigureTextureImporter(string assetPath, bool isNormal, int maxSize)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;
            bool changed = false;
            TextureImporterType desiredType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != desiredType) { importer.textureType = desiredType; changed = true; }
            if (importer.maxTextureSize != maxSize) { importer.maxTextureSize = maxSize; changed = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; changed = true; }
            if (!isNormal && !importer.sRGBTexture) { importer.sRGBTexture = true; changed = true; }
            if (importer.textureCompression != TextureImporterCompression.CompressedHQ)
            {
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }

        private static void EnsureFolder(string assetPath)
        {
            if (Directory.Exists(assetPath)) return;
            Directory.CreateDirectory(assetPath);
            AssetDatabase.Refresh();
        }
    }

    internal sealed class MerchantVillagerFbxPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (importedAssets == null) return;
            for (int i = 0; i < importedAssets.Length; i++)
            {
                string path = importedAssets[i];
                if (path != null && path.StartsWith(MerchantVillagerPrefabSync.SharedFolder, System.StringComparison.OrdinalIgnoreCase) &&
                    (path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase)))
                {
                    EditorApplication.delayCall += () =>
                    {
                        if (!Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
                        {
                            MerchantVillagerPrefabSync.BuildAll(logAlways: false);
                        }
                    };
                    break;
                }
            }
        }
    }
}
#endif
