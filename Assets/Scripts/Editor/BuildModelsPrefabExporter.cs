#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using FarmASU.Farming;
using FarmASU.UI;
using FarmASU.Farming.Animals;
using UnityEditor;
using UnityEngine;

namespace FarmASU.Editor
{
    /// <summary>
    /// Converts the imported BuildModels (.obj + textures) into shared .mat and .prefab assets
    /// under Assets/Art/BuildModels/Materials/ and Assets/Prefabs/Buildings/ so the whole team
    /// can drag-and-drop them in Edit Mode and BuildMenuUI references real prefabs.
    /// </summary>
    public static class BuildModelsPrefabExporter
    {
        private const string PrefabsOutputDir = "Assets/Prefabs/Buildings";
        private const string MaterialsOutputDir = "Assets/Art/BuildModels/Materials";
        private const string ManifestAssetPath = "Assets/Resources/BuildModels/manifest.json";

        [Serializable]
        private class ManifestRoot
        {
            public ManifestEntry[] items;
        }

        [Serializable]
        private class ManifestEntry
        {
            public string id;
            public string replaceId;
            public string displayName;
            public int category;
            public int woodCost;
            public int stoneCost;
            public int wheatCost;
            public int goldCost;
            public bool alignToSlope;
            public bool hiddenFromCatalog;
            public float[] worldSize;
            public string modelResourcePath;
            public string iconResourcePath;
            public MaterialEntry[] materials;
            public DoorEntry[] doors;
        }

        [Serializable]
        private class DoorEntry
        {
            public string name;
            public string resourcePath;
            public float[] hingeLocalPos;
            public float[] closedEuler;
            public float[] openEuler;
        }

        [Serializable]
        private class MaterialEntry
        {
            public string matName;
            public string texFile;
            public string texResourcePath;
            public float[] color;
            public float metallic;
            public float smoothness;
        }

        [InitializeOnLoadMethod]
        private static void AutoExportMissingPrefabsOnLoad()
        {
            EditorApplication.delayCall += () =>
            {
                if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (!File.Exists(ManifestAssetPath)) return;

                string barnPrefabFile = $"{PrefabsOutputDir}/animal_barn_custom.prefab";
                string ambarPrefabFile = $"{PrefabsOutputDir}/barn_custom.prefab";
                string coopPrefabFile = $"{PrefabsOutputDir}/chicken_coop_custom.prefab";
                string compostPrefabFile = $"{PrefabsOutputDir}/compost_barrel.prefab";
                GameObject barnCheck = AssetDatabase.LoadAssetAtPath<GameObject>(barnPrefabFile);
                GameObject ambarCheck = AssetDatabase.LoadAssetAtPath<GameObject>(ambarPrefabFile);
                GameObject coopCheck = AssetDatabase.LoadAssetAtPath<GameObject>(coopPrefabFile);
                GameObject compostCheck = AssetDatabase.LoadAssetAtPath<GameObject>(compostPrefabFile);
                bool manifestNewer = !File.Exists(barnPrefabFile) ||
                    File.GetLastWriteTimeUtc(ManifestAssetPath) > File.GetLastWriteTimeUtc(barnPrefabFile);
                Transform rampTr = barnCheck != null ? barnCheck.transform.Find("EntranceRamp") : null;
                bool hasCustomBarnFbx = File.Exists(BarnPrefabSync.FbxAssetPath);
                bool hasCustomAnimalBarnFbx = File.Exists(AnimalBarnPrefabSync.FbxAssetPath);
                bool needsDoorUpgrade = barnCheck == null ||
                    ambarCheck == null ||
                    coopCheck == null ||
                    compostCheck == null ||
                    barnCheck.GetComponent<HingedDoorInteractable>() == null ||
                    (!hasCustomAnimalBarnFbx && (barnCheck.transform.localScale.x < 4.5f || rampTr == null || rampTr.localScale.y > 0.10f)) ||
                    (!hasCustomBarnFbx && (Mathf.Abs(ambarCheck.transform.localScale.x - 1.30f) > 0.05f || ambarCheck.transform.Find("DoorFillTop") != null)) ||
                    coopCheck.transform.localScale.x > 1.05f ||
                    coopCheck.transform.Find("NestBoxEggTrigger") == null ||
                    compostCheck.GetComponent<CompostBarrelInteractable>() == null ||
                    manifestNewer;

                // Export if key prefabs are missing or haven't been upgraded with hinged doors yet
                if (needsDoorUpgrade ||
                    !File.Exists($"{PrefabsOutputDir}/merchant_shop.prefab") ||
                    !File.Exists($"{PrefabsOutputDir}/barn_custom.prefab") ||
                    !File.Exists($"{PrefabsOutputDir}/silo.prefab") ||
                    !File.Exists($"{PrefabsOutputDir}/chicken_coop_custom.prefab"))
                {
                    ExportAllBuildModelPrefabs();
                }
            };
        }

        [MenuItem("FarmASU/Build/Export BuildModels to Shared Prefabs")]
        public static void ExportAllBuildModelPrefabs()
        {
            TextAsset manifestText = AssetDatabase.LoadAssetAtPath<TextAsset>(ManifestAssetPath);
            if (manifestText == null || string.IsNullOrWhiteSpace(manifestText.text))
            {
                Debug.LogWarning("[BuildModelsPrefabExporter] manifest.json not found.");
                return;
            }

            ManifestRoot manifest = JsonUtility.FromJson<ManifestRoot>(manifestText.text);
            if (manifest == null || manifest.items == null) return;

            EnsureFolder("Assets/Prefabs");
            EnsureFolder(PrefabsOutputDir);
            EnsureFolder("Assets/Art");
            EnsureFolder("Assets/Art/BuildModels");
            EnsureFolder(MaterialsOutputDir);

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            Dictionary<string, GameObject> generatedPrefabs = new Dictionary<string, GameObject>();
            Dictionary<string, ManifestEntry> entriesById = new Dictionary<string, ManifestEntry>();
            ManifestEntry barnExteriorEntry = null;
            ManifestEntry barnInteriorEntry = null;

            for (int i = 0; i < manifest.items.Length; i++)
            {
                ManifestEntry entry = manifest.items[i];
                if (entry == null || string.IsNullOrEmpty(entry.id)) continue;
                entriesById[entry.id] = entry;

                if (entry.id == "barn_custom") barnExteriorEntry = entry;
                if (entry.id == "barn_custom_interior") barnInteriorEntry = entry;
            }

            for (int i = 0; i < manifest.items.Length; i++)
            {
                ManifestEntry entry = manifest.items[i];
                if (entry == null || entry.hiddenFromCatalog || entry.id == "barn_custom_interior") continue;

                // Preserve dedicated FBX-baked prefabs built by BarnPrefabSync & AnimalBarnPrefabSync
                if (entry.id == "barn_custom" && File.Exists(BarnPrefabSync.FbxAssetPath))
                {
                    GameObject existingBarn = AssetDatabase.LoadAssetAtPath<GameObject>(BarnPrefabSync.PrefabAssetPath);
                    if (existingBarn == null)
                    {
                        BarnPrefabSync.BuildAll(logAlways: false);
                        existingBarn = AssetDatabase.LoadAssetAtPath<GameObject>(BarnPrefabSync.PrefabAssetPath);
                    }
                    if (existingBarn != null)
                    {
                        generatedPrefabs[entry.id] = existingBarn;
                        continue;
                    }
                }
                else if (entry.id == "animal_barn_custom" && File.Exists(AnimalBarnPrefabSync.FbxAssetPath))
                {
                    GameObject existingAnimalBarn = AssetDatabase.LoadAssetAtPath<GameObject>(AnimalBarnPrefabSync.PrefabAssetPath);
                    if (existingAnimalBarn == null)
                    {
                        AnimalBarnPrefabSync.BuildAll(logAlways: false);
                        existingAnimalBarn = AssetDatabase.LoadAssetAtPath<GameObject>(AnimalBarnPrefabSync.PrefabAssetPath);
                    }
                    if (existingAnimalBarn != null)
                    {
                        generatedPrefabs[entry.id] = existingAnimalBarn;
                        continue;
                    }
                }

                GameObject prefab = CreateSingleModelPrefab(entry, urpLit);
                if (prefab != null) generatedPrefabs[entry.id] = prefab;
            }

            WirePrefabsIntoBuildMenuAsset(generatedPrefabs, entriesById);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[BuildModelsPrefabExporter] Exported {generatedPrefabs.Count} shared prefabs into {PrefabsOutputDir}/");
        }

        private static GameObject CreateSingleModelPrefab(ManifestEntry entry, Shader litShader)
        {
            string objPath = $"Assets/Resources/{entry.modelResourcePath}.obj";
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(objPath);
            if (modelAsset == null)
            {
                Debug.LogWarning($"[BuildModelsPrefabExporter] Model not found at {objPath}");
                return null;
            }

            Material[] mats = BuildOrUpdateMaterials(entry, litShader);

            GameObject root = UnityEngine.Object.Instantiate(modelAsset);
            root.name = entry.id;
            ApplyMaterialsToRenderers(root, mats);

            if (entry.doors != null && entry.doors.Length > 0)
            {
                AttachHingedDoorsToPrefabRoot(root, entry, mats);
            }
            else if (!entry.alignToSlope)
            {
                AddUnrotatedBoundingCollider(root);
            }

            float scaleFactor = GetEnterableScaleFactor(entry.id);
            if (scaleFactor > 1.01f)
            {
                root.transform.localScale = Vector3.one * scaleFactor;
            }

            if (entry.id == "merchant_shop")
            {
                AddTriggerAndStation(root, new Vector3(0f, 1.8f, 0.45f), new Vector3(6.2f, 3.6f, 5.6f), WorldStationKind.MerchantShop);
            }
            else if (entry.id == "watering_trough")
            {
                AddTriggerAndStation(root, new Vector3(0f, 0.7f, 0f), new Vector3(2.4f, 1.6f, 1.6f), WorldStationKind.WaterWell);
            }
            else if (entry.id == "compost_barrel")
            {
                AddBoxCol(root, "CompostInteractTrigger", new Vector3(0f, 0.65f, 0f), new Vector3(1.70f, 1.50f, 1.70f), isTrigger: true);
                if (root.GetComponent<CompostBarrelInteractable>() == null)
                {
                    root.AddComponent<CompostBarrelInteractable>();
                }
            }

            string prefabPath = $"{PrefabsOutputDir}/{entry.id}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static void AttachHingedDoorsToPrefabRoot(GameObject root, ManifestEntry entry, Material[] mats)
        {
            var leaves = new List<HingedDoorInteractable.DoorLeaf>();
            for (int d = 0; d < entry.doors.Length; d++)
            {
                DoorEntry de = entry.doors[d];
                if (de == null || string.IsNullOrEmpty(de.resourcePath)) continue;

                GameObject doorAsset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/{de.resourcePath}.obj");
                if (doorAsset == null) continue;

                GameObject hingeGo = new GameObject($"Hinge_{de.name}");
                hingeGo.transform.SetParent(root.transform, false);
                hingeGo.transform.localPosition = (de.hingeLocalPos != null && de.hingeLocalPos.Length >= 3)
                    ? new Vector3(de.hingeLocalPos[0], de.hingeLocalPos[1], de.hingeLocalPos[2])
                    : Vector3.zero;

                GameObject leafObj = UnityEngine.Object.Instantiate(doorAsset, hingeGo.transform, false);
                leafObj.name = de.name;
                leafObj.transform.localPosition = Vector3.zero;
                ApplyMaterialsToRenderers(leafObj, mats);

                leaves.Add(new HingedDoorInteractable.DoorLeaf
                {
                    Hinge = hingeGo.transform,
                    ClosedEuler = (de.closedEuler != null && de.closedEuler.Length >= 3)
                        ? new Vector3(de.closedEuler[0], de.closedEuler[1], de.closedEuler[2])
                        : Vector3.zero,
                    OpenEuler = (de.openEuler != null && de.openEuler.Length >= 3)
                        ? new Vector3(de.openEuler[0], de.openEuler[1], de.openEuler[2])
                        : new Vector3(0f, 95f, 0f)
                });
            }

            if (leaves.Count == 0) return;

            Material wallMat = (mats != null && mats.Length > 0) ? mats[0] : null;
            Material rampMat = (mats != null && mats.Length > 1) ? mats[1] : wallMat;

            var blockers = new List<Collider>();
            string openPrompt = "Kapıyı Aç";
            string closePrompt = "Kapıyı Kapat";

            if (entry.id == "barn_custom")
            {
                openPrompt = "Ambar Kapısını Aç";
                closePrompt = "Ambar Kapısını Kapat";

                Material barnPlinthMat = (mats != null && mats.Length > 4) ? mats[4] : rampMat;

                // Keep original full-size brown wooden X-doors (1.0x inside 1.3x barn) with wide threshold ramp
                AddBoxCol(root, "FloorCol", new Vector3(0f, 0.14f, 0f), new Vector3(4.96f, 0.28f, 5.10f), false);
                AddBoxCol(root, "BackWallCol", new Vector3(0f, 2.4f, -2.48f), new Vector3(4.96f, 4.8f, 0.24f), false);
                AddBoxCol(root, "LeftWallCol", new Vector3(-2.36f, 2.4f, 0f), new Vector3(0.24f, 4.8f, 5.10f), false);
                AddBoxCol(root, "RightWallCol", new Vector3(2.36f, 2.4f, 0f), new Vector3(0.24f, 4.8f, 5.10f), false);
                AddBoxCol(root, "FrontWallLeftCol", new Vector3(-1.69f, 2.4f, 2.34f), new Vector3(1.58f, 4.8f, 0.24f), false);
                AddBoxCol(root, "FrontWallRightCol", new Vector3(1.69f, 2.4f, 2.34f), new Vector3(1.58f, 4.8f, 0.24f), false);
                AddSlopedRampFromThresholdToGround(root, "EntranceRamp", 1.84f, 0.29f, 2.34f, 3.85f, barnPlinthMat);
                blockers.Add(AddBoxCol(root, "DoorBlocker", new Vector3(0f, 1.35f, 2.34f), new Vector3(1.82f, 2.15f, 0.24f), false));
                AddBoxCol(root, "DoorInteractTrigger", new Vector3(0f, 1.30f, 2.75f), new Vector3(2.20f, 2.20f, 1.60f), true);
            }
            else if (entry.id == "animal_barn_custom")
            {
                openPrompt = "Ahır Kapısını Aç";
                closePrompt = "Ahır Kapısını Kapat";

                ResizeDoorHinge(root, "Hinge_door_back_left", new Vector3(-0.29f, 0.27f, -4.00f), 0.24f);
                ResizeDoorHinge(root, "Hinge_door_back_right", new Vector3(0.29f, 0.27f, -4.00f), 0.24f);
                AddVisualPanel(root, "DoorFillTop", new Vector3(0f, 1.71f, -4.00f), new Vector3(2.44f, 1.66f, 0.16f), wallMat);
                AddVisualPanel(root, "DoorFillLeft", new Vector3(-0.76f, 0.62f, -4.00f), new Vector3(0.94f, 0.56f, 0.16f), wallMat);
                AddVisualPanel(root, "DoorFillRight", new Vector3(0.76f, 0.62f, -4.00f), new Vector3(0.94f, 0.56f, 0.16f), wallMat);

                AddBoxCol(root, "FloorCol", new Vector3(0f, 0.18f, 0f), new Vector3(5.80f, 0.36f, 8.20f), false);
                AddBoxCol(root, "LeftWallCol", new Vector3(-2.85f, 2.6f, 0f), new Vector3(0.26f, 5.2f, 8.20f), false);
                AddBoxCol(root, "RightWallCol", new Vector3(2.85f, 2.6f, 0f), new Vector3(0.26f, 5.2f, 8.20f), false);
                AddBoxCol(root, "FrontWallCol", new Vector3(0f, 2.6f, 4.00f), new Vector3(5.80f, 5.2f, 0.26f), false);
                AddBoxCol(root, "BackWallLeftCol", new Vector3(-1.60f, 2.6f, -4.00f), new Vector3(2.60f, 5.2f, 0.26f), false);
                AddBoxCol(root, "BackWallRightCol", new Vector3(1.60f, 2.6f, -4.00f), new Vector3(2.60f, 5.2f, 0.26f), false);
                AddSlopedRampFromThresholdToGround(root, "EntranceRamp", 0.66f, 0.36f, -4.00f, -5.45f, rampMat);
                blockers.Add(AddBoxCol(root, "DoorBlockerBack", new Vector3(0f, 0.65f, -4.00f), new Vector3(0.62f, 0.60f, 0.24f), false));
                AddBoxCol(root, "DoorInteractTriggerBack", new Vector3(0f, 0.65f, -4.35f), new Vector3(1.20f, 1.00f, 1.30f), true);
            }
            else if (entry.id == "chicken_coop_custom")
            {
                openPrompt = "Kümes Kapısını Aç";
                closePrompt = "Kümes Kapısını Kapat";

                // Original 1.0x coop scale with full-size gate + rear/side nesting box ("folluk kapısı") egg collection
                AddBoxCol(root, "FloorCol", new Vector3(0f, 0.10f, -0.45f), new Vector3(6.80f, 0.20f, 3.20f), false);
                AddBoxCol(root, "BackWallCol", new Vector3(0f, 1.5f, -2.05f), new Vector3(6.80f, 3.0f, 0.22f), false);
                AddBoxCol(root, "LeftWallCol", new Vector3(-3.35f, 1.5f, -0.45f), new Vector3(0.22f, 3.0f, 3.20f), false);
                AddBoxCol(root, "RightWallCol", new Vector3(3.35f, 1.5f, -0.45f), new Vector3(0.22f, 3.0f, 3.20f), false);
                AddBoxCol(root, "FrontLeftCol", new Vector3(-1.35f, 1.5f, 0.82f), new Vector3(4.00f, 3.0f, 0.22f), false);
                AddBoxCol(root, "FrontRightCol", new Vector3(2.85f, 1.5f, 0.82f), new Vector3(1.00f, 3.0f, 0.22f), false);
                blockers.Add(AddBoxCol(root, "DoorBlocker", new Vector3(1.50f, 0.95f, 0.82f), new Vector3(1.64f, 1.85f, 0.22f), false));
                BoxCollider coopDoorTrig = AddBoxCol(root, "DoorInteractTrigger", new Vector3(1.50f, 1.00f, 1.15f), new Vector3(1.66f, 1.90f, 1.12f), true);
                HingedDoorInteractable coopDoorCtrl = coopDoorTrig.gameObject.AddComponent<HingedDoorInteractable>();
                coopDoorCtrl.Configure(openPrompt, closePrompt, leaves.ToArray(), blockers.ToArray(), startOpen: false);

                if (root.GetComponent<ChickenCoopController>() == null)
                {
                    root.AddComponent<ChickenCoopController>();
                }

                GameObject nestGo = new GameObject("NestBoxEggTrigger");
                nestGo.transform.SetParent(root.transform, false);
                nestGo.transform.localPosition = new Vector3(-3.55f, 1.15f, -0.75f);
                BoxCollider nestCol = nestGo.AddComponent<BoxCollider>();
                nestCol.isTrigger = true;
                nestCol.center = Vector3.zero;
                nestCol.size = new Vector3(1.90f, 2.30f, 3.20f);
                nestGo.AddComponent<CoopEggNestInteractable>();
                return;
            }
            else if (entry.id == "fence_gate_wood")
            {
                openPrompt = "Çit Kapısını Aç";
                closePrompt = "Çit Kapısını Kapat";
                AddBoxCol(root, "LeftPostCol", new Vector3(-0.92f, 0.67f, 0f), new Vector3(0.18f, 1.34f, 0.20f), false);
                AddBoxCol(root, "RightPostCol", new Vector3(0.92f, 0.67f, 0f), new Vector3(0.18f, 1.34f, 0.20f), false);
                blockers.Add(AddBoxCol(root, "DoorBlocker", new Vector3(0f, 0.65f, 0f), new Vector3(1.68f, 1.30f, 0.22f), false));
                AddBoxCol(root, "DoorInteractTrigger", new Vector3(0f, 0.8f, 0f), new Vector3(2.4f, 1.8f, 2.2f), true);
            }

            HingedDoorInteractable doorCtrl = root.AddComponent<HingedDoorInteractable>();
            doorCtrl.Configure(openPrompt, closePrompt, leaves.ToArray(), blockers.ToArray(), startOpen: false);
        }

        private static GameObject CreateCombinedBarnPrefab(ManifestEntry extEntry, ManifestEntry intEntry, Shader litShader)
        {
            GameObject extAsset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/{extEntry.modelResourcePath}.obj");
            GameObject intAsset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/{intEntry.modelResourcePath}.obj");
            if (extAsset == null || intAsset == null) return null;

            Material[] extMats = BuildOrUpdateMaterials(extEntry, litShader);
            Material[] intMats = BuildOrUpdateMaterials(intEntry, litShader);

            GameObject root = new GameObject("barn_custom");

            GameObject extObj = UnityEngine.Object.Instantiate(extAsset, root.transform, false);
            extObj.name = "Exterior";
            extObj.transform.localPosition = Vector3.zero;
            ApplyMaterialsToRenderers(extObj, extMats);
            extObj.SetActive(true);

            GameObject intObj = UnityEngine.Object.Instantiate(intAsset, root.transform, false);
            intObj.name = "Interior";
            intObj.transform.localPosition = new Vector3(0f, 0f, -0.10f);
            ApplyMaterialsToRenderers(intObj, intMats);
            intObj.SetActive(false);

            AddBoxCol(root, "FloorCol", new Vector3(0f, 0.14f, 0f), new Vector3(4.96f, 0.28f, 5.10f), false);
            AddBoxCol(root, "BackWallCol", new Vector3(0f, 2.4f, -2.48f), new Vector3(4.96f, 4.8f, 0.24f), false);
            AddBoxCol(root, "LeftWallCol", new Vector3(-2.36f, 2.4f, 0f), new Vector3(0.24f, 4.8f, 5.10f), false);
            AddBoxCol(root, "RightWallCol", new Vector3(2.36f, 2.4f, 0f), new Vector3(0.24f, 4.8f, 5.10f), false);

            BoxCollider frontBlocker = AddBoxCol(root, "FrontDoorCol", new Vector3(0f, 2.4f, 2.52f), new Vector3(4.96f, 4.8f, 0.24f), false);
            AddBoxCol(root, "BarnInteractTrigger", new Vector3(0f, 1.5f, 2.65f), new Vector3(4.6f, 3.0f, 3.4f), true);

            BarnInteractable barn = root.AddComponent<BarnInteractable>();
            barn.Initialize(extObj, intObj, frontBlocker);

            string prefabPath = $"{PrefabsOutputDir}/barn_custom.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static Material[] BuildOrUpdateMaterials(ManifestEntry entry, Shader litShader)
        {
            if (entry.materials == null || entry.materials.Length == 0) return Array.Empty<Material>();

            Material[] result = new Material[entry.materials.Length];
            for (int m = 0; m < entry.materials.Length; m++)
            {
                MaterialEntry ms = entry.materials[m];
                string matPath = $"{MaterialsOutputDir}/{entry.id}_{ms.matName}.mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(litShader);
                    AssetDatabase.CreateAsset(mat, matPath);
                }

                Color col = (ms.color != null && ms.color.Length >= 4)
                    ? new Color(ms.color[0], ms.color[1], ms.color[2], ms.color[3])
                    : Color.white;
                mat.color = col;
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);

                if (!string.IsNullOrEmpty(ms.texResourcePath))
                {
                    Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Resources/{ms.texResourcePath}.png");
                    if (tex != null)
                    {
                        mat.mainTexture = tex;
                        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                    }
                }

                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", ms.metallic);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", ms.smoothness);
                if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
                EditorUtility.SetDirty(mat);
                result[m] = mat;
            }
            return result;
        }

        private static void ApplyMaterialsToRenderers(GameObject root, Material[] builtMats)
        {
            if (builtMats == null || builtMats.Length == 0) return;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
            {
                Renderer r = renderers[rIdx];
                Material[] cur = r.sharedMaterials;
                Material[] next = new Material[cur.Length];
                for (int s = 0; s < cur.Length; s++)
                {
                    Material matched = null;
                    string slotName = cur[s] != null ? cur[s].name : string.Empty;
                    for (int b = 0; b < builtMats.Length; b++)
                    {
                        if (builtMats[b] != null && slotName.StartsWith($"Mat_{b}"))
                        {
                            matched = builtMats[b];
                            break;
                        }
                    }
                    next[s] = matched != null ? matched : builtMats[Mathf.Min(s, builtMats.Length - 1)];
                }
                r.sharedMaterials = next;
            }
        }

        private static void AddUnrotatedBoundingCollider(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);

            BoxCollider bc = root.AddComponent<BoxCollider>();
            bc.center = root.transform.InverseTransformPoint(b.center);
            bc.size = b.size;
        }

        private static void AddTriggerAndStation(GameObject root, Vector3 center, Vector3 size, WorldStationKind kind)
        {
            BoxCollider trigger = root.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = center;
            trigger.size = size;

            WorldStationInteractable st = root.GetComponent<WorldStationInteractable>() ?? root.AddComponent<WorldStationInteractable>();
            st.Configure(kind);
        }

        private static void ResizeDoorHinge(GameObject parent, string hingeName, Vector3 localPos, float uniformScale)
        {
            Transform t = parent.transform.Find(hingeName);
            if (t == null) return;
            t.localPosition = localPos;
            t.localScale = Vector3.one * uniformScale;
        }

        private static void AddVisualPanel(GameObject parent, string name, Vector3 localPos, Vector3 size, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Collider c = go.GetComponent<Collider>();
            if (c != null) UnityEngine.Object.DestroyImmediate(c);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
        }

        private static void AddSlopedRampFromThresholdToGround(GameObject parent, string childName, float width, float yThresh, float zThresh, float zGround, Material mat)
        {
            Vector3 topPt = new Vector3(0f, yThresh, zThresh);
            Vector3 botPt = new Vector3(0f, 0.0f, zGround);
            Vector3 dir = botPt - topPt;
            float length = dir.magnitude;
            if (length < 0.01f) return;

            Quaternion rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            float thickness = 0.08f;
            Vector3 mid = 0.5f * (topPt + botPt) - (rot * Vector3.up) * (thickness * 0.5f);

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = childName;
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = mid;
            go.transform.localRotation = rot;
            go.transform.localScale = new Vector3(width, thickness, length);
            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
        }

        private static float GetEnterableScaleFactor(string itemId)
        {
            if (itemId == "barn_custom") return 1.30f;
            if (itemId == "animal_barn_custom") return 5.0f;
            return 1.0f;
        }

        private static void AddEntranceRampCol(GameObject parent, string childName, Vector3 localPos, Vector3 size, Vector3 localEuler)
        {
            GameObject go = new GameObject(childName);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.center = Vector3.zero;
            bc.size = size;
        }

        private static BoxCollider AddBoxCol(GameObject parent, string childName, Vector3 center, Vector3 size, bool isTrigger)
        {
            GameObject go = new GameObject(childName);
            go.transform.SetParent(parent.transform, false);
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.center = center;
            bc.size = size;
            bc.isTrigger = isTrigger;
            return bc;
        }

        private static void WirePrefabsIntoBuildMenuAsset(
            Dictionary<string, GameObject> prefabs,
            Dictionary<string, ManifestEntry> entries)
        {
            GameObject bmPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/BuildMenuUI.prefab");
            if (bmPrefab == null) return;

            BuildMenuUI bm = bmPrefab.GetComponent<BuildMenuUI>();
            if (bm == null) return;

            SerializedObject so = new SerializedObject(bm);
            SerializedProperty cat = so.FindProperty("_catalog");
            if (cat == null) return;

            foreach (KeyValuePair<string, GameObject> kv in prefabs)
            {
                string id = kv.Key;
                GameObject prefabAsset = kv.Value;
                if (!entries.TryGetValue(id, out ManifestEntry entry) || prefabAsset == null) continue;

                int foundIdx = -1;
                for (int i = 0; i < cat.arraySize; i++)
                {
                    SerializedProperty el = cat.GetArrayElementAtIndex(i);
                    string curId = el.FindPropertyRelative("Id").stringValue;
                    if (curId == id || (!string.IsNullOrEmpty(entry.replaceId) && curId == entry.replaceId))
                    {
                        foundIdx = i;
                        break;
                    }
                }

                if (foundIdx < 0)
                {
                    foundIdx = cat.arraySize;
                    cat.InsertArrayElementAtIndex(foundIdx);
                }

                SerializedProperty targetEl = cat.GetArrayElementAtIndex(foundIdx);
                targetEl.FindPropertyRelative("Id").stringValue = entry.id;
                targetEl.FindPropertyRelative("DisplayName").stringValue = entry.displayName;
                targetEl.FindPropertyRelative("Category").enumValueIndex = entry.category;
                targetEl.FindPropertyRelative("WoodCost").intValue = entry.woodCost;
                targetEl.FindPropertyRelative("StoneCost").intValue = entry.stoneCost;
                targetEl.FindPropertyRelative("WheatCost").intValue = entry.wheatCost;
                targetEl.FindPropertyRelative("GoldCost").intValue = entry.goldCost;
                targetEl.FindPropertyRelative("AlignToSlope").boolValue = entry.alignToSlope;
                if (entry.worldSize != null && entry.worldSize.Length >= 3)
                {
                    targetEl.FindPropertyRelative("WorldSize").vector3Value =
                        new Vector3(entry.worldSize[0], entry.worldSize[1], entry.worldSize[2]) * GetEnterableScaleFactor(entry.id);
                }
                targetEl.FindPropertyRelative("StructurePrefab").objectReferenceValue = prefabAsset;

                Sprite icon = AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Resources/{entry.iconResourcePath}.png");
                if (icon != null)
                {
                    targetEl.FindPropertyRelative("Icon").objectReferenceValue = icon;
                }
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(bmPrefab);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace("\\", "/");
            string name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }
    }
}
#endif
