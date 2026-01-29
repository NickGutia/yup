using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Class&Talents/Class+Talent Database", fileName = "ClassTalentDatabase")]
public class ClassTalentDatabase : ScriptableObject
{
    public List<ClassDefinition> classes = new List<ClassDefinition>();
    public List<TalentDefinition> talents = new List<TalentDefinition>();

    private Dictionary<int, ClassDefinition> _classById;
    private Dictionary<int, TalentDefinition> _talentById;

    public void BuildIndex()
    {
        _classById = new Dictionary<int, ClassDefinition>();
        foreach (var c in classes)
        {
            if (c == null) continue;
            _classById[c.classId] = c;
        }

        _talentById = new Dictionary<int, TalentDefinition>();
        foreach (var t in talents)
        {
            if (t == null) continue;
            _talentById[t.talentId] = t;
        }
    }

    public ClassDefinition GetClass(int classId)
    {
        if (_classById == null) BuildIndex();
        _classById.TryGetValue(classId, out var def);
        return def;
    }

    public TalentDefinition GetTalent(int talentId)
    {
        if (_talentById == null) BuildIndex();
        _talentById.TryGetValue(talentId, out var def);
        return def;
    }
}
