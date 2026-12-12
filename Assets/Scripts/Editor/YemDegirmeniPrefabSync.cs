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
    /// Builds all URP Lit materials from the Cycles-baked Yem Değirmeni (Feed Mill) albedo atlas,
    /// creates the shared enterable prefab (Assets/Prefabs/Buildings/yem_degirmeni_custom.prefab)
    /// with 0 deg upright alignment, flush stone grounding, hinged double front doors (HingedDoorInteractable),
    /// smooth front entrance ramp, solid interior/wall/machinery/silo colliders, warm interior lights,
    /// and wires Assets/Resources/Environment/YemDegirmeniAssetConfig.asset (with YemDegirmeni_Icon.png sprite).
    /// </summary>
    public static class YemDegirmeniPrefabSync
    {
        public const string SharedFolder = "Assets/ortak asset/yem_degirmeni";
        public const string FbxAssetPath = SharedFolder + "/yem_degirmeni.fbx";
        public const string TexturesFolder = SharedFolder + "/Textures";
        public const string MaterialsFolder = SharedFolder + "/Materials";
        public const string AlbedoAssetPath = TexturesFolder + "/YemDegirmeniAtlas_Albedo.png";
        public const string IconAssetPath = TexturesFolder + "/YemDegirmeni_Icon.png";
        public const string PrefabFolder = "Assets/Prefabs/Buildings";
        public const string PrefabAssetPath = PrefabFolder + "/yem_degirmeni_custom.prefab";
        public const string ConfigFolder = "Assets/Resources/Environment";
        public const string ConfigAssetPath = ConfigFolder + "/YemDegirmeniAssetConfig.asset";

        private const int PrefabVersion = 3;
        private const string VersionPrefKey = "FarmASU_NewYemDegirmeniPrefabVersion";

        private static readonly string[] SolidPropMeshNames =
        {
            "Ic_Raf_Kasa_ve_Cuval_Deposu",
            "Ic_Silo_Baglanti_ve_Dolum_Istasyonu",
            "Cekicli_Yem_Kirma_Degirmeni",
            "Konik_Tahil_Silosu",
            "Silindirik_Yem_Karma_Tamburu",
            "Tahil_Cuvallari_Fici_ve_Ahsap_Kurek",
            "Arka_Tahil_Cuvali_Paleti"
        };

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
                AssetDatabase.LoadAssetAtPath<ProductionBuildingAssetConfig>(ConfigAssetPath) == null)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(FbxAssetPath) == null) return;
                BuildAll(logAlways: true);
                EditorPrefs.SetInt(VersionPrefKey, PrefabVersion);
            }
        }

        [MenuItem("FarmASU/Setup New Yem Degirmeni Prefab")]
        public static void BuildAllMenu()
        {
            BuildAll(logAlways: true);
            EditorPrefs.SetInt(VersionPrefKey, PrefabVersion);
        }

        public static void BuildAll(bool logAlways)
        {
            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxAssetPath);
            if (fbxAsset == null)
            {
                if (logAlways) Debug.LogError($"[YemDegirmeniPrefabSync] FBX not found at: {FbxAssetPath}");
                return;
            }

            EnsureFolder(MaterialsFolder);
            EnsureFolder(PrefabFolder);
            EnsureFolder(ConfigFolder);

            ConfigureAtlasImporter(AlbedoAssetPath, 2048);
            ConfigureIconImporter(IconAssetPath, 512);

            Dictionary<string, Material> matMap = BuildUrpMaterials();

            GameObject root = new GameObject("yem_degirmeni_custom");
            try
            {
                GameObject visual = Object.Instantiate(fbxAsset);
                visual.name = "Visual";
                visual.transform.SetParent(root.transform, false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one;

                // Strictly snap orientation to cardinal axes (0 deg tilt!):
                // UP (+Y): Havalandirma_Kupolasi minus Tas_Temel_ve_Esik
                // FRONT (+Z): On_Kapi_Kemer_ve_Ust_Cam minus Arka_Pencere_1
                Vector3? stonePos = GetLandmarkCenter(root.transform, visual.transform, "Tas_Temel_ve_Esik");
                Vector3? cupolaPos = GetLandmarkCenter(root.transform, visual.transform, "Havalandirma_Kupolasi");
                Vector3? frontDoorPos = GetLandmarkCenter(root.transform, visual.transform, "On_Kapi_Kemer_ve_Ust_Cam");
                Vector3? backWinPos = GetLandmarkCenter(root.transform, visual.transform, "Arka_Pencere_1");

                if (stonePos.HasValue && cupolaPos.HasValue && frontDoorPos.HasValue && backWinPos.HasValue)
                {
                    Vector3 snappedUp = SnapToCardinalAxis(cupolaPos.Value - stonePos.Value);
                    Vector3 rawFront = frontDoorPos.Value - backWinPos.Value;
                    rawFront -= Vector3.Dot(rawFront, snappedUp) * snappedUp;
                    Vector3 snappedFront = SnapToCardinalAxis(rawFront);
                    if (Mathf.Abs(Vector3.Dot(snappedFront, snappedUp)) > 0.5f)
                    {
                        snappedFront = snappedUp != Vector3.forward && snappedUp != Vector3.back ? Vector3.forward : Vector3.right;
                    }

                    Quaternion rawBasis = Quaternion.LookRotation(snappedFront, snappedUp);
                    visual.transform.localRotation = Quaternion.Inverse(rawBasis);
                }

                // Assign URP Lit materials & gather bounds
                MeshRenderer[] renderers = visual.GetComponentsInChildren<MeshRenderer>(true);
                Bounds combined = new Bounds();
                bool hasBounds = false;
                Bounds mainBodyBounds = new Bounds();
                bool hasBodyBounds = false;
                float stoneMinY = float.MaxValue;

                for (int i = 0; i < renderers.Length; i++)
                {
                    MeshRenderer mr = renderers[i];
                    Material[] srcMats = mr.sharedMaterials;
                    Material[] dstMats = new Material[srcMats.Length];
                    for (int m = 0; m < srcMats.Length; m++)
                    {
                        string rawName = srcMats[m] != null ? srcMats[m].name : string.Empty;
                        Material mapped = ResolveMappedMaterial(rawName, matMap);
                        dstMats[m] = mapped != null ? mapped : srcMats[m];
                    }
                    mr.sharedMaterials = dstMats;

                    if (!hasBounds) { combined = mr.bounds; hasBounds = true; }
                    else combined.Encapsulate(mr.bounds);

                    if (mr.name == "Tas_Temel_ve_Esik")
                    {
                        stoneMinY = Mathf.Min(stoneMinY, mr.bounds.min.y);
                    }

                    if (mr.name == "Bal_Sedir_Duvar_Kalaslari")
                    {
                        if (!hasBodyBounds) { mainBodyBounds = mr.bounds; hasBodyBounds = true; }
                        else mainBodyBounds.Encapsulate(mr.bounds);
                    }
                }

                // Seat stone foundation flush on Y = -0.02f and center main building on X/Z
                if (hasBounds)
                {
                    float groundRefY = stoneMinY < float.MaxValue ? stoneMinY : combined.min.y;
                    Vector3 bodyCenter = hasBodyBounds
                        ? root.transform.InverseTransformPoint(mainBodyBounds.center)
                        : root.transform.InverseTransformPoint(combined.center);
                    Vector3 shift = new Vector3(-bodyCenter.x, -groundRefY - 0.02f, -bodyCenter.z);
                    visual.transform.localPosition += shift;
                    combined.center += shift;
                    if (hasBodyBounds) mainBodyBounds.center += shift;
                }

                // Cozy warm interior lights (matched to 1.20x player-proportioned Yem Değirmeni)
                AddPointLight(root.transform, "YemLight_Front", new Vector3(0f, 4.38f, 2.16f), new Color(1.00f, 0.88f, 0.68f, 1f), 2.3f, 10.2f);
                AddPointLight(root.transform, "YemLight_Back", new Vector3(0f, 4.38f, -1.92f), new Color(1.00f, 0.88f, 0.68f, 1f), 2.3f, 10.2f);

                // Cohesive solid interior floor (top at Y=0.65f), smooth entrance ramp, perimeter walls & raised doorway header (2.43m clear headroom!)
                AddBoxCol(root, "FloorCol", new Vector3(0f, 0.335f, 0.0f), new Vector3(7.49f, 0.67f, 9.94f), isTrigger: false);
                AddSlopedRampCollider(root, "EntranceRampCol", width: 2.68f, yTop: 0.67f, zTop: 4.94f, zBottom: 6.08f);

                AddBoxCol(root, "BackWallCol", new Vector3(0f, 3.42f, -4.99f), new Vector3(7.73f, 6.60f, 0.34f), isTrigger: false);
                AddBoxCol(root, "LeftWallCol", new Vector3(-3.79f, 3.42f, 0f), new Vector3(0.34f, 6.60f, 10.13f), isTrigger: false);
                AddBoxCol(root, "RightWallCol", new Vector3(3.79f, 3.42f, 0f), new Vector3(0.34f, 6.60f, 10.13f), isTrigger: false);
                AddBoxCol(root, "FrontWallLeftCol", new Vector3(-2.47f, 3.42f, 4.97f), new Vector3(2.83f, 6.60f, 0.34f), isTrigger: false);
                AddBoxCol(root, "FrontWallRightCol", new Vector3(2.47f, 3.42f, 4.97f), new Vector3(2.83f, 6.60f, 0.34f), isTrigger: false);
                AddBoxCol(root, "FrontHeaderCol", new Vector3(0f, 4.88f, 4.97f), new Vector3(2.42f, 3.60f, 0.34f), isTrigger: false);

                // Side covered porch walkable platform derived directly from Sol_Sundurma_Platformu_ve_Cati footprint
                AddPorchFloorColliderFromMesh(root, visual.transform, "Sol_Sundurma_Platformu_ve_Cati", "PorchFloorCol", deckThickness: 0.24f);

                // Solid colliders for all interior racks/silos & outdoor hammer mill/conical silo/mixer/sacks
                for (int i = 0; i < SolidPropMeshNames.Length; i++)
                {
                    AddBoundBoxColliderFromMesh(root, visual.transform, SolidPropMeshNames[i], $"PropCol_{i}", minHeight: 0.45f, padXZ: 0.02f);
                }

                // Smooth HingedDoorInteractable animation on On_Sol_Kapi_Kanadi & On_Sag_Kapi_Kanadi
                var leaves = new List<HingedDoorInteractable.DoorLeaf>();
                TryBuildOpenDoorLeafHinge(root.transform, visual.transform, "On_Sol_Kapi_Kanadi", "Hinge_YemDoorLeft", leaves);
                TryBuildOpenDoorLeafHinge(root.transform, visual.transform, "On_Sag_Kapi_Kanadi", "Hinge_YemDoorRight", leaves);

                if (leaves.Count > 0)
                {
                    BoxCollider doorBlocker = AddBoxCol(root, "DoorBlocker", new Vector3(0f, 1.88f, 4.97f), new Vector3(2.23f, 2.48f, 0.28f), isTrigger: false);
                    BoxCollider doorTrig = AddBoxCol(root, "DoorInteractTrigger", new Vector3(0f, 1.90f, 5.40f), new Vector3(2.64f, 2.82f, 1.98f), isTrigger: true);
                    HingedDoorInteractable doorCtrl = doorTrig.gameObject.AddComponent<HingedDoorInteractable>();
                    doorCtrl.Configure("Yem Değirmeni Kapısını Aç", "Yem Değirmeni Kapısını Kapat", leaves.ToArray(), new Collider[] { doorBlocker }, startOpen: false);
                }

                // Interior Feed Mill Production interaction zone (inside the building, clear of the front door!)
                GameObject prodZone = new GameObject("YemDegirmeniUretimEtkilesim");
                prodZone.transform.SetParent(root.transform, false);
                prodZone.transform.localPosition = new Vector3(0f, 2.10f, -0.42f);
                BoxCollider prodTrig = prodZone.AddComponent<BoxCollider>();
                prodTrig.isTrigger = true;
                prodTrig.size = new Vector3(6.36f, 3.12f, 7.68f);

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabAssetPath);
                if (savedPrefab == null)
                {
                    Debug.LogError($"[YemDegirmeniPrefabSync] Failed to save prefab at {PrefabAssetPath}");
                    return;
                }

                ProductionBuildingAssetConfig cfg = AssetDatabase.LoadAssetAtPath<ProductionBuildingAssetConfig>(ConfigAssetPath);
                if (cfg == null)
                {
                    cfg = ScriptableObject.CreateInstance<ProductionBuildingAssetConfig>();
                    AssetDatabase.CreateAsset(cfg, ConfigAssetPath);
                }
                cfg.BuildingPrefab = savedPrefab;
                cfg.BuildingIcon = AssetDatabase.LoadAssetAtPath<Sprite>(IconAssetPath);
                cfg.WorldSize = hasBounds ? combined.size : new Vector3(10.26f, 6.63f, 9.50f);
                EditorUtility.SetDirty(cfg);
                AssetDatabase.SaveAssets();

                Debug.Log($"[YemDegirmeniPrefabSync] Built enterable {PrefabAssetPath} (bounds={cfg.WorldSize}, doors={leaves.Count}) and wired {ConfigAssetPath}.");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Dictionary<string, Material> BuildUrpMaterials()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var map = new Dictionary<string, Material>(System.StringComparer.OrdinalIgnoreCase);

            Texture2D atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(AlbedoAssetPath);

            // 14 Cycles-baked procedural materials preserving exact Blender metallic & smoothness (1 - roughness)
            map["M_cedar_plank"] = SaveLitMat(urpLit, "M_cedar_plank", Color.white, atlas, 0.00f, 0.38f);
            map["M_oak_beam"] = SaveLitMat(urpLit, "M_oak_beam", Color.white, atlas, 0.00f, 0.42f);
            map["M_floor_oak"] = SaveLitMat(urpLit, "M_floor_oak", Color.white, atlas, 0.00f, 0.34f);
            map["M_terracotta_roof"] = SaveLitMat(urpLit, "M_terracotta_roof", Color.white, atlas, 0.45f, 0.58f);
            map["M_light_stone"] = SaveLitMat(urpLit, "M_light_stone", Color.white, atlas, 0.00f, 0.16f);
            map["M_barrel_wood"] = SaveLitMat(urpLit, "M_barrel_wood", Color.white, atlas, 0.00f, 0.24f);
            map["M_burlap"] = SaveLitMat(urpLit, "M_burlap", Color.white, atlas, 0.00f, 0.06f);
            map["M_corn_grain"] = SaveLitMat(urpLit, "M_corn_grain", Color.white, atlas, 0.00f, 0.38f);
            map["M_wheat_grain"] = SaveLitMat(urpLit, "M_wheat_grain", Color.white, atlas, 0.00f, 0.32f);
            map["M_wood_scoop"] = SaveLitMat(urpLit, "M_wood_scoop", Color.white, atlas, 0.00f, 0.40f);
            map["M_dark_steel"] = SaveLitMat(urpLit, "M_dark_steel", Color.white, atlas, 0.88f, 0.62f);
            map["M_galvanized"] = SaveLitMat(urpLit, "M_galvanized", Color.white, atlas, 0.86f, 0.66f);
            map["M_steel"] = SaveLitMat(urpLit, "M_steel", Color.white, atlas, 0.92f, 0.76f);
            map["M_rubber_belt"] = SaveLitMat(urpLit, "M_rubber_belt", Color.white, atlas, 0.05f, 0.18f);

            // Transparent window/door glass
            map["M_glass"] = SaveGlassMat(urpLit, "M_glass", new Color(0.774f, 0.908f, 0.924f, 0.34f), 0.95f);

            return map;
        }

        private static void TryBuildOpenDoorLeafHinge(
            Transform root,
            Transform visual,
            string leafName,
            string hingeName,
            List<HingedDoorInteractable.DoorLeaf> outLeaves)
        {
            Transform leaf = FindDeepChild(visual, leafName);
            if (leaf == null) return;

            Renderer rend = leaf.GetComponent<Renderer>();
            Vector3 hingeWorldPos = leaf.position;
            Vector3 openDir = rend != null ? (rend.bounds.center - hingeWorldPos) : Vector3.forward;
            openDir.y = 0f;
            if (openDir.sqrMagnitude < 1e-5f) openDir = Vector3.forward;
            openDir.Normalize();

            Vector3 hingeLocal = root.InverseTransformPoint(hingeWorldPos);
            Vector3 closedDir = hingeLocal.x < 0f ? Vector3.right : Vector3.left;
            float closedYaw = Vector3.SignedAngle(openDir, closedDir, Vector3.up);

            GameObject hingeGo = new GameObject(hingeName);
            hingeGo.transform.SetParent(root, false);
            hingeGo.transform.position = hingeWorldPos;
            hingeGo.transform.rotation = root.rotation;

            leaf.SetParent(hingeGo.transform, worldPositionStays: true);

            outLeaves.Add(new HingedDoorInteractable.DoorLeaf
            {
                Hinge = hingeGo.transform,
                ClosedEuler = new Vector3(0f, closedYaw, 0f),
                OpenEuler = Vector3.zero
            });
        }

        private static void AddPorchFloorColliderFromMesh(GameObject root, Transform visual, string meshName, string colName, float deckThickness)
        {
            Transform tf = FindDeepChild(visual, meshName);
            if (tf == null) return;
            Renderer r = tf.GetComponent<Renderer>();
            if (r == null) return;
            Vector3 mn = root.transform.InverseTransformPoint(r.bounds.min);
            Vector3 mx = root.transform.InverseTransformPoint(r.bounds.max);
            Vector3 lo = Vector3.Min(mn, mx);
            Vector3 hi = Vector3.Max(mn, mx);
            Vector3 sz = new Vector3(Mathf.Max(0.4f, hi.x - lo.x), deckThickness, Mathf.Max(0.4f, hi.z - lo.z));
            Vector3 center = new Vector3(0.5f * (lo.x + hi.x), lo.y + deckThickness * 0.5f, 0.5f * (lo.z + hi.z));
            AddBoxCol(root, colName, center, sz, isTrigger: false);
        }

        private static void AddBoundBoxColliderFromMesh(GameObject root, Transform visual, string meshName, string colName, float minHeight, float padXZ)
        {
            Transform tf = FindDeepChild(visual, meshName);
            if (tf == null) return;
            Renderer r = tf.GetComponent<Renderer>();
            if (r == null) return;
            Vector3 mn = root.transform.InverseTransformPoint(r.bounds.min);
            Vector3 mx = root.transform.InverseTransformPoint(r.bounds.max);
            Vector3 lo = Vector3.Min(mn, mx);
            Vector3 hi = Vector3.Max(mn, mx);
            Vector3 sz = hi - lo;
            sz.x = Mathf.Max(0.20f, sz.x + padXZ * 2f);
            sz.y = Mathf.Max(minHeight, sz.y);
            sz.z = Mathf.Max(0.20f, sz.z + padXZ * 2f);
            Vector3 center = new Vector3(0.5f * (lo.x + hi.x), hi.y - sz.y * 0.5f, 0.5f * (lo.z + hi.z));
            AddBoxCol(root, colName, center, sz, isTrigger: false);
        }

        private static void AddPointLight(Transform parent, string name, Vector3 localPos, Color color, float intensity, float range)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }

        private static void AddSlopedRampCollider(GameObject parent, string name, float width, float yTop, float zTop, float zBottom)
        {
            Vector3 topPt = new Vector3(0f, yTop, zTop);
            Vector3 botPt = new Vector3(0f, 0f, zBottom);
            Vector3 dir = botPt - topPt;
            float len = dir.magnitude;
            if (len < 0.05f) return;

            Quaternion rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            float thickness = 0.16f;
            Vector3 mid = 0.5f * (topPt + botPt) - (rot * Vector3.up) * (thickness * 0.5f);

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = mid;
            go.transform.localRotation = rot;
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.size = new Vector3(width, thickness, len);
        }

        private static BoxCollider AddBoxCol(GameObject parent, string name, Vector3 center, Vector3 size, bool isTrigger)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.center = center;
            bc.size = size;
            bc.isTrigger = isTrigger;
            return bc;
        }

        private static Material ResolveMappedMaterial(string rawName, Dictionary<string, Material> map)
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

        private static Material SaveLitMat(Shader shader, string name, Color baseCol, Texture2D mainTex, float metallic, float smoothness)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = shader;

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
            else mat.color = baseCol;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mainTex);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material SaveGlassMat(Shader shader, string name, Color col, float smoothness)
        {
            Material mat = SaveLitMat(shader, name, col, null, 0f, smoothness);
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

        private static void ConfigureAtlasImporter(string assetPath, int maxSize)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;
            bool changed = false;
            if (importer.maxTextureSize != maxSize) { importer.maxTextureSize = maxSize; changed = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; changed = true; }
            if (!importer.sRGBTexture) { importer.sRGBTexture = true; changed = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed)
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
            if (changed) importer.SaveAndReimport();
        }

        private static void ConfigureIconImporter(string assetPath, int maxSize)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;
            bool changed = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; changed = true; }
            if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; changed = true; }
            if (importer.maxTextureSize != maxSize) { importer.maxTextureSize = maxSize; changed = true; }
            if (changed) importer.SaveAndReimport();
        }

        private static Vector3 SnapToCardinalAxis(Vector3 v)
        {
            float ax = Mathf.Abs(v.x); float ay = Mathf.Abs(v.y); float az = Mathf.Abs(v.z);
            if (ay >= ax && ay >= az) return v.y >= 0f ? Vector3.up : Vector3.down;
            if (az >= ax && az >= ay) return v.z >= 0f ? Vector3.forward : Vector3.back;
            return v.x >= 0f ? Vector3.right : Vector3.left;
        }

        private static Vector3? GetLandmarkCenter(Transform root, Transform visual, string name)
        {
            Transform t = FindDeepChild(visual, name);
            if (t == null) return null;
            Renderer r = t.GetComponent<Renderer>();
            return root.InverseTransformPoint(r != null ? r.bounds.center : t.position);
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c.name == name) return c;
                Transform found = FindDeepChild(c, name);
                if (found != null) return found;
            }
            return null;
        }

        private static void EnsureFolder(string assetPath)
        {
            if (Directory.Exists(assetPath)) return;
            Directory.CreateDirectory(assetPath);
            AssetDatabase.Refresh();
        }
    }

    internal sealed class NewYemDegirmeniFbxPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if (importedAssets == null) return;
            for (int i = 0; i < importedAssets.Length; i++)
            {
                string path = importedAssets[i];
                if (path != null && path.StartsWith(YemDegirmeniPrefabSync.SharedFolder, System.StringComparison.OrdinalIgnoreCase) &&
                    (path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase)))
                {
                    EditorApplication.delayCall += () =>
                    {
                        if (!Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
                            YemDegirmeniPrefabSync.BuildAll(logAlways: false);
                    };
                    break;
                }
            }
        }
    }
}
#endif
