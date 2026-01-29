using UnityEngine;
using Unity.Netcode;

public class PlayerWeapon : NetworkBehaviour
{
    private PlayerInventoryNetwork _inventory;

    [Header("Runtime")]
    [SerializeField] private string currentWeaponId;
    [SerializeField] private int currentWeaponLevel;

    [Header("Cached Combat Stats (server uses these)")]
    [SerializeField] private int _cachedAttackDamage = 5;
    [SerializeField] private float _cachedAttackRange = 2.0f;
    [SerializeField] private float _cachedAttackInterval = 1.5f;

    public string CurrentWeaponId => currentWeaponId;
    public int CurrentWeaponLevel => currentWeaponLevel;

    // Used by PlayerAutoAttack
    public int AttackDamage => Mathf.Max(1, _cachedAttackDamage);
    public float AttackRange => Mathf.Max(1f, _cachedAttackRange);
    public float AttackInterval => Mathf.Max(0.2f, _cachedAttackInterval);

    private void Awake()
    {
        _inventory = GetComponent<PlayerInventoryNetwork>();
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (_inventory == null) return;

        // ✅ Your inventory already stores weapon equipment like this:
        string id = _inventory.EquippedWeaponId.Value.ToString();
        int lvl = Mathf.Max(1, _inventory.EquippedWeaponLevel.Value);

        // empty = no weapon equipped
        if (string.IsNullOrEmpty(id))
        {
            ClearWeapon();
            return;
        }

        // Only re-apply when it changes
        if (id == currentWeaponId && lvl == currentWeaponLevel)
            return;

        currentWeaponId = id;
        currentWeaponLevel = lvl;

        ApplyWeaponStats(currentWeaponId, currentWeaponLevel);
    }

    private void ApplyWeaponStats(string weaponId, int level)
    {
        // TEMP weapon stats until you wire real stats from ItemDatabase later.
        // Make it robust to your IDs (case/format).
        string key = weaponId.Trim().ToLowerInvariant();

        int baseDamage = 5;
        float baseRange = 2.0f;
        float baseInterval = 1.5f;

        // Handle a few common IDs (adjust names anytime)
        if (key.Contains("sword"))
        {
            baseDamage = 10; baseRange = 2.2f; baseInterval = 1.6f;
        }
        else if (key.Contains("dagger"))
        {
            baseDamage = 7; baseRange = 1.8f; baseInterval = 1.0f;
        }
        else if (key.Contains("staff") || key.Contains("wand"))
        {
            baseDamage = 9; baseRange = 8.0f; baseInterval = 2.0f;
        }

        // simple level scaling
        float dmgScale = 1f + (level - 1) * 0.15f;

        _cachedAttackDamage = Mathf.RoundToInt(baseDamage * dmgScale);
        _cachedAttackRange = baseRange;
        _cachedAttackInterval = baseInterval;
    }

    private void ClearWeapon()
    {
        currentWeaponId = "";
        currentWeaponLevel = 0;

        _cachedAttackDamage = 5;
        _cachedAttackRange = 2.0f;
        _cachedAttackInterval = 1.5f;
    }
}
