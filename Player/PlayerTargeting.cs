using UnityEngine;
using Unity.Netcode;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class PlayerTargeting : NetworkBehaviour
{
    [Header("Raycast")]
    [SerializeField] private Camera cam;
    [SerializeField] private LayerMask targetMask = ~0;
    [SerializeField] private float maxDistance = 200f;

    public NetworkVariable<ulong> TargetNetId = new(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private EnemyHighlight _hovered;
    private EnemyHighlight _selected;

    public override void OnNetworkSpawn()
    {
        if (!IsOwner)
        {
            enabled = false;
            return;
        }

        if (cam == null) cam = Camera.main;
    }

    private void Update()
    {
        if (!IsOwner) return;

        // Don’t steal clicks when pointer is over UI
        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        UpdateHover(overUI);

        if (!overUI && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            TrySelectUnderMouse();
        }
    }

    private void UpdateHover(bool overUI)
    {
        EnemyHighlight newHover = null;

        if (!overUI && cam != null && Mouse.current != null)
        {
            Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            if (Physics.Raycast(ray, out RaycastHit hit, maxDistance, targetMask, QueryTriggerInteraction.Ignore))
            {
                var enemy = hit.collider.GetComponentInParent<EnemyNetwork>();
                if (enemy != null)
                    newHover = enemy.GetComponent<EnemyHighlight>();
            }
        }

        if (_hovered != null && _hovered != _selected)
            _hovered.SetHover(false);

        _hovered = newHover;

        if (_hovered != null && _hovered != _selected)
            _hovered.SetHover(true);
    }

    private void TrySelectUnderMouse()
    {
        if (cam == null || Mouse.current == null) return;

        Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (!Physics.Raycast(ray, out RaycastHit hit, maxDistance, targetMask, QueryTriggerInteraction.Ignore))
            return;

        var enemy = hit.collider.GetComponentInParent<EnemyNetwork>();
        if (enemy == null) return;

        ulong id = enemy.NetworkObjectId;
        SetTargetServerRpc(id);

        // local visual selection
        SetSelectedLocal(enemy);
    }

    private void SetSelectedLocal(EnemyNetwork enemy)
    {
        // clear old selection
        if (_selected != null)
        {
            _selected.SetSelected(false);
            _selected.SetCombat(false);
        }

        _selected = enemy != null ? enemy.GetComponent<EnemyHighlight>() : null;

        if (_selected != null)
        {
            _selected.SetHover(false);
            _selected.SetSelected(true);
        }
    }

    [ServerRpc(RequireOwnership = false)]
    private void SetTargetServerRpc(ulong targetNetId)
    {
        TargetNetId.Value = targetNetId;
    }

    public EnemyNetwork GetSelectedEnemy()
    {
        if (NetworkManager.Singleton == null) return null;
        if (TargetNetId.Value == 0) return null;

        if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(TargetNetId.Value, out var no))
            return no.GetComponent<EnemyNetwork>();

        return null;
    }

    // Called by AutoAttack / abilities to flip “in combat” red highlight locally.
    public void SetSelectedCombatLocal(bool inCombat)
    {
        if (_selected != null)
            _selected.SetCombat(inCombat);
    }
}
