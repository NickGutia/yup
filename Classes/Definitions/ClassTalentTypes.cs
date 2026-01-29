using System;
using UnityEngine;

public enum AttributeType { Strength, Constitution, Intelligence, Dexterity }

public enum ModifierType
{
    StrengthFlat,
    ConstitutionFlat,
    IntelligenceFlat,
    DexterityFlat,

    MaxHPFlat,
    MaxManaFlat,
    PhysicalDefenseFlat,
    MagicalDefenseFlat,

    MeleeDamageFlat,
    RangedDamageFlat,
    MagicDamageFlat,
    HealingPowerFlat,
}

[Serializable]
public struct StatModifier
{
    public ModifierType Type;
    public float Value;
}

[Serializable]
public struct AttributeSet
{
    public int Strength;
    public int Constitution;
    public int Intelligence;
    public int Dexterity;

    public static AttributeSet BaseOnes() => new AttributeSet
    {
        Strength = 1,
        Constitution = 1,
        Intelligence = 1,
        Dexterity = 1
    };

    public void Add(AttributeSet other)
    {
        Strength += other.Strength;
        Constitution += other.Constitution;
        Intelligence += other.Intelligence;
        Dexterity += other.Dexterity;
    }
}
