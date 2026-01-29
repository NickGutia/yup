using UnityEngine;
using Unity.Netcode;

public class PlayerAutoAttack : NetworkBehaviour
{
    [Header("Auto Attack")]
    [SerializeField] private float outOfRangeStopSeconds = 1.5f;

    private PlayerTargeting _targeting;
    private PlayerWeapon _weapon;
    private PlayerCombat _combat;

    private float _attackTimer = 0f;
    private float _outOfRangeTimer = 0f;

    private void Awake()
    {
        _targeting = GetComponent<PlayerTargeting>();
        _weapon = GetComponent<PlayerWeapon>();
        _combat = GetComponent<PlayerCombat>();
    }

    private void Update()
    {
        // ✅ Target selection exists only on the owning client
        if (!IsOwner) return;

        if (_targeting == null) _targeting = GetComponent<PlayerTargeting>();
        if (_weapon == null) _weapon = GetComponent<PlayerWeapon>();
        if (_combat == null) _combat = GetComponent<PlayerCombat>();

        if (_targeting == null || _weapon == null || _combat == null)
            return;

        // ✅ New API: directly returns EnemyNetwork (or null)
        var enemy = _targeting.GetSelectedEnemy();
        if (enemy == null)
        {
            ResetTimers();
            _targeting.SetSelectedCombatLocal(false);
            return;
        }

        // enemy.IsDead is server-written; still readable on client (NetworkVariable)
        if (enemy.IsDead.Value)
        {
            ResetTimers();
            _targeting.SetSelectedCombatLocal(false);
            return;
        }

        float range = Mathf.Max(1f, _weapon.AttackRange);
        float interval = Mathf.Max(0.2f, _weapon.AttackInterval);
        int dmg = Mathf.Max(1, _weapon.AttackDamage);

        float dist = Vector3.Distance(transform.position, enemy.transform.position);
        if (dist > range)
        {
            _outOfRangeTimer += Time.deltaTime;
            if (_outOfRangeTimer >= outOfRangeStopSeconds)
                _attackTimer = 0f;

            _targeting.SetSelectedCombatLocal(false);
            return;
        }

        _outOfRangeTimer = 0f;

        // in combat highlight (red)
        _targeting.SetSelectedCombatLocal(true);

        _attackTimer += Time.deltaTime;
        if (_attackTimer < interval) return;
        _attackTimer = 0f;

        // ✅ Authoritative damage through PlayerCombat (ServerRpc inside PlayerCombat)
        _combat.RequestDamageEnemy(enemy, dmg);
    }

    private void ResetTimers()
    {
        _attackTimer = 0f;
        _outOfRangeTimer = 0f;
    }
}
