using Unity.Netcode;
using UnityEngine;

public class PlayerVitals : NetworkBehaviour
{
    public enum DamageType
    {
        Physical = 0,
        Magical = 1
    }

    [Header("Defaults")]
    [SerializeField] private float defaultMaxHealth = 100f;
    [SerializeField] private float defaultMaxMana = 50f;

    public NetworkVariable<float> MaxHealth = new NetworkVariable<float>(
        100f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    public NetworkVariable<float> Health = new NetworkVariable<float>(
        100f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    public NetworkVariable<float> MaxMana = new NetworkVariable<float>(
        50f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    public NetworkVariable<float> Mana = new NetworkVariable<float>(
        50f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> PhysicalDefense = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> MagicalDefense = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    private void Start()
    {
        if (IsServer)
        {
            MaxHealth.Value = defaultMaxHealth;
            Health.Value = defaultMaxHealth;

            MaxMana.Value = defaultMaxMana;
            Mana.Value = defaultMaxMana;

            PhysicalDefense.Value = 0;
            MagicalDefense.Value = 0;
        }
    }

    [ServerRpc(RequireOwnership = false)]
    public void SetMaxHealthServerRpc(float newMaxHealth)
    {
        newMaxHealth = Mathf.Max(1f, newMaxHealth);
        MaxHealth.Value = newMaxHealth;
        Health.Value = Mathf.Clamp(Health.Value, 0f, MaxHealth.Value);
    }

    [ServerRpc(RequireOwnership = false)]
    public void SetHealthServerRpc(float newHealth)
    {
        Health.Value = Mathf.Clamp(newHealth, 0f, MaxHealth.Value);
    }

    [ServerRpc(RequireOwnership = false)]
    public void SetMaxManaServerRpc(float newMaxMana)
    {
        newMaxMana = Mathf.Max(0f, newMaxMana);
        MaxMana.Value = newMaxMana;
        Mana.Value = Mathf.Clamp(Mana.Value, 0f, MaxMana.Value);
    }

    [ServerRpc(RequireOwnership = false)]
    public void SetManaServerRpc(float newMana)
    {
        Mana.Value = Mathf.Clamp(newMana, 0f, MaxMana.Value);
    }

    [ServerRpc(RequireOwnership = false)]
    public void SetDefensesServerRpc(int physical, int magical)
    {
        PhysicalDefense.Value = Mathf.Max(0, physical);
        MagicalDefense.Value = Mathf.Max(0, magical);
    }

    // ✅ NEW: Heal (server authoritative)
    [ServerRpc(RequireOwnership = false)]
    public void HealServerRpc(int amount)
    {
        if (!IsServer) return;
        if (amount <= 0) return;
        if (Health.Value <= 0f) return; // dead check (optional)

        Health.Value = Mathf.Clamp(Health.Value + amount, 0f, MaxHealth.Value);
    }

    // ---------------- Damage ----------------

    /// <summary>
    /// Server-authoritative damage. Uses Defense Rating -> % reduction with diminishing returns.
    /// Formula: taken = raw * 100 / (100 + defense)
    /// </summary>
    public void ApplyDamageServer(int rawDamage, DamageType type)
    {
        if (!IsServer) return;
        if (rawDamage <= 0) return;
        if (Health.Value <= 0f) return;

        int defense = (type == DamageType.Physical) ? PhysicalDefense.Value : MagicalDefense.Value;
        int taken = CalculateDamageTaken(rawDamage, defense);

        Health.Value = Mathf.Clamp(Health.Value - taken, 0f, MaxHealth.Value);
    }

    [ServerRpc(RequireOwnership = false)]
    public void ApplyDamageServerRpc(int rawDamage, DamageType type)
    {
        ApplyDamageServer(rawDamage, type);
    }

    public static int CalculateDamageTaken(int rawDamage, int defenseRating)
    {
        rawDamage = Mathf.Max(0, rawDamage);
        defenseRating = Mathf.Max(0, defenseRating);

        float multiplier = 100f / (100f + defenseRating);
        int taken = Mathf.RoundToInt(rawDamage * multiplier);

        if (rawDamage > 0)
            taken = Mathf.Max(1, taken);

        return taken;
    }
}
