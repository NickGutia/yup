using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Class&Talents/Talent Tree", fileName = "TalentTree_")]
public class TalentTreeDefinition : ScriptableObject
{
    public string treeName = "Tree";
    public List<TalentDefinition> talents = new List<TalentDefinition>();
}
