using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Class&Talents/Class Definition", fileName = "ClassDefinition_")]
public class ClassDefinition : ScriptableObject
{
    [Header("Identity")]
    public int classId = 1;
    public string className = "Warrior";

    [Header("Base bonuses (added on top of base attributes=1)")]
    public AttributeSet attributeBonuses;

    [Header("Flat modifiers (HP, Mana, Def, etc.)")]
    public List<StatModifier> flatModifiers = new List<StatModifier>();

    [Header("Talent Trees (3)")]
    public List<TalentTreeDefinition> trees = new List<TalentTreeDefinition>(3);

    [Header("Starting Abilities (shared across subclasses for now)")]
    public List<AbilityDefinition> startingAbilities = new List<AbilityDefinition>();
}
