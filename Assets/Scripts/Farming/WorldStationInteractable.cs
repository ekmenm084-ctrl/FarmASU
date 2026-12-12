using FarmASU.Core;
using FarmASU.Inventory;
using FarmASU.UI;
using UnityEngine;

namespace FarmASU.Farming
{
    public enum WorldStationKind
    {
        MerchantShop = 0,
        WaterWell = 1,
        SleepHouse = 2,
        CraftingTable = 3,
        FarmSilo = 4,
        FarmBarn = 5,
        OrderBoard = 6
    }

    /// <summary>
    /// Connects physical 3D farmstead landmarks (Merchant Cart/Signpost, Water Well, Cottage Door, Crafting Table)
    /// directly to the Shop, Watering Can refill, Sleep/Next-Day cycle, and Crafting UI via [E] interaction.
    /// </summary>
    public class WorldStationInteractable : MonoBehaviour, IInteractable
    {
        [SerializeField] private WorldStationKind _stationKind = WorldStationKind.MerchantShop;

        public WorldStationKind StationKind => _stationKind;

        public string InteractionPrompt
        {
            get
            {
                switch (_stationKind)
                {
                    case WorldStationKind.MerchantShop:
                        return "Tüccar Mağazası";
                    case WorldStationKind.WaterWell:
                        WateringCanState wc = FindAnyObjectByType<WateringCanState>();
                        string suffix = wc != null ? $" ({wc.CurrentWater}/{wc.MaxWater})" : "";
                        return $"Matarayı Doldur{suffix}";
                    case WorldStationKind.SleepHouse:
                    case WorldStationKind.CraftingTable:
                        return string.Empty;
                    case WorldStationKind.FarmSilo:
                        FarmStorageManager siloMgr = FarmStorageManager.Instance;
                        string siloStat = siloMgr != null ? $" ({siloMgr.GetUsedCapacity(FarmStorageKind.Silo)}/{siloMgr.SiloCapacity})" : "";
                        return $"Silo — Ekin Deposu{siloStat}";
                    case WorldStationKind.FarmBarn:
                        FarmStorageManager barnMgr = FarmStorageManager.Instance;
                        string barnStat = barnMgr != null ? $" ({barnMgr.GetUsedCapacity(FarmStorageKind.Barn)}/{barnMgr.BarnCapacity})" : "";
                        return $"Ambar — Malzeme Deposu{barnStat}";
                    case WorldStationKind.OrderBoard:
                        return "Sipariş Panosu";
                    default:
                        return "Etkileşim";
                }
            }
        }

        public void Configure(WorldStationKind kind)
        {
            _stationKind = kind;
        }

        private void Start()
        {
            if (_stationKind == WorldStationKind.MerchantShop &&
                !gameObject.name.StartsWith("BuildGhost_"))
            {
                MerchantShopkeeperAnimator.EnsureAttachedToShop(gameObject);
            }
        }

        public bool CanInteract(GameObject interactor)
        {
            return _stationKind != WorldStationKind.SleepHouse &&
                   _stationKind != WorldStationKind.CraftingTable;
        }

        public void Interact(GameObject interactor)
        {
            switch (_stationKind)
            {
                case WorldStationKind.MerchantShop:
                    MerchantShopkeeperAnimator shopkeeper = GetComponentInChildren<MerchantShopkeeperAnimator>();
                    if (shopkeeper != null)
                    {
                        shopkeeper.TriggerGreetingWave();
                    }

                    ShopUI shop = ShopUI.Instance != null
                        ? ShopUI.Instance
                        : FindAnyObjectByType<ShopUI>(FindObjectsInactive.Include);
                    if (shop != null)
                    {
                        shop.OpenShop();
                    }
                    break;

                case WorldStationKind.WaterWell:
                    InventoryController inv = FindAnyObjectByType<InventoryController>();
                    if (inv == null || !inv.HasItem(FarmSoilPlot.WateringCanItemId, 1))
                    {
                        ToastNotificationUI.Show("Önce Tüccar'dan Sulama Matarası satın almalısın!", ToastType.Warning);
                        return;
                    }

                    WateringCanState wc = FindAnyObjectByType<WateringCanState>();
                    if (wc != null)
                    {
                        if (wc.IsFull)
                        {
                            ToastNotificationUI.Show($"Sulama Matarası zaten dolu! ({wc.CurrentWater}/{wc.MaxWater})", ToastType.Info);
                        }
                        else
                        {
                            wc.RefillToMax();
                            ToastNotificationUI.Show($"Sulama Matarası dolduruldu! ({wc.CurrentWater}/{wc.MaxWater})", ToastType.Success);
                        }
                    }
                    break;

                case WorldStationKind.SleepHouse:
                case WorldStationKind.CraftingTable:
                    break;

                case WorldStationKind.FarmSilo:
                    FarmStorageUI siloUi = FarmStorageUI.EnsureInstance();
                    if (siloUi != null)
                    {
                        siloUi.OpenFor(FarmStorageKind.Silo);
                    }
                    break;

                case WorldStationKind.FarmBarn:
                    FarmStorageUI barnUi = FarmStorageUI.EnsureInstance();
                    if (barnUi != null)
                    {
                        barnUi.OpenFor(FarmStorageKind.Barn);
                    }
                    break;

                case WorldStationKind.OrderBoard:
                    OrderBoardUI orderBoard = OrderBoardUI.EnsureCreated();
                    if (orderBoard != null)
                    {
                        orderBoard.OpenBoard();
                    }
                    break;
            }
        }
    }
}
