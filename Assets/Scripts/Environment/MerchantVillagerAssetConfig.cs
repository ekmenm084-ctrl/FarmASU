using UnityEngine;

namespace FarmASU.Environment
{
    /// <summary>
    /// Shared asset configuration referencing the custom 1:1 baked Blender Merchant Villager
    /// ("Köylü Tüccar") prefab and its exact local placement behind the Merchant Shop counter.
    /// Auto-wired by MerchantVillagerPrefabSync at Assets/Resources/Environment/MerchantVillagerAssetConfig.asset.
    /// </summary>
    public class MerchantVillagerAssetConfig : ScriptableObject
    {
        public GameObject VillagerPrefab;
        public Vector3 ShopLocalPosition = new Vector3(0f, 0.25f, 0.42f);
        public Vector3 ShopLocalEuler = Vector3.zero;
        public float ShopLocalScale = 1.08f;
    }
}
