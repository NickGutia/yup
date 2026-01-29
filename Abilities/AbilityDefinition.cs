using UnityEngine;

public enum AbilityTargetType
{
    None = 0,
    Enemy = 1,
    Self = 2,
    Ally = 3,
    Ground = 4,
}

[CreateAssetMenu(menuName = "Abilities/Ability Definition", fileName = "Ability_")]
public class AbilityDefinition : ScriptableObject
{
    [Header("Identity")]
    public string abilityId = ""; // Unique stable id (e.g. "warrior_strike")
    public string displayName = "New Ability";

    [Header("UI")]
    public Sprite icon;
    [TextArea] public string description;

    [Header("Gameplay")]
    public AbilityTargetType targetType = AbilityTargetType.Enemy;
    public float range = 3f;
    public float cooldownSeconds = 3f;
    public float castTimeSeconds = 0f;
}
