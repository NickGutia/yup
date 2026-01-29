using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Class&Talents/Talent", fileName = "Talent_")]
public class TalentDefinition : ScriptableObject
{
    [Header("Identity")]
    public int talentId = 1001;
    public string talentName = "Talent";
    [TextArea] public string description;
    public Sprite icon;

    [Header("Ranks")]
    public int maxRank = 5;

    [Header("Per-rank modifiers (applied once per rank)")]
    public List<StatModifier> perRankModifiers = new List<StatModifier>();

    [Header("Optional prereq")]
    public bool hasPrerequisite = false;
    public int prereqTalentId;
    public int prereqRankRequired = 1;
}
