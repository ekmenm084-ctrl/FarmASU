using System;
using System.Collections.Generic;
using UnityEngine;

namespace FarmASU.Farming.Animals
{
    /// <summary>
    /// Tracks an Animal Barn ("Hayvan Ahırı"), its front/back doors, and all 6 interior stalls
    /// (StallGateInteract_Sol_1..3 & StallGateInteract_Sag_1..3) so cows sent to the barn only enter
    /// when the front door and a free stall gate are genuinely open.
    /// </summary>
    public class AnimalBarnController : MonoBehaviour
    {
        public static readonly List<AnimalBarnController> ActiveBarns = new List<AnimalBarnController>();

        public sealed class StallSlot
        {
            public string Tag;
            public HingedDoorInteractable GateDoor;
            public Vector3 AisleApproachLocal;
            public Vector3 StallCenterLocal;
            public CowBarnAI Occupant;

            public bool IsGateOpen => GateDoor != null && GateDoor.IsOpen;
            public bool IsOccupied => Occupant != null;
        }

        private HingedDoorInteractable _frontDoor;
        private readonly List<StallSlot> _stalls = new List<StallSlot>();
        private bool _scanned;
        private float _floorLocalTopY = 0.58f;
        private CharacterController _cachedPlayerCC;

        public bool IsFrontDoorOpen => _frontDoor == null || _frontDoor.IsOpen;
        public int StallCount
        {
            get
            {
                EnsureScanned();
                return _stalls.Count;
            }
        }

        public float FloorLocalTopY => _floorLocalTopY;
        public float GetBarnFloorWorldY() => transform.TransformPoint(new Vector3(0f, _floorLocalTopY, 0f)).y;

        public Vector3 RampBottomWorldPos => transform.TransformPoint(new Vector3(0f, 0.05f, 6.75f));
        public Vector3 RampTopDoorWorldPos => transform.TransformPoint(new Vector3(0f, _floorLocalTopY, 4.35f));
        public Vector3 AisleEntryWorldPos => transform.TransformPoint(new Vector3(0f, _floorLocalTopY, 3.15f));
        public Vector3 YardOutsideWorldPos => transform.TransformPoint(new Vector3(0f, 0.05f, 8.20f));

        public static void EnsureAllBarnsRegistered()
        {
            HingedDoorInteractable[] doors = FindObjectsByType<HingedDoorInteractable>(FindObjectsSortMode.None);
            for (int i = 0; i < doors.Length; i++)
            {
                HingedDoorInteractable d = doors[i];
                if (d == null) continue;
                Transform root = d.transform;
                if (root.Find("StallGateInteract_Sol_1") != null || root.Find("StallGateInteract_Sag_1") != null)
                {
                    if (root.GetComponent<AnimalBarnController>() == null)
                    {
                        root.gameObject.AddComponent<AnimalBarnController>();
                    }
                }
            }
        }

        public static AnimalBarnController FindNearestBarn(Vector3 worldPos, float maxRadius = 60f)
        {
            EnsureAllBarnsRegistered();
            AnimalBarnController best = null;
            float bestDistSq = maxRadius * maxRadius;
            for (int i = ActiveBarns.Count - 1; i >= 0; i--)
            {
                AnimalBarnController b = ActiveBarns[i];
                if (b == null || !b.isActiveAndEnabled)
                {
                    ActiveBarns.RemoveAt(i);
                    continue;
                }
                float dSq = (b.transform.position - worldPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = b;
                }
            }
            return best;
        }

        private void OnEnable()
        {
            if (!ActiveBarns.Contains(this)) ActiveBarns.Add(this);
            EnsureScanned();
            EnsureWalkableFloorAndRamp();
        }

        private void Start()
        {
            EnsureScanned();
            EnsureWalkableFloorAndRamp();
        }

        private void LateUpdate()
        {
            KeepPlayerAboveBarnFloor();
            KeepAnimalsAboveBarnFloor();
        }

        private void OnDisable()
        {
            ActiveBarns.Remove(this);
        }

        /// <summary>
        /// Guarantees FloorCol matches or slightly clears the actual wooden plank top (Ahir_Ahsap_Zemin)
        /// and extends solid below terrain, and widens/thickens EntranceRampCol so the player never
        /// sinks under the barn floor or clips through the threshold ramp even on existing prefabs/saves.
        /// </summary>
        private void EnsureWalkableFloorAndRamp()
        {
            float targetFloorTopY = 0.58f;
            Transform floorMesh = FindDeepChild(transform, "Ahir_Ahsap_Zemin");
            if (floorMesh != null)
            {
                Renderer r = floorMesh.GetComponent<Renderer>();
                if (r != null)
                {
                    float measuredTopLocalY = transform.InverseTransformPoint(new Vector3(r.bounds.center.x, r.bounds.max.y, r.bounds.center.z)).y;
                    if (measuredTopLocalY > 0.25f && measuredTopLocalY < 1.50f)
                    {
                        targetFloorTopY = Mathf.Max(targetFloorTopY, measuredTopLocalY + 0.02f);
                    }
                }
            }
            _floorLocalTopY = targetFloorTopY;

            // Keep already-scanned stall/aisle waypoint heights aligned with the actual wooden plank top
            for (int i = 0; i < _stalls.Count; i++)
            {
                Vector3 a = _stalls[i].AisleApproachLocal;
                a.y = _floorLocalTopY;
                _stalls[i].AisleApproachLocal = a;

                Vector3 c = _stalls[i].StallCenterLocal;
                c.y = _floorLocalTopY;
                _stalls[i].StallCenterLocal = c;
            }

            // Upgrade or create FloorCol so it is solid from below terrain (-0.45) up to targetFloorTopY
            Transform floorColTf = transform.Find("FloorCol");
            BoxCollider floorCol = floorColTf != null ? floorColTf.GetComponent<BoxCollider>() : null;
            if (floorCol == null)
            {
                GameObject go = new GameObject("FloorCol");
                go.transform.SetParent(transform, false);
                floorCol = go.AddComponent<BoxCollider>();
            }
            floorCol.isTrigger = false;
            float bottomY = -0.45f;
            float height = targetFloorTopY - bottomY;
            floorCol.center = new Vector3(0f, bottomY + height * 0.5f, 0f);
            floorCol.size = new Vector3(6.36f, height, 9.16f);

            // Upgrade EntranceRampCol to be thick, wide, and anchored into terrain (-0.06) up to targetFloorTopY
            Transform rampTf = transform.Find("EntranceRampCol");
            if (rampTf != null)
            {
                BoxCollider rampCol = rampTf.GetComponent<BoxCollider>();
                if (rampCol != null)
                {
                    Vector3 topPt = new Vector3(0f, targetFloorTopY, 4.35f);
                    Vector3 botPt = new Vector3(0f, -0.06f, 6.28f);
                    Vector3 dir = botPt - topPt;
                    float len = dir.magnitude;
                    Quaternion rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
                    float thickness = 0.45f;
                    rampTf.localPosition = 0.5f * (topPt + botPt) - (rot * Vector3.up) * (thickness * 0.5f);
                    rampTf.localRotation = rot;
                    rampCol.isTrigger = false;
                    rampCol.center = Vector3.zero;
                    rampCol.size = new Vector3(2.84f, thickness, len);
                }
            }
        }

        private void KeepPlayerAboveBarnFloor()
        {
            if (_cachedPlayerCC == null)
            {
                GameObject playerGo = GameObject.FindWithTag("Player");
                if (playerGo != null)
                {
                    _cachedPlayerCC = playerGo.GetComponent<CharacterController>();
                }
            }
            if (_cachedPlayerCC == null || !_cachedPlayerCC.enabled) return;

            Transform pt = _cachedPlayerCC.transform;
            Vector3 lp = transform.InverseTransformPoint(pt.position);
            // Strictly inside barn interior footprint (between walls and inside front/back thresholds)
            if (Mathf.Abs(lp.x) > 3.12f || lp.z < -4.35f || lp.z > 4.35f) return;

            float ccBottomOffset = _cachedPlayerCC.center.y - (_cachedPlayerCC.height * 0.5f) - _cachedPlayerCC.skinWidth;
            float playerFeetWorldY = pt.position.y + ccBottomOffset;
            float barnFloorWorldY = transform.TransformPoint(new Vector3(0f, _floorLocalTopY, 0f)).y;

            // If the player somehow entered below the raised wooden floor, smoothly lift them flush onto the floor
            if (playerFeetWorldY < barnFloorWorldY - 0.12f && playerFeetWorldY > barnFloorWorldY - 1.25f)
            {
                float targetPlayerY = barnFloorWorldY - ccBottomOffset + 0.02f;
                _cachedPlayerCC.enabled = false;
                pt.position = new Vector3(pt.position.x, targetPlayerY, pt.position.z);
                _cachedPlayerCC.enabled = true;
            }
        }

        /// <summary>
        /// Returns the exact walkable wooden floor or entrance ramp surface world Y whenever a point
        /// lies over this barn's raised interior floor or sloped entrance ramp. Prevents cows & sheep
        /// from ever sinking through thick FloorCol onto the terrain beneath.
        /// </summary>
        public bool TryGetBarnWalkableSurfaceY(Vector3 worldPos, out float surfaceWorldY)
        {
            Vector3 lp = transform.InverseTransformPoint(worldPos);

            // Interior wooden floor footprint (matches FloorCol X: +-3.18, Z: +-4.58)
            if (Mathf.Abs(lp.x) <= 3.16f && lp.z >= -4.48f && lp.z <= 4.42f)
            {
                surfaceWorldY = transform.TransformPoint(new Vector3(lp.x, _floorLocalTopY, lp.z)).y;
                return true;
            }

            // Sloped front entrance ramp (X: +-1.48, Z: 4.42..6.30)
            if (Mathf.Abs(lp.x) <= 1.48f && lp.z > 4.42f && lp.z <= 6.32f)
            {
                float t = Mathf.InverseLerp(6.28f, 4.35f, lp.z);
                float rampLocalY = Mathf.Lerp(-0.02f, _floorLocalTopY, t);
                float rampWorldY = transform.TransformPoint(new Vector3(lp.x, rampLocalY, lp.z)).y;
                float terrainY = SoilPlotPlacer.SampleGroundHeight(worldPos).y;
                surfaceWorldY = Mathf.Max(rampWorldY, terrainY);
                return true;
            }

            surfaceWorldY = worldPos.y;
            return false;
        }

        private void KeepAnimalsAboveBarnFloor()
        {
            var wanderers = FarmAnimalWanderer.ActiveWanderers;
            if (wanderers == null || wanderers.Count == 0) return;

            for (int i = wanderers.Count - 1; i >= 0; i--)
            {
                FarmAnimalWanderer w = wanderers[i];
                if (w == null || !w.gameObject.activeInHierarchy) continue;

                Transform at = w.transform;
                Vector3 pos = at.position;
                if (!TryGetBarnWalkableSurfaceY(pos, out float surfaceY)) continue;

                // Lift any cow or sheep whose hooves dipped below the wooden planks or ramp surface
                if (pos.y < surfaceY - 0.02f && pos.y > surfaceY - 1.80f)
                {
                    at.position = new Vector3(pos.x, surfaceY, pos.z);
                    w.ForceFloorHeight(surfaceY);
                }
            }
        }

        private void EnsureScanned()
        {
            if (_scanned) return;
            _scanned = true;

            _frontDoor = GetComponent<HingedDoorInteractable>();
            _stalls.Clear();

            // Permanently disable any legacy BackDoorInteract on existing barn instances
            Transform legacyBackDoor = transform.Find("BackDoorInteract");
            if (legacyBackDoor != null)
            {
                legacyBackDoor.gameObject.SetActive(false);
            }

            string[] sides = { "Sol", "Sag" };
            for (int s = 0; s < sides.Length; s++)
            {
                for (int idx = 1; idx <= 3; idx++)
                {
                    string tag = $"{sides[s]}_{idx}";
                    Transform gateInteract = transform.Find($"StallGateInteract_{tag}");
                    if (gateInteract == null) continue;

                    HingedDoorInteractable gateDoor = gateInteract.GetComponent<HingedDoorInteractable>();
                    if (gateDoor == null) continue;

                    Vector3 gateLocal = gateInteract.localPosition;
                    float sideSign = gateLocal.x >= 0f ? 1f : -1f;

                    // Compute exact stall interior center (between aisle wall +-1.33 and outer wall +-3.15 -> +-2.22)
                    // and stall center Z aligned cleanly inside the stall!
                    float stallCenterZ = gateLocal.z;
                    Transform stallMesh = FindDeepChild(transform, $"{sides[s]}_Hayvan_Bolmesi_{idx}");
                    if (stallMesh != null)
                    {
                        Renderer r = stallMesh.GetComponent<Renderer>();
                        if (r != null)
                        {
                            Vector3 cLocal = transform.InverseTransformPoint(r.bounds.center);
                            stallCenterZ = cLocal.z;
                        }
                    }

                    _stalls.Add(new StallSlot
                    {
                        Tag = tag,
                        GateDoor = gateDoor,
                        AisleApproachLocal = new Vector3(0f, _floorLocalTopY, gateLocal.z),
                        StallCenterLocal = new Vector3(sideSign * 2.20f, _floorLocalTopY, stallCenterZ),
                        Occupant = null
                    });
                }
            }
        }

        public bool IsPointInsideBarn(Vector3 worldPos)
        {
            Vector3 lp = transform.InverseTransformPoint(worldPos);
            return Mathf.Abs(lp.x) < 3.15f && lp.z > -4.45f && lp.z < 4.45f;
        }

        public bool TryFindOpenAvailableStall(CowBarnAI cow, out int stallIndex)
        {
            EnsureScanned();
            stallIndex = -1;
            PruneDeadOccupants();

            // Prefer a stall already reserved by this cow if its gate is open
            for (int i = 0; i < _stalls.Count; i++)
            {
                if (_stalls[i].Occupant == cow && _stalls[i].IsGateOpen)
                {
                    stallIndex = i;
                    return true;
                }
            }

            // Pick the closest free stall whose gate is genuinely OPEN!
            float bestDistSq = float.MaxValue;
            Vector3 cowPos = cow != null ? cow.transform.position : AisleEntryWorldPos;

            for (int i = 0; i < _stalls.Count; i++)
            {
                StallSlot slot = _stalls[i];
                if (slot.IsOccupied) continue;
                if (!slot.IsGateOpen) continue;

                // Also check no stray un-registered cow is physically standing inside that stall
                Vector3 centerWorld = transform.TransformPoint(slot.StallCenterLocal);
                if (HasOtherCowNear(centerWorld, cow, 1.15f)) continue;

                float dSq = (centerWorld - cowPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    stallIndex = i;
                }
            }

            if (stallIndex >= 0)
            {
                ReleaseStall(cow);
                _stalls[stallIndex].Occupant = cow;
                return true;
            }

            return false;
        }

        public void OpenFrontDoor()
        {
            EnsureScanned();
            if (_frontDoor != null) _frontDoor.SetOpen(true);
        }

        public void OpenStallGate(int stallIndex)
        {
            EnsureScanned();
            if (stallIndex < 0 || stallIndex >= _stalls.Count) return;
            if (_stalls[stallIndex].GateDoor != null) _stalls[stallIndex].GateDoor.SetOpen(true);
        }

        public void OpenFirstFreeStallGate()
        {
            EnsureScanned();
            PruneDeadOccupants();
            for (int i = 0; i < _stalls.Count; i++)
            {
                if (_stalls[i].IsOccupied) continue;
                if (_stalls[i].IsGateOpen) return;
            }

            for (int i = 0; i < _stalls.Count; i++)
            {
                if (_stalls[i].IsOccupied) continue;
                if (_stalls[i].GateDoor != null) _stalls[i].GateDoor.SetOpen(true);
                return;
            }
        }

        public bool IsStallGateOpen(int stallIndex)
        {
            EnsureScanned();
            if (stallIndex < 0 || stallIndex >= _stalls.Count) return false;
            return _stalls[stallIndex].IsGateOpen;
        }

        public Vector3 GetStallAisleApproachWorldPos(int stallIndex)
        {
            EnsureScanned();
            if (stallIndex < 0 || stallIndex >= _stalls.Count) return AisleEntryWorldPos;
            return transform.TransformPoint(_stalls[stallIndex].AisleApproachLocal);
        }

        public Vector3 GetStallCenterWorldPos(int stallIndex)
        {
            EnsureScanned();
            if (stallIndex < 0 || stallIndex >= _stalls.Count) return AisleEntryWorldPos;
            return transform.TransformPoint(_stalls[stallIndex].StallCenterLocal);
        }

        public void ReleaseStall(CowBarnAI cow)
        {
            if (cow == null) return;
            for (int i = 0; i < _stalls.Count; i++)
            {
                if (_stalls[i].Occupant == cow)
                {
                    _stalls[i].Occupant = null;
                }
            }
        }

        public int DetectCurrentStallIndex(Vector3 worldPos)
        {
            EnsureScanned();
            for (int i = 0; i < _stalls.Count; i++)
            {
                Vector3 c = transform.TransformPoint(_stalls[i].StallCenterLocal);
                Vector2 a = new Vector2(c.x, c.z);
                Vector2 b = new Vector2(worldPos.x, worldPos.z);
                if (Vector2.Distance(a, b) < 1.35f)
                {
                    return i;
                }
            }
            return -1;
        }

        public void ClaimStallIfFree(int stallIndex, CowBarnAI cow)
        {
            EnsureScanned();
            if (stallIndex < 0 || stallIndex >= _stalls.Count) return;
            if (_stalls[stallIndex].Occupant == null || _stalls[stallIndex].Occupant == cow)
            {
                ReleaseStall(cow);
                _stalls[stallIndex].Occupant = cow;
            }
        }

        private void PruneDeadOccupants()
        {
            for (int i = 0; i < _stalls.Count; i++)
            {
                if (_stalls[i].Occupant == null) _stalls[i].Occupant = null;
            }
        }

        private static bool HasOtherCowNear(Vector3 centerWorld, CowBarnAI self, float radius)
        {
            CowBarnAI[] all = FindObjectsByType<CowBarnAI>(FindObjectsSortMode.None);
            float rSq = radius * radius;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || all[i] == self) continue;
                Vector3 d = all[i].transform.position - centerWorld;
                d.y = 0f;
                if (d.sqrMagnitude < rSq) return true;
            }
            return false;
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
