using System.Collections.Generic;
using Unity.Netcode;
using Unity.Collections;
using UnityEngine;

public class SkillBarNetwork : NetworkBehaviour
{
    public const int SIZE = 8;

    [Header("Defaults (optional)")]
    [SerializeField] private bool fillDefaultsIfEmpty = true;

    [Tooltip("Ability IDs to place into slots 0..N on spawn (server). Ex: warrior_bonk, warrior_charge")]
    [SerializeField] private List<string> defaultAbilities = new();

    public NetworkList<FixedString64Bytes> Abilities { get; private set; }

    private void Awake()
    {
        Abilities = new NetworkList<FixedString64Bytes>();
    }

    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            EnsureSize();

            if (fillDefaultsIfEmpty && IsAllEmpty())
                FillDefaults();
        }
    }

    private void EnsureSize()
    {
        while (Abilities.Count < SIZE)
            Abilities.Add(new FixedString64Bytes(""));
        while (Abilities.Count > SIZE)
            Abilities.RemoveAt(Abilities.Count - 1);
    }

    private bool IsAllEmpty()
    {
        for (int i = 0; i < Abilities.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(Abilities[i].ToString()))
                return false;
        }
        return true;
    }

    private void FillDefaults()
    {
        for (int i = 0; i < SIZE; i++)
            Abilities[i] = new FixedString64Bytes("");

        for (int i = 0; i < defaultAbilities.Count && i < SIZE; i++)
        {
            string id = defaultAbilities[i] != null ? defaultAbilities[i].Trim() : "";
            Abilities[i] = new FixedString64Bytes(id);
        }
    }

    public string GetAbilityId(int index)
    {
        if (index < 0 || index >= Abilities.Count) return "";
        return Abilities[index].ToString();
    }
}
