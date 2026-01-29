using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Unity.Netcode;
using Unity.Collections;
using TMPro;
using UnityEngine.SceneManagement;

public class PlayerIdentityNetwork : NetworkBehaviour
{
    [Header("Models")]
    [SerializeField] private GameObject[] models;

    [Header("Nameplate")]
    [SerializeField] private TMP_Text nameText;

    [Header("Autosave")]
    [SerializeField] private float autosaveIntervalSeconds = 5f;

    // IMPORTANT: NetworkVariables should be readonly so Unity doesn't serialize/overwrite them in builds.
    public readonly NetworkVariable<FixedString32Bytes> PlayerName = new(
        new FixedString32Bytes("Player"),
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<FixedString64Bytes> AuthId = new(
    new FixedString64Bytes(""),
    NetworkVariableReadPermission.Everyone,
    NetworkVariableWritePermission.Server);


    // ---------------- Party (Hub) ----------------
    // 0 = not in a party
    public readonly NetworkVariable<int> PartyId = new(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    // 0 = no leader (not in party). Uses clientId of the leader.
    public readonly NetworkVariable<ulong> PartyLeaderId = new(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    // Used to promote the "oldest member" when leader leaves.
    public readonly NetworkVariable<int> PartyJoinOrder = new(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    // Contract "ready" state (scoped to party contract vote in hub).
    public readonly NetworkVariable<bool> PartyReady = new(
        false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    public readonly NetworkVariable<int> ModelIndex = new(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // NOTE: We will treat this as "ClassId" (not array index).
    public readonly NetworkVariable<int> ClassIndex = new(
        1,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Progression
    public readonly NetworkVariable<int> Level = new(
        1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    public readonly NetworkVariable<int> XP = new(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    public readonly NetworkVariable<int> UnspentTalentPoints = new(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    // Attributes (server authoritative, replicated for UI)
    public readonly NetworkVariable<int> STR = new(1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> CON = new(1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> INT = new(1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> DEX = new(1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // Derived
    public readonly NetworkVariable<int> MeleeDamage = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> RangedDamage = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> MagicDamage = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> HealingPower = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // Talent ranks stored server-side (NetworkList)
    public struct TalentRankEntry : INetworkSerializable, IEquatable<TalentRankEntry>
    {
        public int TalentId;
        public int Rank;

        public TalentRankEntry(int talentId, int rank)
        {
            TalentId = talentId;
            Rank = rank;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref TalentId);
            serializer.SerializeValue(ref Rank);
        }

        public bool Equals(TalentRankEntry other) => TalentId == other.TalentId && Rank == other.Rank;
    }

    // NetworkLists are reference types; keep them non-serialized and initialize in Awake.
    [System.NonSerialized] public NetworkList<TalentRankEntry> TalentRanks;

    private NetworkCharacterMotor _motor;
    private PlayerVitals _vitals;

    private float _saveTimer;
    private int _slotIndex;

    private const int MAX_LEVEL = 30;

    private void Awake()
    {
        // Important: instantiate the list early.
        TalentRanks = new NetworkList<TalentRankEntry>();
    }

    public override void OnNetworkSpawn()
    {
        _motor = GetComponent<NetworkCharacterMotor>();
        _vitals = GetComponent<PlayerVitals>();

        ApplyVisuals();

        PlayerName.OnValueChanged += (_, __) => ApplyVisuals();
        ModelIndex.OnValueChanged += (_, __) => ApplyVisuals();
        ClassIndex.OnValueChanged += (_, __) => { if (IsServer) RecalculateAllStatsServer(); };

        if (IsOwner)
        {
            var profiles = Profiles.Load();
            _slotIndex = Mathf.Clamp(profiles.lastSelectedSlot, 0, 4);
            var c = profiles.slots[_slotIndex];

            if (c != null && c.isUsed)
            {
                SubmitIdentityServerRpc(c.characterName, c.modelIndex, c.classIndex);

                SubmitProgressionServerRpc(
                    Mathf.Clamp(c.level, 1, MAX_LEVEL),
                    Mathf.Max(0, c.xp),
                    Mathf.Max(0, c.unspentTalentPoints),
                    c.talentRanksCsv
                );

                ApplyVitalsToServer(c.maxHealth, c.health, c.stamina);
            }
            else
            {
                SubmitProgressionServerRpc(1, 0, 0, "");
            }
        }

        if (IsServer)
        {
            RecalculateAllStatsServer();
        }
    }

    private void Update()
    {
        if (!IsOwner || !IsSpawned) return;

        _saveTimer += Time.deltaTime;
        if (_saveTimer >= autosaveIntervalSeconds)
        {
            _saveTimer = 0f;
            SaveBackToProfile();
        }
    }

    // ---------- Existing identity ----------
    [ServerRpc(RequireOwnership = false)]
    private void SubmitIdentityServerRpc(string rawName, int modelIndex, int classIndex)
    {
        // ✅ Explicit FixedString assignment (no implicit conversion edge-cases)
        PlayerName.Value = new FixedString32Bytes(SanitizeName(rawName) ?? "Player");

        ModelIndex.Value = Mathf.Clamp(modelIndex, 0, models != null ? models.Length - 1 : 0);
        ClassIndex.Value = Mathf.Max(1, classIndex);
    }

    [ServerRpc(RequireOwnership = false)]
    public void SubmitAuthIdServerRpc(string authId, ServerRpcParams rpcParams = default)
    {
        if (!IsServer) return;

        // Only allow setting if empty, unless you want to support relog/override
        if (AuthId.Value.Length > 0) return;

        if (string.IsNullOrWhiteSpace(authId))
            return;

        AuthId.Value = new FixedString64Bytes(authId.Trim());
    }
    // ---------- NEW: Progression load ----------
    [ServerRpc(RequireOwnership = false)]
    private void SubmitProgressionServerRpc(int level, int xp, int unspentPoints, string talentRanksCsv)
    {
        Level.Value = Mathf.Clamp(level, 1, MAX_LEVEL);
        XP.Value = Mathf.Max(0, xp);

        int totalPoints = Mathf.Max(0, Level.Value - 1);

        TalentRanks.Clear();
        LoadTalentRanksCsvIntoNetworkList(talentRanksCsv);

        int spent = GetSpentPoints();
        UnspentTalentPoints.Value = Mathf.Clamp(unspentPoints, 0, Mathf.Max(0, totalPoints - spent));

        RecalculateAllStatsServer();
    }

    private void ApplyVitalsToServer(float maxHealth, float health, float stamina)
    {
        if (!IsServer) return;
        if (_vitals == null) return;

        _vitals.MaxHealth.Value = Mathf.Max(1f, maxHealth);
        _vitals.Health.Value = Mathf.Clamp(health, 0f, _vitals.MaxHealth.Value);

        if (_motor != null)
            _motor.Stamina.Value = Mathf.Clamp(stamina, 0f, _motor.MaxStamina);
    }

    private void SaveBackToProfile()
    {
        var profiles = Profiles.Load();
        var c = profiles.slots[_slotIndex];

        if (c == null) c = new CharacterData();
        c.isUsed = true;

        c.characterName = PlayerName.Value.ToString();
        c.modelIndex = ModelIndex.Value;
        c.classIndex = ClassIndex.Value;

        c.level = Level.Value;
        c.xp = XP.Value;
        c.unspentTalentPoints = UnspentTalentPoints.Value;
        c.talentRanksCsv = BuildTalentRanksCsv();

        if (_vitals != null)
        {
            c.maxHealth = _vitals.MaxHealth.Value;
            c.health = _vitals.Health.Value;

            if (_motor != null)
                c.stamina = _motor.Stamina.Value;
        }

        profiles.slots[_slotIndex] = c;
        Profiles.Save(profiles);
    }

    // ---------- Investing talents ----------
    [ServerRpc(RequireOwnership = false)]
    public void InvestTalentServerRpc(int talentId, ServerRpcParams rpcParams = default)
    {
        if (!IsServer) return;
        if (UnspentTalentPoints.Value <= 0) return;

        var db = Bootstrapper.Instance != null ? Bootstrapper.Instance.ClassTalentDb : null;
        if (db == null) return;

        var talentDef = db.GetTalent(talentId);
        if (talentDef == null) return;

        int currentRank = GetTalentRank(talentId);
        if (currentRank >= talentDef.maxRank) return;

        if (!IsTalentInCurrentClassTrees(talentId, db, ClassIndex.Value)) return;
        if (!PrereqMet(talentDef)) return;

        SetTalentRank(talentId, currentRank + 1);
        UnspentTalentPoints.Value = Mathf.Max(0, UnspentTalentPoints.Value - 1);

        RecalculateAllStatsServer();
    }

    private bool PrereqMet(TalentDefinition def)
    {
        if (!def.hasPrerequisite) return true;
        return GetTalentRank(def.prereqTalentId) >= def.prereqRankRequired;
    }

    // ---------- Respec / change class (Camp only) ----------
    [ServerRpc(RequireOwnership = false)]
    public void RespecToClassServerRpc(int newClassId, ServerRpcParams rpcParams = default)
    {
        if (!IsServer) return;

        string scene = SceneManager.GetActiveScene().name;
        if (!string.Equals(scene, "Camp", StringComparison.OrdinalIgnoreCase))
            return;

        newClassId = Mathf.Max(1, newClassId);

        ClassIndex.Value = newClassId;
        TalentRanks.Clear();

        int totalPoints = Mathf.Max(0, Level.Value - 1);
        UnspentTalentPoints.Value = totalPoints;

        RecalculateAllStatsServer();
    }

    // ---------- XP/Level ----------
    [ServerRpc(RequireOwnership = false)]
    public void AddXpServerRpc(int amount)
    {
        if (!IsServer) return;
        if (amount <= 0) return;
        if (Level.Value >= MAX_LEVEL) return;

        XP.Value += amount;
        TryLevelUpServer();
    }

    private void TryLevelUpServer()
    {
        while (Level.Value < MAX_LEVEL)
        {
            int req = 100 * Level.Value * Level.Value;
            if (XP.Value < req) break;

            XP.Value -= req;
            Level.Value++;
            UnspentTalentPoints.Value += 1;
        }

        RecalculateAllStatsServer();
    }

    // ---------- Stat calculation ----------
    private void RecalculateAllStatsServer()
    {
        if (!IsServer) return;

        var db = Bootstrapper.Instance != null ? Bootstrapper.Instance.ClassTalentDb : null;
        if (db == null) return;

        var classDef = db.GetClass(ClassIndex.Value);
        if (classDef == null) return;

        AttributeSet attrs = AttributeSet.BaseOnes();
        attrs.Add(classDef.attributeBonuses);

        float hpFlat = 0, manaFlat = 0, pdefFlat = 0, mdefFlat = 0;
        float meleeFlat = 0, rangedFlat = 0, magicFlat = 0, healFlat = 0;

        ApplyModifiers(classDef.flatModifiers, ref attrs, ref hpFlat, ref manaFlat, ref pdefFlat, ref mdefFlat, ref meleeFlat, ref rangedFlat, ref magicFlat, ref healFlat);

        foreach (var tr in TalentRanks)
        {
            var tDef = db.GetTalent(tr.TalentId);
            if (tDef == null) continue;

            int rank = Mathf.Clamp(tr.Rank, 0, tDef.maxRank);
            for (int i = 0; i < rank; i++)
                ApplyModifiers(tDef.perRankModifiers, ref attrs, ref hpFlat, ref manaFlat, ref pdefFlat, ref mdefFlat, ref meleeFlat, ref rangedFlat, ref magicFlat, ref healFlat);
        }

        STR.Value = attrs.Strength;
        CON.Value = attrs.Constitution;
        INT.Value = attrs.Intelligence;
        DEX.Value = attrs.Dexterity;

        int maxHp = Mathf.RoundToInt(100 + attrs.Constitution * 20 + hpFlat);
        int maxMana = Mathf.RoundToInt(50 + attrs.Intelligence * 15 + manaFlat);

        int pDef = Mathf.RoundToInt(attrs.Constitution * 2 + pdefFlat);
        int mDef = Mathf.RoundToInt(attrs.Intelligence * 2 + mdefFlat);

        int melee = Mathf.RoundToInt(attrs.Strength * 2 + meleeFlat);
        int ranged = Mathf.RoundToInt(attrs.Dexterity * 2 + rangedFlat);
        int magic = Mathf.RoundToInt(attrs.Intelligence * 2 + magicFlat);
        int heal = Mathf.RoundToInt(attrs.Intelligence * 2 + healFlat);

        MeleeDamage.Value = Mathf.Max(0, melee);
        RangedDamage.Value = Mathf.Max(0, ranged);
        MagicDamage.Value = Mathf.Max(0, magic);
        HealingPower.Value = Mathf.Max(0, heal);

        if (_vitals != null)
        {
            _vitals.MaxHealth.Value = Mathf.Max(1, maxHp);
            _vitals.Health.Value = Mathf.Clamp(_vitals.Health.Value, 0, _vitals.MaxHealth.Value);

            _vitals.MaxMana.Value = Mathf.Max(0, maxMana);
            _vitals.Mana.Value = Mathf.Clamp(_vitals.Mana.Value, 0, _vitals.MaxMana.Value);

            _vitals.PhysicalDefense.Value = Mathf.Max(0, pDef);
            _vitals.MagicalDefense.Value = Mathf.Max(0, mDef);
        }
    }

    private static void ApplyModifiers(
        List<StatModifier> mods,
        ref AttributeSet attrs,
        ref float hpFlat, ref float manaFlat,
        ref float pdefFlat, ref float mdefFlat,
        ref float meleeFlat, ref float rangedFlat, ref float magicFlat, ref float healFlat)
    {
        if (mods == null) return;
        foreach (var m in mods)
        {
            switch (m.Type)
            {
                case ModifierType.StrengthFlat: attrs.Strength += Mathf.RoundToInt(m.Value); break;
                case ModifierType.ConstitutionFlat: attrs.Constitution += Mathf.RoundToInt(m.Value); break;
                case ModifierType.IntelligenceFlat: attrs.Intelligence += Mathf.RoundToInt(m.Value); break;
                case ModifierType.DexterityFlat: attrs.Dexterity += Mathf.RoundToInt(m.Value); break;

                case ModifierType.MaxHPFlat: hpFlat += m.Value; break;
                case ModifierType.MaxManaFlat: manaFlat += m.Value; break;
                case ModifierType.PhysicalDefenseFlat: pdefFlat += m.Value; break;
                case ModifierType.MagicalDefenseFlat: mdefFlat += m.Value; break;

                case ModifierType.MeleeDamageFlat: meleeFlat += m.Value; break;
                case ModifierType.RangedDamageFlat: rangedFlat += m.Value; break;
                case ModifierType.MagicDamageFlat: magicFlat += m.Value; break;
                case ModifierType.HealingPowerFlat: healFlat += m.Value; break;
            }
        }
    }

    // ---------- Talent rank helpers ----------
    public int GetTalentRank(int talentId)
    {
        for (int i = 0; i < TalentRanks.Count; i++)
            if (TalentRanks[i].TalentId == talentId)
                return TalentRanks[i].Rank;
        return 0;
    }

    private void SetTalentRank(int talentId, int newRank)
    {
        for (int i = 0; i < TalentRanks.Count; i++)
        {
            if (TalentRanks[i].TalentId == talentId)
            {
                TalentRanks[i] = new TalentRankEntry(talentId, newRank);
                return;
            }
        }
        TalentRanks.Add(new TalentRankEntry(talentId, newRank));
    }

    private int GetSpentPoints()
    {
        int spent = 0;
        for (int i = 0; i < TalentRanks.Count; i++)
            spent += Mathf.Max(0, TalentRanks[i].Rank);
        return spent;
    }

    private bool IsTalentInCurrentClassTrees(int talentId, ClassTalentDatabase db, int classId)
    {
        var classDef = db.GetClass(classId);
        if (classDef == null || classDef.trees == null) return false;

        foreach (var tree in classDef.trees)
        {
            if (tree == null || tree.talents == null) continue;
            foreach (var t in tree.talents)
            {
                if (t != null && t.talentId == talentId)
                    return true;
            }
        }
        return false;
    }

    // ---------- CSV save/load ----------
    private string BuildTalentRanksCsv()
    {
        if (TalentRanks == null || TalentRanks.Count == 0) return "";

        var sb = new StringBuilder();
        for (int i = 0; i < TalentRanks.Count; i++)
        {
            var tr = TalentRanks[i];
            if (tr.Rank <= 0) continue;

            if (sb.Length > 0) sb.Append(",");
            sb.Append(tr.TalentId);
            sb.Append(":");
            sb.Append(tr.Rank);
        }
        return sb.ToString();
    }

    private void LoadTalentRanksCsvIntoNetworkList(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return;

        var parts = csv.Split(',');
        foreach (var p in parts)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            var kv = p.Split(':');
            if (kv.Length != 2) continue;

            if (!int.TryParse(kv[0], out int tid)) continue;
            if (!int.TryParse(kv[1], out int rank)) continue;

            if (rank <= 0) continue;
            TalentRanks.Add(new TalentRankEntry(tid, rank));
        }
    }

    // ---------- Visuals ----------
    private void ApplyVisuals()
    {
        if (models != null && models.Length > 0)
        {
            for (int i = 0; i < models.Length; i++)
            {
                if (models[i] == null) continue;

                bool active = (i == ModelIndex.Value);
                models[i].SetActive(active);

                if (active)
                {
                    models[i].transform.localScale = Vector3.one;
                    foreach (Transform child in models[i].transform)
                        child.localScale = Vector3.one;
                }
            }
        }

        if (nameText != null)
            nameText.text = PlayerName.Value.ToString();
    }

    private string SanitizeName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Player";
        raw = raw.Trim();
        if (raw.Length > 16) raw = raw.Substring(0, 16);
        return raw;
    }
}
