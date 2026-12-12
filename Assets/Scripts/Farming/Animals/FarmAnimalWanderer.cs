using System.Collections.Generic;
using UnityEngine;

namespace FarmASU.Farming.Animals
{
    /// <summary>
    /// Cozy ambient movement for 3D farm animals inside their fenced pen or barn stall.
    /// Enforces full-body wall/gate containment (ComputePenetration + OverlapBox), continuous walkable
    /// floor grounding (never sinks under barn floors), and ledge drop-off protection.
    /// </summary>
    public class FarmAnimalWanderer : MonoBehaviour
    {
        public static readonly List<FarmAnimalWanderer> ActiveWanderers = new List<FarmAnimalWanderer>();

        [SerializeField] private float _wanderRadius = 2.0f;
        [SerializeField] private float _moveSpeed = 0.65f;
        [SerializeField] private float _bobAmplitude = 0.04f;
        [SerializeField] private float _bobFrequency = 5.5f;

        private Vector3 _homeWorldPos;
        private Vector3 _targetWorldPos;
        private float _pauseTimer;
        private float _bobPhase;
        private CowProceduralAnimator _cowAnim;
        private ChickenProceduralAnimator _chickenAnim;
        private BoxCollider _bodyBox;
        private Collider[] _selfColliders;
        private Vector3 _bodyHalfExtents = new Vector3(0.42f, 0.58f, 1.05f);
        private float _bodyCenterY = 0.68f;
        private float _groundedY;
        private bool _hasGroundedY;

        private void Awake()
        {
            if (!ActiveWanderers.Contains(this)) ActiveWanderers.Add(this);
        }

        private void OnEnable()
        {
            if (!ActiveWanderers.Contains(this)) ActiveWanderers.Add(this);
        }

        private void OnDestroy()
        {
            ActiveWanderers.Remove(this);
        }

        public void ForceFloorHeight(float worldY)
        {
            _groundedY = worldY;
            _hasGroundedY = true;
        }

        public void Configure(float wanderRadius, float moveSpeed)
        {
            _wanderRadius = Mathf.Max(0.45f, wanderRadius);
            _moveSpeed = Mathf.Max(0.2f, moveSpeed);
        }

        public void ResetHomeToCurrentPosition()
        {
            if (TrySampleWalkableFloorY(transform.position, isInitialSnap: true, out float floorY))
            {
                _groundedY = floorY;
                _hasGroundedY = true;
                transform.position = new Vector3(transform.position.x, _groundedY, transform.position.z);
            }
            _homeWorldPos = transform.position;
            _targetWorldPos = _homeWorldPos;
            _pauseTimer = Random.Range(0.4f, 1.6f);
        }

        private void Start()
        {
            _cowAnim = GetComponent<CowProceduralAnimator>();
            _chickenAnim = GetComponent<ChickenProceduralAnimator>();
            _bodyBox = GetComponent<BoxCollider>();
            _selfColliders = GetComponentsInChildren<Collider>(true);

            CacheBodyMetrics();

            // Immediately snap onto highest walkable floor (e.g. barn wooden floor Y=0.56f) and push clear of any walls!
            if (TrySampleWalkableFloorY(transform.position, isInitialSnap: true, out float floorY))
            {
                _groundedY = floorY;
                _hasGroundedY = true;
                transform.position = new Vector3(transform.position.x, _groundedY, transform.position.z);
            }
            else
            {
                _groundedY = transform.position.y;
                _hasGroundedY = true;
            }

            ResolveWallPenetration(maxIterations: 4);

            // Re-sample floor after wall push-out so hooves stay flush on the floor
            if (TrySampleWalkableFloorY(transform.position, isInitialSnap: true, out float postFloorY))
            {
                _groundedY = postFloorY;
                transform.position = new Vector3(transform.position.x, _groundedY, transform.position.z);
            }

            _homeWorldPos = transform.position;
            _targetWorldPos = _homeWorldPos;
            _pauseTimer = Random.Range(0.4f, 2.2f);
            _bobPhase = Random.Range(0f, Mathf.PI * 2f);
        }

        private void CacheBodyMetrics()
        {
            if (_bodyBox != null)
            {
                Vector3 lossy = transform.lossyScale;
                float sx = Mathf.Abs(lossy.x);
                float sy = Mathf.Abs(lossy.y);
                float sz = Mathf.Abs(lossy.z);
                _bodyHalfExtents = new Vector3(
                    Mathf.Max(0.28f, _bodyBox.size.x * 0.5f * sx),
                    Mathf.Max(0.35f, _bodyBox.size.y * 0.42f * sy),
                    Mathf.Max(0.45f, _bodyBox.size.z * 0.5f * sz));
                _bodyCenterY = Mathf.Max(0.50f, _bodyBox.center.y * sy);
            }
            else
            {
                Renderer[] rends = GetComponentsInChildren<Renderer>(true);
                if (rends.Length > 0)
                {
                    Bounds b = rends[0].bounds;
                    for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                    _bodyHalfExtents = new Vector3(
                        Mathf.Max(0.28f, b.extents.x),
                        Mathf.Max(0.35f, b.extents.y * 0.8f),
                        Mathf.Max(0.45f, b.extents.z));
                    _bodyCenterY = Mathf.Max(0.45f, b.center.y - transform.position.y);
                }
            }
        }

        private void Update()
        {
            // Continuously enforce wall/closed-gate containment so nose, body, and tail NEVER clip outside
            ResolveWallPenetration(maxIterations: 2);

            if (TrySampleWalkableFloorY(transform.position, isInitialSnap: false, out float curFloorY))
            {
                _groundedY = _hasGroundedY ? Mathf.Lerp(_groundedY, curFloorY, Time.deltaTime * 12f) : curFloorY;
                _hasGroundedY = true;
            }

            if (_pauseTimer > 0f)
            {
                _pauseTimer -= Time.deltaTime;
                transform.position = new Vector3(transform.position.x, _groundedY, transform.position.z);
                if (_pauseTimer <= 0f)
                {
                    PickNewTarget();
                }
                return;
            }

            Vector3 currentXZ = new Vector3(transform.position.x, _groundedY, transform.position.z);
            Vector3 toTarget = new Vector3(_targetWorldPos.x - currentXZ.x, 0f, _targetWorldPos.z - currentXZ.z);
            float dist = toTarget.magnitude;

            if (dist < 0.10f)
            {
                _pauseTimer = Random.Range(2.0f, 4.8f);
                transform.position = currentXZ;
                return;
            }

            Vector3 dirWorld = toTarget / dist;
            Quaternion targetRot = Quaternion.LookRotation(dirWorld, Vector3.up);
            Quaternion nextRot = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 4.0f);

            // Step forward only if the animal's FULL body box (head to tail) clears every wall/gate AND stays on walkable floor
            float stepDist = Mathf.Min(dist, _moveSpeed * Time.deltaTime);
            Vector3 nextPos = currentXZ + dirWorld * stepDist;

            // Check look-ahead slightly in front so the cow stops smoothly before touching any wall
            Vector3 probePos = currentXZ + dirWorld * Mathf.Max(stepDist, 0.22f);
            if (!IsPoseClearOfWalls(probePos, nextRot, wallMargin: 0.12f) || !HasSafeFloorAt(probePos, _groundedY))
            {
                _pauseTimer = Random.Range(1.4f, 3.2f);
                _targetWorldPos = currentXZ;
                transform.position = currentXZ;
                return;
            }

            float nextY = _groundedY;
            if (TrySampleWalkableFloorY(nextPos, isInitialSnap: false, out float nextFloorY))
            {
                _groundedY = Mathf.Lerp(_groundedY, nextFloorY, Time.deltaTime * 12f);
                nextY = _groundedY;
            }

            float bobY = 0f;
            bool hasSkeletalAnim = (_cowAnim != null && _cowAnim.HasValidRig) || (_chickenAnim != null && _chickenAnim.HasValidRig);
            if (!hasSkeletalAnim)
            {
                _bobPhase += Time.deltaTime * _bobFrequency;
                bobY = Mathf.Abs(Mathf.Sin(_bobPhase)) * _bobAmplitude;
            }

            transform.position = new Vector3(nextPos.x, nextY + bobY, nextPos.z);
            transform.rotation = nextRot;

            // Final pass: guarantee zero clipping after step + rotation
            ResolveWallPenetration(maxIterations: 2);
        }

        private void PickNewTarget()
        {
            Vector3 cur = new Vector3(transform.position.x, _groundedY, transform.position.z);

            for (int attempt = 0; attempt < 10; attempt++)
            {
                Vector2 rnd = Random.insideUnitCircle * _wanderRadius;
                Vector3 candidate = new Vector3(_homeWorldPos.x + rnd.x, _groundedY, _homeWorldPos.z + rnd.y);
                Vector3 diff = candidate - cur;
                diff.y = 0f;
                float d = diff.magnitude;
                if (d < 0.25f) continue;

                Vector3 dir = diff / d;
                Quaternion candRot = Quaternion.LookRotation(dir, Vector3.up);

                // Validate midpoint AND destination for full-body wall clearance + continuous floor
                Vector3 mid = cur + dir * (d * 0.5f);
                if (IsPoseClearOfWalls(mid, candRot, wallMargin: 0.14f) &&
                    IsPoseClearOfWalls(candidate, candRot, wallMargin: 0.14f) &&
                    HasSafeFloorAt(mid, _groundedY) &&
                    HasSafeFloorAt(candidate, _groundedY))
                {
                    _targetWorldPos = candidate;
                    return;
                }
            }

            // Tight enclosed stall: stay peacefully in place and wait
            _targetWorldPos = cur;
            _pauseTimer = Random.Range(2.2f, 4.8f);
        }

        private bool IsPoseClearOfWalls(Vector3 worldFeetPos, Quaternion worldRot, float wallMargin)
        {
            Vector3 boxCenter = worldFeetPos + Vector3.up * (_bodyCenterY + 0.12f);
            Vector3 half = new Vector3(
                _bodyHalfExtents.x + wallMargin,
                Mathf.Max(0.25f, _bodyHalfExtents.y - 0.10f),
                _bodyHalfExtents.z + wallMargin);

            Collider[] hits = Physics.OverlapBox(boxCenter, half, worldRot, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i];
                if (IsIgnoredWallCollider(col, worldFeetPos.y)) continue;
                return false;
            }
            return true;
        }

        private void ResolveWallPenetration(int maxIterations)
        {
            if (_bodyBox == null) return;

            for (int iter = 0; iter < maxIterations; iter++)
            {
                Vector3 boxCenter = transform.position + Vector3.up * (_bodyCenterY + 0.10f);
                Vector3 half = new Vector3(
                    _bodyHalfExtents.x + 0.10f,
                    Mathf.Max(0.25f, _bodyHalfExtents.y - 0.08f),
                    _bodyHalfExtents.z + 0.10f);

                Collider[] hits = Physics.OverlapBox(boxCenter, half, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
                bool pushedAny = false;

                for (int i = 0; i < hits.Length; i++)
                {
                    Collider col = hits[i];
                    if (IsIgnoredWallCollider(col, transform.position.y)) continue;

                    if (Physics.ComputePenetration(
                            _bodyBox, transform.position, transform.rotation,
                            col, col.transform.position, col.transform.rotation,
                            out Vector3 pushDir, out float pushDist))
                    {
                        pushDir.y = 0f;
                        if (pushDir.sqrMagnitude > 1e-5f && pushDist > 0.001f)
                        {
                            pushDir.Normalize();
                            transform.position += pushDir * (pushDist + 0.02f);
                            pushedAny = true;
                        }
                    }
                }

                if (!pushedAny) break;
            }
        }

        private bool IsIgnoredWallCollider(Collider col, float feetY)
        {
            if (col == null || !col.enabled || col.isTrigger) return true;
            if (col is TerrainCollider) return true;
            if (IsSelfCollider(col)) return true;

            // Ignore flat floor slabs & ramps underneath the animal's hooves
            string n = col.gameObject.name;
            if (n.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Ramp", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            // Also ignore any low flat collider whose top surface is at or below ankle height
            if (col.bounds.max.y <= feetY + 0.25f) return true;

            return false;
        }

        private bool HasSafeFloorAt(Vector3 worldPos, float referenceY)
        {
            if (!TrySampleWalkableFloorY(worldPos, isInitialSnap: false, out float sampledY)) return false;
            // Prevent animals from stepping off elevated barn foundations or sudden drops
            return Mathf.Abs(sampledY - referenceY) <= 0.35f;
        }

        private bool TrySampleWalkableFloorY(Vector3 worldPos, bool isInitialSnap, out float floorY)
        {
            // Priority 1: If over any Animal Barn's raised wooden floor or entrance ramp, use the exact
            // barn floor/ramp surface Y directly so thick FloorCol slabs NEVER get skipped when raycasting!
            var barns = AnimalBarnController.ActiveBarns;
            for (int b = 0; b < barns.Count; b++)
            {
                AnimalBarnController barn = barns[b];
                if (barn != null && barn.isActiveAndEnabled && barn.TryGetBarnWalkableSurfaceY(worldPos, out float barnY))
                {
                    floorY = barnY;
                    return true;
                }
            }

            // During normal walking, cast from low knee height (+0.42m) so chickens NEVER snap up onto overhead
            // coop shelves or other animals' BoxColliders (eliminating the up-and-down bounce bug inside coops!).
            float castHeight = isInitialSnap ? 1.15f : 0.42f;
            float maxStepUp = isInitialSnap ? 0.90f : 0.30f;
            Vector3 origin = new Vector3(worldPos.x, worldPos.y + castHeight, worldPos.z);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, castHeight + 2.5f, ~0, QueryTriggerInteraction.Ignore);

            float bestFloorY = float.MinValue;
            bool found = false;

            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider == null || IsSelfCollider(h.collider)) continue;
                if (h.normal.y < 0.72f) continue;

                // NEVER stand on top of another animal or the player!
                if (h.collider.GetComponentInParent<FarmAnimalWanderer>() != null) continue;
                if (h.collider.CompareTag("Player")) continue;

                // Only accept genuine walkable ground/floor/ramp surfaces (never walls, fences, or overhead nest boxes)
                bool isTerrain = h.collider is TerrainCollider;
                string n = h.collider.gameObject.name;
                bool isFloorOrRamp = n.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     n.IndexOf("Ramp", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isTerrain && !isFloorOrRamp) continue;

                if (h.point.y > worldPos.y + maxStepUp) continue;

                if (h.point.y > bestFloorY)
                {
                    bestFloorY = h.point.y;
                    found = true;
                }
            }

            floorY = found ? bestFloorY : worldPos.y;
            return found;
        }

        private bool IsSelfCollider(Collider col)
        {
            if (_selfColliders == null) return false;
            for (int i = 0; i < _selfColliders.Length; i++)
            {
                if (_selfColliders[i] == col) return true;
            }
            return false;
        }
    }
}
