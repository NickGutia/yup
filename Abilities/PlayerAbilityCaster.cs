using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;

public class PlayerAbilityCaster : NetworkBehaviour
{
    [Header("Data")]
    [SerializeField] private AbilityDatabase abilityDb;

    [Header("Skillbar")]
    [SerializeField] private int skillbarSize = 8;

    [Header("Warrior Tuning")]
    [SerializeField] private int bonkBonusDamage = 10;
    [SerializeField] private float chargeMaxRange = 20f;

    private SkillBarNetwork _skillbar;
    private PlayerTargeting _targeting;
    private PlayerCombat _combat;
    private PlayerWeapon _weapon;
    private NetworkCharacterMotor _motor;

    private void Awake()
    {
        _skillbar = GetComponent<SkillBarNetwork>();
        _targeting = GetComponent<PlayerTargeting>();
        _combat = GetComponent<PlayerCombat>();
        _weapon = GetComponent<PlayerWeapon>();
        _motor = GetComponent<NetworkCharacterMotor>();
    }

    public override void OnNetworkSpawn()
    {
        if (!IsOwner)
            enabled = false;
    }

    private void Update()
    {
        if (!IsOwner) return;

        var kb = Keyboard.current;
        if (kb == null) return;

        if (kb.digit1Key.wasPressedThisFrame) TryCastSlot(0);
        if (kb.digit2Key.wasPressedThisFrame) TryCastSlot(1);
        if (kb.digit3Key.wasPressedThisFrame) TryCastSlot(2);
        if (kb.digit4Key.wasPressedThisFrame) TryCastSlot(3);
        if (kb.digit5Key.wasPressedThisFrame) TryCastSlot(4);
        if (kb.digit6Key.wasPressedThisFrame) TryCastSlot(5);
        if (kb.digit7Key.wasPressedThisFrame) TryCastSlot(6);
        if (kb.digit8Key.wasPressedThisFrame) TryCastSlot(7);
    }

    private void TryCastSlot(int index)
    {
        if (_skillbar == null) _skillbar = GetComponent<SkillBarNetwork>();
        if (_targeting == null) _targeting = GetComponent<PlayerTargeting>();
        if (_combat == null) _combat = GetComponent<PlayerCombat>();
        if (_motor == null) _motor = GetComponent<NetworkCharacterMotor>();

        if (_skillbar == null || _targeting == null || _combat == null || _motor == null)
            return;

        if (index < 0 || index >= skillbarSize) return;

        string abilityId = _skillbar.GetAbilityId(index);
        if (string.IsNullOrWhiteSpace(abilityId)) return;

        var def = abilityDb != null ? abilityDb.Get(abilityId) : null;
        if (def == null)
        {
            Debug.LogWarning($"[AbilityCaster] Ability '{abilityId}' not found in AbilityDatabase.");
            return;
        }

        // currently: only enemy-target abilities (bonk/charge)
        var enemy = _targeting.GetSelectedEnemy();
        if (enemy == null || enemy.NetworkObject == null)
        {
            UIManager.Instance?.SetPrompt("Select a target.");
            return;
        }

        var targetNo = enemy.NetworkObject;
        float dist = Vector3.Distance(transform.position, targetNo.transform.position);

        if (abilityId == "warrior_bonk")
        {
            float range = Mathf.Max(1f, def.range);
            if (dist > range)
            {
                UIManager.Instance?.SetPrompt("Too far to Bonk.");
                return;
            }

            int weaponDmg = Mathf.Max(1, _combat.GetWeaponDamage());
            int total = weaponDmg + bonkBonusDamage;

            _combat.RequestDamageEnemy(targetNo.NetworkObjectId, total);
            UIManager.Instance?.SetPrompt("Bonk!");
            return;
        }

        if (abilityId == "warrior_charge")
        {
            float max = Mathf.Max(1f, chargeMaxRange);
            if (dist > max)
            {
                UIManager.Instance?.SetPrompt("Target too far to Charge.");
                return;
            }

            _motor.BeginChargeServerRpc(targetNo.NetworkObjectId);
            UIManager.Instance?.SetPrompt("Charge!");
            return;
        }

        UIManager.Instance?.SetPrompt($"(Unwired ability) {def.displayName}");
    }
}
