using FarmASU.Core;
using FarmASU.UI;
using UnityEngine;

namespace FarmASU.Farming.Animals
{
    /// <summary>
    /// Cow pasture loop. She grazes outside until milk is ready, walks into the barn
    /// on her own, waits to be milked, then returns to the pasture and starts again.
    /// </summary>
    public class CowBarnAI : MonoBehaviour, IInteractable
    {
        public enum CowState
        {
            OutdoorFree = 0,
            WalkToBarnRamp = 1,
            WaitAtFrontDoor = 2,
            WalkUpRampToAisle = 3,
            WaitForOpenStall = 4,
            WalkToStallApproach = 5,
            EnterOpenStall = 6,
            InsideStall = 7,
            ExitStallToAisle = 8,
            ExitDownRamp = 9
        }

        [SerializeField] private float _walkSpeed = 1.15f;
        [SerializeField] private bool _isSheep = false;

        public bool IsSheep => _isSheep;
        public string DisplayTitle => _isSheep ? "Koyun" : "Holstein İneği";
        public string AnimalNoun => _isSheep ? "Koyun" : "İnek";
        public string FeedDisplayName => _isSheep ? "Koyun Yemi" : "İnek Yemi";
        public string HarvestVerb => _isSheep ? "Kırk" : "Sağ";
        public string ProductDisplayName => _isSheep ? "Yün" : "İnek Sütü";

        public void ConfigureAsSheep()
        {
            _isSheep = true;
            _walkSpeed = 1.25f;
            CowVoice voice = GetComponent<CowVoice>();
            if (voice != null)
            {
                if (Application.isPlaying) Destroy(voice);
                else DestroyImmediate(voice);
            }
        }

        private CowState _state = CowState.OutdoorFree;
        private AnimalBarnController _targetBarn;
        private int _reservedStallIndex = -1;
        private float _stateTimer;
        private float _reminderCooldown;

        private FarmAnimalWanderer _wanderer;
        private CowProceduralAnimator _animator;
        private FarmAnimalPen _milkPen;

        public CowState CurrentState => _state;
        public FarmAnimalPen MilkPen => _milkPen;

        public bool IsInsideBarn
        {
            get
            {
                if (_state == CowState.InsideStall || _state == CowState.WaitForOpenStall ||
                    _state == CowState.WalkToStallApproach || _state == CowState.EnterOpenStall ||
                    _state == CowState.ExitStallToAisle)
                {
                    return true;
                }
                AnimalBarnController barn = _targetBarn ?? AnimalBarnController.FindNearestBarn(transform.position, 14f);
                return barn != null && barn.IsPointInsideBarn(transform.position);
            }
        }

        public bool IsMovingToBarn =>
            _state == CowState.WalkToBarnRamp || _state == CowState.WaitAtFrontDoor ||
            _state == CowState.WalkUpRampToAisle || _state == CowState.WaitForOpenStall ||
            _state == CowState.WalkToStallApproach || _state == CowState.EnterOpenStall;

        public string StatusSummary
        {
            get
            {
                switch (_state)
                {
                    case CowState.WalkToBarnRamp: return "Ahıra doğru yürüyor...";
                    case CowState.WaitAtFrontDoor: return "Ahır kapısının açılmasını bekliyor";
                    case CowState.WalkUpRampToAisle: return "Ahıra giriyor...";
                    case CowState.WaitForOpenStall: return "Açık bölme kapısı bekliyor";
                    case CowState.WalkToStallApproach:
                    case CowState.EnterOpenStall: return "Açık bölmeye giriyor...";
                    case CowState.InsideStall:
                        return _milkPen != null && _milkPen.ReadyCount > 0
                            ? (_isSheep ? "Ahırda, yün kırkılmaya hazır" : "Ahırda, süt sağılmaya hazır")
                            : "Ahır bölmesinde";
                    case CowState.ExitStallToAisle:
                    case CowState.ExitDownRamp: return "Otlak alanına çıkıyor...";
                    default: return _milkPen != null && _milkPen.ProducingCount > 0
                        ? (_isSheep ? "Dışarıda otluyor, yün uzuyor" : "Dışarıda otluyor, süt doluyor")
                        : "Dışarıda otlakta";
                }
            }
        }

        private bool _leaveBarnForPasture;

        public string InteractionPrompt
        {
            get
            {
                if (_milkPen != null && _milkPen.ReadyCount > 0)
                {
                    return $"{AnimalNoun} — Etkileşim ({ProductDisplayName} Hazır)";
                }
                return IsInsideBarn
                    ? $"{AnimalNoun} — Etkileşim (Dışarı Çıkar • {HarvestVerb})"
                    : $"{AnimalNoun} — Etkileşim (Ahıra Gönder • {HarvestVerb})";
            }
        }

        public bool CanInteract(GameObject interactor) => true;

        public void Interact(GameObject interactor)
        {
            CowInteractionMenuUI.OpenFor(this);
        }

        private void Awake()
        {
            _wanderer = GetComponent<FarmAnimalWanderer>();
            _animator = GetComponent<CowProceduralAnimator>();
            _milkPen = GetComponentInChildren<FarmAnimalPen>(true);
            if (!_isSheep && GetComponent<CowVoice>() == null)
            {
                gameObject.AddComponent<CowVoice>();
            }
        }

        private void Start()
        {
            ResolveComponents();

            // Detect if cow was placed directly inside a barn stall
            AnimalBarnController barn = AnimalBarnController.FindNearestBarn(transform.position, 14f);
            if (barn != null && barn.IsPointInsideBarn(transform.position))
            {
                _targetBarn = barn;
                int stallIdx = barn.DetectCurrentStallIndex(transform.position);
                if (stallIdx >= 0)
                {
                    _reservedStallIndex = stallIdx;
                    barn.ClaimStallIfFree(stallIdx, this);
                    _state = CowState.InsideStall;
                    if (_milkPen == null || _milkPen.ReadyCount <= 0)
                    {
                        _leaveBarnForPasture = true;
                    }
                }
            }

            SyncAnimatorGrazingEligibility();
        }

        private void ResolveComponents()
        {
            if (_wanderer == null) _wanderer = GetComponent<FarmAnimalWanderer>();
            if (_animator == null) _animator = GetComponent<CowProceduralAnimator>();
            if (_milkPen == null) _milkPen = GetComponentInChildren<FarmAnimalPen>(true);
        }

        private void OnDestroy()
        {
            if (_targetBarn != null)
            {
                _targetBarn.ReleaseStall(this);
            }
        }

        /// <summary>
        /// Commands an outdoor (or aisle-standing) cow to walk to the nearest Animal Barn and enter an OPEN stall.
        /// </summary>
        public bool CommandSendToBarn()
        {
            ResolveComponents();
            AnimalBarnController barn = AnimalBarnController.FindNearestBarn(transform.position, 80f);
            if (barn == null)
            {
                ToastNotificationUI.Show("Yakında Hayvan Ahırı bulunamadı! Önce bir Hayvan Ahırı yerleştir.", ToastType.Warning);
                return false;
            }

            _targetBarn = barn;
            barn.OpenFrontDoor();
            barn.OpenFirstFreeStallGate();
            SetWanderEnabled(false);
            _animator?.SetAllowOutdoorGrazing(false);

            if (barn.IsPointInsideBarn(transform.position))
            {
                // Already inside the barn aisle -> immediately look for an open stall gate!
                TryEnterAnOpenStallOrWait(showToast: true);
                return true;
            }

            _state = CowState.WalkToBarnRamp;
            _stateTimer = 45f;
            _leaveBarnForPasture = false;
            if (!_isSheep) GetComponent<CowVoice>()?.PlayMoo();
            bool ready = _milkPen != null && _milkPen.ReadyCount > 0;
            ToastNotificationUI.Show(
                ready ? $"{ProductDisplayName} hazır. {AnimalNoun} ahıra giriyor." : $"{AnimalNoun} ahıra doğru yürüyor...",
                ToastType.Info);
            return true;
        }

        /// <summary>
        /// Commands an indoor cow/sheep to leave its stall (only when stall gate & front door are open) and return outside.
        /// </summary>
        public bool CommandExitBarn()
        {
            ResolveComponents();
            if (_targetBarn == null)
            {
                _targetBarn = AnimalBarnController.FindNearestBarn(transform.position, 16f);
            }

            if (_targetBarn == null || !_targetBarn.IsPointInsideBarn(transform.position))
            {
                ReturnToOutdoorFree();
                return true;
            }

            int stallIdx = _reservedStallIndex >= 0 ? _reservedStallIndex : _targetBarn.DetectCurrentStallIndex(transform.position);
            _targetBarn.OpenFrontDoor();
            if (stallIdx >= 0) _targetBarn.OpenStallGate(stallIdx);

            if (stallIdx >= 0 && !_targetBarn.IsStallGateOpen(stallIdx))
            {
                string gen = _isSheep ? "Koyunun" : "İneğin";
                ToastNotificationUI.Show($"{gen} çıkması için önce bölme kapısını aç!", ToastType.Warning);
                return false;
            }

            if (!_targetBarn.IsFrontDoorOpen)
            {
                string gen = _isSheep ? "Koyunun" : "İneğin";
                ToastNotificationUI.Show($"{gen} dışarı çıkması için önce ahırın ana kapısını aç!", ToastType.Warning);
                return false;
            }

            _reservedStallIndex = stallIdx;
            SetWanderEnabled(false);
            _state = stallIdx >= 0 ? CowState.ExitStallToAisle : CowState.ExitDownRamp;
            _stateTimer = 25f;
            ToastNotificationUI.Show($"{AnimalNoun} otlak alanına çıkıyor...", ToastType.Info);
            return true;
        }

        public void TriggerFeedOrMilk(GameObject interactor)
        {
            TriggerMilkOnly();
        }

        public void TriggerFeedOnly()
        {
            string msg = _isSheep
                ? "Koyun yem beklemez. Dışarıda otlayınca yünü uzar."
                : "İnek yem beklemez. Dışarıda otlayınca sütü dolar.";
            ToastNotificationUI.Show(msg, ToastType.Info);
        }

        public void TriggerMilkOnly()
        {
            if (_milkPen == null) _milkPen = GetComponentInChildren<FarmAnimalPen>(true);
            if (_milkPen == null)
            {
                ToastNotificationUI.Show("Bu hayvanda toplama bileşeni bağlı değil.", ToastType.Info);
                return;
            }

            if (_milkPen.ReadyCount > 0)
            {
                var inv = FindAnyObjectByType<FarmASU.Inventory.InventoryController>();
                var storage = FarmASU.Inventory.FarmStorageManager.EnsureInstance();
                if (_milkPen.CollectAllReady(inv, storage) > 0)
                {
                    _leaveBarnForPasture = true;
                }
            }
            else if (_milkPen.HungryCount > 0)
            {
                string msg = _isSheep
                    ? "Koyun henüz kırkılacak kadar yün büyütmedi. Otlaması gerekiyor."
                    : "İnek henüz sağılacak kadar süt biriktirmedi. Otlaması gerekiyor.";
                ToastNotificationUI.Show(msg, ToastType.Info);
            }
            else
            {
                string rem = FarmSoilPlot.FormatRemainingTime(_milkPen.GetShortestRemainingSeconds());
                ToastNotificationUI.Show($"{ProductDisplayName} henüz hazır değil ({rem} kaldı).", ToastType.Info);
            }
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            if (_reminderCooldown > 0f) _reminderCooldown -= Time.deltaTime;
            SyncAnimatorGrazingEligibility();
            RunPastureCycle();

            if (_state == CowState.OutdoorFree || _state == CowState.InsideStall)
            {
                return;
            }

            if (_targetBarn == null || !_targetBarn.isActiveAndEnabled)
            {
                ReturnToOutdoorFree();
                return;
            }

            switch (_state)
            {
                case CowState.WalkToBarnRamp:
                    _stateTimer -= Time.deltaTime;
                    if (MoveToward(_targetBarn.RampBottomWorldPos, _walkSpeed, 0.45f) || _stateTimer <= 0f)
                    {
                        if (_targetBarn.IsFrontDoorOpen)
                        {
                            _state = CowState.WalkUpRampToAisle;
                            _stateTimer = 14f;
                        }
                        else
                        {
                            _targetBarn.OpenFrontDoor();
                            _state = CowState.WaitAtFrontDoor;
                        }
                    }
                    break;

                case CowState.WaitAtFrontDoor:
                    _targetBarn.OpenFrontDoor();
                    FacePoint(_targetBarn.RampTopDoorWorldPos, Time.deltaTime * 4f);
                    if (_targetBarn.IsFrontDoorOpen)
                    {
                        _state = CowState.WalkUpRampToAisle;
                        _stateTimer = 14f;
                    }
                    break;

                case CowState.WalkUpRampToAisle:
                    // If front door gets closed before entering doorway, pause at ramp bottom!
                    if (!_targetBarn.IsFrontDoorOpen && !_targetBarn.IsPointInsideBarn(transform.position))
                    {
                        _targetBarn.OpenFrontDoor();
                        _state = CowState.WaitAtFrontDoor;
                        return;
                    }
                    _stateTimer -= Time.deltaTime;
                    if (MoveToward(_targetBarn.AisleEntryWorldPos, _walkSpeed * 0.92f, 0.38f) || _stateTimer <= 0f)
                    {
                        TryEnterAnOpenStallOrWait(showToast: true);
                    }
                    break;

                case CowState.WaitForOpenStall:
                    _targetBarn.OpenFirstFreeStallGate();
                    if (_targetBarn.TryFindOpenAvailableStall(this, out int openIdx))
                    {
                        _reservedStallIndex = openIdx;
                        _state = CowState.WalkToStallApproach;
                        _stateTimer = 14f;
                    }
                    break;

                case CowState.WalkToStallApproach:
                    // Strict gate check: if player closed this stall gate while cow was walking down aisle, stop & wait!
                    if (!_targetBarn.IsStallGateOpen(_reservedStallIndex))
                    {
                        _targetBarn.OpenStallGate(_reservedStallIndex);
                    }
                    _stateTimer -= Time.deltaTime;
                    Vector3 aislePt = _targetBarn.GetStallAisleApproachWorldPos(_reservedStallIndex);
                    if (MoveToward(aislePt, _walkSpeed * 0.85f, 0.32f) || _stateTimer <= 0f)
                    {
                        if (_targetBarn.IsStallGateOpen(_reservedStallIndex))
                        {
                            _state = CowState.EnterOpenStall;
                            _stateTimer = 12f;
                        }
                        else
                        {
                            _targetBarn.ReleaseStall(this);
                            _reservedStallIndex = -1;
                            TryEnterAnOpenStallOrWait(showToast: true);
                        }
                    }
                    break;

                case CowState.EnterOpenStall:
                    // Never phase through a stall gate if closed before crossing into the stall!
                    Vector3 stallCenter = _targetBarn.GetStallCenterWorldPos(_reservedStallIndex);
                    float distToCenter = Vector2.Distance(
                        new Vector2(transform.position.x, transform.position.z),
                        new Vector2(stallCenter.x, stallCenter.z));
                    if (distToCenter > 1.05f && !_targetBarn.IsStallGateOpen(_reservedStallIndex))
                    {
                        _targetBarn.OpenStallGate(_reservedStallIndex);
                    }

                    _stateTimer -= Time.deltaTime;
                    if (MoveToward(stallCenter, _walkSpeed * 0.78f, 0.28f) || _stateTimer <= 0f)
                    {
                        _state = CowState.InsideStall;
                        SetWanderEnabled(true);
                        _wanderer?.Configure(0.55f, 0.38f);
                        _wanderer?.ResetHomeToCurrentPosition();
                        string readyMsg = _isSheep
                            ? "Koyun ahırda. Yününü kırkabilirsin."
                            : "İnek ahırda. Sütünü sağabilirsin.";
                        ToastNotificationUI.Show(readyMsg, ToastType.Success);
                    }
                    break;

                case CowState.ExitStallToAisle:
                    if (_reservedStallIndex >= 0 && !_targetBarn.IsStallGateOpen(_reservedStallIndex))
                    {
                        _targetBarn.OpenStallGate(_reservedStallIndex);
                    }
                    _stateTimer -= Time.deltaTime;
                    Vector3 exitAisle = _targetBarn.GetStallAisleApproachWorldPos(_reservedStallIndex);
                    if (MoveToward(exitAisle, _walkSpeed * 0.85f, 0.35f) || _stateTimer <= 0f)
                    {
                        _targetBarn.ReleaseStall(this);
                        _reservedStallIndex = -1;
                        _state = CowState.ExitDownRamp;
                        _stateTimer = 18f;
                    }
                    break;

                case CowState.ExitDownRamp:
                    if (!_targetBarn.IsFrontDoorOpen && _targetBarn.IsPointInsideBarn(transform.position))
                    {
                        _targetBarn.OpenFrontDoor();
                    }
                    _stateTimer -= Time.deltaTime;
                    if (MoveToward(_targetBarn.YardOutsideWorldPos, _walkSpeed, 0.45f) || _stateTimer <= 0f)
                    {
                        ReturnToOutdoorFree();
                    }
                    break;
            }
        }

        private void RunPastureCycle()
        {
            ResolveComponents();
            if (_milkPen == null) return;

            if (_state == CowState.OutdoorFree)
            {
                _milkPen.BeginPastureProduction();
                if (_milkPen.ReadyCount > 0 && _reminderCooldown <= 0f && !CommandSendToBarn())
                {
                    _reminderCooldown = 8f;
                }
            }
            else if (_state == CowState.InsideStall && _leaveBarnForPasture && _milkPen.ReadyCount <= 0)
            {
                _leaveBarnForPasture = false;
                CommandExitBarn();
            }
        }

        private void TryEnterAnOpenStallOrWait(bool showToast)
        {
            _targetBarn.OpenFirstFreeStallGate();
            if (_targetBarn.TryFindOpenAvailableStall(this, out int openIdx))
            {
                _reservedStallIndex = openIdx;
                _state = CowState.WalkToStallApproach;
                _stateTimer = 14f;
            }
            else
            {
                _state = CowState.WaitForOpenStall;
                if (showToast && _reminderCooldown <= 0f)
                {
                    string gen = _isSheep ? "Koyunun" : "İneğin";
                    ToastNotificationUI.Show($"Ahırda açık bölme kapısı yok! {gen} bölmeye girmesi için bir bölme kapısını aç.", ToastType.Warning);
                    _reminderCooldown = 6f;
                }
            }
        }

        private void ReturnToOutdoorFree()
        {
            if (_targetBarn != null)
            {
                _targetBarn.ReleaseStall(this);
            }
            _reservedStallIndex = -1;
            _state = CowState.OutdoorFree;
            SetWanderEnabled(true);
            _wanderer?.Configure(2.6f, 0.48f);
            _wanderer?.ResetHomeToCurrentPosition();
            SyncAnimatorGrazingEligibility();
        }

        private void SyncAnimatorGrazingEligibility()
        {
            if (_animator == null) return;
            bool allowGraze = (_state == CowState.OutdoorFree) && !IsInsideBarn;
            _animator.SetAllowOutdoorGrazing(allowGraze);
        }

        private void SetWanderEnabled(bool enabledState)
        {
            if (_wanderer == null) _wanderer = GetComponent<FarmAnimalWanderer>();
            if (_wanderer != null)
            {
                _wanderer.enabled = enabledState;
            }
        }

        private bool MoveToward(Vector3 targetWorldPos, float speed, float arriveDist)
        {
            Vector3 to = targetWorldPos - transform.position;
            Vector3 flat = new Vector3(to.x, 0f, to.z);
            float dist = flat.magnitude;
            if (dist <= arriveDist) return true;

            Vector3 dir = flat / dist;
            float step = Mathf.Min(dist, speed * Time.deltaTime);
            Vector3 next = transform.position + dir * step;

            // Outdoors -> follow real terrain height smoothly; on barn ramp/interior -> track exact barn surface Y!
            if (_targetBarn != null && _targetBarn.TryGetBarnWalkableSurfaceY(next, out float barnSurfaceY))
            {
                next.y = Mathf.Max(barnSurfaceY, Mathf.Lerp(transform.position.y, barnSurfaceY, Time.deltaTime * 14f));
            }
            else if (_state == CowState.WalkToBarnRamp && _targetBarn != null && !_targetBarn.IsPointInsideBarn(next))
            {
                float terrainY = SoilPlotPlacer.SampleGroundHeight(next).y;
                next.y = Mathf.Lerp(transform.position.y, terrainY, Time.deltaTime * 10f);
            }
            else
            {
                next.y = Mathf.Lerp(transform.position.y, targetWorldPos.y, Time.deltaTime * 8f);
            }

            transform.position = next;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir, Vector3.up), Time.deltaTime * 5.5f);
            return false;
        }

        private void FacePoint(Vector3 targetWorldPos, float slerpT)
        {
            Vector3 d = targetWorldPos - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(d.normalized, Vector3.up), slerpT);
        }
    }
}
