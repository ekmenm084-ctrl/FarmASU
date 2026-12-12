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
    /// Builds all URP Lit materials from the Cycles-baked Mandıra albedo atlas, creates the shared enterable
    /// prefab (Assets/Prefabs/Buildings/mandira_custom.prefab) with 0 deg upright alignment, flush stone grounding,
    /// hinged double glass doors (HingedDoorInteractable), solid interior/wall/prop colliders, warm interior lights,
    /// and wires Assets/Resources/Environment/MandiraAssetConfig.asset (with Mandira_Icon.png sprite).
    /// </summary>
    public static class MandiraPrefabSync
    {
        public const string SharedFolder = "Assets/ortak asset/mandira";
        public const string FbxAssetPath = SharedFolder + "/mandira.fbx";
        public const string TexturesFolder = SharedFolder + "/Textures";
        public const string MaterialsFolder = SharedFolder + "/Materials";
        public const string AlbedoAssetPath = TexturesFolder + "/MandiraAtlas_Albedo.png";
        public const string IconAssetPath = TexturesFolder + "/Mandira_Icon.png";
        public const string PrefabFolder = "Assets/Prefabs/Buildings";
        public const string PrefabAssetPath = PrefabFolder + "/mandira_custom.prefab";
        public const string ConfigFolder = "Assets/Resources/Environment";
        public const string ConfigAssetPath = ConfigFolder + "/MandiraAssetConfig.asset";

        private const int PrefabVersion = 4;
        private const string VersionPrefKey = "FarmASU_NewMandiraPrefabVersion";

        private static readonly string[] SolidPropMeshNames =
        {
            "Dairy_Pasteurization_Tanks",
            "FrontRight_Bottling_Counter",
            "Cheese_Pressing_Table",
            "Back_YellowCheese_Rack_Frame",
            "Back_WhiteCheese_Rack_Frame",
            "RightWall_Cheese_Rack_Frame",
            "Porch_CheeseRack_Frame"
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

        [MenuItem("FarmASU/Setup New Mandira Prefab")]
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
                if (logAlways) Debug.LogError($"[MandiraPrefabSync] FBX not found at: {FbxAssetPath}");
                return;
            }

            EnsureFolder(MaterialsFolder);
            EnsureFolder(PrefabFolder);
            EnsureFolder(ConfigFolder);

            ConfigureAtlasImporter(AlbedoAssetPath, 2048);
            ConfigureIconImporter(IconAssetPath, 512);

            Dictionary<string, Material> matMap = BuildUrpMaterials();

            GameObject root = new GameObject("mandira_custom");
            try
            {
                // Object.Instantiate allows reparenting Mandira_Door_Left & Mandira_Door_Right into hinge pivots
                GameObject visual = Object.Instantiate(fbxAsset);
                visual.name = "Visual";
                visual.transform.SetParent(root.transform, false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one;

                // Strictly snap orientation to cardinal axes (0 deg tilt!):
                // UP (+Y): Cupola minus Stone Plinth; FRONT (+Z): Front Sign Plaque minus Back Cheese Rack
                Vector3? stonePos = GetLandmarkCenter(root.transform, visual.transform, "Stone_Plinth_and_Piers");
                Vector3? cupolaPos = GetLandmarkCenter(root.transform, visual.transform, "Cupola_Pyramid_Roof");
                Vector3? signPos = GetLandmarkCenter(root.transform, visual.transform, "Sign_Walnut_Plaque");
                Vector3? backRackPos = GetLandmarkCenter(root.transform, visual.transform, "Back_YellowCheese_Rack_Frame");

                if (stonePos.HasValue && cupolaPos.HasValue && signPos.HasValue && backRackPos.HasValue)
                {
                    Vector3 snappedUp = SnapToCardinalAxis(cupolaPos.Value - stonePos.Value);
                    Vector3 rawFront = signPos.Value - backRackPos.Value;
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

                    if (mr.name == "Stone_Plinth_and_Piers" || mr.name == "Porch_Stone_Curb")
                    {
                        stoneMinY = Mathf.Min(stoneMinY, mr.bounds.min.y);
                    }

                    if (mr.name == "Honey_Cedar_Siding")
                    {
                        if (!hasBodyBounds) { mainBodyBounds = mr.bounds; hasBodyBounds = true; }
                        else mainBodyBounds.Encapsulate(mr.bounds);
                    }
                }

                // Ground stone plinth flush on Y = -0.02f and center main building on X/Z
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

                // Cozy warm interior lights (matched to 1.18x player-proportioned Mandıra)
                AddPointLight(root.transform, "MandiraLight_Front", new Vector3(0f, 4.19f, 2.12f), new Color(1.00f, 0.88f, 0.70f, 1f), 2.3f, 10.0f);
                AddPointLight(root.transform, "MandiraLight_Back", new Vector3(0f, 4.19f, -1.89f), new Color(1.00f, 0.88f, 0.70f, 1f), 2.3f, 10.0f);

                // Cohesive solid floor, smooth entrance step, covered side porch floor, perimeter walls & raised doorway header (2.40m clear headroom!)
                AddBoxCol(root, "FloorCol", new Vector3(0f, 0.11f, 0.07f), new Vector3(7.38f, 0.22f, 9.91f), isTrigger: false);
                AddSlopedRampCollider(root, "EntranceRampCol", width: 2.27f, yTop: 0.22f, zTop: 4.93f, zBottom: 5.81f);

                AddBoxCol(root, "BackWallCol", new Vector3(0f, 3.13f, -4.93f), new Vector3(7.65f, 6.25f, 0.33f), isTrigger: false);
                AddBoxCol(root, "LeftWallCol", new Vector3(-3.73f, 3.13f, 0f), new Vector3(0.33f, 6.25f, 10.01f), isTrigger: false);
                AddBoxCol(root, "RightWallCol", new Vector3(3.73f, 3.13f, 0f), new Vector3(0.33f, 6.25f, 10.01f), isTrigger: false);
                AddBoxCol(root, "FrontWallLeftCol", new Vector3(-2.50f, 3.13f, 4.91f), new Vector3(2.67f, 6.25f, 0.33f), isTrigger: false);
                AddBoxCol(root, "FrontWallRightCol", new Vector3(2.50f, 3.13f, 4.91f), new Vector3(2.67f, 6.25f, 0.33f), isTrigger: false);
                AddBoxCol(root, "FrontHeaderCol", new Vector3(0f, 4.42f, 4.91f), new Vector3(2.48f, 3.60f, 0.33f), isTrigger: false);

                // Side covered porch walkable floor & post colliders derived directly from aligned mesh bounds
                AddBoundBoxColliderFromMesh(root, visual.transform, "Porch_Wooden_Deck", "PorchFloorCol", minHeight: 0.20f, padXZ: 0.04f);

                // Solid colliders for all interior dairy tanks, counters, pressing table & cheese racks (no walking through props!)
                for (int i = 0; i < SolidPropMeshNames.Length; i++)
                {
                    AddBoundBoxColliderFromMesh(root, visual.transform, SolidPropMeshNames[i], $"PropCol_{i}", minHeight: 0.50f, padXZ: 0.02f);
                }

                // Wire smooth HingedDoorInteractable animation on Mandira_Door_Left & Mandira_Door_Right
                var leaves = new List<HingedDoorInteractable.DoorLeaf>();
                TryBuildOpenDoorLeafHinge(root.transform, visual.transform, "Mandira_Door_Left", "Hinge_MandiraDoorLeft", leaves);
                TryBuildOpenDoorLeafHinge(root.transform, visual.transform, "Mandira_Door_Right", "Hinge_MandiraDoorRight", leaves);

                if (leaves.Count > 0)
                {
                    BoxCollider doorBlocker = AddBoxCol(root, "DoorBlocker", new Vector3(0f, 1.42f, 4.91f), new Vector3(2.30f, 2.48f, 0.28f), isTrigger: false);
                    BoxCollider doorTrig = AddBoxCol(root, "DoorInteractTrigger", new Vector3(0f, 1.50f, 5.25f), new Vector3(2.65f, 2.65f, 1.85f), isTrigger: true);
                    HingedDoorInteractable doorCtrl = doorTrig.gameObject.AddComponent<HingedDoorInteractable>();
                    doorCtrl.Configure("Mandıra Kapısını Aç", "Mandıra Kapısını Kapat", leaves.ToArray(), new Collider[] { doorBlocker }, startOpen: false);
                }

                // Interior Dairy Production interaction zone (inside the mandıra, clear of the doorway!)
                GameObject prodZone = new GameObject("MandiraUretimEtkilesim");
                prodZone.transform.SetParent(root.transform, false);
                prodZone.transform.localPosition = new Vector3(0f, 1.55f, -0.35f);
                BoxCollider prodTrig = prodZone.AddComponent<BoxCollider>();
                prodTrig.isTrigger = true;
                prodTrig.size = new Vector3(6.15f, 2.85f, 7.55f);

                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabAssetPath);
                if (savedPrefab == null)
                {
                    Debug.LogError($"[MandiraPrefabSync] Failed to save prefab at {PrefabAssetPath}");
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
                cfg.WorldSize = hasBounds ? combined.size : new Vector3(8.90f, 6.28f, 9.36f);
                EditorUtility.SetDirty(cfg);
                AssetDatabase.SaveAssets();

                Debug.Log($"[MandiraPrefabSync] Built enterable {PrefabAssetPath} (bounds={cfg.WorldSize}, doors={leaves.Count}) and wired {ConfigAssetPath}.");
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

            // 5 Cycles-baked procedural architectural materials
            map["Mat_CedarPlank"] = SaveLitMat(urpLit, "Mat_CedarPlank", Color.white, atlas, 0.0f, 0.34f);
            map["Mat_OakBeam"] = SaveLitMat(urpLit, "Mat_OakBeam", Color.white, atlas, 0.0f, 0.42f);
            map["Mat_TerracottaRoof"] = SaveLitMat(urpLit, "Mat_TerracottaRoof", Color.white, atlas, 0.35f, 0.52f);
            map["Mat_LightStone"] = SaveLitMat(urpLit, "Mat_LightStone", Color.white, atlas, 0.0f, 0.22f);
            map["Mat_WalnutPlaque"] = SaveLitMat(urpLit, "Mat_WalnutPlaque", Color.white, atlas, 0.0f, 0.48f);

            // Solid / metallic / glass dairy materials
            map["Mat_StainlessSteel"] = SaveLitMat(urpLit, "Mat_StainlessSteel", LinearToGamma(0.82f, 0.84f, 0.86f), null, 0.90f, 0.78f);
            map["Mat_YellowCheese"] = SaveLitMat(urpLit, "Mat_YellowCheese", LinearToGamma(0.94f, 0.66f, 0.09f), null, 0.0f, 0.52f);
            map["Mat_Milk"] = SaveLitMat(urpLit, "Mat_Milk", LinearToGamma(0.98f, 0.98f, 0.96f), null, 0.0f, 0.82f);
            map["Mat_RedMilkCan"] = SaveLitMat(urpLit, "Mat_RedMilkCan", LinearToGamma(0.78f, 0.07f, 0.06f), null, 0.15f, 0.74f);
            map["Mat_BlueCap"] = SaveLitMat(urpLit, "Mat_BlueCap", LinearToGamma(0.10f, 0.38f, 0.78f), null, 0.0f, 0.68f);
            map["Mat_CowBlack"] = SaveLitMat(urpLit, "Mat_CowBlack", LinearToGamma(0.08f, 0.08f, 0.09f), null, 0.0f, 0.50f);

            Material signWhite = SaveLitMat(urpLit, "Mat_SignWhite", LinearToGamma(0.96f, 0.96f, 0.95f), null, 0.0f, 0.62f);
            map["Mat_SignWhite"] = signWhite;
            map["Mat_SignWhite.001"] = signWhite;
            map["Mat_SignWhite.002"] = signWhite;

            map["Mat_ClearGlass"] = SaveGlassMat(urpLit, "Mat_ClearGlass", new Color(0.88f, 0.95f, 0.98f, 0.26f), 0.96f);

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
            float thickness = 0.14f;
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

        private static Color LinearToGamma(float r, float g, float b)
        {
            return new Color(Mathf.LinearToGammaSpace(r), Mathf.LinearToGammaSpace(g), Mathf.LinearToGammaSpace(b), 1f);
        }

        private static void EnsureFolder(string assetPath)
        {
            if (Directory.Exists(assetPath)) return;
            Directory.CreateDirectory(assetPath);
            AssetDatabase.Refresh();
        }
    }

    internal sealed class NewMandiraFbxPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if (importedAssets == null) return;
            for (int i = 0; i < importedAssets.Length; i++)
            {
                string path = importedAssets[i];
                if (path != null && path.StartsWith(MandiraPrefabSync.SharedFolder, System.StringComparison.OrdinalIgnoreCase) &&
                    (path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase)))
                {
                    EditorApplication.delayCall += () =>
                    {
                        if (!Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
                            MandiraPrefabSync.BuildAll(logAlways: false);
                    };
                    break;
                }
            }
        }
    }
}
#endif
