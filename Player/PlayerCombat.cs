using UnityEngine;
using Unity.Netcode;

public class PlayerCombat : NetworkBehaviour
{
    [Header("Defaults (used if weapon missing)")]
    [SerializeField] private int fallbackDamage = 5;

    private PlayerWeapon _weapon;

    private void Awake()
    {
        _weapon = GetComponent<PlayerWeapon>();
    }

    public int GetWeaponDamage()
    {
        if (_weapon != null) return Mathf.Max(1, _weapon.AttackDamage);
        return Mathf.Max(1, fallbackDamage);
    }

    public void RequestDamageEnemy(EnemyNetwork enemy, int amount)
    {
        if (enemy == null) return;
        RequestDamageEnemy(enemy.NetworkObjectId, amount);
    }

    public void RequestDamageEnemy(ulong enemyNetworkObjectId, int amount)
    {
        if (!IsOwner) return;
        if (amount <= 0) return;
        DamageEnemyServerRpc(enemyNetworkObjectId, amount);
    }

    [ServerRpc(RequireOwnership = false)]
    private void DamageEnemyServerRpc(ulong enemyNetworkObjectId, int dmg)
    {
        if (!IsServer) return;
        if (NetworkManager.Singleton == null) return;

        if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(enemyNetworkObjectId, out var netObj))
        {
            var enemy = netObj.GetComponent<EnemyNetwork>();
            if (enemy != null)
                enemy.ApplyDamageServer(dmg); // your existing server-authoritative path :contentReference[oaicite:4]{index=4}
        }
    }
}
