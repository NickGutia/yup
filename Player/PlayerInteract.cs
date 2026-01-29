
using UnityEngine;
using Unity.Netcode;
using UnityEngine.InputSystem;

public class PlayerInteract : NetworkBehaviour
{
    [Header("Debug")]
    [SerializeField] private bool debug = false;

    [Header("Fallback Loot Scan")]
    [SerializeField] private float fallbackLootScanRadius = 2.0f;

    private Smithy _nearbySmithy;
    private QuestBoard _nearbyQuestBoard;
    private LootContainerNetwork _nearbyLoot;
    private WorldItemDropNetwork _nearbyWorldDrop;

    private PlayerInput _playerInput;
    private InputAction _interactAction;

    private void Start()
    {
        if (!IsOwner) return;

        _playerInput = GetComponent<PlayerInput>();
        if (_playerInput != null)
        {
            var actions = _playerInput.actions;
            _interactAction = actions != null ? actions.FindAction("Interact", true) : null;
        }

        if (debug)
            Debug.Log("[PlayerInteract] Spawned (owner). Interact action bound=" + (_interactAction != null));
    }

    private void Update()
    {
        if (!IsOwner) return;
        if (_interactAction == null) return;
        if (!_interactAction.WasPressedThisFrame()) return;

        if (debug)
            Debug.Log($"[PlayerInteract] Interact pressed. nearbyLoot={(_nearbyLoot ? _nearbyLoot.name : "null")}");

        // ✅ Fallback: if triggers failed, try a small overlap scan to find loot/chest nearby.
        if (_nearbyLoot == null)
        {
            var found = FindNearestLootContainer();
            if (found != null)
            {
                _nearbyLoot = found;
                if (debug) Debug.Log($"[PlayerInteract] Fallback found loot/chest: {found.name}");
            }
        }

        // Priority: Loot > World Drop > Quest Board > Smithy
        if (_nearbyLoot != null)
        {
            UIManager.Instance?.OpenLoot(_nearbyLoot);
            return;
        }

        if (_nearbyWorldDrop != null)
        {
            _nearbyWorldDrop.PickupServerRpc(NetworkManager.Singleton.LocalClientId);
            return;
        }

        if (_nearbyQuestBoard != null)
        {
            UIManager.Instance?.OpenQuestBoard(gameObject);
            return;
        }

        if (_nearbySmithy != null)
        {
            UIManager.Instance?.OpenSmithy(gameObject);
            return;
        }
    }

    private LootContainerNetwork FindNearestLootContainer()
    {
        var cols = Physics.OverlapSphere(transform.position, Mathf.Max(0.5f, fallbackLootScanRadius));
        LootContainerNetwork best = null;
        float bestSqr = float.MaxValue;

        for (int i = 0; i < cols.Length; i++)
        {
            var c = cols[i];
            if (c == null) continue;

            var lc = c.GetComponentInParent<LootContainerNetwork>();
            if (lc == null) continue;

            float d = (lc.transform.position - transform.position).sqrMagnitude;
            if (d < bestSqr)
            {
                bestSqr = d;
                best = lc;
            }
        }

        return best;
    }

    // ------------------ Loot ------------------
    public void SetNearbyLoot(LootContainerNetwork container)
    {
        if (container == null) return;

        _nearbyLoot = container;
        UIManager.Instance?.SetPrompt(container.IsChest ? "Press F / X to open chest" : "Press F / X to loot");

        if (debug)
            Debug.Log($"[PlayerInteract] Nearby loot set: {container.name} HasAnyLoot={container.HasAnyLoot()}");
    }

    public void ClearNearbyLoot(LootContainerNetwork container)
    {
        if (_nearbyLoot == container)
            _nearbyLoot = null;

        UIManager.Instance?.ClearPrompt();

        if (debug)
            Debug.Log("[PlayerInteract] Nearby loot cleared.");
    }

    // ---------------- World Drop ----------------
    public void SetNearbyWorldDrop(WorldItemDropNetwork drop)
    {
        if (drop == null) return;
        _nearbyWorldDrop = drop;
        UIManager.Instance?.SetPrompt("Press F / X to pick up item");
    }

    public void ClearNearbyWorldDrop(WorldItemDropNetwork drop)
    {
        if (_nearbyWorldDrop == drop)
            _nearbyWorldDrop = null;

        UIManager.Instance?.ClearPrompt();
    }

    // ---------------- Smithy ----------------
    public void SetNearbySmithy(Smithy smithy)
    {
        _nearbySmithy = smithy;
        UIManager.Instance?.SetPrompt("Press F / X to use Smithy");
    }

    public void ClearNearbySmithy(Smithy smithy)
    {
        if (_nearbySmithy == smithy)
            _nearbySmithy = null;

        UIManager.Instance?.ClearPrompt();
        UIManager.Instance?.CloseSmithy();
    }

    // ---------------- Quest Board ----------------
    public void SetNearbyQuestBoard(QuestBoard board)
    {
        _nearbyQuestBoard = board;
        UIManager.Instance?.SetPrompt("Press F / X to use Quest Board");
    }

    public void ClearNearbyQuestBoard(QuestBoard board)
    {
        if (_nearbyQuestBoard == board)
            _nearbyQuestBoard = null;

        UIManager.Instance?.ClearPrompt();
        UIManager.Instance?.CloseQuestBoard();
    }
}
