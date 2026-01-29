using System;
using UnityEngine;
using Unity.Netcode;
using Unity.Collections;

public class PlayerInventoryNetwork : NetworkBehaviour
{
    public const int BAG_SIZE = 24;
    public const int HOTBAR_SIZE = 8;

    public enum Container { Bag = 0, Hotbar = 1 }
    public enum aContainer { Bag = 0, Hotbar = 1 }
    public enum EquipSlot { None = 0, Helmet = 1, Chest = 2, Legs = 3, Boots = 4, Weapon = 5 }

    [Serializable]
    public struct NetItemSlot : INetworkSerializable, IEquatable<NetItemSlot>
    {
        public FixedString64Bytes itemId;
        public int amount;
        public int level;

        // Legacy alias used by older UI scripts
        public int quantity { get => amount; set => amount = value; }

        public bool IsEmpty => amount <= 0 || itemId.Length == 0;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref itemId);
            serializer.SerializeValue(ref amount);
            serializer.SerializeValue(ref level);
        }

        public bool Equals(NetItemSlot other)
        {
            return itemId.Equals(other.itemId) && amount == other.amount && level == other.level;
        }
    }

    [Header("Inventory")]
    [SerializeField] private int bagSize = BAG_SIZE;
    [SerializeField] private int hotbarSize = HOTBAR_SIZE;
    [SerializeField] private ItemDatabase itemDb;

    [Header("World Drops")]
    [Tooltip("Network prefab containing WorldItemDropNetwork + NetworkObject. Must be registered in NetworkManager.")]
    [SerializeField] private NetworkObject worldDropPrefab;

    [Tooltip("Drop spawn distance in front of player.")]
    [SerializeField] private float dropForwardDistance = 1.25f;

    [Tooltip("Drop spawn height offset.")]
    [SerializeField] private float dropHeightOffset = 0.35f;

    public NetworkList<NetItemSlot> Bag { get; private set; }
    public NetworkList<NetItemSlot> Hotbar { get; private set; }

    public readonly NetworkVariable<int> EquippedHotbarIndex = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public readonly NetworkVariable<FixedString32Bytes> EquippedHelmetId = new NetworkVariable<FixedString32Bytes>(new FixedString32Bytes(""));
    public readonly NetworkVariable<int> EquippedHelmetLevel = new NetworkVariable<int>(1);

    public readonly NetworkVariable<FixedString32Bytes> EquippedChestId = new NetworkVariable<FixedString32Bytes>(new FixedString32Bytes(""));
    public readonly NetworkVariable<int> EquippedChestLevel = new NetworkVariable<int>(1);

    public readonly NetworkVariable<FixedString32Bytes> EquippedLegsId = new NetworkVariable<FixedString32Bytes>(new FixedString32Bytes(""));
    public readonly NetworkVariable<int> EquippedLegsLevel = new NetworkVariable<int>(1);

    public readonly NetworkVariable<FixedString32Bytes> EquippedBootsId = new NetworkVariable<FixedString32Bytes>(new FixedString32Bytes(""));
    public readonly NetworkVariable<int> EquippedBootsLevel = new NetworkVariable<int>(1);

    public readonly NetworkVariable<FixedString32Bytes> EquippedWeaponId = new NetworkVariable<FixedString32Bytes>(new FixedString32Bytes(""));
    public readonly NetworkVariable<int> EquippedWeaponLevel = new NetworkVariable<int>(1);

    private void Awake()
    {
        Bag = new NetworkList<NetItemSlot>();
        Hotbar = new NetworkList<NetItemSlot>();
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        if (IsServer)
        {
            EnsureSize(Bag, bagSize);
            EnsureSize(Hotbar, hotbarSize);

            EquippedHotbarIndex.Value = Mathf.Clamp(EquippedHotbarIndex.Value, 0, Mathf.Max(0, Hotbar.Count - 1));

            EquippedHelmetLevel.Value = Mathf.Max(1, EquippedHelmetLevel.Value);
            EquippedChestLevel.Value = Mathf.Max(1, EquippedChestLevel.Value);
            EquippedLegsLevel.Value = Mathf.Max(1, EquippedLegsLevel.Value);
            EquippedBootsLevel.Value = Mathf.Max(1, EquippedBootsLevel.Value);
            EquippedWeaponLevel.Value = Mathf.Max(1, EquippedWeaponLevel.Value);
        }
    }

    private void EnsureSize(NetworkList<NetItemSlot> list, int size)
    {
        while (list.Count < size)
            list.Add(EmptySlot());
    }

    private NetItemSlot EmptySlot()
        => new NetItemSlot { itemId = new FixedString64Bytes(""), amount = 0, level = 0 };

    // =========================================================
    // GetSlot (legacy helpers)
    // =========================================================
    public NetItemSlot GetSlot(Container container, int index)
    {
        var list = (container == Container.Hotbar) ? Hotbar : Bag;
        if (index < 0 || index >= list.Count) return default;
        return list[index];
    }

    public NetItemSlot GetSlot(aContainer container, int index)
        => GetSlot(container == aContainer.Hotbar ? Container.Hotbar : Container.Bag, index);

    public NetItemSlot GetSlot(int container, int index)
        => GetSlot((Container)container, index);

    // =========================================================
    // Hotbar selection
    // =========================================================
    [ServerRpc(RequireOwnership = true)]
    public void SetEquippedHotbarIndexServerRpc(int index)
    {
        if (!IsServer) return;
        EquippedHotbarIndex.Value = Mathf.Clamp(index, 0, Mathf.Max(0, Hotbar.Count - 1));
    }

    // =========================================================
    // Smithy: upgrade equipped weapon
    // =========================================================
    [ServerRpc(RequireOwnership = true)]
    public void UpgradeEquippedWeaponServerRpc()
    {
        if (!IsServer) return;
        if (EquippedWeaponId.Value.Length == 0) return;
        EquippedWeaponLevel.Value = Mathf.Max(1, EquippedWeaponLevel.Value + 1);
    }

    // =========================================================
    // World drop expects TryAddItemServer (legacy alias)
    // =========================================================
    public int TryAddItemServer(string itemId, int amount, int level)
        => ServerTryAddItem(itemId, amount, level);

    // =========================================================
    // Server add with stack rules (Bag only)
    // =========================================================
    public int ServerTryAddItem(string itemId, int amount, int level)
    {
        if (!IsServer) return 0;
        if (string.IsNullOrEmpty(itemId) || amount <= 0) return 0;

        bool stackable = itemDb == null || itemDb.IsStackable(itemId);
        int maxStack = itemDb != null ? itemDb.GetMaxStack(itemId) : 999;

        int remaining = amount;

        if (stackable)
            remaining = MergeIntoList(Bag, itemId, remaining, maxStack);

        remaining = FillEmptySlots(Bag, itemId, remaining, Mathf.Max(1, level), stackable, maxStack);

        return amount - remaining;
    }

    // =========================================================
    // ✅ ONLY ONE ServerRpc PER NAME (ILPP requirement)
    // =========================================================

    [ServerRpc(RequireOwnership = true)]
    public void MoveItemServerRpc(int fromContainer, int fromIndex, int toContainer, int toIndex)
    {
        if (!IsServer) return;

        var srcC = (Container)fromContainer;
        var dstC = (Container)toContainer;

        var src = (srcC == Container.Hotbar) ? Hotbar : Bag;
        var dst = (dstC == Container.Hotbar) ? Hotbar : Bag;

        if (fromIndex < 0 || fromIndex >= src.Count) return;
        if (toIndex < 0 || toIndex >= dst.Count) return;

        var a = src[fromIndex];
        if (a.IsEmpty) return;

        var b = dst[toIndex];

        string aId = a.itemId.ToString();
        bool stackable = itemDb == null || itemDb.IsStackable(aId);
        int maxStack = itemDb != null ? itemDb.GetMaxStack(aId) : 999;

        if (b.IsEmpty)
        {
            dst[toIndex] = a;
            src[fromIndex] = EmptySlot();
            return;
        }

        if (stackable && b.itemId.ToString().Equals(aId, StringComparison.OrdinalIgnoreCase))
        {
            int canAdd = maxStack - b.amount;
            if (canAdd > 0)
            {
                int add = Mathf.Min(canAdd, a.amount);
                b.amount += add;
                a.amount -= add;

                dst[toIndex] = b;
                src[fromIndex] = (a.amount <= 0) ? EmptySlot() : a;
                return;
            }
        }

        dst[toIndex] = a;
        src[fromIndex] = b;
    }

    [ServerRpc(RequireOwnership = true)]
    public void EquipGearFromSlotServerRpc(int fromContainer, int fromIndex, int equipSlotIgnored)
    {
        if (!IsServer) return;
        if ((Container)fromContainer != Container.Bag) return;

        EquipGearFromBagIndex(fromIndex);
    }

    [ServerRpc(RequireOwnership = true)]
    public void DropItemFromSlotServerRpc(int fromContainer, int fromIndex, int amount)
    {
        if (!IsServer) return;

        var c = (Container)fromContainer;
        var list = (c == Container.Hotbar) ? Hotbar : Bag;

        if (fromIndex < 0 || fromIndex >= list.Count) return;
        if (amount <= 0) return;

        var s = list[fromIndex];
        if (s.IsEmpty) return;

        int take = Mathf.Min(amount, s.amount);

        // Snapshot what we're dropping
        string dropId = s.itemId.ToString();
        int dropLevel = Mathf.Max(1, s.level);

        // Remove from inventory first (authoritative)
        s.amount -= take;
        list[fromIndex] = (s.amount <= 0) ? EmptySlot() : s;

        // Spawn world drop
        SpawnWorldDrop(dropId, take, dropLevel);
    }

    private void SpawnWorldDrop(string itemId, int amount, int level)
    {
        if (!IsServer) return;
        if (string.IsNullOrEmpty(itemId) || amount <= 0) return;

        if (worldDropPrefab == null)
        {
            Debug.LogWarning("[PlayerInventoryNetwork] worldDropPrefab is not assigned; cannot spawn world drop.");
            return;
        }

        // Spawn in front of the player
        Vector3 pos = transform.position + transform.forward * dropForwardDistance + Vector3.up * dropHeightOffset;
        Quaternion rot = Quaternion.identity;

        var no = Instantiate(worldDropPrefab, pos, rot);
        no.Spawn(true);

        var drop = no.GetComponent<WorldItemDropNetwork>();
        if (drop != null)
        {
            drop.ServerInit(itemId, amount, level);
        }
        else
        {
            Debug.LogWarning("[PlayerInventoryNetwork] Spawned worldDropPrefab has no WorldItemDropNetwork component.");
        }
    }

    // =========================================================
    // ✅ Non-RPC wrappers (safe for ILPP)
    // =========================================================
    public void RequestMoveItem(Container fromContainer, int fromIndex, Container toContainer, int toIndex)
        => MoveItemServerRpc((int)fromContainer, fromIndex, (int)toContainer, toIndex);

    public void RequestMoveItem(aContainer fromContainer, int fromIndex, aContainer toContainer, int toIndex)
        => MoveItemServerRpc(fromContainer == aContainer.Hotbar ? (int)Container.Hotbar : (int)Container.Bag,
                             fromIndex,
                             toContainer == aContainer.Hotbar ? (int)Container.Hotbar : (int)Container.Bag,
                             toIndex);

    public void RequestMoveItem(aContainer fromContainer, int fromIndex, Container toContainer, int toIndex)
        => MoveItemServerRpc(fromContainer == aContainer.Hotbar ? (int)Container.Hotbar : (int)Container.Bag,
                             fromIndex,
                             (int)toContainer,
                             toIndex);

    public void RequestMoveItem(Container fromContainer, int fromIndex, aContainer toContainer, int toIndex)
        => MoveItemServerRpc((int)fromContainer,
                             fromIndex,
                             toContainer == aContainer.Hotbar ? (int)Container.Hotbar : (int)Container.Bag,
                             toIndex);

    public void RequestEquipFromSlot(Container fromContainer, int fromIndex, EquipSlot equipSlotIgnored = EquipSlot.None)
        => EquipGearFromSlotServerRpc((int)fromContainer, fromIndex, (int)equipSlotIgnored);

    public void RequestDropFromSlot(Container fromContainer, int fromIndex, int amount)
        => DropItemFromSlotServerRpc((int)fromContainer, fromIndex, amount);

    public void RequestDropFromSlot(aContainer fromContainer, int fromIndex, int amount)
        => DropItemFromSlotServerRpc(fromContainer == aContainer.Hotbar ? (int)Container.Hotbar : (int)Container.Bag, fromIndex, amount);

    // =========================================================
    // Equip internals
    // =========================================================
    private void EquipGearFromBagIndex(int bagIndex)
    {
        if (bagIndex < 0 || bagIndex >= Bag.Count) return;

        var s = Bag[bagIndex];
        if (s.IsEmpty) return;

        string id = s.itemId.ToString();
        int lvl = Mathf.Max(1, s.level);

        EquipSlot slot = ResolveEquipSlot(id);
        if (slot == EquipSlot.None) return;

        switch (slot)
        {
            case EquipSlot.Helmet:
                SwapEquippedIntoBag(EquippedHelmetId.Value.ToString(), EquippedHelmetLevel.Value);
                EquippedHelmetId.Value = new FixedString32Bytes(id);
                EquippedHelmetLevel.Value = lvl;
                break;

            case EquipSlot.Chest:
                SwapEquippedIntoBag(EquippedChestId.Value.ToString(), EquippedChestLevel.Value);
                EquippedChestId.Value = new FixedString32Bytes(id);
                EquippedChestLevel.Value = lvl;
                break;

            case EquipSlot.Legs:
                SwapEquippedIntoBag(EquippedLegsId.Value.ToString(), EquippedLegsLevel.Value);
                EquippedLegsId.Value = new FixedString32Bytes(id);
                EquippedLegsLevel.Value = lvl;
                break;

            case EquipSlot.Boots:
                SwapEquippedIntoBag(EquippedBootsId.Value.ToString(), EquippedBootsLevel.Value);
                EquippedBootsId.Value = new FixedString32Bytes(id);
                EquippedBootsLevel.Value = lvl;
                break;

            case EquipSlot.Weapon:
                SwapEquippedIntoBag(EquippedWeaponId.Value.ToString(), EquippedWeaponLevel.Value);
                EquippedWeaponId.Value = new FixedString32Bytes(id);
                EquippedWeaponLevel.Value = lvl;
                break;
        }

        s.amount -= 1;
        Bag[bagIndex] = (s.amount <= 0) ? EmptySlot() : s;
    }

    private EquipSlot ResolveEquipSlot(string itemId)
    {
        if (itemDb == null) return EquipSlot.None;

        string n = itemDb.GetEquipSlot(itemId).ToString();
        if (n.Equals("Helmet", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Helmet;
        if (n.Equals("Chest", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Chest;
        if (n.Equals("Legs", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Legs;
        if (n.Equals("Boots", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Boots;
        if (n.Equals("Weapon", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Weapon;

        return EquipSlot.None;
    }

    private void SwapEquippedIntoBag(string equippedId, int equippedLevel)
    {
        if (string.IsNullOrEmpty(equippedId)) return;
        ServerTryAddItem(equippedId, 1, Mathf.Max(1, equippedLevel));
    }

    [ServerRpc(RequireOwnership = false)]
    public void UnequipServerRpc(int equipSlot)
    {
        if (!IsServer) return;

        var slot = (EquipSlot)equipSlot;

        switch (slot)
        {
            case EquipSlot.Helmet:
                SwapEquippedIntoBag(EquippedHelmetId.Value.ToString(), EquippedHelmetLevel.Value);
                EquippedHelmetId.Value = new FixedString32Bytes("");
                EquippedHelmetLevel.Value = 1;
                break;

            case EquipSlot.Chest:
                SwapEquippedIntoBag(EquippedChestId.Value.ToString(), EquippedChestLevel.Value);
                EquippedChestId.Value = new FixedString32Bytes("");
                EquippedChestLevel.Value = 1;
                break;

            case EquipSlot.Legs:
                SwapEquippedIntoBag(EquippedLegsId.Value.ToString(), EquippedLegsLevel.Value);
                EquippedLegsId.Value = new FixedString32Bytes("");
                EquippedLegsLevel.Value = 1;
                break;

            case EquipSlot.Boots:
                SwapEquippedIntoBag(EquippedBootsId.Value.ToString(), EquippedBootsLevel.Value);
                EquippedBootsId.Value = new FixedString32Bytes("");
                EquippedBootsLevel.Value = 1;
                break;

            case EquipSlot.Weapon:
                SwapEquippedIntoBag(EquippedWeaponId.Value.ToString(), EquippedWeaponLevel.Value);
                EquippedWeaponId.Value = new FixedString32Bytes("");
                EquippedWeaponLevel.Value = 1;
                break;
        }
    }

    // =========================================================
    // Chest deposit called by LootContainerNetwork
    // =========================================================
    public void ServerDepositToChest(LootContainerNetwork chest, int fromBagIndex, int amount, int targetChestSlot)
    {
        if (!IsServer) return;
        if (chest == null || !chest.IsChest) return;
        if (fromBagIndex < 0 || fromBagIndex >= Bag.Count) return;
        if (targetChestSlot < 0 || targetChestSlot >= chest.Loot.Count) return;
        if (amount <= 0) return;

        var bagSlot = Bag[fromBagIndex];
        if (bagSlot.IsEmpty) return;

        string itemId = bagSlot.itemId.ToString();
        int lvl = Mathf.Max(1, bagSlot.level);

        var chestSlot = chest.Loot[targetChestSlot];

        bool stackable = itemDb == null || itemDb.IsStackable(itemId);
        int maxStack = itemDb != null ? itemDb.GetMaxStack(itemId) : 999;

        int movable = Mathf.Min(amount, bagSlot.amount);
        int moved = 0;

        if (chestSlot.amount <= 0 || chestSlot.itemId.Length == 0)
        {
            int add = stackable ? Mathf.Min(maxStack, movable) : 1;
            chestSlot.itemId = new FixedString64Bytes(itemId);
            chestSlot.amount = add;
            chestSlot.level = lvl;
            chest.Loot[targetChestSlot] = chestSlot;
            moved = add;
        }
        else if (stackable && chestSlot.itemId.ToString().Equals(itemId, StringComparison.OrdinalIgnoreCase))
        {
            int canAdd = maxStack - chestSlot.amount;
            if (canAdd > 0)
            {
                int add = Mathf.Min(canAdd, movable);
                chestSlot.amount += add;
                chest.Loot[targetChestSlot] = chestSlot;
                moved = add;
            }
        }

        if (moved > 0)
        {
            bagSlot.amount -= moved;
            if (bagSlot.amount <= 0) bagSlot = EmptySlot();
            Bag[fromBagIndex] = bagSlot;
        }
    }

    // =========================================================
    // Stack helpers
    // =========================================================
    private int MergeIntoList(NetworkList<NetItemSlot> list, string itemId, int remaining, int maxStack)
    {
        for (int i = 0; i < list.Count && remaining > 0; i++)
        {
            var s = list[i];
            if (s.IsEmpty) continue;
            if (!s.itemId.ToString().Equals(itemId, StringComparison.OrdinalIgnoreCase)) continue;

            int canAdd = maxStack - s.amount;
            if (canAdd <= 0) continue;

            int add = Mathf.Min(canAdd, remaining);
            s.amount += add;
            list[i] = s;
            remaining -= add;
        }
        return remaining;
    }

    private int FillEmptySlots(NetworkList<NetItemSlot> list, string itemId, int remaining, int level, bool stackable, int maxStack)
    {
        for (int i = 0; i < list.Count && remaining > 0; i++)
        {
            var s = list[i];
            if (!s.IsEmpty) continue;

            int add = stackable ? Mathf.Min(maxStack, remaining) : 1;

            s.itemId = new FixedString64Bytes(itemId);
            s.amount = add;
            s.level = level;

            list[i] = s;
            remaining -= add;
        }
        return remaining;
    }
}
