using UnityEngine;
using Unity.Netcode;
using Unity.Collections;

[RequireComponent(typeof(PlayerInventoryNetwork))]
[RequireComponent(typeof(PlayerIdentityNetwork))]
public class PlayerInventoryPersistence : NetworkBehaviour
{
    private PlayerInventoryNetwork _inv;
    private PlayerIdentityNetwork _id;

    private bool _dirty;
    private bool _loaded;
    private string _playerKey;

    private void Awake()
    {
        _inv = GetComponent<PlayerInventoryNetwork>();
        _id = GetComponent<PlayerIdentityNetwork>();
    }

    public override void OnNetworkSpawn()
    {
        if (!IsServer) return;

        // Mark dirty on changes (no disk writes here)
        _inv.Bag.OnListChanged += _ => _dirty = true;
        _inv.Hotbar.OnListChanged += _ => _dirty = true;

        _dirty = false;
        _loaded = false;
        _playerKey = null;

        // Try to load immediately (may retry until AuthId is received)
        TryResolveKeyAndLoad();
    }

    private void Update()
    {
        if (!IsServer) return;

        // If AuthId wasn't available at spawn, keep trying until it is
        if (!_loaded)
            TryResolveKeyAndLoad();
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer)
        {
            // Save on disconnect/despawn if we loaded and were dirty
            if (_loaded && _dirty)
                SaveNow();
        }
        base.OnNetworkDespawn();
    }

    private void TryResolveKeyAndLoad()
    {
        if (!IsServer) return;
        if (_loaded) return;

        string authId = _id.AuthId.Value.ToString();
        string name = _id.PlayerName.Value.ToString();

        if (!string.IsNullOrEmpty(authId))
            _playerKey = $"auth_{authId}";
        else if (!string.IsNullOrEmpty(name))
            _playerKey = $"name_{name}";
        else
            _playerKey = $"client_{OwnerClientId}";

        if (!string.IsNullOrEmpty(_playerKey))
        {
            LoadIntoInventory();
            _dirty = false;
            _loaded = true;
            Debug.Log($"[PlayerInventoryPersistence] Loaded inventory for key={_playerKey}");
        }
    }

    public bool IsDirty => _dirty;
    public bool IsLoaded => _loaded;
    public string PlayerKey => _playerKey;

    public void MarkDirty() => _dirty = true;

    public void SaveNow()
    {
        if (!IsServer) return;
        if (!_loaded) return;
        if (string.IsNullOrEmpty(_playerKey)) return;

        var data = new PlayerSaveData { playerKey = _playerKey };

        // Bag
        for (int i = 0; i < _inv.Bag.Count; i++)
        {
            var s = _inv.Bag[i];
            if (s.IsEmpty) continue;
            data.bag.Add(new ItemStackData
            {
                itemId = s.itemId.ToString(),
                amount = s.amount,
                level = s.level
            });
        }

        // Hotbar
        for (int i = 0; i < _inv.Hotbar.Count; i++)
        {
            var s = _inv.Hotbar[i];
            if (s.IsEmpty) continue;
            data.hotbar.Add(new ItemStackData
            {
                itemId = s.itemId.ToString(),
                amount = s.amount,
                level = s.level
            });
        }

        data.equippedHotbarIndex = _inv.EquippedHotbarIndex.Value;

        data.helmetId = _inv.EquippedHelmetId.Value.ToString();
        data.helmetLevel = _inv.EquippedHelmetLevel.Value;

        data.chestId = _inv.EquippedChestId.Value.ToString();
        data.chestLevel = _inv.EquippedChestLevel.Value;

        data.legsId = _inv.EquippedLegsId.Value.ToString();
        data.legsLevel = _inv.EquippedLegsLevel.Value;

        data.bootsId = _inv.EquippedBootsId.Value.ToString();
        data.bootsLevel = _inv.EquippedBootsLevel.Value;

        data.weaponId = _inv.EquippedWeaponId.Value.ToString();
        data.weaponLevel = _inv.EquippedWeaponLevel.Value;

        ServerSaveSystem.Save(data);
        _dirty = false;

        Debug.Log($"[PlayerInventoryPersistence] Saved inventory key={_playerKey}");
    }

    private void LoadIntoInventory()
    {
        if (!IsServer) return;

        var data = ServerSaveSystem.Load(_playerKey);

        // Clear slots
        for (int i = 0; i < _inv.Bag.Count; i++)
            _inv.Bag[i] = new PlayerInventoryNetwork.NetItemSlot { itemId = new FixedString64Bytes(""), amount = 0, level = 0 };

        for (int i = 0; i < _inv.Hotbar.Count; i++)
            _inv.Hotbar[i] = new PlayerInventoryNetwork.NetItemSlot { itemId = new FixedString64Bytes(""), amount = 0, level = 0 };

        // Fill bag
        int bi = 0;
        foreach (var it in data.bag)
        {
            if (bi >= _inv.Bag.Count) break;
            if (string.IsNullOrEmpty(it.itemId) || it.amount <= 0) continue;

            _inv.Bag[bi] = new PlayerInventoryNetwork.NetItemSlot
            {
                itemId = new FixedString64Bytes(it.itemId),
                amount = it.amount,
                level = Mathf.Max(0, it.level)
            };
            bi++;
        }

        // Fill hotbar
        int hi = 0;
        foreach (var it in data.hotbar)
        {
            if (hi >= _inv.Hotbar.Count) break;
            if (string.IsNullOrEmpty(it.itemId) || it.amount <= 0) continue;

            _inv.Hotbar[hi] = new PlayerInventoryNetwork.NetItemSlot
            {
                itemId = new FixedString64Bytes(it.itemId),
                amount = it.amount,
                level = Mathf.Max(0, it.level)
            };
            hi++;
        }

        _inv.EquippedHotbarIndex.Value = Mathf.Clamp(data.equippedHotbarIndex, 0, Mathf.Max(0, _inv.Hotbar.Count - 1));

        _inv.EquippedHelmetId.Value = new FixedString32Bytes(data.helmetId ?? "");
        _inv.EquippedHelmetLevel.Value = Mathf.Max(1, data.helmetLevel);

        _inv.EquippedChestId.Value = new FixedString32Bytes(data.chestId ?? "");
        _inv.EquippedChestLevel.Value = Mathf.Max(1, data.chestLevel);

        _inv.EquippedLegsId.Value = new FixedString32Bytes(data.legsId ?? "");
        _inv.EquippedLegsLevel.Value = Mathf.Max(1, data.legsLevel);

        _inv.EquippedBootsId.Value = new FixedString32Bytes(data.bootsId ?? "");
        _inv.EquippedBootsLevel.Value = Mathf.Max(1, data.bootsLevel);

        _inv.EquippedWeaponId.Value = new FixedString32Bytes(data.weaponId ?? "");
        _inv.EquippedWeaponLevel.Value = Mathf.Max(1, data.weaponLevel);
    }
}
