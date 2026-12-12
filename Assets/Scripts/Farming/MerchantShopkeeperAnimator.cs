using FarmASU.Environment;
using UnityEngine;

namespace FarmASU.Farming
{
    /// <summary>
    /// Drives subtle, lifelike shopkeeper idle animations on the 5-bone rigged Merchant Villager
    /// (Root, Torso, Head, Arm_L, Arm_R) standing behind the Merchant Shop counter:
    /// - Gentle breathing & weight-shift sway
    /// - Smooth head look-at tracking toward nearby players approaching the counter
    /// - Warm hand wave & friendly nod greeting when the player walks up or opens the shop
    /// Also provides EnsureAttachedToShop() so every Merchant Shop (placed via BuildMenuUI,
    /// spawned at world start, loaded from save, or pre-placed in scene) automatically includes the shopkeeper.
    /// </summary>
    public class MerchantShopkeeperAnimator : MonoBehaviour
    {
        public const string ShopkeeperChildName = "MerchantShopkeeper_Villager";
        public const string ConfigResourcePath = "Environment/MerchantVillagerAssetConfig";

        [Header("Idle & Look-At Tuning")]
        [SerializeField] private float _lookAtRange = 8.0f;
        [SerializeField] private float _maxHeadYaw = 36f;
        [SerializeField] private float _maxHeadPitch = 14f;
        [SerializeField] private float _autoGreetRadius = 4.2f;
        [SerializeField] private float _autoGreetCooldown = 18f;

        private Transform _torso;
        private Transform _head;
        private Transform _armL;
        private Transform _armR;

        private Quaternion _torsoBind;
        private Quaternion _headBind;
        private Quaternion _armLBind;
        private Quaternion _armRBind;
        private bool _bonesBound;

        private Transform _playerTf;
        private float _phase;
        private float _curHeadYaw;
        private float _curHeadPitch;
        private float _waveTimer;
        private float _greetCooldownTimer;
        private bool _wasPlayerNear;

        private void Awake()
        {
            _phase = Random.Range(0f, Mathf.PI * 2f);
            BindBones();
        }

        private void Start()
        {
            BindBones();
        }

        private void BindBones()
        {
            if (_bonesBound) return;
            _torso = FindDeepChild(transform, "Torso");
            _head = FindDeepChild(transform, "Head");
            _armL = FindDeepChild(transform, "Arm_L");
            _armR = FindDeepChild(transform, "Arm_R");

            if (_torso != null) _torsoBind = _torso.localRotation;
            if (_head != null) _headBind = _head.localRotation;
            if (_armL != null) _armLBind = _armL.localRotation;
            if (_armR != null) _armRBind = _armR.localRotation;
            _bonesBound = (_torso != null || _head != null || _armL != null || _armR != null);
        }

        public void TriggerGreetingWave()
        {
            _waveTimer = 1.65f;
            _greetCooldownTimer = _autoGreetCooldown;
        }

        private void LateUpdate()
        {
            if (!_bonesBound)
            {
                BindBones();
                if (!_bonesBound) return;
            }

            float dt = Time.deltaTime;
            _phase += dt;
            if (_greetCooldownTimer > 0f) _greetCooldownTimer -= dt;
            if (_waveTimer > 0f) _waveTimer = Mathf.Max(0f, _waveTimer - dt);

            if (_playerTf == null)
            {
                GameObject playerGo = GameObject.FindWithTag("Player");
                if (playerGo != null) _playerTf = playerGo.transform;
            }

            float targetYaw = Mathf.Sin(_phase * 0.42f) * 8f;
            float targetPitch = Mathf.Sin(_phase * 0.29f + 1.1f) * 2.5f;

            if (_playerTf != null)
            {
                Vector3 headOrigin = _head != null ? _head.position : (transform.position + Vector3.up * 1.55f);
                Vector3 toPlayer = (_playerTf.position + Vector3.up * 1.45f) - headOrigin;
                float dist = toPlayer.magnitude;

                bool playerNear = dist <= _autoGreetRadius && Vector3.Dot(transform.forward, toPlayer.normalized) > 0.15f;
                if (playerNear && !_wasPlayerNear && _greetCooldownTimer <= 0f)
                {
                    TriggerGreetingWave();
                }
                _wasPlayerNear = playerNear;

                if (dist <= _lookAtRange && dist > 0.25f)
                {
                    Vector3 localDir = transform.InverseTransformDirection(toPlayer / dist);
                    if (localDir.z > -0.15f)
                    {
                        float yaw = Mathf.Atan2(localDir.x, Mathf.Max(0.15f, localDir.z)) * Mathf.Rad2Deg;
                        float pitch = -Mathf.Asin(Mathf.Clamp(localDir.y, -0.6f, 0.6f)) * Mathf.Rad2Deg;
                        targetYaw = Mathf.Clamp(yaw, -_maxHeadYaw, _maxHeadYaw);
                        targetPitch = Mathf.Clamp(pitch, -_maxHeadPitch, _maxHeadPitch);
                    }
                }
            }

            float smooth = 1f - Mathf.Exp(-5.5f * dt);
            _curHeadYaw = Mathf.Lerp(_curHeadYaw, targetYaw, smooth);
            _curHeadPitch = Mathf.Lerp(_curHeadPitch, targetPitch, smooth);

            // Gentle breathing + warm weight sway
            float breath = Mathf.Sin(_phase * 1.75f);
            float sway = Mathf.Sin(_phase * 0.85f);

            // Friendly nod & arm greeting curve during wave
            float waveEnvelope = 0f;
            float waveOsc = 0f;
            float nodPitch = 0f;
            if (_waveTimer > 0f)
            {
                float progress = 1f - (_waveTimer / 1.65f);
                waveEnvelope = Mathf.Sin(Mathf.Clamp01(progress) * Mathf.PI);
                waveOsc = Mathf.Sin(progress * Mathf.PI * 5.0f) * waveEnvelope;
                nodPitch = Mathf.Sin(Mathf.Clamp01(progress * 2.0f) * Mathf.PI) * 9.0f;
            }

            // Apply world-intuitive bone offsets on top of Blender FBX bind poses
            // Note: Blender Z-up bone axis maps local Y along bone length, local X pitch, local Z roll
            if (_torso != null)
            {
                _torso.localRotation = _torsoBind * Quaternion.Euler(breath * 1.4f, sway * 2.2f, sway * 1.2f);
            }

            if (_head != null)
            {
                _head.localRotation = _headBind * Quaternion.Euler(_curHeadPitch + nodPitch, -_curHeadYaw, sway * 1.0f);
            }

            if (_armL != null)
            {
                float idlePitchL = Mathf.Sin(_phase * 1.15f + 0.4f) * 2.5f;
                float idleRollL = 2.0f + breath * 1.2f;
                _armL.localRotation = _armLBind * Quaternion.Euler(idlePitchL, 0f, idleRollL);
            }

            if (_armR != null)
            {
                // Right arm lifts gently forward/upward to welcome customer, then returns smoothly to rest
                float idlePitchR = Mathf.Sin(_phase * 1.15f + 2.4f) * 2.5f;
                float greetLift = -42f * waveEnvelope;
                float greetSway = 18f * waveEnvelope + 11f * waveOsc;
                _armR.localRotation = _armRBind * Quaternion.Euler(idlePitchR + greetLift, 0f, -2.0f - breath * 1.2f - greetSway);
            }
        }

        /// <summary>
        /// Ensures the custom 1:1 Merchant Villager shopkeeper is spawned inside a Merchant Shop root
        /// right behind the wooden counter facing customers (+Z), along with a soft warm interior fill light.
        /// Safe to call multiple times (idempotent).
        /// </summary>
        public static GameObject EnsureAttachedToShop(GameObject shopRoot)
        {
            if (shopRoot == null) return null;

            Transform existing = shopRoot.transform.Find(ShopkeeperChildName);
            if (existing != null)
            {
                if (existing.GetComponent<MerchantShopkeeperAnimator>() == null)
                {
                    existing.gameObject.AddComponent<MerchantShopkeeperAnimator>();
                }
                return existing.gameObject;
            }

            MerchantVillagerAssetConfig cfg = Resources.Load<MerchantVillagerAssetConfig>(ConfigResourcePath);
            if (cfg == null || cfg.VillagerPrefab == null)
            {
                return null;
            }

            GameObject keeper = Instantiate(cfg.VillagerPrefab, shopRoot.transform, false);
            keeper.name = ShopkeeperChildName;
            keeper.transform.localPosition = cfg.ShopLocalPosition;
            keeper.transform.localRotation = Quaternion.Euler(cfg.ShopLocalEuler);
            keeper.transform.localScale = Vector3.one * Mathf.Max(0.2f, cfg.ShopLocalScale);
            keeper.SetActive(true);

            // Shopkeeper stands inside the shop's own collider, so remove any stray colliders on the visual
            Collider[] cols = keeper.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) Destroy(cols[i]);
            }

            if (keeper.GetComponent<MerchantShopkeeperAnimator>() == null)
            {
                keeper.AddComponent<MerchantShopkeeperAnimator>();
            }

            // Soft warm interior shop lantern glow so the merchant's face & apron stay inviting under the awning
            if (shopRoot.transform.Find("MerchantInteriorFillLight") == null)
            {
                GameObject lightGo = new GameObject("MerchantInteriorFillLight");
                lightGo.transform.SetParent(shopRoot.transform, false);
                lightGo.transform.localPosition = new Vector3(0f, 2.25f, 0.55f);
                Light fill = lightGo.AddComponent<Light>();
                fill.type = LightType.Point;
                fill.color = new Color(1.00f, 0.90f, 0.72f, 1f);
                fill.intensity = 1.85f;
                fill.range = 4.8f;
                fill.shadows = LightShadows.None;
            }

            return keeper;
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
    }
}
