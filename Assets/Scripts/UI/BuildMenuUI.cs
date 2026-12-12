using System;
using System.Collections.Generic;
using FarmASU.Core;
using FarmASU.Environment;
using FarmASU.Farming;
using FarmASU.Farming.Animals;
using FarmASU.Inventory;
using FarmASU.Player;
using FarmASU.Production;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FarmASU.UI
{
    /// <summary>
    /// Compact bottom-docked Build Mode Menu ("BuildMenuUI") with 5 category tabs
    /// (ÇİTLER, TARLA, YAPILAR, DEKOR, HAYVANLAR), 4 cost-checked build cards,
    /// top floating "Yerleştirme Modu Etkin" hint bar, and live 3D ghost placement ([R] 90° rotate, Left-Click place).
    /// </summary>
    public class BuildMenuUI : MonoBehaviour, IModalUI
    {
        public static BuildMenuUI Instance { get; private set; }

        public string WindowId => "BuildMenu";

        public enum BuildCategory
        {
            Fences = 0,
            Farming = 1,
            Structures = 2,
            Decor = 3,
            Animals = 4
        }

        [Serializable]
        public class BuildItemDef
        {
            public string Id;
            public string DisplayName;
            public BuildCategory Category;
            public Sprite Icon;
            public int WoodCost;
            public int StoneCost;
            public int WheatCost;
            public int GoldCost;
            /// <summary>Item id from inventory required per placement (e.g. soil_untilled). Never skipped in test mode.</summary>
            public string InventoryItemId;
            public int InventoryItemCost;
            public Vector3 WorldSize = new Vector3(2.2f, 1.8f, 2.2f);
            public Color StructureColor = new Color32(168, 92, 62, 255);
            public bool AlignToSlope;
            public GameObject StructurePrefab;
            [NonSerialized] public bool IsUserAddedModel;
            [NonSerialized] public int UnlockLevel = 1;
        }

        [Serializable]
        public class BuildCardRefs
        {
            public Button CardButton;
            public Image CardBackground;
            public TextMeshProUGUI TitleText;
            public Image IconImage;

            public GameObject WoodCostGroup;
            public TextMeshProUGUI WoodCostText;
            public GameObject StoneCostGroup;
            public TextMeshProUGUI StoneCostText;
            public GameObject WheatCostGroup;
            public TextMeshProUGUI WheatCostText;
            public GameObject GoldCostGroup;
            public TextMeshProUGUI GoldCostText;
        }

        [Header("Core References")]
        [SerializeField] private GameObject _menuRoot;
        [SerializeField] private GameObject _placementHintBarRoot;
        [SerializeField] private InventoryController _inventory;

        [Header("Category Tabs")]
        [SerializeField] private Sprite _activeTabSprite;
        [SerializeField] private Sprite _inactiveTabSprite;
        [SerializeField] private Button[] _tabButtons;
        [SerializeField] private Image[] _tabImages;
        [SerializeField] private RectTransform[] _tabRects;

        [Header("4 Visible Build Cards")]
        [SerializeField] private BuildCardRefs[] _cardSlots;

        [Header("Catalog")]
        [SerializeField] private BuildItemDef[] _catalog;

        private readonly List<BuildItemDef> _filteredItems = new List<BuildItemDef>();
        private readonly List<CatalogSlotRefs> _catalogSlots = new List<CatalogSlotRefs>();
        private BuildCategory _activeCategory = BuildCategory.Structures; // YAPILAR default
        private BuildItemDef _selectedBuildItem;
        private GameObject _ghostPreview;
        private Renderer _ghostRenderer;
        private float _placementRotationY;
        private bool _isInitialized;
        private bool _isBuildModeOpen;
        private HotbarController _hotbarRef;

        private GameObject _catalogOverlayRoot;
        private TextMeshProUGUI _catalogTitleText;
        private RectTransform _catalogGridParent;
        private Button _tabCatalogBadgeButton;
        private GameObject _runtimeTemplatesRoot;
        private int _cardScrollOffset;
        private Button _scrollLeftButton;
        private Button _scrollRightButton;
        private Image _scrollLeftBg;
        private Image _scrollRightBg;
        private bool _isBarDragging;
        private bool _barDragDidScroll;
        private float _barDragStartX;
        private int _barDragStartOffset;

        private class CatalogSlotRefs
        {
            public GameObject Root;
            public Button Button;
            public Image Background;
            public Image Icon;
            public TextMeshProUGUI NameText;
            public TextMeshProUGUI CostText;
            public Outline SelectionOutline;
        }

        public bool IsOpen => _isBuildModeOpen || (_menuRoot != null && _menuRoot.activeSelf);
        public bool IsPlacing => _selectedBuildItem != null;
        public bool IsRemoving => _isRemoveMode;
        public bool IsCatalogOpen => _catalogOverlayRoot != null && _catalogOverlayRoot.activeSelf;

        public const string PackedItemPrefix = "packed_";

        private bool _isRemoveMode;
        private bool _openedDirectlyForRemove;
        private GameObject _highlightedTarget;
        private readonly Dictionary<Renderer, Material[]> _savedTargetMaterials = new Dictionary<Renderer, Material[]>();
        private readonly Dictionary<string, ItemDefinition> _packedItemCache = new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase);
        private Material _removeHighlightMat;
        private Button _removeModeButton;
        private GameObject _removeBannerRoot;
        private TextMeshProUGUI _removeBannerText;
        private string _hotbarPackedIdActive;
        private float _ghostBottomYOffset;
        private float _ghostPanelSpan = 2.0f;
        private bool _ghostPanelSpansAlongX = true;
        private Vector3 _ghostLocalCenterXZ = Vector3.zero;
        private bool _isLineDragging;
        private float _lineDragAppliedYaw;
        private Vector3 _dragStartWorldPos;
        private bool _dragHasAnchorEndpoint;
        private Vector3 _dragAnchorEndpoint;
        private bool _lastGhostUsedEndpointSnap;
        private Vector3 _lastGhostAnchorEndpoint;
        private bool _lastGhostUsedGateInlineSnap;
        private float _lastGhostEffectiveYaw;
        private bool _lastGhostIsHorizontalEdge;
        private bool _dragStartIsHorizontalEdge;
        private int _edgeOrientationOverride; // 0 = Auto nearest edge, 1 = Force Horizontal, 2 = Force Vertical
        private readonly List<GameObject> _lineDragGhosts = new List<GameObject>();
        private readonly List<Vector3> _lineDragPositions = new List<Vector3>();

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }

            InitializeIfNeeded();
        }

        private void Start()
        {
            InitializeIfNeeded();
            EnsureFlatStarterWorldAligned();
            EnsureWorldMerchantShopSpawned();
            if (_inventory != null)
            {
                _inventory.OnInventoryUpdated += RefreshCards;
            }

            if (ClockAndGoldHUD.Instance != null)
            {
                ClockAndGoldHUD.Instance.OnGoldChanged += HandleGoldChanged;
            }

            FarmProgressionManager prog = FarmProgressionManager.EnsureInstance();
            if (prog != null)
            {
                prog.OnLevelUp += HandleFarmLevelUp;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            if (_inventory != null)
            {
                _inventory.OnInventoryUpdated -= RefreshCards;
            }

            if (ClockAndGoldHUD.Instance != null)
            {
                ClockAndGoldHUD.Instance.OnGoldChanged -= HandleGoldChanged;
            }

            if (FarmProgressionManager.Instance != null)
            {
                FarmProgressionManager.Instance.OnLevelUp -= HandleFarmLevelUp;
            }

            DestroyGhostPreview();
            if (_runtimeTemplatesRoot != null)
            {
                Destroy(_runtimeTemplatesRoot);
            }
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;

            // Global [X] shortcut to toggle Structure Remove Mode from gameplay or Build Menu
            if (kb != null && kb.xKey.wasPressedThisFrame)
            {
                bool rebinding = (SettingsUI.Instance != null && SettingsUI.Instance.IsWaitingForRebind) ||
                                 (KeybindingsModalUI.Instance != null && KeybindingsModalUI.Instance.IsWaitingForRebind);
                if (!rebinding)
                {
                    if (_isRemoveMode)
                    {
                        ExitRemoveMode(reopenMenu: !_openedDirectlyForRemove);
                        if (_openedDirectlyForRemove)
                        {
                            _openedDirectlyForRemove = false;
                            if (UIManager.Instance != null) UIManager.Instance.CloseModal(this);
                            else Close();
                        }
                        return;
                    }
                    else if (IsOpen)
                    {
                        _openedDirectlyForRemove = false;
                        EnterRemoveMode();
                        return;
                    }
                    else if (UIManager.Instance == null || !UIManager.Instance.IsAnyModalOpen)
                    {
                        _openedDirectlyForRemove = true;
                        if (UIManager.Instance != null) UIManager.Instance.OpenModal(this);
                        else Open();
                        EnterRemoveMode();
                        return;
                    }
                }
            }

            if (!IsOpen)
            {
                UpdateHotbarPackedStructurePlacement();
                return;
            }

            ClearHotbarPackedGhostIfNeeded();

            if (_isRemoveMode)
            {
                UpdateRemoveModeLoop();
                return;
            }

            if (_selectedBuildItem == null)
            {
                UpdateBottomBarHorizontalScroll();
                return;
            }

            UpdateGhostPlacementPosition();

            if (kb != null && kb.rKey.wasPressedThisFrame)
            {
                if (IsPanelFenceItem(_selectedBuildItem.Id) || IsModularFenceGateItem(_selectedBuildItem.Id))
                {
                    _edgeOrientationOverride = (_edgeOrientationOverride + 1) % 3;
                }
                else
                {
                    _placementRotationY = (_placementRotationY + 90f) % 360f;
                    if (_ghostPreview != null)
                    {
                        _ghostPreview.transform.rotation = Quaternion.Euler(0f, _placementRotationY, 0f);
                    }
                }
            }

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.rightButton.wasPressedThisFrame)
                {
                    if (_isLineDragging)
                    {
                        CancelLineDrag();
                        return;
                    }
                    CancelPlacement();
                    return;
                }

                if (IsLineDraggableItem(_selectedBuildItem))
                {
                    if (mouse.leftButton.wasPressedThisFrame)
                    {
                        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
                        BeginLineDrag();
                    }
                    else if (_isLineDragging && mouse.leftButton.isPressed)
                    {
                        UpdateLineDragPreview();
                    }
                    else if (_isLineDragging && mouse.leftButton.wasReleasedThisFrame)
                    {
                        CommitLineDragPlacement();
                    }
                }
                else if (mouse.leftButton.wasPressedThisFrame)
                {
                    if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                    {
                        return;
                    }
                    TryPlaceSelectedStructure();
                }
            }
        }

        private void InitializeIfNeeded()
        {
            if (_isInitialized) return;
            _isInitialized = true;

            if (_inventory == null)
            {
                _inventory = FindAnyObjectByType<InventoryController>();
            }

            _hotbarRef = FindAnyObjectByType<HotbarController>(FindObjectsInactive.Include);

            if (_tabButtons != null)
            {
                for (int i = 0; i < _tabButtons.Length; i++)
                {
                    int catIdx = i;
                    if (_tabButtons[i] != null)
                    {
                        _tabButtons[i].onClick.RemoveAllListeners();
                        _tabButtons[i].onClick.AddListener(() => SelectCategory((BuildCategory)catIdx));
                    }
                }
            }

            if (_cardSlots != null)
            {
                for (int i = 0; i < _cardSlots.Length; i++)
                {
                    int slotIdx = i;
                    if (_cardSlots[i] != null && _cardSlots[i].CardButton != null)
                    {
                        _cardSlots[i].CardButton.onClick.RemoveAllListeners();
                        _cardSlots[i].CardButton.onClick.AddListener(() => SelectBuildCard(slotIdx));
                    }
                }
            }

            LoadExternalBuildModelsFromResources();
            NormalizeModularGridTemplates();
            ApplyPureHayDayGoldEconomy();
            RegisterAllPackedStructureItems();
            EnsureBottomBarScrollArrows();
        }

        public void Open()
        {
            InitializeIfNeeded();

            _isBuildModeOpen = true;
            if (_menuRoot != null) _menuRoot.SetActive(true);
            if (_placementHintBarRoot != null) _placementHintBarRoot.SetActive(_selectedBuildItem != null);

            if (_hotbarRef != null)
            {
                _hotbarRef.gameObject.SetActive(false);
            }

            SelectCategory(_activeCategory);
        }

        public void Close()
        {
            ExitRemoveMode(reopenMenu: false);
            _openedDirectlyForRemove = false;
            _isBuildModeOpen = false;
            CloseCategoryCatalog();
            CancelPlacement();
            if (_menuRoot != null) _menuRoot.SetActive(false);
            if (_placementHintBarRoot != null) _placementHintBarRoot.SetActive(false);

            if (_hotbarRef != null)
            {
                _hotbarRef.gameObject.SetActive(true);
            }
        }

        public void Toggle()
        {
            if (UIManager.Instance != null)
            {
                UIManager.Instance.ToggleModal(this);
            }
            else
            {
                if (IsOpen) Close();
                else Open();
            }
        }

        /// <summary>
        /// Handles [Esc]: cancels active placement first; if not placing, closes Build Menu.
        /// Returns true if consumed.
        /// </summary>
        public bool HandleEscape()
        {
            if (!IsOpen) return false;

            if (IsCatalogOpen)
            {
                CloseCategoryCatalog();
                return true;
            }

            if (_isRemoveMode)
            {
                bool closeAll = _openedDirectlyForRemove;
                ExitRemoveMode(reopenMenu: !closeAll);
                _openedDirectlyForRemove = false;
                if (closeAll)
                {
                    if (UIManager.Instance != null) UIManager.Instance.CloseModal(this);
                    else Close();
                }
                return true;
            }

            if (_selectedBuildItem != null)
            {
                CancelPlacement();
                return true;
            }

            Close();
            return true;
        }

        public void SelectCategory(BuildCategory category)
        {
            _activeCategory = category;
            _cardScrollOffset = 0;

            if (_tabImages != null)
            {
                for (int i = 0; i < _tabImages.Length; i++)
                {
                    bool active = (i == (int)category);
                    if (_tabImages[i] != null)
                    {
                        _tabImages[i].sprite = active ? _activeTabSprite : _inactiveTabSprite;
                        _tabImages[i].color = Color.white;
                    }

                    if (_tabRects != null && i < _tabRects.Length && _tabRects[i] != null)
                    {
                        _tabRects[i].sizeDelta = new Vector2(_tabRects[i].sizeDelta.x, active ? 52f : 44f);
                    }
                }
            }

            RefreshCards();
        }

        private void RefreshCards()
        {
            _filteredItems.Clear();
            if (_catalog != null)
            {
                // First add items backed by real 3D models (or core soil plot), then remaining items
                for (int i = 0; i < _catalog.Length; i++)
                {
                    BuildItemDef it = _catalog[i];
                    if (it != null && it.Category == _activeCategory && (it.StructurePrefab != null || it.Id == "soil_plot"))
                    {
                        _filteredItems.Add(it);
                    }
                }
                for (int i = 0; i < _catalog.Length; i++)
                {
                    BuildItemDef it = _catalog[i];
                    if (it != null && it.Category == _activeCategory && it.StructurePrefab == null && it.Id != "soil_plot")
                    {
                        _filteredItems.Add(it);
                    }
                }

                // Story progression sort: unlocked items first (ascending UnlockLevel, custom Blender models up front),
                // followed by upcoming locked items sorted by UnlockLevel so the player sees what unlocks next!
                _filteredItems.Sort((a, b) =>
                {
                    bool aLocked = !IsBuildItemUnlocked(a);
                    bool bLocked = !IsBuildItemUnlocked(b);
                    int lockCmp = aLocked.CompareTo(bLocked);
                    if (lockCmp != 0) return lockCmp;

                    int lvlCmp = Mathf.Max(1, a.UnlockLevel).CompareTo(Mathf.Max(1, b.UnlockLevel));
                    if (lvlCmp != 0) return lvlCmp;

                    int customCmp = b.IsUserAddedModel.CompareTo(a.IsUserAddedModel);
                    if (customCmp != 0) return customCmp;

                    return a.GoldCost.CompareTo(b.GoldCost);
                });
            }

            if (_cardSlots == null) return;

            int visibleCount = _cardSlots.Length;
            int maxOffset = Mathf.Max(0, _filteredItems.Count - visibleCount);
            _cardScrollOffset = Mathf.Clamp(_cardScrollOffset, 0, maxOffset);

            for (int i = 0; i < visibleCount; i++)
            {
                BuildCardRefs card = _cardSlots[i];
                if (card == null || card.CardButton == null) continue;

                int itemIndex = _cardScrollOffset + i;
                if (itemIndex >= _filteredItems.Count)
                {
                    card.CardButton.gameObject.SetActive(false);
                    continue;
                }

                BuildItemDef def = _filteredItems[itemIndex];
                card.CardButton.gameObject.SetActive(true);

                if (card.TitleText != null) card.TitleText.text = def.DisplayName;
                if (card.IconImage != null)
                {
                    card.IconImage.enabled = def.Icon != null;
                    card.IconImage.sprite = def.Icon;
                }

                bool unlocked = IsBuildItemUnlocked(def);
                bool affordable = unlocked && CanAfford(def);
                bool selected = (_selectedBuildItem == def);

                if (card.IconImage != null)
                {
                    card.IconImage.color = unlocked ? Color.white : new Color32(132, 126, 118, 190);
                }

                if (card.CardBackground != null)
                {
                    if (!unlocked) card.CardBackground.color = new Color32(148, 134, 118, 225);
                    else if (selected) card.CardBackground.color = new Color32(255, 232, 168, 255);
                    else if (!affordable) card.CardBackground.color = new Color32(215, 195, 175, 210);
                    else card.CardBackground.color = Color.white;
                }

                if (!unlocked)
                {
                    SetCostBadge(card.WoodCostGroup, card.WoodCostText, 0, "x{0}", true);
                    SetCostBadge(card.StoneCostGroup, card.StoneCostText, 0, "x{0}", true);
                    SetCostBadge(card.WheatCostGroup, card.WheatCostText, 0, "x{0}", true);
                    if (card.GoldCostGroup != null) card.GoldCostGroup.SetActive(true);
                    if (card.GoldCostText != null)
                    {
                        card.GoldCostText.text = $"Sv.{def.UnlockLevel}";
                        card.GoldCostText.color = new Color32(255, 198, 112, 255);
                    }
                }
                else
                {
                    int invCost = string.IsNullOrEmpty(def.InventoryItemId) ? 0 : def.InventoryItemCost;
                    if (invCost > 0)
                    {
                        SetCostBadge(card.WoodCostGroup, card.WoodCostText, invCost, "x{0}", HasInventoryItem(def.InventoryItemId, invCost));
                        SetCostBadge(card.StoneCostGroup, card.StoneCostText, def.StoneCost, "x{0}", HasResource("stone", def.StoneCost));
                        SetCostBadge(card.WheatCostGroup, card.WheatCostText, def.WheatCost, "x{0}", HasResource("wheat", def.WheatCost));
                        SetCostBadge(card.GoldCostGroup, card.GoldCostText, def.GoldCost, "{0}g", HasGold(def.GoldCost));
                    }
                    else
                    {
                        SetCostBadge(card.WoodCostGroup, card.WoodCostText, def.WoodCost, "x{0}", HasResource("wood", def.WoodCost));
                        SetCostBadge(card.StoneCostGroup, card.StoneCostText, def.StoneCost, "x{0}", HasResource("stone", def.StoneCost));
                        SetCostBadge(card.WheatCostGroup, card.WheatCostText, def.WheatCost, "x{0}", HasResource("wheat", def.WheatCost));
                        SetCostBadge(card.GoldCostGroup, card.GoldCostText, def.GoldCost, "{0}g", HasGold(def.GoldCost));
                    }
                }
            }

            UpdateScrollArrowVisuals();
        }

        public void ScrollBottomBar(int delta)
        {
            if (_cardSlots == null || _cardSlots.Length == 0) return;
            int maxOffset = Mathf.Max(0, _filteredItems.Count - _cardSlots.Length);
            int next = Mathf.Clamp(_cardScrollOffset + delta, 0, maxOffset);
            if (next != _cardScrollOffset)
            {
                _cardScrollOffset = next;
                RefreshCards();
            }
        }

        private void UpdateBottomBarHorizontalScroll()
        {
            if (_menuRoot == null || !_menuRoot.activeInHierarchy) return;
            if (_cardSlots == null || _filteredItems.Count <= _cardSlots.Length) return;

            // 1. Mouse scroll wheel slides smoothly left / right
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.05f)
                {
                    ScrollBottomBar(scrollY > 0f ? -1 : 1);
                }

                // 2. Horizontal drag directly over the bottom build bar
                RectTransform menuRt = _menuRoot.GetComponent<RectTransform>();
                Vector2 mousePos = mouse.position.ReadValue();
                if (mouse.leftButton.wasPressedThisFrame && menuRt != null &&
                    RectTransformUtility.RectangleContainsScreenPoint(menuRt, mousePos))
                {
                    _isBarDragging = true;
                    _barDragDidScroll = false;
                    _barDragStartX = mousePos.x;
                    _barDragStartOffset = _cardScrollOffset;
                }
                else if (_isBarDragging && mouse.leftButton.isPressed)
                {
                    float dx = mousePos.x - _barDragStartX;
                    int stepDelta = Mathf.RoundToInt(-dx / 120f);
                    int maxOffset = Mathf.Max(0, _filteredItems.Count - _cardSlots.Length);
                    int targetOffset = Mathf.Clamp(_barDragStartOffset + stepDelta, 0, maxOffset);
                    if (targetOffset != _cardScrollOffset)
                    {
                        _barDragDidScroll = true;
                        _cardScrollOffset = targetOffset;
                        RefreshCards();
                    }
                }
                else if (_isBarDragging && !mouse.leftButton.isPressed)
                {
                    _isBarDragging = false;
                }
            }

            // 3. Arrow keys (Left / Right) slide smoothly
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftArrowKey.wasPressedThisFrame) ScrollBottomBar(-1);
                else if (kb.rightArrowKey.wasPressedThisFrame) ScrollBottomBar(1);
            }
        }

        private void EnsureBottomBarScrollArrows()
        {
            if (_menuRoot == null || _scrollLeftButton != null) return;

            CreateBarScrollArrow(isRight: false, out _scrollLeftButton, out _scrollLeftBg);
            CreateBarScrollArrow(isRight: true, out _scrollRightButton, out _scrollRightBg);
            UpdateScrollArrowVisuals();
        }

        private void CreateBarScrollArrow(bool isRight, out Button button, out Image bg)
        {
            GameObject arrowGo = new GameObject(isRight ? "ScrollRightArrow" : "ScrollLeftArrow",
                typeof(RectTransform), typeof(Image), typeof(Button));
            arrowGo.transform.SetParent(_menuRoot.transform, false);

            RectTransform rt = arrowGo.GetComponent<RectTransform>();
            rt.anchorMin = isRight ? new Vector2(1f, 0.42f) : new Vector2(0f, 0.42f);
            rt.anchorMax = isRight ? new Vector2(1f, 0.42f) : new Vector2(0f, 0.42f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = isRight ? new Vector2(22f, -6f) : new Vector2(-22f, -6f);
            rt.sizeDelta = new Vector2(36f, 76f);

            bg = arrowGo.GetComponent<Image>();
            bg.color = new Color32(94, 58, 30, 245);
            Outline ol = arrowGo.AddComponent<Outline>();
            ol.effectColor = new Color32(226, 182, 82, 235);
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            GameObject lblGo = new GameObject("Glyph", typeof(RectTransform), typeof(TextMeshProUGUI));
            lblGo.transform.SetParent(arrowGo.transform, false);
            RectTransform lrt = lblGo.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero;
            lrt.offsetMax = Vector2.zero;

            TextMeshProUGUI tmp = lblGo.GetComponent<TextMeshProUGUI>();
            TextMeshProUGUI refTmp = FindAnyObjectByType<TextMeshProUGUI>(FindObjectsInactive.Include);
            if (refTmp != null && refTmp.font != null) tmp.font = refTmp.font;
            tmp.text = isRight ? ">" : "<";
            tmp.fontSize = 24f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = new Color32(255, 240, 200, 255);
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            button = arrowGo.GetComponent<Button>();
            button.targetGraphic = bg;
            int step = isRight ? 1 : -1;
            button.onClick.AddListener(() => ScrollBottomBar(step));
        }

        private void UpdateScrollArrowVisuals()
        {
            if (_scrollLeftButton == null || _scrollRightButton == null) return;
            int visibleCount = _cardSlots != null ? _cardSlots.Length : 4;
            bool needsScroll = _filteredItems.Count > visibleCount;

            _scrollLeftButton.gameObject.SetActive(needsScroll);
            _scrollRightButton.gameObject.SetActive(needsScroll);
            if (!needsScroll) return;

            int maxOffset = Mathf.Max(0, _filteredItems.Count - visibleCount);
            bool canLeft = _cardScrollOffset > 0;
            bool canRight = _cardScrollOffset < maxOffset;

            _scrollLeftButton.interactable = canLeft;
            _scrollRightButton.interactable = canRight;
            if (_scrollLeftBg != null) _scrollLeftBg.color = canLeft ? new Color32(94, 58, 30, 245) : new Color32(72, 54, 40, 140);
            if (_scrollRightBg != null) _scrollRightBg.color = canRight ? new Color32(94, 58, 30, 245) : new Color32(72, 54, 40, 140);
        }

        private static void SetCostBadge(GameObject group, TextMeshProUGUI txt, int cost, string format, bool enough)
        {
            if (group != null) group.SetActive(cost > 0);
            if (txt != null && cost > 0)
            {
                txt.text = string.Format(format, cost);
                txt.color = enough ? UITheme.TextOnDark : new Color32(255, 130, 115, 255);
            }
        }

        private void SelectBuildCard(int slotIndex)
        {
            if (_barDragDidScroll)
            {
                _barDragDidScroll = false;
                return;
            }

            int itemIndex = _cardScrollOffset + slotIndex;
            if (itemIndex < 0 || itemIndex >= _filteredItems.Count) return;

            BuildItemDef clicked = _filteredItems[itemIndex];
            if (_selectedBuildItem == clicked)
            {
                CancelPlacement();
                return;
            }

            SelectBuildItem(clicked);
        }

        private void HandleFarmLevelUp(int newLevel, int newMaxPlots)
        {
            RefreshCards();
            if (IsCatalogOpen) RefreshCatalogGrid();
        }

        private bool IsBuildItemUnlocked(BuildItemDef def)
        {
            if (def == null) return false;
            if (GameTestMode.UnlimitedResources) return true;
            if (HasPackedStructureItem(def.Id)) return true; // Always allow re-placing an already-owned packed item
            int req = Mathf.Max(1, def.UnlockLevel);
            return FarmStoryProgression.IsUnlocked(req);
        }

        private void SelectBuildItem(BuildItemDef item)
        {
            if (item == null) return;

            if (!IsBuildItemUnlocked(item))
            {
                ToastNotificationUI.Show(FarmStoryProgression.FormatLockedToast(item.DisplayName, item.UnlockLevel), ToastType.Warning);
                return;
            }

            if (!CanAfford(item))
            {
                ToastNotificationUI.Show("Yetersiz altın veya envanterde eşya yok!", ToastType.Warning);
                return;
            }

            _selectedBuildItem = item;
            _placementRotationY = 0f;
            _edgeOrientationOverride = 0;

            // Hide bottom card bar during placement so player can walk & look around freely
            if (_menuRoot != null)
            {
                _menuRoot.SetActive(false);
            }

            if (_placementHintBarRoot != null)
            {
                _placementHintBarRoot.SetActive(true);
            }

            CreateGhostPreview(item);
            CloseCategoryCatalog();
            RefreshCards();
            UIManager.Instance?.RefreshInputLockState();
        }

        public void CancelPlacement()
        {
            _selectedBuildItem = null;
            if (_placementHintBarRoot != null)
            {
                _placementHintBarRoot.SetActive(false);
            }

            if (_isBuildModeOpen && _menuRoot != null)
            {
                _menuRoot.SetActive(true);
            }

            DestroyGhostPreview();
            RefreshCards();
            UIManager.Instance?.RefreshInputLockState();
        }

        private void CreateGhostPreview(BuildItemDef def)
        {
            DestroyGhostPreview();

            if (def.StructurePrefab != null)
            {
                _ghostPreview = Instantiate(def.StructurePrefab);
                _ghostPreview.name = $"BuildGhost_{def.Id}";
                _ghostPreview.SetActive(true);
                _ghostPreview.transform.position = Vector3.zero;
                _ghostPreview.transform.rotation = Quaternion.identity;

                Collider[] cols = _ghostPreview.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] != null) Destroy(cols[i]);
                }

                MerchantShopkeeperAnimator[] ghostKeepers = _ghostPreview.GetComponentsInChildren<MerchantShopkeeperAnimator>(true);
                for (int i = 0; i < ghostKeepers.Length; i++)
                {
                    if (ghostKeepers[i] != null) Destroy(ghostKeepers[i]);
                }

                WorldStationInteractable[] ghostStations = _ghostPreview.GetComponentsInChildren<WorldStationInteractable>(true);
                for (int i = 0; i < ghostStations.Length; i++)
                {
                    if (ghostStations[i] != null) Destroy(ghostStations[i]);
                }

                Light[] ghostLights = _ghostPreview.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < ghostLights.Length; i++)
                {
                    if (ghostLights[i] != null) ghostLights[i].enabled = false;
                }

                // Measure exact unrotated bottom lift & panel span so EVERY ghost sits flush ON TOP of ground
                // and multi-post fence panels (wood_fence) chain end-to-end with zero overlap!
                CacheGhostBoundsMetrics(_ghostPreview, def);

                Color tint = CanAfford(def) ? new Color(0.72f, 1.0f, 0.76f, 1.0f) : new Color(1.0f, 0.45f, 0.42f, 1.0f);
                Renderer[] renderers = _ghostPreview.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null) continue;
                    Material[] srcMats = r.sharedMaterials;
                    Material[] instMats = new Material[srcMats.Length];
                    for (int m = 0; m < srcMats.Length; m++)
                    {
                        if (srcMats[m] == null) continue;
                        Material gm = new Material(srcMats[m]);
                        Color baseCol = gm.HasProperty("_BaseColor") ? gm.GetColor("_BaseColor") : gm.color;
                        Color tinted = new Color(baseCol.r * tint.r, baseCol.g * tint.g, baseCol.b * tint.b, 1f);
                        gm.color = tinted;
                        if (gm.HasProperty("_BaseColor")) gm.SetColor("_BaseColor", tinted);
                        instMats[m] = gm;
                    }
                    r.sharedMaterials = instMats;
                }
                return;
            }

            _ghostPreview = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ghostPreview.name = $"BuildGhost_{def.Id}";
            _ghostPreview.transform.localScale = def.WorldSize;
            Collider col = _ghostPreview.GetComponent<Collider>();
            if (col != null) Destroy(col);

            _ghostRenderer = _ghostPreview.GetComponent<Renderer>();
            if (_ghostRenderer != null)
            {
                Color c = CanAfford(def) ? new Color(0.35f, 0.85f, 0.4f, 0.55f) : new Color(0.85f, 0.3f, 0.25f, 0.55f);
                Material mat = new Material(_ghostRenderer.sharedMaterial) { color = c };
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
                _ghostRenderer.sharedMaterial = mat;
            }

            _ghostBottomYOffset = def.WorldSize.y * 0.5f;
            _ghostPanelSpan = Mathf.Max(1.0f, Mathf.Max(def.WorldSize.x, def.WorldSize.z));
            _ghostPanelSpansAlongX = def.WorldSize.x >= def.WorldSize.z;
            _ghostLocalCenterXZ = Vector3.zero;
        }

        private void CacheGhostBoundsMetrics(GameObject ghost, BuildItemDef def)
        {
            _ghostBottomYOffset = 0f;
            _ghostPanelSpan = Mathf.Max(1.0f, Mathf.Max(def.WorldSize.x, def.WorldSize.z));
            _ghostPanelSpansAlongX = def.WorldSize.x >= def.WorldSize.z;
            _ghostLocalCenterXZ = Vector3.zero;

            Renderer[] rends = ghost.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) return;

            bool hasBounds = false;
            Bounds b = default;
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                string rName = r.gameObject.name;
                if (ShouldExcludeFromGroundingBounds(rName)) continue;
                if (!hasBounds)
                {
                    b = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    b.Encapsulate(r.bounds);
                }
            }

            if (!hasBounds)
            {
                b = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++)
                {
                    if (rends[i] != null) b.Encapsulate(rends[i].bounds);
                }
            }

            // Exact bottom lift using building body only so ground-meeting ramps never lift the structure
            _ghostBottomYOffset = -b.min.y;
            _ghostLocalCenterXZ = new Vector3(b.center.x, 0f, b.center.z);
            float sx = b.size.x;
            float sz = b.size.z;
            if (sx > 0.2f || sz > 0.2f)
            {
                _ghostPanelSpan = Mathf.Max(sx, sz);
                _ghostPanelSpansAlongX = sx >= sz;
            }
        }

        private void DestroyGhostPreview()
        {
            CancelLineDrag();
            if (_ghostPreview != null)
            {
                Destroy(_ghostPreview);
                _ghostPreview = null;
                _ghostRenderer = null;
            }
        }

        private static bool IsModularFenceItem(string id)
        {
            // Single vertical posts auto-connect 4-way horizontal wooden rails via ModularFenceNode
            return id == "fence_post_single" || id == "corner_post";
        }

        private static bool IsPanelFenceItem(string id)
        {
            // Pre-built multi-post picket fence panels chain end-to-end by exact panel span (NO extra floating rails!)
            return id == "wood_fence";
        }

        private static bool IsModularFenceGateItem(string id)
        {
            return id == "fence_gate_wood" || id == "fence_gate";
        }

        private static bool IsModularPathItem(string id)
        {
            return id == "stone_path_tile" || id == "stone_path";
        }

        private static bool IsLineDraggableItem(BuildItemDef def)
        {
            if (def == null) return false;
            return def.Id == "soil_plot" || IsModularPathItem(def.Id) || IsModularFenceItem(def.Id) || IsPanelFenceItem(def.Id);
        }

        private Vector3 GetGhostSpanAxisXZ(float yawDegrees)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 axis = _ghostPanelSpansAlongX ? (rot * Vector3.right) : (rot * Vector3.forward);
            axis.y = 0f;
            return axis.sqrMagnitude > 0.001f ? axis.normalized : Vector3.right;
        }

        private Vector3 GetGhostCenterOffsetXZ(float yawDegrees)
        {
            Vector3 offset = Quaternion.Euler(0f, yawDegrees, 0f) * _ghostLocalCenterXZ;
            offset.y = 0f;
            return offset;
        }

        private float GetSnapStepForItem(BuildItemDef def)
        {
            if (def == null) return 0.75f;
            if (def.Id == "soil_plot" || IsModularPathItem(def.Id) || IsModularFenceItem(def.Id) || IsPanelFenceItem(def.Id) || IsModularFenceGateItem(def.Id))
            {
                return WorldSquareGrid.CellSize; // Unified 1.50m world square grid!
            }
            return WorldSquareGrid.HalfCell; // 0.75m half-cell grid for buildings & props
        }

        private Vector3 SnapPositionForItem(
            Vector3 worldPos,
            BuildItemDef def,
            float yawDegrees,
            out bool usedEndpointSnap,
            out Vector3 anchorEndpoint,
            out bool usedGateInlineSnap,
            out float effectiveYawDegrees)
        {
            usedEndpointSnap = false;
            anchorEndpoint = Vector3.zero;
            usedGateInlineSnap = false;
            effectiveYawDegrees = yawDegrees;

            if (def != null)
            {
                // 1) Square Cells (1.50m x 1.50m): Soil Plots & Stone Paths
                if (def.Id == "soil_plot" || IsModularPathItem(def.Id))
                {
                    Vector3 cellPos = WorldSquareGrid.SnapToCellCenter(worldPos);
                    SoilPlotPlacer.SampleGroundPointAndNormal(cellPos, out Vector3 groundedCell, out _);
                    return groundedCell;
                }

                // 2) Square Corners (1.50m cell vertices): Single Fence Posts
                if (IsModularFenceItem(def.Id))
                {
                    Vector3 cornerPos = WorldSquareGrid.SnapToCornerVertex(worldPos);
                    SoilPlotPlacer.SampleGroundPointAndNormal(cornerPos, out Vector3 groundedCorner, out _);
                    return groundedCorner;
                }

                // 3) Square Edges (1.50m borders of every soil/path square): Wood Fences & Fence Gates!
                if (IsPanelFenceItem(def.Id) || IsModularFenceGateItem(def.Id))
                {
                    WorldSquareGrid.SnapToNearestEdge(
                        worldPos,
                        _ghostPanelSpansAlongX,
                        out Vector3 edgeCenter,
                        out float edgeYaw,
                        out bool isHorizEdge,
                        _edgeOrientationOverride);

                    _lastGhostIsHorizontalEdge = isHorizEdge;
                    usedEndpointSnap = true;
                    usedGateInlineSnap = true;
                    effectiveYawDegrees = edgeYaw;

                    Vector3 pivotPos = edgeCenter - GetGhostCenterOffsetXZ(edgeYaw);
                    SoilPlotPlacer.SampleGroundPointAndNormal(pivotPos, out Vector3 groundedEdge, out _);
                    return groundedEdge;
                }
            }

            float step = GetSnapStepForItem(def);
            float sx = Mathf.Round(worldPos.x / step) * step;
            float sz = Mathf.Round(worldPos.z / step) * step;
            SoilPlotPlacer.SampleGroundPointAndNormal(new Vector3(sx, worldPos.y, sz), out Vector3 grounded, out _);
            return grounded;
        }

        private Vector3 SnapPositionForItem(Vector3 worldPos, BuildItemDef def)
        {
            return SnapPositionForItem(worldPos, def, _placementRotationY, out _, out _, out _, out _);
        }

        private void UpdateGhostPlacementPosition()
        {
            if (_ghostPreview == null || _selectedBuildItem == null) return;
            Camera cam = Camera.main;
            if (cam == null) return;

            Mouse mouse = Mouse.current;
            Ray ray = (Cursor.lockState == CursorLockMode.Locked || mouse == null)
                ? cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f))
                : cam.ScreenPointToRay(mouse.position.ReadValue());

            bool allowIndoorFloor = _selectedBuildItem.Id == "farm_cow" || _selectedBuildItem.Id == "farm_chicken" || _selectedBuildItem.Id == "farm_sheep" || _selectedBuildItem.Id == "farm_rooster";
            float maxReach = PlacementReach.GetMaxReachForSize(_selectedBuildItem.WorldSize);
            float minClearance = allowIndoorFloor ? 0f : PlacementReach.GetMinClearanceForSize(_selectedBuildItem.WorldSize);
            Vector3 rawSurfacePt = allowIndoorFloor
                ? RaycastWalkableOrTerrainSurface(ray)
                : RaycastTerrainSurface(ray);
            Vector3 hitPt = PlacementReach.ClampToPlayerRange(rawSurfacePt, minClearance, maxReach, cam.transform.forward);
            Vector3 snapped = SnapPositionForItem(
                hitPt,
                _selectedBuildItem,
                _placementRotationY,
                out _lastGhostUsedEndpointSnap,
                out _lastGhostAnchorEndpoint,
                out _lastGhostUsedGateInlineSnap,
                out _lastGhostEffectiveYaw);

            Vector3 groundPos;
            Vector3 groundNormal;
            if (allowIndoorFloor && TrySampleWalkableFloor(snapped, hitPt.y, out groundPos, out groundNormal))
            {
                // Seated directly on interior barn wooden floor / stall surface
            }
            else
            {
                SoilPlotPlacer.SampleGroundPointAndNormal(snapped, out groundPos, out groundNormal);
            }

            bool alignToSlope = _selectedBuildItem.AlignToSlope || _selectedBuildItem.Id == "soil_plot" || IsModularPathItem(_selectedBuildItem.Id);
            bool usesEdgeYaw = IsPanelFenceItem(_selectedBuildItem.Id) || IsModularFenceGateItem(_selectedBuildItem.Id);
            float activeYaw = usesEdgeYaw ? _lastGhostEffectiveYaw : _placementRotationY;
            Quaternion targetRot = alignToSlope
                ? SoilPlotPlacer.AlignRotationToSurface(groundNormal, activeYaw)
                : Quaternion.Euler(0f, activeYaw, 0f);

            Vector3 upAxis = alignToSlope ? groundNormal : Vector3.up;
            _ghostPreview.transform.position = groundPos + upAxis * _ghostBottomYOffset;
            _ghostPreview.transform.rotation = targetRot;

            if (_placementHintBarRoot != null && !_isLineDragging && usesEdgeYaw)
            {
                TextMeshProUGUI hintTmp = _placementHintBarRoot.GetComponentInChildren<TextMeshProUGUI>(true);
                if (hintTmp != null)
                {
                    string modeTag = _edgeOrientationOverride == 0 ? "Oto Kenar" : (_edgeOrientationOverride == 1 ? "Yatay Kilit" : "Dikey Kilit");
                    if (IsModularFenceGateItem(_selectedBuildItem.Id))
                    {
                        Vector3 vc = groundPos + GetGhostCenterOffsetXZ(activeYaw);
                        bool willCarve = FenceSegmentEndpoints.IsDuplicateSegment(vc, GetGhostSpanAxisXZ(activeYaw), isGateCandidate: false)
                                      && !FenceSegmentEndpoints.IsDuplicateSegment(vc, GetGhostSpanAxisXZ(activeYaw), isGateCandidate: true);
                        hintTmp.text = willCarve
                            ? $"Çit Kapısı (Bu Çitte Kapı Açılacak • {modeTag})  •  [Sol Tık] Yerleştir  •  [R] Yön  •  [Sağ Tık] İptal"
                            : $"Çit Kapısı ({modeTag})  •  Kare Kenarına veya Çit Üstüne Koy  •  [R] Yön  •  [Sağ Tık] İptal";
                    }
                    else
                    {
                        hintTmp.text = $"Ahşap Çit ({modeTag})  •  [Sol Tık Sürükle] Kare Kenarı Boyunca Çek  •  [R] Yön  •  [Sağ Tık] İptal";
                    }
                }
            }

            bool placementOk = CanAfford(_selectedBuildItem)
                && PlacementReach.IsWithinRange(groundPos, maxReach)
                && !IsSelectedPlacementBlocked(groundPos, activeYaw);
            if (_ghostRenderer != null && _ghostRenderer.sharedMaterial != null)
            {
                Color c = placementOk ? new Color(0.35f, 0.85f, 0.4f, 0.55f) : new Color(0.85f, 0.3f, 0.25f, 0.55f);
                _ghostRenderer.sharedMaterial.color = c;
                if (_ghostRenderer.sharedMaterial.HasProperty("_BaseColor"))
                {
                    _ghostRenderer.sharedMaterial.SetColor("_BaseColor", c);
                }
            }
        }

        private bool IsSelectedPlacementBlocked(Vector3 groundedGridPos, float? yawOverride = null)
        {
            if (_selectedBuildItem == null) return true;

            float activeYawForBounds = yawOverride ?? _lastGhostEffectiveYaw;
            if (IsFootprintBlockedByLockedZone(groundedGridPos, _selectedBuildItem, activeYawForBounds, out _))
            {
                return true;
            }

            if (_selectedBuildItem.Id == "soil_plot")
            {
                return SoilPlotPlacer.IsPlacementBlocked(groundedGridPos);
            }

            if (IsModularPathItem(_selectedBuildItem.Id))
            {
                return ModularGridOccupant.IsCellOccupied(ModularGridLayer.Path, groundedGridPos);
            }

            if (IsModularFenceItem(_selectedBuildItem.Id))
            {
                return ModularGridOccupant.IsCellOccupied(ModularGridLayer.Fence, groundedGridPos);
            }

            if (IsPanelFenceItem(_selectedBuildItem.Id) || IsModularFenceGateItem(_selectedBuildItem.Id))
            {
                // Allow 90-degree corners, fence-to-gate joins, AND placing a gate directly onto an existing fence edge!
                bool isGate = IsModularFenceGateItem(_selectedBuildItem.Id);
                float activeYaw = yawOverride ?? _lastGhostEffectiveYaw;
                Vector3 visualCenter = groundedGridPos + GetGhostCenterOffsetXZ(activeYaw);
                return FenceSegmentEndpoints.IsDuplicateSegment(visualCenter, GetGhostSpanAxisXZ(activeYaw), isGateCandidate: isGate);
            }

            return false;
        }

        /// <summary>
        /// Checks whether ANY part of the building's rotated XZ footprint (center, 4 corners, 4 edge midpoints)
        /// touches or crosses into a locked expansion zone. Guarantees structures can NEVER overflow past the red boundary.
        /// </summary>
        private bool IsFootprintBlockedByLockedZone(Vector3 pos, BuildItemDef item, float yawDegrees, out LandExpansionZoneDef lockedZone)
        {
            if (LandExpansionManager.IsPositionBlockedByLockedZone(pos, out lockedZone))
            {
                return true;
            }

            if (item == null) return false;

            float halfX = Mathf.Max(0.45f, item.WorldSize.x * 0.5f);
            float halfZ = Mathf.Max(0.45f, item.WorldSize.z * 0.5f);

            // If we have a live ghost preview for this item, use its real mesh renderer bounds
            // so wide roofs, porches, or custom Blender models never poke over the red line.
            if (_ghostPreview != null && _ghostPreview.activeInHierarchy && _selectedBuildItem == item)
            {
                Renderer[] renderers = _ghostPreview.GetComponentsInChildren<Renderer>(false);
                if (renderers != null && renderers.Length > 0)
                {
                    Bounds b = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++)
                    {
                        if (renderers[i] != null) b.Encapsulate(renderers[i].bounds);
                    }

                    // Translate ghost bounds to the tested world position
                    Vector3 delta = pos - _ghostPreview.transform.position;
                    float minX = b.min.x + delta.x - 0.12f;
                    float maxX = b.max.x + delta.x + 0.12f;
                    float minZ = b.min.z + delta.z - 0.12f;
                    float maxZ = b.max.z + delta.z + 0.12f;
                    float midX = (minX + maxX) * 0.5f;
                    float midZ = (minZ + maxZ) * 0.5f;

                    Vector3[] worldSamples =
                    {
                        new Vector3(minX, pos.y, minZ),
                        new Vector3(maxX, pos.y, minZ),
                        new Vector3(maxX, pos.y, maxZ),
                        new Vector3(minX, pos.y, maxZ),
                        new Vector3(midX, pos.y, minZ),
                        new Vector3(midX, pos.y, maxZ),
                        new Vector3(minX, pos.y, midZ),
                        new Vector3(maxX, pos.y, midZ)
                    };

                    for (int i = 0; i < worldSamples.Length; i++)
                    {
                        if (LandExpansionManager.IsPositionBlockedByLockedZone(worldSamples[i], out lockedZone))
                        {
                            return true;
                        }
                    }

                    return false;
                }
            }

            // Fallback: rotated WorldSize footprint (4 corners + 4 edge midpoints)
            Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3[] localOffsets =
            {
                new Vector3(-halfX, 0f, -halfZ),
                new Vector3( halfX, 0f, -halfZ),
                new Vector3( halfX, 0f,  halfZ),
                new Vector3(-halfX, 0f,  halfZ),
                new Vector3(    0f, 0f, -halfZ),
                new Vector3(    0f, 0f,  halfZ),
                new Vector3(-halfX, 0f,     0f),
                new Vector3( halfX, 0f,     0f)
            };

            for (int i = 0; i < localOffsets.Length; i++)
            {
                Vector3 sample = pos + rot * localOffsets[i];
                if (LandExpansionManager.IsPositionBlockedByLockedZone(sample, out lockedZone))
                {
                    return true;
                }
            }

            return false;
        }

        private void BeginLineDrag()
        {
            if (_ghostPreview == null || _selectedBuildItem == null) return;
            _isLineDragging = true;
            _dragStartWorldPos = new Vector3(_ghostPreview.transform.position.x, 0f, _ghostPreview.transform.position.z);
            SoilPlotPlacer.SampleGroundPointAndNormal(_dragStartWorldPos, out _dragStartWorldPos, out _);
            _dragHasAnchorEndpoint = _lastGhostUsedEndpointSnap;
            _dragAnchorEndpoint = _lastGhostAnchorEndpoint;
            _dragStartIsHorizontalEdge = _lastGhostIsHorizontalEdge;
            UpdateLineDragPreview();
        }

        private void UpdateLineDragPreview()
        {
            if (!_isLineDragging || _ghostPreview == null || _selectedBuildItem == null) return;

            Camera cam = Camera.main;
            Vector3 cursorGround = _ghostPreview.transform.position;
            if (cam != null)
            {
                Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
                cursorGround = PlacementReach.ClampToPlayer(RaycastTerrainSurface(ray));
            }

            List<Vector3> pts;
            float rowYaw = _placementRotationY;

            if (IsPanelFenceItem(_selectedBuildItem.Id))
            {
                float startYaw = _dragStartIsHorizontalEdge
                    ? (_ghostPanelSpansAlongX ? 0f : 90f)
                    : (_ghostPanelSpansAlongX ? 90f : 0f);
                Vector3 startEdgeCenter = _dragStartWorldPos + GetGhostCenterOffsetXZ(startYaw);
                pts = WorldSquareGrid.BuildEdgeRow(
                    startEdgeCenter,
                    _dragStartIsHorizontalEdge,
                    cursorGround,
                    maxLength: 16,
                    out bool rowIsHoriz);

                rowYaw = rowIsHoriz
                    ? (_ghostPanelSpansAlongX ? 0f : 90f)
                    : (_ghostPanelSpansAlongX ? 90f : 0f);

                Vector3 rowCenterOffset = GetGhostCenterOffsetXZ(rowYaw);
                for (int i = 0; i < pts.Count; i++)
                {
                    pts[i] -= rowCenterOffset;
                }
            }
            else
            {
                Vector3 currentEnd = SnapPositionForItem(cursorGround, _selectedBuildItem);
                float step = GetSnapStepForItem(_selectedBuildItem);
                pts = ModularFenceNode.BuildCardinalGridLine(_dragStartWorldPos, currentEnd, step, maxLength: 16);
            }

            pts.RemoveAll(p => !PlacementReach.IsWithin(p));
            _lineDragAppliedYaw = rowYaw;

            _lineDragPositions.Clear();
            _lineDragPositions.AddRange(pts);

            // Hide the single-cursor ghost while dragging > 1 tile so it never overlaps a line clone
            if (_ghostPreview != null)
            {
                _ghostPreview.SetActive(pts.Count <= 1);
            }

            // Reuse/grow extra ghost clones for tiles 0..N-1 (and hide the single preview while dragging > 1)
            while (_lineDragGhosts.Count < pts.Count)
            {
                GameObject clone = Instantiate(_ghostPreview);
                clone.name = $"LineDragGhost_{_lineDragGhosts.Count}";
                clone.SetActive(true);
                foreach (Collider c in clone.GetComponentsInChildren<Collider>()) Destroy(c);
                _lineDragGhosts.Add(clone);
            }

            bool alignToSlope = _selectedBuildItem.AlignToSlope || _selectedBuildItem.Id == "soil_plot" || IsModularPathItem(_selectedBuildItem.Id);
            int validCount = 0;

            for (int i = 0; i < _lineDragGhosts.Count; i++)
            {
                bool active = i < pts.Count;
                _lineDragGhosts[i].SetActive(active);
                if (!active) continue;

                SoilPlotPlacer.SampleGroundPointAndNormal(pts[i], out Vector3 gPos, out Vector3 gNorm);
                Quaternion rot = alignToSlope
                    ? SoilPlotPlacer.AlignRotationToSurface(gNorm, rowYaw)
                    : Quaternion.Euler(0f, rowYaw, 0f);

                Vector3 upAxis = alignToSlope ? gNorm : Vector3.up;
                _lineDragGhosts[i].transform.position = gPos + upAxis * _ghostBottomYOffset;
                _lineDragGhosts[i].transform.rotation = rot;

                bool ok = !IsSelectedPlacementBlocked(gPos, rowYaw);
                if (ok) validCount++;
            }

            if (_placementHintBarRoot != null)
            {
                TextMeshProUGUI hintTmp = _placementHintBarRoot.GetComponentInChildren<TextMeshProUGUI>(true);
                if (hintTmp != null)
                {
                    hintTmp.text = pts.Count > 1
                        ? $"SIRA ÇEKME: {validCount}x {_selectedBuildItem.DisplayName}  •  Bırakınca Yerleştir  •  [Sağ Tık] İptal"
                        : $"Yerleştirme: {_selectedBuildItem.DisplayName}  •  [Sol Tık Sürükle] Sıra Çek  •  [R] Döndür  •  [Sağ Tık] İptal";
                }
            }
        }

        private void CommitLineDragPlacement()
        {
            if (!_isLineDragging || _selectedBuildItem == null)
            {
                CancelLineDrag();
                return;
            }

            List<Vector3> pointsToPlace = new List<Vector3>(_lineDragPositions);
            float appliedYaw = _lineDragAppliedYaw;
            CancelLineDrag();

            if (pointsToPlace.Count <= 1)
            {
                TryPlaceSelectedStructure();
                return;
            }

            float prevYaw = _placementRotationY;
            float prevEffectiveYaw = _lastGhostEffectiveYaw;
            _placementRotationY = appliedYaw;
            _lastGhostEffectiveYaw = appliedYaw;

            int placedCount = 0;
            for (int i = 0; i < pointsToPlace.Count; i++)
            {
                if (TryPlaceSelectedStructureAt(pointsToPlace[i], silentToast: true, skipResnap: true))
                {
                    placedCount++;
                }
            }

            _placementRotationY = prevYaw;
            _lastGhostEffectiveYaw = prevEffectiveYaw;

            if (placedCount > 0)
            {
                ToastNotificationUI.Show(
                    $"{placedCount}x {_selectedBuildItem.DisplayName} sıra halinde yerleştirildi!",
                    ToastType.Success,
                    _selectedBuildItem.Icon);
                RefreshCards();
            }
            else
            {
                ToastNotificationUI.Show("Bu hatta yerleştirilecek boş yer veya yeterli malzeme yok!", ToastType.Warning);
            }
        }

        private void CancelLineDrag()
        {
            _isLineDragging = false;
            _lineDragPositions.Clear();
            for (int i = 0; i < _lineDragGhosts.Count; i++)
            {
                if (_lineDragGhosts[i] != null) Destroy(_lineDragGhosts[i]);
            }
            _lineDragGhosts.Clear();
            if (_ghostPreview != null) _ghostPreview.SetActive(true);
        }

        private static Vector3 SnapToFarmGrid(Vector3 worldPos)
        {
            float step = FarmSoilPlot.PlotGridStep;
            float gx = Mathf.Round(worldPos.x / step) * step;
            float gz = Mathf.Round(worldPos.z / step) * step;
            SoilPlotPlacer.SampleGroundPointAndNormal(new Vector3(gx, worldPos.y, gz), out Vector3 snapped, out _);
            return snapped;
        }

        private static Vector3 RaycastWalkableOrTerrainSurface(Ray ray)
        {
            RaycastHit[] hits = Physics.RaycastAll(ray, 80f, ~0, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            Vector3 bestPt = Vector3.zero;
            bool foundFloor = false;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider == null || h.collider is TerrainCollider) continue;
                if (h.collider.transform.CompareTag("Player")) continue;
                if (h.normal.y < 0.7f) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    bestPt = h.point;
                    foundFloor = true;
                }
            }
            if (foundFloor) return bestPt;
            return RaycastTerrainSurface(ray);
        }

        private static bool TrySampleWalkableFloor(Vector3 xzPos, float hintY, out Vector3 floorPos, out Vector3 floorNormal)
        {
            Vector3 origin = new Vector3(xzPos.x, hintY + 1.8f, xzPos.z);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 4.0f, ~0, QueryTriggerInteraction.Ignore);
            float bestY = float.MinValue;
            floorPos = xzPos;
            floorNormal = Vector3.up;
            bool found = false;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider == null || h.collider is TerrainCollider) continue;
                if (h.collider.transform.CompareTag("Player")) continue;
                if (h.normal.y < 0.7f) continue;
                if (h.point.y > bestY)
                {
                    bestY = h.point.y;
                    floorPos = h.point;
                    floorNormal = h.normal;
                    found = true;
                }
            }
            return found;
        }

        private static Vector3 RaycastTerrainSurface(Ray ray)
        {
            Terrain terrain = Terrain.activeTerrain != null ? Terrain.activeTerrain : FindAnyObjectByType<Terrain>();
            if (terrain != null)
            {
                TerrainCollider tc = terrain.GetComponent<TerrainCollider>();
                if (tc != null && tc.Raycast(ray, out RaycastHit tHit, 80f))
                {
                    return tHit.point;
                }
            }

            if (Physics.Raycast(ray, out RaycastHit hitInfo, 80f))
            {
                return hitInfo.point;
            }

            Plane fallbackPlane = new Plane(Vector3.up, Vector3.zero);
            if (fallbackPlane.Raycast(ray, out float enter) && enter > 0f && enter < 80f)
            {
                return ray.GetPoint(enter);
            }

            return Vector3.zero;
        }

        private void TryPlaceSelectedStructure()
        {
            if (_selectedBuildItem == null) return;
            Vector3 rawPos = _ghostPreview != null ? _ghostPreview.transform.position : Vector3.zero;
            TryPlaceSelectedStructureAt(rawPos, silentToast: false, skipResnap: _lastGhostUsedEndpointSnap);
        }

        private bool TryPlaceSelectedStructureAt(Vector3 rawPos, bool silentToast, bool skipResnap = false)
        {
            if (_selectedBuildItem == null) return false;

            if (_selectedBuildItem.Id == "soil_plot")
            {
                FarmProgressionManager prog = FarmProgressionManager.EnsureInstance();
                if (prog != null && !prog.CanPlaceSoilPlot(FarmSoilPlot.ActivePlotCount))
                {
                    if (!silentToast)
                    {
                        ToastNotificationUI.Show(
                            $"Tarla limitine ulaştın ({FarmSoilPlot.ActivePlotCount}/{prog.MaxSoilPlots})! Seviye atlayarak yeni parseller aç.",
                            ToastType.Warning);
                    }
                    return false;
                }
            }

            if (!CanAfford(_selectedBuildItem))
            {
                if (!silentToast) ToastNotificationUI.Show("Yetersiz malzeme veya envanterde eşya yok!", ToastType.Warning);
                return false;
            }

            Vector3 spawnPos = skipResnap ? rawPos : SnapPositionForItem(rawPos, _selectedBuildItem);
            Vector3 groundNormal;
            if ((_selectedBuildItem.Id == "farm_cow" || _selectedBuildItem.Id == "farm_chicken" || _selectedBuildItem.Id == "farm_sheep" || _selectedBuildItem.Id == "farm_rooster") && TrySampleWalkableFloor(spawnPos, rawPos.y, out Vector3 floorPos, out groundNormal))
            {
                spawnPos = floorPos;
            }
            else
            {
                SoilPlotPlacer.SampleGroundPointAndNormal(spawnPos, out spawnPos, out groundNormal);
            }

            float maxReach = PlacementReach.GetMaxReachForSize(_selectedBuildItem.WorldSize);
            if (!PlacementReach.IsWithinRange(spawnPos, maxReach))
            {
                if (!silentToast) ToastNotificationUI.Show("Buraya yetişemezsin. Biraz daha yaklaşıp yerleştir.", ToastType.Warning);
                return false;
            }

            if (IsFootprintBlockedByLockedZone(spawnPos, _selectedBuildItem, _placementRotationY, out LandExpansionZoneDef lockedZone))
            {
                if (!silentToast)
                {
                    ToastNotificationUI.Show(
                        $"Yapı kırmızı sınırın dışına taşıyor ({lockedZone.DisplayName})! Önce kırmızı sınıra yaklaşıp [E] ile araziyi aç veya yapıyı içeri çek.",
                        ToastType.Warning);
                }
                return false;
            }

            bool usesEdgeYaw = IsPanelFenceItem(_selectedBuildItem.Id) || IsModularFenceGateItem(_selectedBuildItem.Id);
            float finalYaw = usesEdgeYaw ? _lastGhostEffectiveYaw : _placementRotationY;
            if (IsSelectedPlacementBlocked(spawnPos, finalYaw))
            {
                if (!silentToast) ToastNotificationUI.Show("Bu noktada zaten başka bir parça var!", ToastType.Warning);
                return false;
            }

            if (_selectedBuildItem.Id == "soil_plot")
            {
                if (SoilPlotPlacer.Instance == null || SoilPlotPlacer.Instance.SoilPlotPrefab == null)
                {
                    if (!silentToast) ToastNotificationUI.Show("Toprak prefabı bulunamadı!", ToastType.Warning);
                    return false;
                }

                if (!SoilPlotPlacer.Instance.TryConsumeDrySoilAndSpawn(spawnPos, Quaternion.Euler(0f, _placementRotationY, 0f)))
                {
                    if (!silentToast) ToastNotificationUI.Show("Envanterde yerleştirilecek toprak yok!", ToastType.Warning);
                    return false;
                }

                if (!silentToast)
                {
                    ToastNotificationUI.Show($"{_selectedBuildItem.DisplayName} yerleştirildi!", ToastType.Success, _selectedBuildItem.Icon);
                    RefreshCards();
                }
                return true;
            }

            bool alignToSlope = _selectedBuildItem.AlignToSlope || IsModularPathItem(_selectedBuildItem.Id);

            // Prevent building a solid large structure directly on top of the player (skip small fences & flat paths!)
            if (!alignToSlope && !IsModularFenceItem(_selectedBuildItem.Id) && !IsPanelFenceItem(_selectedBuildItem.Id) && !IsModularFenceGateItem(_selectedBuildItem.Id))
            {
                PlayerController player = FindAnyObjectByType<PlayerController>();
                if (player != null)
                {
                    float minClearance = (_selectedBuildItem.Id == "farm_cow" || _selectedBuildItem.Id == "farm_chicken" || _selectedBuildItem.Id == "farm_sheep" || _selectedBuildItem.Id == "farm_rooster")
                        ? 0.55f
                        : Mathf.Max(1.1f, Mathf.Max(_selectedBuildItem.WorldSize.x, _selectedBuildItem.WorldSize.z) * 0.52f);
                    Vector2 pXZ = new Vector2(player.transform.position.x, player.transform.position.z);
                    Vector2 sXZ = new Vector2(spawnPos.x, spawnPos.z);
                    if (Vector2.Distance(pXZ, sXZ) < minClearance)
                    {
                        if (!silentToast) ToastNotificationUI.Show("Karakterin tam üzerine inşa edilemez, biraz uzağa yerleştir!", ToastType.Warning);
                        return false;
                    }
                }
            }

            if (!ConsumeBuildMaterialCosts(_selectedBuildItem))
            {
                if (!silentToast) ToastNotificationUI.Show("Malzeme düşülemedi — işlem iptal.", ToastType.Warning);
                return false;
            }

            Quaternion spawnRot = alignToSlope
                ? SoilPlotPlacer.AlignRotationToSurface(groundNormal, finalYaw)
                : Quaternion.Euler(0f, finalYaw, 0f);

            int carvedFenceCount = 0;
            GameObject newlyPlacedObj = null;
            if (_selectedBuildItem.StructurePrefab != null)
            {
                GameObject placedPrefab = Instantiate(_selectedBuildItem.StructurePrefab, spawnPos, spawnRot);
                placedPrefab.name = $"Built_{_selectedBuildItem.DisplayName}";
                placedPrefab.SetActive(true);
                bool skipTerrainSkirt = alignToSlope || _selectedBuildItem.Id == "farm_cow" || _selectedBuildItem.Id == "farm_chicken" || _selectedBuildItem.Id == "farm_sheep" || _selectedBuildItem.Id == "farm_rooster";
                GroundStructureBottomAndEnsureCollider(placedPrefab, spawnPos, skipTerrainSkirt);
                AttachStructureInteractionIfApplicable(placedPrefab, _selectedBuildItem.Id);
                AttachRemovableMetadata(placedPrefab, _selectedBuildItem);
                newlyPlacedObj = placedPrefab;

                if (IsModularFenceGateItem(_selectedBuildItem.Id))
                {
                    FenceSegmentEndpoints gateSeg = placedPrefab.GetComponent<FenceSegmentEndpoints>();
                    if (gateSeg != null)
                    {
                        carvedFenceCount = FenceSegmentEndpoints.CarveOpeningForGate(gateSeg);
                    }
                }
            }
            else
            {
                GameObject placed = GameObject.CreatePrimitive(PrimitiveType.Cube);
                placed.name = $"Built_{_selectedBuildItem.DisplayName}";
                placed.transform.position = spawnPos + Vector3.up * (_selectedBuildItem.WorldSize.y * 0.5f);
                placed.transform.rotation = spawnRot;
                placed.transform.localScale = _selectedBuildItem.WorldSize;

                Renderer r = placed.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null)
                {
                    Material mat = new Material(r.sharedMaterial) { color = _selectedBuildItem.StructureColor };
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", _selectedBuildItem.StructureColor);
                    r.sharedMaterial = mat;
                }

                AttachStructureInteractionIfApplicable(placed, _selectedBuildItem.Id);
                AttachRemovableMetadata(placed, _selectedBuildItem);
                newlyPlacedObj = placed;

                if (IsModularFenceGateItem(_selectedBuildItem.Id))
                {
                    FenceSegmentEndpoints gateSeg = placed.GetComponent<FenceSegmentEndpoints>();
                    if (gateSeg != null)
                    {
                        carvedFenceCount = FenceSegmentEndpoints.CarveOpeningForGate(gateSeg);
                    }
                }
            }

            // Ensure no wild tree or wide canopy overlaps a newly built structure
            if (newlyPlacedObj != null &&
                !alignToSlope &&
                _selectedBuildItem.Id != "farm_cow" &&
                _selectedBuildItem.Id != "farm_chicken" &&
                _selectedBuildItem.Id != "farm_sheep" &&
                _selectedBuildItem.Id != "farm_rooster" &&
                !IsModularFenceItem(_selectedBuildItem.Id) &&
                !IsPanelFenceItem(_selectedBuildItem.Id) &&
                !IsModularFenceGateItem(_selectedBuildItem.Id) &&
                !IsModularPathItem(_selectedBuildItem.Id))
            {
                LivingWorldNatureSpawner.Instance?.ClearOverlappingNatureNearObject(newlyPlacedObj);
            }

            FarmAudioAndVfxFeedback.PlayBuildFeedback(spawnPos);
            StarterQuestManager.Instance?.NotifyStructureBuilt(_selectedBuildItem.Id);
            FarmJournalAndAchievementsManager.Instance?.RecordStructureBuilt(1);
            StoryMilestoneCinematicController.NotifyLandmarkPlaced(_selectedBuildItem.Id, spawnPos);

            if (!silentToast)
            {
                string msg = carvedFenceCount > 0
                    ? $"{_selectedBuildItem.DisplayName} yerleştirildi — çitte kapı boşluğu açıldı!"
                    : $"{_selectedBuildItem.DisplayName} inşa edildi!";
                ToastNotificationUI.Show(msg, ToastType.Success, _selectedBuildItem.Icon);
                RefreshCards();
            }
            return true;
        }

        private bool CanAfford(BuildItemDef def)
        {
            if (def == null) return false;
            if (HasPackedStructureItem(def.Id)) return true;
            return HasInventoryItem(def.InventoryItemId, def.InventoryItemCost) &&
                   HasResource("wood", def.WoodCost) &&
                   HasResource("stone", def.StoneCost) &&
                   HasResource("wheat", def.WheatCost) &&
                   HasGold(def.GoldCost);
        }

        private bool HasInventoryItem(string itemId, int amount)
        {
            if (string.IsNullOrEmpty(itemId) || amount <= 0) return true;
            return _inventory != null && _inventory.CountItem(itemId) >= amount;
        }

        private bool HasResource(string id, int amount)
        {
            if (GameTestMode.FreeBuildAndCraftMaterials || amount <= 0) return true;
            return _inventory != null && _inventory.CountItem(id) >= amount;
        }

        private static bool HasGold(int amount)
        {
            if (GameTestMode.FreeBuildAndCraftMaterials || amount <= 0) return true;
            return ClockAndGoldHUD.Instance != null && ClockAndGoldHUD.Instance.CurrentGold >= amount;
        }

        private bool ConsumeBuildMaterialCosts(BuildItemDef def)
        {
            if (def == null) return false;

            // If player holds a packed copy of this structure (picked up via Remove Mode [X]), place it for FREE!
            if (TryConsumePackedStructureItem(def.Id))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(def.InventoryItemId) && def.InventoryItemCost > 0)
            {
                if (_inventory == null || !_inventory.RemoveItem(def.InventoryItemId, def.InventoryItemCost))
                {
                    return false;
                }
            }

            if (GameTestMode.FreeBuildAndCraftMaterials)
            {
                return true;
            }

            if (_inventory != null)
            {
                if (def.WoodCost > 0 && !_inventory.RemoveItem("wood", def.WoodCost)) return false;
                if (def.StoneCost > 0 && !_inventory.RemoveItem("stone", def.StoneCost)) return false;
                if (def.WheatCost > 0 && !_inventory.RemoveItem("wheat", def.WheatCost)) return false;
            }

            if (def.GoldCost > 0)
            {
                if (ClockAndGoldHUD.Instance == null || ClockAndGoldHUD.Instance.CurrentGold < def.GoldCost)
                {
                    return false;
                }

                ClockAndGoldHUD.Instance.AddGold(-def.GoldCost);
            }

            return true;
        }

        private static bool ShouldExcludeFromGroundingBounds(string rendererName)
        {
            if (string.IsNullOrEmpty(rendererName)) return false;
            return rendererName == "EntranceRamp" ||
                   rendererName == "StoneFoundationPlinth" ||
                   rendererName == "On_Giris_Rampasi" ||
                   rendererName == "Gevsek_Saman_Yiginlari" ||
                   rendererName == "Dis_On_Sol_Saman_Balyasi" ||
                   rendererName.StartsWith("Dis_Pado_Saman_Balyasi", System.StringComparison.Ordinal);
        }

        private static void GroundStructureBottomAndEnsureCollider(GameObject instance, Vector3 targetGroundPos, bool isFlatGroundTile)
        {
            Renderer[] allRenderers = instance.GetComponentsInChildren<Renderer>();
            if (allRenderers.Length == 0) return;

            // Exclude entrance ramp and foundation skirt from grounding bounds so the ramp never lifts the building into the air
            var bodyRenderers = new List<Renderer>(allRenderers.Length);
            Material plinthMat = null;
            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null) continue;
                string rName = r.gameObject.name;
                if (rName == "EntranceRamp")
                {
                    if (plinthMat == null) plinthMat = r.sharedMaterial;
                    continue;
                }
                if (ShouldExcludeFromGroundingBounds(rName)) continue;
                bodyRenderers.Add(r);
            }

            if (bodyRenderers.Count == 0)
            {
                bodyRenderers.AddRange(allRenderers);
            }

            Bounds worldBounds = bodyRenderers[0].bounds;
            for (int i = 1; i < bodyRenderers.Count; i++)
            {
                worldBounds.Encapsulate(bodyRenderers[i].bounds);
            }

            float seatY = targetGroundPos.y;
            float minGroundY = targetGroundPos.y;
            float maxGroundY = targetGroundPos.y;

            if (!isFlatGroundTile)
            {
                // Sample a 5x5 grid across the footprint so neither corners nor interior mounds poke through the floor
                for (int gx = 0; gx <= 4; gx++)
                {
                    float px = Mathf.Lerp(worldBounds.min.x, worldBounds.max.x, gx * 0.25f);
                    for (int gz = 0; gz <= 4; gz++)
                    {
                        float pz = Mathf.Lerp(worldBounds.min.z, worldBounds.max.z, gz * 0.25f);
                        float h = SoilPlotPlacer.SampleGroundHeight(new Vector3(px, 0f, pz)).y;
                        if (h < minGroundY) minGroundY = h;
                        if (h > maxGroundY) maxGroundY = h;
                    }
                }
                // Seat flush on flat ground (0 gap), or slightly above the peak on sloped ground
                seatY = (maxGroundY - minGroundY > 0.02f) ? (maxGroundY + 0.02f) : maxGroundY;
            }

            float liftY = seatY - worldBounds.min.y;
            instance.transform.position += new Vector3(0f, liftY, 0f);

            // Compute unrotated local bounds for accurate BoxCollider AND optional hillside stone foundation skirt
            if (!isFlatGroundTile)
            {
                Quaternion savedRot = instance.transform.rotation;
                instance.transform.rotation = Quaternion.identity;

                Bounds unrotatedBounds = bodyRenderers[0].bounds;
                for (int i = 1; i < bodyRenderers.Count; i++) unrotatedBounds.Encapsulate(bodyRenderers[i].bounds);

                Vector3 lossy = instance.transform.lossyScale;
                float sx = Mathf.Max(0.001f, Mathf.Abs(lossy.x));
                float sy = Mathf.Max(0.001f, Mathf.Abs(lossy.y));
                float sz = Mathf.Max(0.001f, Mathf.Abs(lossy.z));
                Vector3 localCenter = instance.transform.InverseTransformPoint(unrotatedBounds.center);
                Vector3 localSize = new Vector3(unrotatedBounds.size.x / sx, unrotatedBounds.size.y / sy, unrotatedBounds.size.z / sz);

                if (instance.GetComponentInChildren<Collider>() == null)
                {
                    BoxCollider bc = instance.AddComponent<BoxCollider>();
                    bc.center = localCenter;
                    bc.size = localSize;
                }

                // Add a leveled stone foundation plinth underneath on sloped ground so downhill side never floats
                float slopeGap = seatY - minGroundY;
                if (slopeGap > 0.04f && unrotatedBounds.size.x > 0.7f && unrotatedBounds.size.z > 0.7f)
                {
                    float plinthHeight = slopeGap + 0.45f;
                    GameObject plinth = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    plinth.name = "StoneFoundationPlinth";
                    Collider pCol = plinth.GetComponent<Collider>();
                    if (pCol != null) Destroy(pCol);

                    plinth.transform.SetParent(instance.transform, false);
                    float localBottomY = localCenter.y - (localSize.y * 0.5f);
                    float localPlinthH = plinthHeight / sy;
                    plinth.transform.localPosition = new Vector3(localCenter.x, localBottomY - (localPlinthH * 0.5f) + 0.04f, localCenter.z);
                    plinth.transform.localRotation = Quaternion.identity;
                    plinth.transform.localScale = new Vector3(localSize.x * 0.90f, localPlinthH, localSize.z * 0.90f);

                    Renderer pr = plinth.GetComponent<Renderer>();
                    if (pr != null)
                    {
                        Material baseMat = plinthMat != null ? plinthMat : bodyRenderers[0].sharedMaterial;
                        if (baseMat != null)
                        {
                            pr.sharedMaterial = baseMat;
                        }
                    }
                }

                instance.transform.rotation = savedRot;
            }
        }

        private void HandleGoldChanged(int _)
        {
            if (IsOpen) RefreshCards();
        }

        #region 20-Slot Category Catalog ([Tab])

        public void ToggleCategoryCatalog()
        {
            if (IsCatalogOpen) CloseCategoryCatalog();
            else OpenCategoryCatalog();
        }

        public void OpenCategoryCatalog()
        {
            EnsureCatalogOverlayCreated();
            if (_catalogOverlayRoot == null) return;

            RefreshCards();
            _catalogOverlayRoot.SetActive(true);
            _catalogOverlayRoot.transform.SetAsLastSibling();
            RefreshCatalogGrid();
        }

        public void CloseCategoryCatalog()
        {
            if (_catalogOverlayRoot != null)
            {
                _catalogOverlayRoot.SetActive(false);
            }
        }

        private void EnsureCatalogBadgeOnBottomBar()
        {
            if (_tabCatalogBadgeButton != null || _menuRoot == null) return;

            GameObject badgeObj = new GameObject("TabCatalogBadge", typeof(RectTransform), typeof(Image), typeof(Button));
            badgeObj.transform.SetParent(_menuRoot.transform, false);

            RectTransform rt = badgeObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-24f, 34f);
            rt.sizeDelta = new Vector2(198f, 34f);

            Image bg = badgeObj.GetComponent<Image>();
            bg.color = new Color32(72, 46, 26, 240);
            Outline outline = badgeObj.AddComponent<Outline>();
            outline.effectColor = new Color32(218, 174, 72, 230);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            GameObject labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(badgeObj.transform, false);
            RectTransform lrt = labelGo.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(6f, 2f);
            lrt.offsetMax = new Vector2(-6f, -2f);

            TextMeshProUGUI txt = labelGo.GetComponent<TextMeshProUGUI>();
            txt.text = "[Tab] Tüm Seçenekler (20)";
            txt.fontSize = 14.5f;
            txt.fontStyle = FontStyles.Bold;
            txt.color = new Color32(255, 240, 200, 255);
            txt.alignment = TextAlignmentOptions.Center;
            txt.textWrappingMode = TextWrappingModes.NoWrap;
            txt.raycastTarget = false;

            _tabCatalogBadgeButton = badgeObj.GetComponent<Button>();
            _tabCatalogBadgeButton.targetGraphic = bg;
            _tabCatalogBadgeButton.onClick.AddListener(ToggleCategoryCatalog);
        }

        private void EnsureCatalogOverlayCreated()
        {
            if (_catalogOverlayRoot != null) return;

            Image woodFrameSrc = _menuRoot != null ? _menuRoot.GetComponent<Image>() : null;
            Image cardBgSrc = (_cardSlots != null && _cardSlots.Length > 0 && _cardSlots[0] != null) ? _cardSlots[0].CardBackground : null;
            Transform parchmentChild = _menuRoot != null ? _menuRoot.transform.Find("BuildParchmentSheet") : null;
            Image parchmentSrc = parchmentChild != null ? parchmentChild.GetComponent<Image>() : null;

            _catalogOverlayRoot = new GameObject("CategoryCatalogOverlay", typeof(RectTransform), typeof(Image), typeof(Button));
            _catalogOverlayRoot.transform.SetParent(transform, false);
            RectTransform overlayRt = _catalogOverlayRoot.GetComponent<RectTransform>();
            overlayRt.anchorMin = Vector2.zero;
            overlayRt.anchorMax = Vector2.one;
            overlayRt.offsetMin = Vector2.zero;
            overlayRt.offsetMax = Vector2.zero;

            Image dimImg = _catalogOverlayRoot.GetComponent<Image>();
            dimImg.color = new Color32(14, 10, 6, 175);
            Button dimBtn = _catalogOverlayRoot.GetComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(CloseCategoryCatalog);

            // Center Wood Frame
            GameObject window = new GameObject("CatalogWindow", typeof(RectTransform), typeof(Image));
            window.transform.SetParent(_catalogOverlayRoot.transform, false);
            RectTransform winRt = window.GetComponent<RectTransform>();
            winRt.anchorMin = new Vector2(0.5f, 0.5f);
            winRt.anchorMax = new Vector2(0.5f, 0.5f);
            winRt.pivot = new Vector2(0.5f, 0.5f);
            winRt.anchoredPosition = new Vector2(0f, 36f);
            winRt.sizeDelta = new Vector2(1140f, 670f);

            Image winImg = window.GetComponent<Image>();
            if (woodFrameSrc != null && woodFrameSrc.sprite != null)
            {
                winImg.sprite = woodFrameSrc.sprite;
                winImg.type = woodFrameSrc.type;
                winImg.color = Color.white;
            }
            else
            {
                winImg.color = new Color32(82, 53, 30, 255);
            }

            // Inner Parchment Sheet
            GameObject sheet = new GameObject("CatalogParchment", typeof(RectTransform), typeof(Image));
            sheet.transform.SetParent(window.transform, false);
            RectTransform sheetRt = sheet.GetComponent<RectTransform>();
            sheetRt.anchorMin = Vector2.zero;
            sheetRt.anchorMax = Vector2.one;
            sheetRt.offsetMin = new Vector2(24f, 22f);
            sheetRt.offsetMax = new Vector2(-24f, -66f);

            Image sheetImg = sheet.GetComponent<Image>();
            if (parchmentSrc != null && parchmentSrc.sprite != null)
            {
                sheetImg.sprite = parchmentSrc.sprite;
                sheetImg.type = parchmentSrc.type;
                sheetImg.color = Color.white;
            }
            else
            {
                sheetImg.color = new Color32(236, 221, 190, 255);
            }

            // Title text
            GameObject titleGo = new GameObject("CatalogTitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleGo.transform.SetParent(window.transform, false);
            RectTransform titleRt = titleGo.GetComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -14f);
            titleRt.sizeDelta = new Vector2(-140f, 44f);

            _catalogTitleText = titleGo.GetComponent<TextMeshProUGUI>();
            _catalogTitleText.text = "KATEGORİ SEÇENEKLERİ (20 SLOT)";
            _catalogTitleText.fontSize = 26f;
            _catalogTitleText.fontStyle = FontStyles.Bold;
            _catalogTitleText.color = new Color32(255, 244, 214, 255);
            _catalogTitleText.alignment = TextAlignmentOptions.Center;
            _catalogTitleText.raycastTarget = false;

            // Close [X] button
            GameObject closeGo = new GameObject("Btn_CloseCatalog", typeof(RectTransform), typeof(Image), typeof(Button));
            closeGo.transform.SetParent(window.transform, false);
            RectTransform closeRt = closeGo.GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(1f, 1f);
            closeRt.anchorMax = new Vector2(1f, 1f);
            closeRt.pivot = new Vector2(1f, 1f);
            closeRt.anchoredPosition = new Vector2(-14f, -12f);
            closeRt.sizeDelta = new Vector2(40f, 40f);
            Image closeImg = closeGo.GetComponent<Image>();
            closeImg.color = new Color32(178, 52, 42, 255);
            Button closeBtn = closeGo.GetComponent<Button>();
            closeBtn.targetGraphic = closeImg;
            closeBtn.onClick.AddListener(CloseCategoryCatalog);

            GameObject closeTxtGo = new GameObject("X", typeof(RectTransform), typeof(TextMeshProUGUI));
            closeTxtGo.transform.SetParent(closeGo.transform, false);
            RectTransform xrt = closeTxtGo.GetComponent<RectTransform>();
            xrt.anchorMin = Vector2.zero;
            xrt.anchorMax = Vector2.one;
            xrt.offsetMin = Vector2.zero;
            xrt.offsetMax = Vector2.zero;
            TextMeshProUGUI xTmp = closeTxtGo.GetComponent<TextMeshProUGUI>();
            xTmp.text = "X";
            xTmp.fontSize = 22f;
            xTmp.fontStyle = FontStyles.Bold;
            xTmp.color = Color.white;
            xTmp.alignment = TextAlignmentOptions.Center;
            xTmp.raycastTarget = false;

            // ScrollRect + 5-column Grid (supports 20+ slots cleanly)
            GameObject scrollGo = new GameObject("CatalogScroll", typeof(RectTransform), typeof(ScrollRect), typeof(RectMask2D));
            scrollGo.transform.SetParent(sheet.transform, false);
            RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(16f, 14f);
            scrollRt.offsetMax = new Vector2(-16f, -14f);

            GameObject contentGo = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(scrollGo.transform, false);
            _catalogGridParent = contentGo.GetComponent<RectTransform>();
            _catalogGridParent.anchorMin = new Vector2(0f, 1f);
            _catalogGridParent.anchorMax = new Vector2(1f, 1f);
            _catalogGridParent.pivot = new Vector2(0.5f, 1f);
            _catalogGridParent.anchoredPosition = Vector2.zero;
            _catalogGridParent.sizeDelta = new Vector2(0f, 0f);

            GridLayoutGroup grid = contentGo.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(196f, 126f);
            grid.spacing = new Vector2(16f, 14f);
            grid.padding = new RectOffset(8, 8, 8, 8);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperCenter;

            ContentSizeFitter fitter = contentGo.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = scrollGo.GetComponent<ScrollRect>();
            sr.content = _catalogGridParent;
            sr.viewport = scrollRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 28f;

            // Pre-build 20 slot cards (auto-grows if category has >20)
            EnsureCatalogSlotCount(20, cardBgSrc);
            _catalogOverlayRoot.SetActive(false);
        }

        private void EnsureCatalogSlotCount(int targetCount, Image cardBgSrc)
        {
            if (_catalogGridParent == null) return;

            while (_catalogSlots.Count < targetCount)
            {
                GameObject slotGo = new GameObject($"CatalogSlot_{_catalogSlots.Count + 1}", typeof(RectTransform), typeof(Image), typeof(Button));
                slotGo.transform.SetParent(_catalogGridParent, false);

                Image bg = slotGo.GetComponent<Image>();
                if (cardBgSrc != null && cardBgSrc.sprite != null)
                {
                    bg.sprite = cardBgSrc.sprite;
                    bg.type = cardBgSrc.type;
                }
                bg.color = Color.white;

                Outline selOutline = slotGo.AddComponent<Outline>();
                selOutline.effectColor = new Color32(236, 184, 54, 255);
                selOutline.effectDistance = new Vector2(3f, -3f);
                selOutline.enabled = false;

                // Icon
                GameObject iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(slotGo.transform, false);
                RectTransform iconRt = iconGo.GetComponent<RectTransform>();
                iconRt.anchorMin = new Vector2(0.5f, 1f);
                iconRt.anchorMax = new Vector2(0.5f, 1f);
                iconRt.pivot = new Vector2(0.5f, 1f);
                iconRt.anchoredPosition = new Vector2(0f, -10f);
                iconRt.sizeDelta = new Vector2(54f, 54f);
                Image iconImg = iconGo.GetComponent<Image>();
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;

                // Name
                GameObject nameGo = new GameObject("Name", typeof(RectTransform), typeof(TextMeshProUGUI));
                nameGo.transform.SetParent(slotGo.transform, false);
                RectTransform nameRt = nameGo.GetComponent<RectTransform>();
                nameRt.anchorMin = new Vector2(0f, 0f);
                nameRt.anchorMax = new Vector2(1f, 0f);
                nameRt.pivot = new Vector2(0.5f, 0f);
                nameRt.anchoredPosition = new Vector2(0f, 28f);
                nameRt.sizeDelta = new Vector2(-14f, 30f);
                TextMeshProUGUI nameTmp = nameGo.GetComponent<TextMeshProUGUI>();
                nameTmp.fontSize = 15.5f;
                nameTmp.fontStyle = FontStyles.Bold;
                nameTmp.color = UITheme.TextOnDark;
                nameTmp.alignment = TextAlignmentOptions.Center;
                nameTmp.enableAutoSizing = true;
                nameTmp.fontSizeMin = 11f;
                nameTmp.fontSizeMax = 15.5f;
                nameTmp.textWrappingMode = TextWrappingModes.NoWrap;
                nameTmp.overflowMode = TextOverflowModes.Ellipsis;
                nameTmp.raycastTarget = false;

                // Cost summary
                GameObject costGo = new GameObject("Cost", typeof(RectTransform), typeof(TextMeshProUGUI));
                costGo.transform.SetParent(slotGo.transform, false);
                RectTransform costRt = costGo.GetComponent<RectTransform>();
                costRt.anchorMin = new Vector2(0f, 0f);
                costRt.anchorMax = new Vector2(1f, 0f);
                costRt.pivot = new Vector2(0.5f, 0f);
                costRt.anchoredPosition = new Vector2(0f, 6f);
                costRt.sizeDelta = new Vector2(-12f, 22f);
                TextMeshProUGUI costTmp = costGo.GetComponent<TextMeshProUGUI>();
                costTmp.fontSize = 12.5f;
                costTmp.fontStyle = FontStyles.Bold;
                costTmp.color = new Color32(236, 220, 178, 255);
                costTmp.alignment = TextAlignmentOptions.Center;
                costTmp.enableAutoSizing = true;
                costTmp.fontSizeMin = 9.5f;
                costTmp.fontSizeMax = 12.5f;
                costTmp.textWrappingMode = TextWrappingModes.NoWrap;
                costTmp.overflowMode = TextOverflowModes.Ellipsis;
                costTmp.raycastTarget = false;

                _catalogSlots.Add(new CatalogSlotRefs
                {
                    Root = slotGo,
                    Button = slotGo.GetComponent<Button>(),
                    Background = bg,
                    Icon = iconImg,
                    NameText = nameTmp,
                    CostText = costTmp,
                    SelectionOutline = selOutline
                });
            }
        }

        private void RefreshCatalogGrid()
        {
            if (_catalogOverlayRoot == null) return;

            if (_catalogTitleText != null)
            {
                _catalogTitleText.text = $"{GetCategoryDisplayName(_activeCategory)} — Model Kataloğu (20 Slot)   [Tab / Esc: Kapat]";
            }

            List<BuildItemDef> catalogModels = new List<BuildItemDef>();
            for (int i = 0; i < _filteredItems.Count; i++)
            {
                if (_filteredItems[i] != null && _filteredItems[i].IsUserAddedModel && _filteredItems[i].StructurePrefab != null)
                {
                    catalogModels.Add(_filteredItems[i]);
                }
            }

            Image cardBgSrc = (_cardSlots != null && _cardSlots.Length > 0 && _cardSlots[0] != null) ? _cardSlots[0].CardBackground : null;
            EnsureCatalogSlotCount(Mathf.Max(20, catalogModels.Count), cardBgSrc);

            for (int i = 0; i < _catalogSlots.Count; i++)
            {
                CatalogSlotRefs slot = _catalogSlots[i];
                slot.Root.SetActive(true);
                slot.Button.onClick.RemoveAllListeners();

                if (i >= catalogModels.Count)
                {
                    if (slot.Icon != null)
                    {
                        slot.Icon.enabled = false;
                        slot.Icon.sprite = null;
                    }
                    if (slot.NameText != null) slot.NameText.text = string.Empty;
                    if (slot.CostText != null) slot.CostText.text = string.Empty;
                    if (slot.Background != null) slot.Background.color = new Color32(196, 178, 152, 165);
                    if (slot.SelectionOutline != null) slot.SelectionOutline.enabled = false;
                    if (slot.Button != null) slot.Button.interactable = false;
                    continue;
                }

                BuildItemDef def = catalogModels[i];
                if (slot.Button != null) slot.Button.interactable = true;

                if (slot.Icon != null)
                {
                    slot.Icon.enabled = def.Icon != null;
                    slot.Icon.sprite = def.Icon;
                }

                if (slot.NameText != null)
                {
                    slot.NameText.text = def.DisplayName;
                }

                bool unlocked = IsBuildItemUnlocked(def);
                bool affordable = unlocked && CanAfford(def);
                bool selected = (_selectedBuildItem == def);

                if (slot.Icon != null)
                {
                    slot.Icon.color = unlocked ? Color.white : new Color32(132, 126, 118, 190);
                }

                if (slot.CostText != null)
                {
                    if (!unlocked)
                    {
                        slot.CostText.text = $"KİLİTLİ • Sv.{def.UnlockLevel}";
                        slot.CostText.color = new Color32(255, 198, 112, 255);
                    }
                    else
                    {
                        slot.CostText.text = BuildCompactCostLabel(def);
                        slot.CostText.color = affordable ? new Color32(236, 224, 184, 255) : new Color32(255, 130, 115, 255);
                    }
                }

                if (slot.Background != null)
                {
                    if (!unlocked) slot.Background.color = new Color32(148, 134, 118, 225);
                    else if (selected) slot.Background.color = new Color32(255, 232, 168, 255);
                    else if (!affordable) slot.Background.color = new Color32(205, 185, 165, 220);
                    else slot.Background.color = Color.white;
                }

                if (slot.SelectionOutline != null)
                {
                    slot.SelectionOutline.enabled = selected;
                }

                BuildItemDef captured = def;
                slot.Button.onClick.AddListener(() =>
                {
                    SelectBuildItem(captured);
                    ToastNotificationUI.Show($"{captured.DisplayName} elde — yerleştirmek için sol tıkla!", ToastType.Info, captured.Icon);
                });
            }
        }

        private static string GetCategoryDisplayName(BuildCategory cat)
        {
            switch (cat)
            {
                case BuildCategory.Fences: return "ÇİTLER";
                case BuildCategory.Farming: return "TARLA";
                case BuildCategory.Structures: return "YAPILAR";
                case BuildCategory.Decor: return "DEKOR";
                case BuildCategory.Animals: return "HAYVANLAR";
                default: return "İNŞA";
            }
        }

        private static string BuildCompactCostLabel(BuildItemDef def)
        {
            List<string> parts = new List<string>(4);
            if (def.WoodCost > 0) parts.Add($"{def.WoodCost} Odun");
            if (def.StoneCost > 0) parts.Add($"{def.StoneCost} Taş");
            if (def.WheatCost > 0) parts.Add($"{def.WheatCost} Buğday");
            if (def.GoldCost > 0) parts.Add($"{def.GoldCost}g");
            return parts.Count > 0 ? string.Join(" • ", parts) : "Ücretsiz";
        }

        [Serializable]
        private class ExternalBuildManifest
        {
            public ExternalBuildModelEntry[] items;
        }

        [Serializable]
        private class ExternalBuildModelEntry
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
            public ExternalMaterialEntry[] materials;
            public ExternalDoorEntry[] doors;
        }

        [Serializable]
        private class ExternalDoorEntry
        {
            public string name;
            public string resourcePath;
            public float[] hingeLocalPos;
            public float[] closedEuler;
            public float[] openEuler;
        }

        [Serializable]
        private class ExternalMaterialEntry
        {
            public string matName;
            public string texFile;
            public string texResourcePath;
            public float[] color;
            public float metallic;
            public float smoothness;
        }

        private void LoadExternalBuildModelsFromResources()
        {
            TextAsset manifestAsset = Resources.Load<TextAsset>("BuildModels/manifest");
            if (manifestAsset == null || string.IsNullOrWhiteSpace(manifestAsset.text)) return;

            ExternalBuildManifest manifest = JsonUtility.FromJson<ExternalBuildManifest>(manifestAsset.text);
            if (manifest == null || manifest.items == null || manifest.items.Length == 0) return;

            if (_runtimeTemplatesRoot == null)
            {
                _runtimeTemplatesRoot = new GameObject("BuildRuntimeModelTemplates");
                _runtimeTemplatesRoot.SetActive(false);
            }

            // Obtain pipeline-compatible default Lit material once via temporary primitive
            GameObject tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Material baseLitMat = tempCube.GetComponent<Renderer>().sharedMaterial;
            Destroy(tempCube);

            List<BuildItemDef> catalogList = _catalog != null ? new List<BuildItemDef>(_catalog) : new List<BuildItemDef>();

            for (int i = 0; i < manifest.items.Length; i++)
            {
                ExternalBuildModelEntry entry = manifest.items[i];
                if (entry == null || string.IsNullOrEmpty(entry.modelResourcePath)) continue;

                bool usedCustomPrefab = false;
                Vector3 customWorldSize = Vector3.zero;
                GameObject template = null;
                Material[] builtMats = null;

                if (entry.id == "barn_custom")
                {
                    BarnAssetConfig barnCfg = Resources.Load<BarnAssetConfig>("Environment/BarnAssetConfig");
                    if (barnCfg != null && barnCfg.BarnPrefab != null)
                    {
                        template = Instantiate(barnCfg.BarnPrefab, _runtimeTemplatesRoot.transform);
                        template.name = $"Template_{entry.id}";
                        template.transform.localPosition = Vector3.zero;
                        template.transform.localRotation = Quaternion.identity;
                        template.transform.localScale = Vector3.one;
                        customWorldSize = barnCfg.WorldSize;
                        usedCustomPrefab = true;
                    }
                }
                else if (entry.id == "animal_barn_custom")
                {
                    AnimalBarnAssetConfig animalBarnCfg = Resources.Load<AnimalBarnAssetConfig>("Environment/AnimalBarnAssetConfig");
                    if (animalBarnCfg != null && animalBarnCfg.AnimalBarnPrefab != null)
                    {
                        template = Instantiate(animalBarnCfg.AnimalBarnPrefab, _runtimeTemplatesRoot.transform);
                        template.name = $"Template_{entry.id}";
                        template.transform.localPosition = Vector3.zero;
                        template.transform.localRotation = Quaternion.identity;
                        template.transform.localScale = Vector3.one;
                        customWorldSize = animalBarnCfg.WorldSize;
                        usedCustomPrefab = true;
                    }
                }

                if (!usedCustomPrefab)
                {
                    GameObject rawModel = Resources.Load<GameObject>(entry.modelResourcePath);
                    if (rawModel == null) continue;

                    template = Instantiate(rawModel, _runtimeTemplatesRoot.transform);
                    template.name = $"Template_{entry.id}";
                    template.transform.localPosition = Vector3.zero;
                    template.transform.localRotation = Quaternion.identity;
                    template.transform.localScale = Vector3.one;

                    // Build URP Lit materials for all submeshes
                    if (entry.materials != null && entry.materials.Length > 0 && baseLitMat != null)
                    {
                        builtMats = new Material[entry.materials.Length];
                        for (int m = 0; m < entry.materials.Length; m++)
                        {
                            ExternalMaterialEntry ms = entry.materials[m];
                            Material mat = new Material(baseLitMat);
                            mat.name = ms.matName;

                            Color col = (ms.color != null && ms.color.Length >= 4)
                                ? new Color(ms.color[0], ms.color[1], ms.color[2], ms.color[3])
                                : Color.white;
                            mat.color = col;
                            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);

                            if (!string.IsNullOrEmpty(ms.texResourcePath))
                            {
                                Texture2D tex = Resources.Load<Texture2D>(ms.texResourcePath);
                                if (tex != null)
                                {
                                    tex.wrapMode = TextureWrapMode.Repeat;
                                    mat.mainTexture = tex;
                                    if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                                }
                            }

                            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", ms.metallic);
                            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", ms.smoothness);
                            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
                            builtMats[m] = mat;
                        }

                        Renderer[] renderers = template.GetComponentsInChildren<Renderer>(true);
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
                                    if (builtMats[b] != null && slotName.StartsWith(builtMats[b].name))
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

                    // Instantiate hinged door leaves if defined in manifest
                    if (entry.doors != null && entry.doors.Length > 0)
                    {
                        AttachHingedDoorLeavesFromResources(template, entry.doors, builtMats);
                    }
                }

                // Resolve 2D icon Sprite (works whether imported as Sprite or Texture2D)
                Sprite iconSprite = null;
                if (!string.IsNullOrEmpty(entry.iconResourcePath))
                {
                    iconSprite = Resources.Load<Sprite>(entry.iconResourcePath);
                    if (iconSprite == null)
                    {
                        Texture2D iconTex = Resources.Load<Texture2D>(entry.iconResourcePath);
                        if (iconTex != null)
                        {
                            iconSprite = Sprite.Create(
                                iconTex,
                                new Rect(0f, 0f, iconTex.width, iconTex.height),
                                new Vector2(0.5f, 0.5f),
                                100f);
                        }
                    }
                }

                if (entry.hiddenFromCatalog || entry.id == "barn_custom_interior") continue;

                Vector3 wSize = (entry.worldSize != null && entry.worldSize.Length >= 3)
                    ? new Vector3(entry.worldSize[0], entry.worldSize[1], entry.worldSize[2])
                    : new Vector3(1.5f, 1.5f, 1.5f);

                if (usedCustomPrefab)
                {
                    if (customWorldSize.sqrMagnitude > 0.1f)
                    {
                        wSize = customWorldSize;
                    }
                }
                else
                {
                    float scaleFactor = GetEnterableScaleFactor(entry.id);
                    if (scaleFactor > 1.01f)
                    {
                        template.transform.localScale = Vector3.one * scaleFactor;
                        wSize *= scaleFactor;
                    }
                }

                BuildItemDef targetDef = null;
                for (int c = 0; c < catalogList.Count; c++)
                {
                    BuildItemDef existing = catalogList[c];
                    if (existing == null) continue;
                    if (existing.Id == entry.id || (!string.IsNullOrEmpty(entry.replaceId) && existing.Id == entry.replaceId))
                    {
                        targetDef = existing;
                        break;
                    }
                }

                if (targetDef == null)
                {
                    targetDef = new BuildItemDef();
                    catalogList.Add(targetDef);
                }

                targetDef.Id = entry.id;
                targetDef.DisplayName = entry.displayName;
                targetDef.Category = (BuildCategory)entry.category;
                if (iconSprite != null) targetDef.Icon = iconSprite;
                targetDef.WoodCost = entry.woodCost;
                targetDef.StoneCost = entry.stoneCost;
                targetDef.WheatCost = entry.wheatCost;
                targetDef.GoldCost = entry.goldCost;
                targetDef.AlignToSlope = entry.alignToSlope;
                targetDef.WorldSize = wSize;
                targetDef.StructurePrefab = template;
                targetDef.IsUserAddedModel = true;

                // Pre-attach walkable perimeter colliders so GroundStructureBottomAndEnsureCollider preserves open doorways
                if (!usedCustomPrefab)
                {
                    SetupWalkableCollidersAndDoors(template, entry.id, entry.doors, builtMats);
                }
            }

            // Phase 4: Register Hay Day Production Buildings (Yem Değirmeni, Fırın, Mandıra, Şeker Değirmeni) in Build Menu
            EnsureProductionBuildEntry(catalogList, ProductionMachineCatalog.FeedMillId, "Yem Değirmeni", 140, new Vector3(3.4f, 3.6f, 3.4f), new Color32(166, 116, 68, 255));
            EnsureProductionBuildEntry(catalogList, ProductionMachineCatalog.BakeryId, "Fırın", 120, new Vector3(3.4f, 2.8f, 3.0f), new Color32(198, 122, 68, 255));
            EnsureProductionBuildEntry(catalogList, ProductionMachineCatalog.DairyId, "Mandıra", 180, new Vector3(3.6f, 2.8f, 3.2f), new Color32(108, 152, 196, 255));
            EnsureProductionBuildEntry(catalogList, ProductionMachineCatalog.SugarMillId, "Şeker Değirmeni", 220, new Vector3(3.4f, 2.7f, 3.0f), new Color32(204, 156, 68, 255));

            // Phase 8: Register Hay Day Orchard Fruit Trees (Elma Ağacı & Kiraz Ağacı) under TARLA (Farming)
            FruitTreeCatalog.EnsureFruitItemsRegistered();
            EnsureFruitTreeBuildEntry(catalogList, FruitTreeCatalog.AppleTreeSpec);
            EnsureFruitTreeBuildEntry(catalogList, FruitTreeCatalog.CherryTreeSpec);

            // Register custom 3D Cow ("İnek"), Chicken ("Tavuk"), Rooster ("Horoz"), Sheep ("Koyun") & Beehive ("Arı Kovanı") under HAYVANLAR (Animals)
            EnsureCowBuildEntry(catalogList);
            EnsureChickenBuildEntry(catalogList);
            EnsureRoosterBuildEntry(catalogList);
            EnsureSheepBuildEntry(catalogList);
            EnsureBeehiveBuildEntry(catalogList);

            // Remove legacy multi-picket 'wood_fence' from the build catalog so only the clean modular single fence
            // ('fence_post_single' / "Bahçe Çiti") and 'fence_gate_wood' ("Çit Kapısı") appear in ÇİTLER!
            catalogList.RemoveAll(item => item != null && item.Id == "wood_fence");

            _catalog = catalogList.ToArray();
        }

        /// <summary>
        /// Enforces Pure Hay Day Gold Economy across the entire Build Catalog:
        /// removes legacy Wood/Stone/Wheat build costs and sets balanced Gold prices so players
        /// progress purely through farming, animals, production machines, and orders.
        /// </summary>
        private void ApplyPureHayDayGoldEconomy()
        {
            if (_catalog == null) return;

            for (int i = 0; i < _catalog.Length; i++)
            {
                BuildItemDef def = _catalog[i];
                if (def == null) continue;

                def.WoodCost = 0;
                def.StoneCost = 0;
                def.WheatCost = 0;
                def.UnlockLevel = FarmStoryProgression.GetBuildItemUnlockLevel(def.Id);

                switch (def.Id)
                {
                    case "wood_fence": def.GoldCost = 8; break;
                    case "fence_gate_wood":
                    case "fence_gate": def.GoldCost = 20; break;
                    case "fence_post_single":
                    case "corner_post":
                        def.DisplayName = "Bahçe Çiti";
                        def.GoldCost = 8;
                        break;
                    case "stone_wall": def.GoldCost = 15; break;
                    case "stone_path_tile":
                    case "stone_path": def.GoldCost = 5; break;
                    case "lantern_post_iron":
                    case "lantern_post": def.GoldCost = 25; break;
                    case "chicken_coop_custom":
                        def.GoldCost = 160;
                        def.Category = BuildCategory.Animals;
                        break;
                    case "animal_barn_custom":
                        def.GoldCost = 320;
                        def.Category = BuildCategory.Animals;
                        break;
                    case "farm_cow":
                        def.GoldCost = 120;
                        def.Category = BuildCategory.Animals;
                        break;
                    case "farm_chicken":
                        def.GoldCost = 45;
                        def.Category = BuildCategory.Animals;
                        break;
                    case "farm_rooster":
                        def.GoldCost = 65;
                        def.Category = BuildCategory.Animals;
                        break;
                    case "farm_sheep":
                        def.GoldCost = 110;
                        def.Category = BuildCategory.Animals;
                        break;
                    case "bee_hive_custom":
                        def.GoldCost = 140;
                        def.Category = BuildCategory.Animals;
                        break;
                    case "barn_custom": def.GoldCost = 260; break;
                    case "silo": def.GoldCost = 240; break;
                    case FruitTreeCatalog.AppleTreeId: def.GoldCost = FruitTreeCatalog.AppleTreeSpec.BuildGoldCost; break;
                    case FruitTreeCatalog.CherryTreeId: def.GoldCost = FruitTreeCatalog.CherryTreeSpec.BuildGoldCost; break;
                    default:
                        if (def.Id != "soil_plot" && def.GoldCost <= 0 && string.IsNullOrEmpty(def.InventoryItemId))
                        {
                            def.GoldCost = 35;
                        }
                        break;
                }
            }

            // Filter out legacy primitive-cube placeholder entries that lack a real prefab
            // (soil_plot & packed inventory items are kept because they have dedicated handlers).
            List<BuildItemDef> cleaned = new List<BuildItemDef>(_catalog.Length);
            for (int i = 0; i < _catalog.Length; i++)
            {
                BuildItemDef def = _catalog[i];
                if (def == null) continue;
                if (def.StructurePrefab == null &&
                    def.Id != "soil_plot" &&
                    string.IsNullOrEmpty(def.InventoryItemId))
                {
                    continue;
                }
                cleaned.Add(def);
            }
            _catalog = cleaned.ToArray();
        }

        /// <summary>
        /// Normalizes modular square-grid templates (wood_fence, fence_gate_wood, stone_path_tile) to exact
        /// 1.50m WorldSquareGrid proportions so fences & gates sit flush along soil plot edges, corners interlock
        /// cleanly at 0.00m, and stone paths tile seamlessly beside soil squares!
        /// </summary>
        private void NormalizeModularGridTemplates()
        {
            if (_catalog == null || _catalog.Length == 0) return;

            if (_runtimeTemplatesRoot == null)
            {
                _runtimeTemplatesRoot = new GameObject("BuildMenuRuntimeTemplates");
                _runtimeTemplatesRoot.SetActive(false);
            }

            for (int i = 0; i < _catalog.Length; i++)
            {
                BuildItemDef def = _catalog[i];
                if (def == null || def.StructurePrefab == null) continue;

                if (IsPanelFenceItem(def.Id))
                {
                    GameObject tpl = Instantiate(def.StructurePrefab, _runtimeTemplatesRoot.transform);
                    tpl.name = $"NormalizedTemplate_{def.Id}";
                    tpl.transform.localPosition = Vector3.zero;
                    tpl.transform.localRotation = Quaternion.identity;
                    tpl.SetActive(true);

                    Renderer[] rends = tpl.GetComponentsInChildren<Renderer>(true);
                    if (rends.Length > 0)
                    {
                        Bounds b = rends[0].bounds;
                        for (int r = 1; r < rends.Length; r++)
                        {
                            if (rends[r] != null) b.Encapsulate(rends[r].bounds);
                        }

                        bool spansX = b.size.x >= b.size.z;
                        float span = spansX ? b.size.x : b.size.z;
                        float targetLen = WorldSquareGrid.CellSize + 0.04f; // 1.54m -> 2cm corner interlock!
                        if (span > targetLen + 0.08f)
                        {
                            float mid = spansX ? b.center.x : b.center.z;
                            FenceMeshSlicer.SliceObjectAlongLocalAxis(tpl, spansX, mid - targetLen * 0.5f, mid + targetLen * 0.5f);
                        }
                        FenceMeshSlicer.RecenterMeshBoundsXZ(tpl);
                        def.WorldSize = new Vector3(WorldSquareGrid.CellSize, Mathf.Max(0.8f, b.size.y), 0.22f);
                    }

                    tpl.SetActive(false);
                    def.StructurePrefab = tpl;
                }
                else if (IsModularFenceGateItem(def.Id))
                {
                    GameObject tpl = def.StructurePrefab.transform.parent == _runtimeTemplatesRoot.transform
                        ? def.StructurePrefab
                        : Instantiate(def.StructurePrefab, _runtimeTemplatesRoot.transform);
                    tpl.name = $"NormalizedTemplate_{def.Id}";
                    tpl.transform.localPosition = Vector3.zero;
                    tpl.transform.localRotation = Quaternion.identity;
                    tpl.SetActive(true);

                    Renderer[] rends = tpl.GetComponentsInChildren<Renderer>(true);
                    if (rends.Length > 0)
                    {
                        Bounds b = rends[0].bounds;
                        for (int r = 1; r < rends.Length; r++)
                        {
                            if (rends[r] != null) b.Encapsulate(rends[r].bounds);
                        }

                        bool spansX = b.size.x >= b.size.z;
                        float width = spansX ? b.size.x : b.size.z;
                        float targetGateWidth = WorldSquareGrid.CellSize + 0.02f; // 1.52m -> exact 1 square edge!
                        if (width > 0.2f && Mathf.Abs(width - targetGateWidth) > 0.06f)
                        {
                            float scaleSpan = targetGateWidth / width;
                            float scaleY = Mathf.Clamp(scaleSpan * 1.18f, 0.85f, 1.0f);
                            float scaleThick = Mathf.Max(0.85f, scaleSpan);
                            Vector3 sc = tpl.transform.localScale;
                            tpl.transform.localScale = spansX
                                ? new Vector3(sc.x * scaleSpan, sc.y * scaleY, sc.z * scaleThick)
                                : new Vector3(sc.x * scaleThick, sc.y * scaleY, sc.z * scaleSpan);
                        }
                        def.WorldSize = new Vector3(WorldSquareGrid.CellSize, Mathf.Max(1.0f, b.size.y * 0.9f), 0.22f);
                    }

                    tpl.SetActive(false);
                    def.StructurePrefab = tpl;
                }
                else if (IsModularPathItem(def.Id))
                {
                    GameObject tpl = def.StructurePrefab.transform.parent == _runtimeTemplatesRoot.transform
                        ? def.StructurePrefab
                        : Instantiate(def.StructurePrefab, _runtimeTemplatesRoot.transform);
                    tpl.name = $"NormalizedTemplate_{def.Id}";
                    tpl.transform.localPosition = Vector3.zero;
                    tpl.transform.localRotation = Quaternion.identity;
                    tpl.SetActive(true);

                    Renderer[] rends = tpl.GetComponentsInChildren<Renderer>(true);
                    if (rends.Length > 0)
                    {
                        Bounds b = rends[0].bounds;
                        for (int r = 1; r < rends.Length; r++)
                        {
                            if (rends[r] != null) b.Encapsulate(rends[r].bounds);
                        }

                        if (b.size.x > 0.2f && b.size.z > 0.2f)
                        {
                            float sx = WorldSquareGrid.CellSize / b.size.x;
                            float sz = WorldSquareGrid.CellSize / b.size.z;
                            Vector3 sc = tpl.transform.localScale;
                            tpl.transform.localScale = new Vector3(sc.x * sx, sc.y, sc.z * sz);
                        }
                        def.WorldSize = new Vector3(WorldSquareGrid.CellSize, 0.08f, WorldSquareGrid.CellSize);
                    }

                    tpl.SetActive(false);
                    def.StructurePrefab = tpl;
                }
            }
        }

        private void EnsureProductionBuildEntry(List<BuildItemDef> catalogList, string machineId, string displayName, int goldCost, Vector3 size, Color color)
        {
            ProductionBuildingAssetConfig customCfg = ProductionMachineCatalog.GetCustomBuildingConfig(machineId);
            bool hasCustomPrefab = customCfg != null && customCfg.BuildingPrefab != null;

            BuildItemDef existing = null;
            for (int i = 0; i < catalogList.Count; i++)
            {
                if (catalogList[i] != null && catalogList[i].Id == machineId)
                {
                    existing = catalogList[i];
                    break;
                }
            }

            if (existing != null && !hasCustomPrefab) return;

            GameObject template = ProductionMachineCatalog.BuildStylizedMachineModel(machineId, $"Template_{machineId}");
            template.transform.SetParent(_runtimeTemplatesRoot.transform, false);
            template.transform.localPosition = Vector3.zero;
            template.transform.localRotation = Quaternion.identity;
            template.transform.localScale = Vector3.one;
            template.SetActive(false);

            Vector3 resolvedSize = (hasCustomPrefab && customCfg.WorldSize.sqrMagnitude > 0.1f)
                ? customCfg.WorldSize
                : size;
            Sprite resolvedIcon = (customCfg != null && customCfg.BuildingIcon != null)
                ? customCfg.BuildingIcon
                : (existing != null && existing.Icon != null
                    ? existing.Icon
                    : ProductionMachineCatalog.GetOrCreateMachineIcon(machineId));

            if (existing == null)
            {
                existing = new BuildItemDef();
                if (hasCustomPrefab) catalogList.Insert(0, existing);
                else catalogList.Add(existing);
            }
            else if (hasCustomPrefab)
            {
                catalogList.Remove(existing);
                catalogList.Insert(0, existing);
            }

            existing.Id = machineId;
            existing.DisplayName = displayName;
            existing.Category = BuildCategory.Structures;
            existing.Icon = resolvedIcon;
            existing.GoldCost = goldCost;
            existing.WorldSize = resolvedSize;
            existing.StructureColor = color;
            existing.StructurePrefab = template;
            if (hasCustomPrefab) existing.IsUserAddedModel = true;
        }

        private void EnsureFruitTreeBuildEntry(List<BuildItemDef> catalogList, FruitTreeSpec spec)
        {
            for (int i = 0; i < catalogList.Count; i++)
            {
                if (catalogList[i] != null && catalogList[i].Id == spec.TreeStructureId) return;
            }

            GameObject template = FruitTreeCatalog.BuildStylizedFruitTreeModel(spec.TreeStructureId, $"Template_{spec.TreeStructureId}");
            template.transform.SetParent(_runtimeTemplatesRoot.transform, false);
            template.SetActive(false);

            Sprite icon = FruitTreeCatalog.GetOrCreateIcon(spec.TreeStructureId, spec.FruitColor, spec.FoliageHealthyColor);

            catalogList.Add(new BuildItemDef
            {
                Id = spec.TreeStructureId,
                DisplayName = spec.DisplayName,
                Category = BuildCategory.Farming,
                Icon = icon,
                GoldCost = spec.BuildGoldCost,
                WorldSize = new Vector3(1.5f, 3.2f, 1.5f),
                StructureColor = spec.FoliageHealthyColor,
                StructurePrefab = template
            });
        }

        private void EnsureCowBuildEntry(List<BuildItemDef> catalogList)
        {
            CowAssetConfig cowCfg = Resources.Load<CowAssetConfig>("Environment/CowAssetConfig");
            if (cowCfg == null || cowCfg.CowPrefab == null) return;

            GameObject template = Instantiate(cowCfg.CowPrefab, _runtimeTemplatesRoot.transform);
            template.name = "Template_farm_cow";
            template.transform.localPosition = Vector3.zero;
            template.transform.localRotation = Quaternion.identity;
            template.transform.localScale = Vector3.one;
            template.SetActive(false);

            Vector3 size = cowCfg.WorldSize.sqrMagnitude > 0.05f
                ? cowCfg.WorldSize
                : new Vector3(0.82f, 1.52f, 2.65f);

            BuildItemDef existing = null;
            for (int i = 0; i < catalogList.Count; i++)
            {
                if (catalogList[i] != null && catalogList[i].Id == "farm_cow")
                {
                    existing = catalogList[i];
                    break;
                }
            }

            if (existing == null)
            {
                existing = new BuildItemDef();
                catalogList.Insert(0, existing);
            }

            existing.Id = "farm_cow";
            existing.DisplayName = "İnek";
            existing.Category = BuildCategory.Animals;
            existing.Icon = cowCfg.CowIcon;
            existing.GoldCost = 120;
            existing.WorldSize = size;
            existing.StructureColor = new Color32(238, 234, 226, 255);
            existing.StructurePrefab = template;
            existing.IsUserAddedModel = true;
        }

        private void EnsureChickenBuildEntry(List<BuildItemDef> catalogList)
        {
            ChickenAssetConfig chickenCfg = Resources.Load<ChickenAssetConfig>("Environment/ChickenAssetConfig");
            if (chickenCfg == null || chickenCfg.ChickenPrefab == null) return;

            GameObject template = Instantiate(chickenCfg.ChickenPrefab, _runtimeTemplatesRoot.transform);
            template.name = "Template_farm_chicken";
            template.transform.localPosition = Vector3.zero;
            template.transform.localRotation = Quaternion.identity;
            template.transform.localScale = Vector3.one;
            template.SetActive(false);

            Vector3 size = chickenCfg.WorldSize.sqrMagnitude > 0.02f
                ? chickenCfg.WorldSize
                : new Vector3(0.32f, 0.58f, 0.56f);

            BuildItemDef existing = null;
            for (int i = 0; i < catalogList.Count; i++)
            {
                if (catalogList[i] != null && catalogList[i].Id == "farm_chicken")
                {
                    existing = catalogList[i];
                    break;
                }
            }

            if (existing == null)
            {
                existing = new BuildItemDef();
                catalogList.Insert(0, existing);
            }

            existing.Id = "farm_chicken";
            existing.DisplayName = "Tavuk";
            existing.Category = BuildCategory.Animals;
            existing.Icon = chickenCfg.ChickenIcon;
            existing.GoldCost = 45;
            existing.WorldSize = size;
            existing.StructureColor = new Color32(218, 178, 132, 255);
            existing.StructurePrefab = template;
            existing.IsUserAddedModel = true;
        }

        private void EnsureSheepBuildEntry(List<BuildItemDef> catalogList)
        {
            SheepAssetConfig sheepCfg = Resources.Load<SheepAssetConfig>("Environment/SheepAssetConfig");
            if (sheepCfg == null || sheepCfg.SheepPrefab == null) return;

            GameObject template = Instantiate(sheepCfg.SheepPrefab, _runtimeTemplatesRoot.transform);
            template.name = "Template_farm_sheep";
            template.transform.localPosition = Vector3.zero;
            template.transform.localRotation = Quaternion.identity;
            template.transform.localScale = Vector3.one;
            template.SetActive(false);

            Vector3 size = sheepCfg.WorldSize.sqrMagnitude > 0.03f
                ? sheepCfg.WorldSize
                : new Vector3(0.57f, 1.07f, 1.41f);

            BuildItemDef existing = null;
            for (int i = 0; i < catalogList.Count; i++)
            {
                if (catalogList[i] != null && catalogList[i].Id == "farm_sheep")
                {
                    existing = catalogList[i];
                    break;
                }
            }

            if (existing == null)
            {
                existing = new BuildItemDef();
                catalogList.Insert(0, existing);
            }

            existing.Id = "farm_sheep";
            existing.DisplayName = "Koyun";
            existing.Category = BuildCategory.Animals;
            existing.Icon = sheepCfg.SheepIcon;
            existing.GoldCost = 110;
            existing.WorldSize = size;
            existing.StructureColor = new Color32(244, 240, 232, 255);
            existing.StructurePrefab = template;
            existing.IsUserAddedModel = true;
        }

        private void EnsureRoosterBuildEntry(List<BuildItemDef> catalogList)
        {
            RoosterAssetConfig roosterCfg = Resources.Load<RoosterAssetConfig>("Environment/RoosterAssetConfig");
            if (roosterCfg == null || roosterCfg.RoosterPrefab == null) return;

            GameObject template = Instantiate(roosterCfg.RoosterPrefab, _runtimeTemplatesRoot.transform);
            template.name = "Template_farm_rooster";
            template.transform.localPosition = Vector3.zero;
            template.transform.localRotation = Quaternion.identity;
            template.transform.localScale = Vector3.one;
            template.SetActive(false);

            Vector3 size = roosterCfg.WorldSize.sqrMagnitude > 0.02f
                ? roosterCfg.WorldSize
                : new Vector3(0.36f, 0.67f, 0.76f);

            BuildItemDef existing = null;
            for (int i = 0; i < catalogList.Count; i++)
            {
                if (catalogList[i] != null && catalogList[i].Id == "farm_rooster")
                {
                    existing = catalogList[i];
                    break;
                }
            }

            if (existing == null)
            {
                existing = new BuildItemDef();
                catalogList.Insert(0, existing);
            }

            existing.Id = "farm_rooster";
            existing.DisplayName = "Horoz";
            existing.Category = BuildCategory.Animals;
            existing.Icon = roosterCfg.RoosterIcon;
            existing.GoldCost = 65;
            existing.WorldSize = size;
            existing.StructureColor = new Color32(198, 92, 42, 255);
            existing.StructurePrefab = template;
            existing.IsUserAddedModel = true;
        }

        private void EnsureBeehiveBuildEntry(List<BuildItemDef> catalogList)
        {
            BeehiveAssetConfig hiveCfg = Resources.Load<BeehiveAssetConfig>("Environment/BeehiveAssetConfig");
            if (hiveCfg == null || hiveCfg.BeehivePrefab == null) return;

            GameObject template = Instantiate(hiveCfg.BeehivePrefab, _runtimeTemplatesRoot.transform);
            template.name = "Template_bee_hive_custom";
            template.transform.localPosition = Vector3.zero;
            template.transform.localRotation = Quaternion.identity;
            template.transform.localScale = Vector3.one;
            template.SetActive(false);

            Vector3 size = hiveCfg.WorldSize.sqrMagnitude > 0.05f
                ? hiveCfg.WorldSize
                : new Vector3(0.77f, 1.12f, 0.82f);

            BuildItemDef existing = null;
            for (int i = 0; i < catalogList.Count; i++)
            {
                if (catalogList[i] != null && catalogList[i].Id == "bee_hive_custom")
                {
                    existing = catalogList[i];
                    break;
                }
            }

            if (existing == null)
            {
                existing = new BuildItemDef();
                catalogList.Insert(0, existing);
            }

            existing.Id = "bee_hive_custom";
            existing.DisplayName = "Arı Kovanı";
            existing.Category = BuildCategory.Animals;
            existing.Icon = hiveCfg.BeehiveIcon;
            existing.GoldCost = 140;
            existing.WorldSize = size;
            existing.StructureColor = new Color32(188, 138, 78, 255);
            existing.StructurePrefab = template;
            existing.IsUserAddedModel = true;
        }

        private static void AttachHingedDoorLeavesFromResources(GameObject template, ExternalDoorEntry[] doors, Material[] builtMats)
        {
            for (int d = 0; d < doors.Length; d++)
            {
                ExternalDoorEntry de = doors[d];
                if (de == null || string.IsNullOrEmpty(de.resourcePath)) continue;

                GameObject doorAsset = Resources.Load<GameObject>(de.resourcePath);
                if (doorAsset == null) continue;

                GameObject hingeGo = new GameObject($"Hinge_{de.name}");
                hingeGo.transform.SetParent(template.transform, false);
                Vector3 hp = (de.hingeLocalPos != null && de.hingeLocalPos.Length >= 3)
                    ? new Vector3(de.hingeLocalPos[0], de.hingeLocalPos[1], de.hingeLocalPos[2])
                    : Vector3.zero;
                hingeGo.transform.localPosition = hp;
                hingeGo.transform.localRotation = Quaternion.identity;

                GameObject leafObj = Instantiate(doorAsset, hingeGo.transform, false);
                leafObj.name = de.name;
                leafObj.transform.localPosition = Vector3.zero;
                leafObj.transform.localRotation = Quaternion.identity;

                if (builtMats != null && builtMats.Length > 0)
                {
                    Renderer[] renderers = leafObj.GetComponentsInChildren<Renderer>(true);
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
                                if (builtMats[b] != null && slotName.StartsWith(builtMats[b].name))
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
            }
        }

        private static void SetupWalkableCollidersAndDoors(GameObject target, string itemId, ExternalDoorEntry[] doorSpecs, Material[] builtMats)
        {
            if (target == null || doorSpecs == null || doorSpecs.Length == 0) return;

            var leaves = new List<HingedDoorInteractable.DoorLeaf>();
            for (int i = 0; i < doorSpecs.Length; i++)
            {
                ExternalDoorEntry de = doorSpecs[i];
                if (de == null) continue;
                Transform hinge = target.transform.Find($"Hinge_{de.name}");
                if (hinge == null) continue;

                Vector3 closedE = (de.closedEuler != null && de.closedEuler.Length >= 3)
                    ? new Vector3(de.closedEuler[0], de.closedEuler[1], de.closedEuler[2])
                    : Vector3.zero;
                Vector3 openE = (de.openEuler != null && de.openEuler.Length >= 3)
                    ? new Vector3(de.openEuler[0], de.openEuler[1], de.openEuler[2])
                    : new Vector3(0f, 95f, 0f);

                leaves.Add(new HingedDoorInteractable.DoorLeaf
                {
                    Hinge = hinge,
                    ClosedEuler = closedE,
                    OpenEuler = openE
                });
            }

            if (leaves.Count == 0) return;

            Material wallMat = (builtMats != null && builtMats.Length > 0) ? builtMats[0] : null;
            Material rampMat = (builtMats != null && builtMats.Length > 1) ? builtMats[1] : wallMat;

            var blockers = new List<Collider>();
            string openPrompt = "Kapıyı Aç";
            string closePrompt = "Kapıyı Kapat";

            if (itemId == "barn_custom")
            {
                openPrompt = "Ambar Kapısını Aç";
                closePrompt = "Ambar Kapısını Kapat";

                Material barnPlinthMat = (builtMats != null && builtMats.Length > 4) ? builtMats[4] : rampMat;

                // Keep original full-size brown wooden X-doors (1.0x inside 1.3x barn) with wide threshold ramp
                AddBoxCol(target, "FloorCol", new Vector3(0f, 0.14f, 0f), new Vector3(4.96f, 0.28f, 5.10f), false);
                AddBoxCol(target, "BackWallCol", new Vector3(0f, 2.4f, -2.48f), new Vector3(4.96f, 4.8f, 0.24f), false);
                AddBoxCol(target, "LeftWallCol", new Vector3(-2.36f, 2.4f, 0f), new Vector3(0.24f, 4.8f, 5.10f), false);
                AddBoxCol(target, "RightWallCol", new Vector3(2.36f, 2.4f, 0f), new Vector3(0.24f, 4.8f, 5.10f), false);
                AddBoxCol(target, "FrontWallLeftCol", new Vector3(-1.69f, 2.4f, 2.34f), new Vector3(1.58f, 4.8f, 0.24f), false);
                AddBoxCol(target, "FrontWallRightCol", new Vector3(1.69f, 2.4f, 2.34f), new Vector3(1.58f, 4.8f, 0.24f), false);
                AddSlopedRampFromThresholdToGround(target, "EntranceRamp", 1.84f, 0.29f, 2.34f, 3.85f, barnPlinthMat);
                blockers.Add(AddBoxCol(target, "DoorBlocker", new Vector3(0f, 1.35f, 2.34f), new Vector3(1.82f, 2.15f, 0.24f), false));
                AddBoxCol(target, "DoorInteractTrigger", new Vector3(0f, 1.30f, 2.75f), new Vector3(2.20f, 2.20f, 1.60f), true);
            }
            else if (itemId == "animal_barn_custom")
            {
                openPrompt = "Ahır Kapısını Aç";
                closePrompt = "Ahır Kapısını Kapat";

                // Scale doors to ~2.55m world height (0.24x inside 5x building) & frame remaining opening
                ResizeDoorHinge(target, "Hinge_door_back_left", new Vector3(-0.29f, 0.27f, -4.00f), 0.24f);
                ResizeDoorHinge(target, "Hinge_door_back_right", new Vector3(0.29f, 0.27f, -4.00f), 0.24f);
                AddVisualPanel(target, "DoorFillTop", new Vector3(0f, 1.71f, -4.00f), new Vector3(2.44f, 1.66f, 0.16f), wallMat);
                AddVisualPanel(target, "DoorFillLeft", new Vector3(-0.76f, 0.62f, -4.00f), new Vector3(0.94f, 0.56f, 0.16f), wallMat);
                AddVisualPanel(target, "DoorFillRight", new Vector3(0.76f, 0.62f, -4.00f), new Vector3(0.94f, 0.56f, 0.16f), wallMat);

                AddBoxCol(target, "FloorCol", new Vector3(0f, 0.18f, 0f), new Vector3(5.80f, 0.36f, 8.20f), false);
                AddBoxCol(target, "LeftWallCol", new Vector3(-2.85f, 2.6f, 0f), new Vector3(0.26f, 5.2f, 8.20f), false);
                AddBoxCol(target, "RightWallCol", new Vector3(2.85f, 2.6f, 0f), new Vector3(0.26f, 5.2f, 8.20f), false);
                AddBoxCol(target, "FrontWallCol", new Vector3(0f, 2.6f, 4.00f), new Vector3(5.80f, 5.2f, 0.26f), false);
                AddBoxCol(target, "BackWallLeftCol", new Vector3(-1.60f, 2.6f, -4.00f), new Vector3(2.60f, 5.2f, 0.26f), false);
                AddBoxCol(target, "BackWallRightCol", new Vector3(1.60f, 2.6f, -4.00f), new Vector3(2.60f, 5.2f, 0.26f), false);
                AddSlopedRampFromThresholdToGround(target, "EntranceRamp", 0.66f, 0.36f, -4.00f, -5.45f, rampMat);
                blockers.Add(AddBoxCol(target, "DoorBlockerBack", new Vector3(0f, 0.65f, -4.00f), new Vector3(0.62f, 0.60f, 0.24f), false));
                AddBoxCol(target, "DoorInteractTriggerBack", new Vector3(0f, 0.65f, -4.35f), new Vector3(1.20f, 1.00f, 1.30f), true);
            }
            else if (itemId == "chicken_coop_custom")
            {
                openPrompt = "Kümes Kapısını Aç";
                closePrompt = "Kümes Kapısını Kapat";

                // Original 1.0x coop scale with full-size gate + rear/side nesting box ("folluk kapısı") egg collection
                AddBoxCol(target, "FloorCol", new Vector3(0f, 0.10f, -0.45f), new Vector3(6.80f, 0.20f, 3.20f), false);
                AddBoxCol(target, "BackWallCol", new Vector3(0f, 1.5f, -2.05f), new Vector3(6.80f, 3.0f, 0.22f), false);
                AddBoxCol(target, "LeftWallCol", new Vector3(-3.35f, 1.5f, -0.45f), new Vector3(0.22f, 3.0f, 3.20f), false);
                AddBoxCol(target, "RightWallCol", new Vector3(3.35f, 1.5f, -0.45f), new Vector3(0.22f, 3.0f, 3.20f), false);
                AddBoxCol(target, "FrontLeftCol", new Vector3(-1.35f, 1.5f, 0.82f), new Vector3(4.00f, 3.0f, 0.22f), false);
                AddBoxCol(target, "FrontRightCol", new Vector3(2.85f, 1.5f, 0.82f), new Vector3(1.00f, 3.0f, 0.22f), false);
                blockers.Add(AddBoxCol(target, "DoorBlocker", new Vector3(1.50f, 0.95f, 0.82f), new Vector3(1.64f, 1.85f, 0.22f), false));
                BoxCollider coopDoorTrig = AddBoxCol(target, "DoorInteractTrigger", new Vector3(1.50f, 1.00f, 1.15f), new Vector3(1.66f, 1.90f, 1.12f), true);
                HingedDoorInteractable coopDoorCtrl = coopDoorTrig.gameObject.AddComponent<HingedDoorInteractable>();
                coopDoorCtrl.Configure(openPrompt, closePrompt, leaves.ToArray(), blockers.ToArray(), startOpen: false);

                if (target.GetComponent<ChickenCoopController>() == null)
                {
                    target.AddComponent<ChickenCoopController>();
                }

                // Egg-collection-only trigger at the rear/side nesting box ("folluk kapısı")
                GameObject nestGo = new GameObject("NestBoxEggTrigger");
                nestGo.transform.SetParent(target.transform, false);
                nestGo.transform.localPosition = new Vector3(-3.55f, 1.15f, -0.75f);
                BoxCollider nestCol = nestGo.AddComponent<BoxCollider>();
                nestCol.isTrigger = true;
                nestCol.center = Vector3.zero;
                nestCol.size = new Vector3(1.90f, 2.30f, 3.20f);
                nestGo.AddComponent<CoopEggNestInteractable>();
                return;
            }
            else if (itemId == "fence_gate_wood")
            {
                openPrompt = "Çit Kapısını Aç";
                closePrompt = "Çit Kapısını Kapat";
                AddBoxCol(target, "LeftPostCol", new Vector3(-0.92f, 0.67f, 0f), new Vector3(0.18f, 1.34f, 0.20f), false);
                AddBoxCol(target, "RightPostCol", new Vector3(0.92f, 0.67f, 0f), new Vector3(0.18f, 1.34f, 0.20f), false);
                blockers.Add(AddBoxCol(target, "DoorBlocker", new Vector3(0f, 0.65f, 0f), new Vector3(1.68f, 1.30f, 0.22f), false));
                AddBoxCol(target, "DoorInteractTrigger", new Vector3(0f, 0.8f, 0f), new Vector3(2.4f, 1.8f, 2.2f), true);
            }

            HingedDoorInteractable doorCtrl = target.GetComponent<HingedDoorInteractable>() ?? target.AddComponent<HingedDoorInteractable>();
            doorCtrl.Configure(openPrompt, closePrompt, leaves.ToArray(), blockers.ToArray(), startOpen: false);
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
            if (c != null) Destroy(c);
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

        private static void AttachStructureInteractionIfApplicable(GameObject instance, string itemId)
        {
            if (instance == null || string.IsNullOrEmpty(itemId)) return;

            if (itemId == "merchant_shop")
            {
                BoxCollider triggerCol = instance.AddComponent<BoxCollider>();
                triggerCol.isTrigger = true;
                triggerCol.center = new Vector3(0f, 1.8f, 0.45f);
                triggerCol.size = new Vector3(6.2f, 3.6f, 5.6f);

                WorldStationInteractable station = instance.GetComponent<WorldStationInteractable>();
                if (station == null) station = instance.AddComponent<WorldStationInteractable>();
                station.Configure(WorldStationKind.MerchantShop);

                MerchantShopkeeperAnimator.EnsureAttachedToShop(instance);
            }
            else if (itemId == "watering_trough")
            {
                BoxCollider triggerCol = instance.AddComponent<BoxCollider>();
                triggerCol.isTrigger = true;
                triggerCol.center = new Vector3(0f, 0.7f, 0f);
                triggerCol.size = new Vector3(2.4f, 1.6f, 1.6f);

                WorldStationInteractable station = instance.GetComponent<WorldStationInteractable>();
                if (station == null) station = instance.AddComponent<WorldStationInteractable>();
                station.Configure(WorldStationKind.WaterWell);
            }
            else if (itemId == "barn_custom")
            {
                // Migrate legacy root HingedDoorInteractable onto DoorInteractTrigger so walls/floor
                // resolve to Ambar Deposu while aiming at the front doorway still opens/closes the door.
                HingedDoorInteractable rootDoor = instance.GetComponent<HingedDoorInteractable>();
                Transform doorTrig = instance.transform.Find("DoorInteractTrigger");
                if (rootDoor != null && doorTrig != null)
                {
                    HingedDoorInteractable childDoor = doorTrig.GetComponent<HingedDoorInteractable>();
                    if (childDoor == null) childDoor = doorTrig.gameObject.AddComponent<HingedDoorInteractable>();
                    rootDoor.CopyConfigTo(childDoor);
                    Destroy(rootDoor);
                }

                WorldStationInteractable rootBarnStation = instance.GetComponent<WorldStationInteractable>();
                if (rootBarnStation == null) rootBarnStation = instance.AddComponent<WorldStationInteractable>();
                rootBarnStation.Configure(WorldStationKind.FarmBarn);

                if (instance.transform.Find("AmbarDepoEtkilesim") == null)
                {
                    AddBarnStorageTriggerZone(instance, "AmbarDepoEtkilesim", new Vector3(0f, 1.30f, -0.50f), new Vector3(4.20f, 2.60f, 3.90f));
                    AddBarnStorageTriggerZone(instance, "AmbarDepoYanSol", new Vector3(-2.75f, 1.30f, 0f), new Vector3(1.10f, 2.60f, 4.80f));
                    AddBarnStorageTriggerZone(instance, "AmbarDepoYanSag", new Vector3(2.75f, 1.30f, 0f), new Vector3(1.10f, 2.60f, 4.80f));
                }
                if (instance.transform.Find("AmbarDepoArka") == null)
                {
                    AddBarnStorageTriggerZone(instance, "AmbarDepoArka", new Vector3(0f, 1.60f, -4.60f), new Vector3(5.80f, 3.20f, 1.30f));
                }
            }
            else if (itemId == "farm_cow")
            {
                FarmAnimalWanderer wander = instance.GetComponent<FarmAnimalWanderer>();
                if (wander == null) wander = instance.AddComponent<FarmAnimalWanderer>();
                wander.Configure(2.4f, 0.48f);

                if (instance.GetComponent<CowBarnAI>() == null)
                {
                    instance.AddComponent<CowBarnAI>();
                }

                // Ensure a trigger collider exists on root so [E] opens CowInteractionMenuUI ("Ahıra Gönder" + "Besle / Süt Sağ")
                bool hasRootTrigger = false;
                BoxCollider[] rootBoxes = instance.GetComponents<BoxCollider>();
                for (int b = 0; b < rootBoxes.Length; b++)
                {
                    if (rootBoxes[b] != null && rootBoxes[b].isTrigger)
                    {
                        hasRootTrigger = true;
                        break;
                    }
                }
                if (!hasRootTrigger)
                {
                    BoxCollider trig = instance.AddComponent<BoxCollider>();
                    trig.isTrigger = true;
                    trig.center = new Vector3(0f, 0.80f, 0f);
                    trig.size = new Vector3(1.65f, 1.65f, 2.55f);
                }

                if (instance.GetComponentInChildren<FarmAnimalPen>(true) == null)
                {
                    GameObject penGo = new GameObject("CowMilkPenData");
                    penGo.transform.SetParent(instance.transform, false);

                    CowAssetConfig cowCfg = Resources.Load<CowAssetConfig>("Environment/CowAssetConfig");
                    AnimalDefinition cowDef = cowCfg != null ? cowCfg.CowDefinition : null;
                    if (cowDef == null)
                    {
                        ItemDatabase db = Resources.Load<ItemDatabase>("ItemDatabase");
                        ItemDefinition feedCow = db != null ? db.GetItem("feed_cow") : null;
                        ItemDefinition milk = db != null ? db.GetItem("cow_milk") : null;
                        cowDef = ScriptableObject.CreateInstance<AnimalDefinition>();
                        cowDef.Initialize("cow", "İnek", "İnek", feedCow, milk, 300f, 4, 1, 1, 1);
                    }

                    FarmAnimalPen pen = penGo.AddComponent<FarmAnimalPen>();
                    pen.Configure(cowDef, 1);
                }
            }
            else if (itemId == "animal_barn_custom")
            {
                if (instance.GetComponent<AnimalBarnController>() == null)
                {
                    instance.AddComponent<AnimalBarnController>();
                }
            }
            else if (itemId == "farm_chicken" || itemId == "farm_rooster")
            {
                FarmAnimalWanderer wander = instance.GetComponent<FarmAnimalWanderer>();
                if (wander == null) wander = instance.AddComponent<FarmAnimalWanderer>();
                wander.Configure(itemId == "farm_rooster" ? 2.8f : 2.4f, itemId == "farm_rooster" ? 0.78f : 0.72f);

                if (instance.GetComponent<ChickenCoopAI>() == null)
                {
                    instance.AddComponent<ChickenCoopAI>();
                }
            }
            else if (itemId == "farm_sheep")
            {
                FarmAnimalWanderer wander = instance.GetComponent<FarmAnimalWanderer>();
                if (wander == null) wander = instance.AddComponent<FarmAnimalWanderer>();
                wander.Configure(2.6f, 0.56f);

                CowProceduralAnimator anim = instance.GetComponent<CowProceduralAnimator>();
                if (anim == null) anim = instance.AddComponent<CowProceduralAnimator>();
                anim.ConfigureForSheep();

                CowBarnAI barnAi = instance.GetComponent<CowBarnAI>();
                if (barnAi == null) barnAi = instance.AddComponent<CowBarnAI>();
                barnAi.ConfigureAsSheep();

                bool hasRootTrigger = false;
                Collider[] rootCols = instance.GetComponents<Collider>();
                for (int i = 0; i < rootCols.Length; i++)
                {
                    if (rootCols[i].isTrigger) { hasRootTrigger = true; break; }
                }
                if (!hasRootTrigger)
                {
                    BoxCollider trig = instance.AddComponent<BoxCollider>();
                    trig.isTrigger = true;
                    trig.center = new Vector3(0f, 0.65f, 0f);
                    trig.size = new Vector3(1.35f, 1.35f, 1.95f);
                }

                if (instance.GetComponentInChildren<FarmAnimalPen>(true) == null)
                {
                    GameObject penGo = new GameObject("SheepWoolPenData");
                    penGo.transform.SetParent(instance.transform, false);

                    SheepAssetConfig sheepCfg = Resources.Load<SheepAssetConfig>("Environment/SheepAssetConfig");
                    AnimalDefinition sheepDef = sheepCfg != null ? sheepCfg.SheepDefinition : null;
                    if (sheepDef == null)
                    {
                        ItemDatabase db = Resources.Load<ItemDatabase>("ItemDatabase");
                        LivestockCatalog.EnsureLivestockItemsRegistered(db);
                        ItemDefinition feedSheep = db != null ? db.GetItem("feed_sheep") : null;
                        ItemDefinition wool = db != null ? db.GetItem("wool") : null;
                        sheepDef = ScriptableObject.CreateInstance<AnimalDefinition>();
                        sheepDef.Initialize("sheep", "Koyun", "Koyun", feedSheep, wool, 320f, 7, 1, 1, 1);
                    }

                    FarmAnimalPen pen = penGo.AddComponent<FarmAnimalPen>();
                    pen.Configure(sheepDef, 1);
                }
            }
            else if (itemId == "chicken_coop_custom")
            {
                if (instance.GetComponent<ChickenCoopController>() == null)
                {
                    instance.AddComponent<ChickenCoopController>();
                }
            }
            else if (itemId == "bee_hive_custom")
            {
                if (instance.GetComponent<BeehiveColonyController>() == null)
                {
                    instance.AddComponent<BeehiveColonyController>();
                }
            }
            else if (itemId == "silo")
            {
                AddBoxCol(instance, "SiloInteractTrigger", new Vector3(0f, 2.0f, 0f), new Vector3(4.2f, 4.0f, 4.2f), isTrigger: true);
                WorldStationInteractable station = instance.GetComponent<WorldStationInteractable>();
                if (station == null) station = instance.AddComponent<WorldStationInteractable>();
                station.Configure(WorldStationKind.FarmSilo);
            }
            else if (itemId == "compost_barrel")
            {
                if (instance.transform.Find("CompostInteractTrigger") == null)
                {
                    AddBoxCol(instance, "CompostInteractTrigger", new Vector3(0f, 0.65f, 0f), new Vector3(1.70f, 1.50f, 1.70f), isTrigger: true);
                }
                if (instance.GetComponent<CompostBarrelInteractable>() == null)
                {
                    instance.AddComponent<CompostBarrelInteractable>();
                }
            }
            else if (IsPanelFenceItem(itemId))
            {
                FenceSegmentEndpoints seg = instance.GetComponent<FenceSegmentEndpoints>();
                if (seg == null) seg = instance.AddComponent<FenceSegmentEndpoints>();
                seg.AutoMeasureFromRenderers(isGate: false);
            }
            else if (IsModularFenceItem(itemId))
            {
                ModularFenceNode fenceNode = instance.GetComponent<ModularFenceNode>();
                if (fenceNode == null) fenceNode = instance.AddComponent<ModularFenceNode>();
                fenceNode.Configure(isGate: false);
            }
            else if (IsModularFenceGateItem(itemId))
            {
                FenceSegmentEndpoints seg = instance.GetComponent<FenceSegmentEndpoints>();
                if (seg == null) seg = instance.AddComponent<FenceSegmentEndpoints>();
                seg.AutoMeasureFromRenderers(isGate: true);
                ModularFenceNode.AttachGateCornerConnectors(instance, seg);
            }
            else if (IsModularPathItem(itemId))
            {
                ModularGridOccupant pathOcc = instance.GetComponent<ModularGridOccupant>();
                if (pathOcc == null) pathOcc = instance.AddComponent<ModularGridOccupant>();
                pathOcc.Configure(ModularGridLayer.Path);
            }
            else if (itemId == ProductionMachineCatalog.FeedMillId ||
                     itemId == ProductionMachineCatalog.BakeryId ||
                     itemId == ProductionMachineCatalog.DairyId ||
                     itemId == ProductionMachineCatalog.SugarMillId)
            {
                // Attach ProductionMachine on building root so interacting from outside walls/porch OR inside works reliably
                // (DoorInteractTrigger child keeps its own HingedDoorInteractable which wins when aiming directly at the door).
                string zoneName = ProductionMachineCatalog.GetInteriorInteractionZoneName(itemId);
                if (!string.IsNullOrEmpty(zoneName))
                {
                    Transform interiorZone = instance.transform.Find(zoneName);
                    if (interiorZone != null)
                    {
                        ProductionMachine legacyChildMachine = interiorZone.GetComponent<ProductionMachine>();
                        if (legacyChildMachine != null) Destroy(legacyChildMachine);
                    }
                }

                ProductionMachine machine = instance.GetComponent<ProductionMachine>();
                if (machine == null) machine = instance.AddComponent<ProductionMachine>();
                ProductionMachineCatalog.ConfigureMachine(machine, itemId);
            }
            else if (FruitTreeCatalog.IsFruitTreeId(itemId))
            {
                FruitTreePlot tree = instance.GetComponent<FruitTreePlot>();
                if (tree == null) tree = instance.AddComponent<FruitTreePlot>();
                tree.Configure(itemId, resetState: true);
            }
            else if (itemId == "sprinkler_basic")
            {
                if (instance.transform.Find("SprinklerInteractTrigger") == null)
                {
                    AddBoxCol(instance, "SprinklerInteractTrigger", new Vector3(0f, 0.55f, 0f), new Vector3(1.50f, 1.20f, 1.50f), isTrigger: true);
                }
                if (instance.GetComponent<FarmSprinklerBehavior>() == null)
                {
                    instance.AddComponent<FarmSprinklerBehavior>();
                }
            }

            EnsureWalkInBuildingCeilingCollider(instance, itemId);
            InteractiveGrassSystem.NotifyObstaclesChanged();
        }

        /// <summary>
        /// Guarantees every walk-in building (Barn, Animal Barn, Chicken Coop, Dairy, Sugar Mill, Feed Mill)
        /// has a solid ceiling/roof BoxCollider so the third-person camera never clips upward through roof planks.
        /// </summary>
        private static void EnsureWalkInBuildingCeilingCollider(GameObject instance, string itemId)
        {
            if (instance == null || string.IsNullOrEmpty(itemId)) return;
            if (instance.transform.Find("CeilingCameraCol") != null) return;

            Vector3 center;
            Vector3 size;
            switch (itemId)
            {
                case "barn_custom":
                    // Bottom at y=2.80m (flush below gable eaves, plenty of headroom above 1.8m player)
                    center = new Vector3(0f, 3.35f, 0f);
                    size = new Vector3(6.80f, 1.10f, 8.80f);
                    break;
                case "animal_barn_custom":
                    center = new Vector3(0f, 3.45f, 0f);
                    size = new Vector3(6.90f, 1.10f, 9.20f);
                    break;
                case "chicken_coop_custom":
                    center = new Vector3(0f, 2.35f, -0.45f);
                    size = new Vector3(7.10f, 0.65f, 3.60f);
                    break;
                case "dairy":
                case "sugar_mill":
                case "feed_mill":
                    center = new Vector3(0f, 3.45f, 0f);
                    size = new Vector3(6.90f, 1.10f, 8.90f);
                    break;
                default:
                    return;
            }

            AddBoxCol(instance, "CeilingCameraCol", center, size, isTrigger: false);
        }

        private static void AddBarnStorageTriggerZone(GameObject parent, string zoneName, Vector3 localPos, Vector3 size)
        {
            if (parent.transform.Find(zoneName) != null) return;
            GameObject zone = new GameObject(zoneName);
            zone.transform.SetParent(parent.transform, false);
            zone.transform.localPosition = localPos;
            BoxCollider col = zone.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = size;
            WorldStationInteractable st = zone.AddComponent<WorldStationInteractable>();
            st.Configure(WorldStationKind.FarmBarn);
        }

        private static readonly string[] LegacyFloatingStarterClutterNames =
        {
            "Farm_Ambar_Station",
            "Farm_Silo_Station",
            "Farm_FeedMill_Machine",
            "Farm_ChickenCoop_Pen",
            "Farm_CowPasture_Pen",
            "Farm_SheepPasture_Pen",
            "Farm_Bakery_Machine",
            "Farm_Dairy_Machine",
            "Farm_SugarMill_Machine",
            "Merchant_Cart_Shop",
            "Pickup_Wood",
            "Pickup_Stone",
            "[FarmPlots]"
        };

        /// <summary>
        /// Guards against MainScene.unity being saved with pre-flatten heights (e.g. [Farmstead] at Y=6.5)
        /// while FarmValleyTerrainData.asset is flattened to Y=0. Snaps starter objects to live terrain
        /// and hides legacy floating pre-placed pens/machines so the starter scene matches the clean flat world.
        /// </summary>
        private void EnsureFlatStarterWorldAligned()
        {
            PlayerController player = FindAnyObjectByType<PlayerController>();
            if (player == null) return;

            GameObject farmstead = GameObject.Find("[Farmstead]");
            bool hadFloatingFarmstead = false;
            if (farmstead != null)
            {
                Vector3 fp = farmstead.transform.position;
                float groundY = SoilPlotPlacer.SampleGroundHeight(fp).y;
                if (Mathf.Abs(fp.y - groundY) > 0.35f)
                {
                    hadFloatingFarmstead = true;
                    farmstead.transform.position = new Vector3(fp.x, groundY, fp.z);

                    GameObject sleepDoor = GameObject.Find("Cottage_SleepDoor_Trigger");
                    if (sleepDoor != null)
                    {
                        sleepDoor.SetActive(false);
                    }

                    Vector3 pp = player.transform.position;
                    float playerGroundY = SoilPlotPlacer.SampleGroundHeight(pp).y;
                    if (Mathf.Abs(pp.y - playerGroundY) > 0.5f)
                    {
                        CharacterController cc = player.GetComponent<CharacterController>();
                        if (cc != null) cc.enabled = false;
                        player.transform.position = new Vector3(pp.x, playerGroundY + 0.05f, pp.z);
                        if (cc != null) cc.enabled = true;
                    }
                }
            }

            for (int i = 0; i < LegacyFloatingStarterClutterNames.Length; i++)
            {
                GameObject clutter = GameObject.Find(LegacyFloatingStarterClutterNames[i]);
                if (clutter == null) continue;
                float clutterGroundY = SoilPlotPlacer.SampleGroundHeight(clutter.transform.position).y;
                if (hadFloatingFarmstead || clutter.transform.position.y > clutterGroundY + 0.8f ||
                    LegacyFloatingStarterClutterNames[i] == "Pickup_Stone" ||
                    LegacyFloatingStarterClutterNames[i] == "Pickup_Wood")
                {
                    clutter.SetActive(false);
                }
            }
        }

        private void EnsureWorldMerchantShopSpawned()
        {
            // Only spawn the world shop landmark inside gameplay scenes (where PlayerController exists)
            if (FindAnyObjectByType<PlayerController>() == null) return;
            if (GameObject.Find("Merchant_Shop_3D") != null) return;

            // Respect any manually placed MerchantShop already present in the scene (e.g. merchant_shop prefab)
            WorldStationInteractable[] stations = FindObjectsByType<WorldStationInteractable>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            bool foundExistingMerchantShop = false;
            for (int i = 0; i < stations.Length; i++)
            {
                if (stations[i] != null && stations[i].StationKind == WorldStationKind.MerchantShop)
                {
                    MerchantShopkeeperAnimator.EnsureAttachedToShop(stations[i].gameObject);
                    foundExistingMerchantShop = true;
                }
            }
            if (foundExistingMerchantShop) return;

            if (_catalog == null) return;

            BuildItemDef shopDef = null;
            for (int i = 0; i < _catalog.Length; i++)
            {
                if (_catalog[i] != null && _catalog[i].Id == "merchant_shop" && _catalog[i].StructurePrefab != null)
                {
                    shopDef = _catalog[i];
                    break;
                }
            }
            if (shopDef == null) return;

            // Hide legacy small placeholder cart if present so the new 3D Merchant Shop replaces it cleanly
            GameObject oldCart = GameObject.Find("Merchant_Cart_Shop");
            if (oldCart != null)
            {
                oldCart.SetActive(false);
            }

            Vector3 shopWorldPos = new Vector3(6.8f, 0f, 3.6f);
            SoilPlotPlacer.SampleGroundPointAndNormal(shopWorldPos, out Vector3 groundPos, out _);
            Quaternion shopRot = Quaternion.Euler(0f, -120f, 0f); // Front awning (+Z) faces directly toward player spawn (0, 0, 0)

            GameObject shopInstance = Instantiate(shopDef.StructurePrefab, groundPos, shopRot);
            shopInstance.name = "Merchant_Shop_3D";
            shopInstance.SetActive(true);
            GroundStructureBottomAndEnsureCollider(shopInstance, groundPos, isFlatGroundTile: false);
            AttachStructureInteractionIfApplicable(shopInstance, "merchant_shop");
        }

        #endregion

        #region Structure Remove Mode ([X] + 100% Full Refund)

        private static void AttachRemovableMetadata(GameObject target, BuildItemDef def)
        {
            if (target == null || def == null) return;
            RemovableStructure rem = target.GetComponent<RemovableStructure>();
            if (rem == null) rem = target.AddComponent<RemovableStructure>();
            rem.Configure(def.Id, def.DisplayName);
        }

        public BuildItemDef FindBuildDefById(string structureId)
        {
            if (string.IsNullOrEmpty(structureId)) return null;
            InitializeIfNeeded();
            if (_catalog == null) return null;

            for (int i = 0; i < _catalog.Length; i++)
            {
                if (_catalog[i] != null && string.Equals(_catalog[i].Id, structureId, StringComparison.OrdinalIgnoreCase))
                {
                    return _catalog[i];
                }
            }
            return null;
        }

        public ItemDefinition GetOrCreatePackedStructureItem(string structureId, string fallbackDisplayName = null)
        {
            if (string.IsNullOrEmpty(structureId)) return null;

            string packedId = PackedItemPrefix + structureId;
            if (_packedItemCache.TryGetValue(packedId, out ItemDefinition cached) && cached != null)
            {
                return cached;
            }

            BuildItemDef def = FindBuildDefById(structureId);
            string display = def != null && !string.IsNullOrEmpty(def.DisplayName)
                ? def.DisplayName
                : (!string.IsNullOrEmpty(fallbackDisplayName) ? fallbackDisplayName : structureId);

            ItemDefinition item = ScriptableObject.CreateInstance<ItemDefinition>();
            item.name = $"Item_{packedId}";
            item.Initialize(
                packedId,
                display,
                maxStack: 20,
                icon: def != null ? def.Icon : null,
                heldPrefab: null,
                category: ItemCategory.Resource,
                description: $"Paketli yapı ({display}). Eline alıp Sol Tık ile tekrar yerleştirebilirsin.",
                sellPrice: 0);

            _packedItemCache[packedId] = item;

            ItemDatabase db = _hotbarRef != null ? _hotbarRef.ItemDatabase : Resources.Load<ItemDatabase>("ItemDatabase");
            if (db != null)
            {
                db.RegisterRuntimeItem(item);
            }

            return item;
        }

        public void RegisterAllPackedStructureItems()
        {
            if (_catalog == null) return;
            for (int i = 0; i < _catalog.Length; i++)
            {
                if (_catalog[i] != null && !string.IsNullOrEmpty(_catalog[i].Id) && _catalog[i].Id != "soil_plot")
                {
                    GetOrCreatePackedStructureItem(_catalog[i].Id, _catalog[i].DisplayName);
                }
            }
        }

        private bool HasPackedStructureItem(string structureId)
        {
            if (string.IsNullOrEmpty(structureId) || _inventory == null) return false;
            return _inventory.CountItem(PackedItemPrefix + structureId) > 0;
        }

        private bool TryConsumePackedStructureItem(string structureId)
        {
            if (string.IsNullOrEmpty(structureId) || _inventory == null) return false;
            return _inventory.RemoveItem(PackedItemPrefix + structureId, 1);
        }

        /// <summary>
        /// Spawns a previously saved structure cleanly with ground seating, colliders, interactables, and RemovableStructure.
        /// Used by SaveManager.LoadGame().
        /// </summary>
        public GameObject SpawnSavedStructure(
            string structureId,
            Vector3 worldPos,
            float rotationY,
            bool hasSliceBounds = false,
            bool sliceSpansLocalX = true,
            float sliceLocalMin = 0f,
            float sliceLocalMax = 0f)
        {
            InitializeIfNeeded();
            BuildItemDef def = FindBuildDefById(structureId);
            if (def == null)
            {
                Debug.LogWarning($"[BuildMenuUI] Saved structure '{structureId}' not found in catalog.");
                return null;
            }

            bool alignToSlope = def.AlignToSlope || def.Id == "stone_path";
            SoilPlotPlacer.SampleGroundPointAndNormal(worldPos, out Vector3 groundedPos, out Vector3 groundNormal);
            Quaternion spawnRot = alignToSlope
                ? SoilPlotPlacer.AlignRotationToSurface(groundNormal, rotationY)
                : Quaternion.Euler(0f, rotationY, 0f);

            GameObject instance;
            if (def.StructurePrefab != null)
            {
                instance = Instantiate(def.StructurePrefab, groundedPos, spawnRot);
                instance.name = $"Built_{def.DisplayName}";
                instance.SetActive(true);
                GroundStructureBottomAndEnsureCollider(instance, groundedPos, alignToSlope);
                AttachStructureInteractionIfApplicable(instance, def.Id);
                if (hasSliceBounds && sliceLocalMax > sliceLocalMin + 0.05f)
                {
                    FenceSegmentEndpoints.ApplySliceToFenceInstance(instance, sliceSpansLocalX, sliceLocalMin, sliceLocalMax);
                }
            }
            else
            {
                instance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                instance.name = $"Built_{def.DisplayName}";
                instance.transform.position = groundedPos + Vector3.up * (def.WorldSize.y * 0.5f);
                instance.transform.rotation = spawnRot;
                instance.transform.localScale = def.WorldSize;
            }

            AttachRemovableMetadata(instance, def);
            return instance;
        }

        private void UpdateHotbarPackedStructurePlacement()
        {
            if (UIManager.Instance != null && UIManager.Instance.IsAnyModalOpen)
            {
                ClearHotbarPackedGhostIfNeeded();
                return;
            }

            if (_hotbarRef == null) _hotbarRef = FindAnyObjectByType<HotbarController>(FindObjectsInactive.Include);
            if (_hotbarRef == null) return;

            var (slot, def) = _hotbarRef.GetSelectedItem();
            if (slot.IsEmpty || string.IsNullOrEmpty(slot.ItemId) || !slot.ItemId.StartsWith(PackedItemPrefix, StringComparison.OrdinalIgnoreCase))
            {
                ClearHotbarPackedGhostIfNeeded();
                return;
            }

            string structureId = slot.ItemId.Substring(PackedItemPrefix.Length);
            BuildItemDef buildDef = FindBuildDefById(structureId);
            if (buildDef == null)
            {
                ClearHotbarPackedGhostIfNeeded();
                return;
            }

            if (_hotbarPackedIdActive != structureId || _ghostPreview == null)
            {
                ClearHotbarPackedGhostIfNeeded();
                _hotbarPackedIdActive = structureId;
                _selectedBuildItem = buildDef;
                _placementRotationY = 0f;
                CreateGhostPreview(buildDef);
            }

            UpdateGhostPlacementPosition();

            Keyboard kb = Keyboard.current;
            if (kb != null && kb.rKey.wasPressedThisFrame)
            {
                if (IsPanelFenceItem(_selectedBuildItem.Id) || IsModularFenceGateItem(_selectedBuildItem.Id))
                {
                    _edgeOrientationOverride = (_edgeOrientationOverride + 1) % 3;
                }
                else
                {
                    _placementRotationY = (_placementRotationY + 90f) % 360f;
                    if (_ghostPreview != null)
                    {
                        _ghostPreview.transform.rotation = Quaternion.Euler(0f, _placementRotationY, 0f);
                    }
                }
            }

            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
                TryPlaceSelectedStructure();
                if (!HasPackedStructureItem(structureId))
                {
                    ClearHotbarPackedGhostIfNeeded();
                }
            }
        }

        private void ClearHotbarPackedGhostIfNeeded()
        {
            if (string.IsNullOrEmpty(_hotbarPackedIdActive)) return;
            _hotbarPackedIdActive = null;
            _selectedBuildItem = null;
            if (_ghostPreview != null)
            {
                Destroy(_ghostPreview);
                _ghostPreview = null;
            }
        }

        private void EnsureRemoveModeButtonOnBottomBar()
        {
            if (_removeModeButton != null || _menuRoot == null) return;

            GameObject btnObj = new GameObject("RemoveModeButton", typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(_menuRoot.transform, false);

            RectTransform rt = btnObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-232f, 34f);
            rt.sizeDelta = new Vector2(176f, 34f);

            Image bg = btnObj.GetComponent<Image>();
            bg.color = new Color32(148, 44, 34, 245);
            Outline outline = btnObj.AddComponent<Outline>();
            outline.effectColor = new Color32(236, 188, 92, 230);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            GameObject labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(btnObj.transform, false);
            RectTransform lrt = labelGo.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(6f, 2f);
            lrt.offsetMax = new Vector2(-6f, -2f);

            TextMeshProUGUI tmp = labelGo.GetComponent<TextMeshProUGUI>();
            TextMeshProUGUI refTmp = FindAnyObjectByType<TextMeshProUGUI>(FindObjectsInactive.Include);
            if (refTmp != null && refTmp.font != null) tmp.font = refTmp.font;
            tmp.text = "Yapı Kaldır [X]";
            tmp.fontSize = 14f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.raycastTarget = false;

            _removeModeButton = btnObj.GetComponent<Button>();
            _removeModeButton.targetGraphic = bg;
            _removeModeButton.onClick.AddListener(() =>
            {
                _openedDirectlyForRemove = false;
                EnterRemoveMode();
            });
        }

        private void EnsureRemoveBanner()
        {
            if (_removeBannerRoot != null) return;

            Canvas hostCanvas = GetComponentInParent<Canvas>();
            if (hostCanvas == null) hostCanvas = FindAnyObjectByType<Canvas>();
            if (hostCanvas == null) return;

            _removeBannerRoot = new GameObject("RemoveModeHintBanner", typeof(RectTransform), typeof(Image));
            _removeBannerRoot.transform.SetParent(hostCanvas.transform, false);

            RectTransform rt = _removeBannerRoot.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -18f);
            rt.sizeDelta = new Vector2(760f, 44f);

            Image bg = _removeBannerRoot.GetComponent<Image>();
            bg.color = new Color32(118, 28, 24, 232);
            bg.raycastTarget = false;
            Outline outline = _removeBannerRoot.AddComponent<Outline>();
            outline.effectColor = new Color32(236, 178, 86, 235);
            outline.effectDistance = new Vector2(2f, -2f);

            GameObject txtGo = new GameObject("BannerText", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtGo.transform.SetParent(_removeBannerRoot.transform, false);
            RectTransform trt = txtGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(14f, 4f);
            trt.offsetMax = new Vector2(-14f, -4f);

            _removeBannerText = txtGo.GetComponent<TextMeshProUGUI>();
            TextMeshProUGUI refTmp = FindAnyObjectByType<TextMeshProUGUI>(FindObjectsInactive.Include);
            if (refTmp != null && refTmp.font != null) _removeBannerText.font = refTmp.font;
            _removeBannerText.alignment = TextAlignmentOptions.Center;
            _removeBannerText.fontStyle = FontStyles.Bold;
            _removeBannerText.enableAutoSizing = true;
            _removeBannerText.fontSizeMin = 12f;
            _removeBannerText.fontSizeMax = 16f;
            _removeBannerText.color = Color.white;
            _removeBannerText.raycastTarget = false;
            _removeBannerRoot.SetActive(false);
        }

        public void EnterRemoveMode()
        {
            CancelPlacement();
            CloseCategoryCatalog();

            _isRemoveMode = true;
            if (_menuRoot != null) _menuRoot.SetActive(false);
            if (_placementHintBarRoot != null) _placementHintBarRoot.SetActive(false);

            EnsureRemoveBanner();
            if (_removeBannerRoot != null) _removeBannerRoot.SetActive(true);
            UpdateRemoveBannerText(null);

            if (UIManager.Instance != null)
            {
                UIManager.Instance.RefreshInputLockState();
            }
        }

        public void ExitRemoveMode(bool reopenMenu = true)
        {
            if (!_isRemoveMode && _highlightedTarget == null) return;

            _isRemoveMode = false;
            ClearRemoveHighlight();

            if (_removeBannerRoot != null) _removeBannerRoot.SetActive(false);

            if (reopenMenu && _isBuildModeOpen && _menuRoot != null)
            {
                _menuRoot.SetActive(true);
                RefreshCards();
            }

            if (UIManager.Instance != null)
            {
                UIManager.Instance.RefreshInputLockState();
            }
        }

        private void UpdateRemoveModeLoop()
        {
            UpdateRemoveHighlight();

            Mouse mouse = Mouse.current;
            if (mouse == null) return;

            if (mouse.rightButton.wasPressedThisFrame)
            {
                bool closeAll = _openedDirectlyForRemove;
                ExitRemoveMode(reopenMenu: !closeAll);
                _openedDirectlyForRemove = false;
                if (closeAll)
                {
                    if (UIManager.Instance != null) UIManager.Instance.CloseModal(this);
                    else Close();
                }
                return;
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                {
                    return;
                }
                TryRemoveHighlightedTarget();
            }
        }

        private void UpdateRemoveHighlight()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                ClearRemoveHighlight();
                UpdateRemoveBannerText(null);
                return;
            }

            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            RaycastHit[] hits = Physics.RaycastAll(ray, 25f, ~0, QueryTriggerInteraction.Collide);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            GameObject foundTarget = null;
            string targetLabel = null;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i].collider;
                if (col == null) continue;
                if (col is TerrainCollider) continue;
                if (col.GetComponentInParent<PlayerController>() != null) continue;

                RemovableStructure rem = col.GetComponentInParent<RemovableStructure>();
                if (rem != null)
                {
                    foundTarget = rem.gameObject;
                    targetLabel = rem.DisplayName;
                    break;
                }

                FarmSoilPlot plot = col.GetComponentInParent<FarmSoilPlot>();
                if (plot != null)
                {
                    foundTarget = plot.gameObject;
                    targetLabel = plot.HasPlantedCrop ? $"Toprak ({plot.CropDisplayName})" : "Toprak";
                    break;
                }
            }

            if (foundTarget != _highlightedTarget)
            {
                ClearRemoveHighlight();
                if (foundTarget != null)
                {
                    SetRemoveHighlight(foundTarget);
                }
            }

            UpdateRemoveBannerText(targetLabel);
        }

        private void TryRemoveHighlightedTarget()
        {
            if (_highlightedTarget == null)
            {
                ToastNotificationUI.Show("Kaldırılabilir bir yapıya veya toprağa nişan al!", ToastType.Info);
                return;
            }

            GameObject target = _highlightedTarget;
            ClearRemoveHighlight();

            ItemDatabase itemDb = _hotbarRef != null ? _hotbarRef.ItemDatabase : Resources.Load<ItemDatabase>("ItemDatabase");

            RemovableStructure rem = target.GetComponent<RemovableStructure>();
            if (rem != null)
            {
                string name = rem.DisplayName;
                bool packed = rem.PackIntoInventory(this, _inventory, out ItemDefinition packedItem);
                if (!packed)
                {
                    ToastNotificationUI.Show("Çanta ve Ambar dolu! Önce yer açmalısın.", ToastType.Warning);
                    return;
                }

                Destroy(target);
                ToastNotificationUI.Show(
                    $"{name} eline/çantana alındı! Hotbar'dan seçip tekrar koyabilirsin.",
                    ToastType.Success,
                    packedItem != null ? packedItem.Icon : null);
                return;
            }

            FarmSoilPlot plot = target.GetComponent<FarmSoilPlot>();
            if (plot != null)
            {
                if (_inventory != null && itemDb != null)
                {
                    ItemDefinition soilDef = itemDb.GetItem(SoilPlotPlacer.DrySoilItemId);
                    if (soilDef != null)
                    {
                        int unadded = _inventory.TryAddItem(soilDef, 1);
                        if (unadded > 0)
                        {
                            FarmStorageManager.Instance?.TryDeposit(FarmStorageKind.Barn, soilDef.Id, unadded);
                        }
                    }
                }

                Destroy(target);
                ToastNotificationUI.Show("Toprak kaldırıldı (+1 Toprak iade)", ToastType.Success);
            }
        }

        private void SetRemoveHighlight(GameObject target)
        {
            _highlightedTarget = target;
            _savedTargetMaterials.Clear();

            if (_removeHighlightMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                _removeHighlightMat = new Material(sh);
                Color redTint = new Color(0.92f, 0.22f, 0.18f, 1f);
                if (_removeHighlightMat.HasProperty("_BaseColor")) _removeHighlightMat.SetColor("_BaseColor", redTint);
                _removeHighlightMat.color = redTint;
            }

            Renderer[] rends = target.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                Material[] orig = r.sharedMaterials;
                _savedTargetMaterials[r] = orig;

                Material[] redMats = new Material[orig.Length];
                for (int m = 0; m < redMats.Length; m++) redMats[m] = _removeHighlightMat;
                r.sharedMaterials = redMats;
            }
        }

        private void ClearRemoveHighlight()
        {
            foreach (var kv in _savedTargetMaterials)
            {
                if (kv.Key != null)
                {
                    kv.Key.sharedMaterials = kv.Value;
                }
            }
            _savedTargetMaterials.Clear();
            _highlightedTarget = null;
        }

        private void UpdateRemoveBannerText(string hoveredTargetName)
        {
            if (_removeBannerText == null) return;

            if (!string.IsNullOrEmpty(hoveredTargetName))
            {
                _removeBannerText.text = $"KALDIR: {hoveredTargetName} (Çantana Alınır)  •  [Sol Tık] Al  •  [Sağ Tık / X / ESC] Çık";
            }
            else
            {
                _removeBannerText.text = "YAPI KALDIRMA MODU  •  Yapıya veya Toprağa Bakıp [Sol Tık] Yap  •  [Sağ Tık / X / ESC] Çık";
            }
        }

        #endregion
    }
}
