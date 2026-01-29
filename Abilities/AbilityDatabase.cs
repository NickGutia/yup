using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Abilities/Ability Database", fileName = "AbilityDatabase")]
public class AbilityDatabase : ScriptableObject
{
    public List<AbilityDefinition> abilities = new List<AbilityDefinition>();

    private Dictionary<string, AbilityDefinition> _byId;

    public void BuildIndex()
    {
        _byId = new Dictionary<string, AbilityDefinition>();
        foreach (var a in abilities)
        {
            if (a == null) continue;
            if (string.IsNullOrWhiteSpace(a.abilityId)) continue;
            _byId[a.abilityId.Trim()] = a;
        }
    }

    public AbilityDefinition Get(string abilityId)
    {
        if (string.IsNullOrWhiteSpace(abilityId)) return null;
        if (_byId == null) BuildIndex();
        _byId.TryGetValue(abilityId.Trim(), out var def);
        return def;
    }
}
