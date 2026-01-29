using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

public class PlayerWeaponVisual : NetworkBehaviour
{
    [Header("Database")]
    [SerializeField] private ItemDatabase itemDatabase;

    [Header("Socket")]
    [SerializeField] private Transform overrideRightHandSocket;

    private PlayerInventoryNetwork _inv;
    private GameObject _spawned;
    private string _currentId;

    private void Awake()
    {
        _inv = GetComponent<PlayerInventoryNetwork>();
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        if (_inv == null) _inv = GetComponent<PlayerInventoryNetwork>();

        if (_inv != null)
            _inv.EquippedWeaponId.OnValueChanged += OnWeaponChanged;

        ApplyCurrent();
    }

    public override void OnNetworkDespawn()
    {
        if (_inv != null)
            _inv.EquippedWeaponId.OnValueChanged -= OnWeaponChanged;

        DestroyCurrent();
        base.OnNetworkDespawn();
    }

    private void OnWeaponChanged(FixedString32Bytes oldId, FixedString32Bytes newId)
    {
        ApplyCurrent();
    }

    private void ApplyCurrent()
    {
        if (_inv == null) return;

        string id = _inv.EquippedWeaponId.Value.ToString();
        if (id == _currentId) return;

        _currentId = id;
        DestroyCurrent();

        if (string.IsNullOrEmpty(id))
            return;

        if (itemDatabase == null)
        {
            Debug.LogWarning("[PlayerWeaponVisual] ItemDatabase not assigned.");
            return;
        }

        var entry = itemDatabase.Get(id);
        if (entry == null)
        {
            Debug.LogWarning($"[PlayerWeaponVisual] No ItemDatabase entry found for id='{id}'.");
            return;
        }

        Transform socket = GetRightHandSocket();
        if (socket == null)
        {
            Debug.LogWarning("[PlayerWeaponVisual] No RightHand socket found. Assign overrideRightHandSocket.");
            return;
        }

        var prefab = itemDatabase.GetEquippedPrefab(id);
        if (prefab == null) return;

        itemDatabase.GetEquipOffsets(id, out var lp, out var le, out var ls);

        _spawned = Instantiate(prefab, socket);
        _spawned.transform.localPosition = lp;
        _spawned.transform.localRotation = Quaternion.Euler(le);
        _spawned.transform.localScale = ls;

    }

    private Transform GetRightHandSocket()
    {
        if (overrideRightHandSocket != null) return overrideRightHandSocket;

        var anim = GetComponentInChildren<Animator>();
        if (anim != null && anim.isHuman)
            return anim.GetBoneTransform(HumanBodyBones.RightHand);

        // Fallback by name
        return transform.Find("RightHand") ?? transform.Find("mixamorig:RightHand");
    }

    private void DestroyCurrent()
    {
        if (_spawned != null)
            Destroy(_spawned);
        _spawned = null;
    }
}
