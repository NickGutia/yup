using UnityEngine;
using Unity.Netcode;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
public class NetworkCharacterMotor : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private CharacterController controller;
    private bool _uiBlocked;

    [Header("Movement")]
    [SerializeField] private float walkSpeed = 5.5f;
    [SerializeField] private float sprintMultiplier = 1.6f;
    [SerializeField] private float jumpHeight = 1.2f;
    [SerializeField] private float gravity = -25f;

    [Header("Gamepad Look Deadzone")]
    [SerializeField, Range(0f, 0.3f)]
    private float gamepadLookDeadzone = 0.12f;

    [Header("Turning (Third Person)")]
    [SerializeField] private float turnSpeedDegreesPerSec = 160f;

    [Header("First Person Yaw Sensitivity")]
    [Tooltip("Mouse X is per-frame delta, so this is degrees per mouse-delta unit.")]
    [SerializeField] private float mouseYawDegreesPerDelta = 0.18f;

    [Tooltip("Gamepad right stick is -1..1, so treat it as degrees per second.")]
    [SerializeField] private float gamepadYawDegreesPerSec = 140f;

    [Header("Stamina")]
    [SerializeField] private float maxStamina = 100f;
    [SerializeField] private float sprintDrainPerSec = 18f;
    [SerializeField] private float regenPerSec = 14f;
    [SerializeField] private float regenDelaySeconds = 0.5f;
    [SerializeField] private float minStaminaToSprint = 1f;
    [SerializeField] private float minMoveToSprint = 0.15f;

    [Header("Server Replication (no NetworkTransform required)")]
    [SerializeField] private float positionLerp = 18f;
    [SerializeField] private float rotationLerp = 22f;
    [SerializeField] private float snapDistance = 3.5f;

    [Header("Charge (Server-authoritative)")]
    [SerializeField] private float chargeSpeed = 12f;
    [SerializeField] private float chargeStopDistance = 1.8f;     // stop “at melee”
    [SerializeField] private float chargeOvershootDistance = 1.25f; // then push a bit further
    [SerializeField] private float chargeMaxSeconds = 1.5f;

    public float MaxStamina => maxStamina;
    private float _regenDelayTimer;

    [System.NonSerialized] public bool FirstPersonLocal;

    // IMPORTANT: NetworkVariables should be readonly so Unity doesn't serialize/overwrite them in builds.
    public readonly NetworkVariable<float> Stamina = new NetworkVariable<float>(
        100f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Server-authoritative transform replication (no NetworkTransform required)
    public readonly NetworkVariable<Vector3> NetPos = new NetworkVariable<Vector3>(
        Vector3.zero,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public readonly NetworkVariable<Quaternion> NetRot = new NetworkVariable<Quaternion>(
        Quaternion.identity,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    private PlayerInput _playerInput;
    private InputAction _moveAction;
    private InputAction _jumpAction;
    private InputAction _turnAction;
    private InputAction _lookAction;
    private InputAction _sprintAction;

    // Freeze flag (UI mode)
    private bool _frozenByUI = false;

    private Vector3 _velocity;
    private InputState _latestInput;

    // ----- CHARGE STATE (server) -----
    private bool _chargeActive;
    private ulong _chargeTargetNetId;
    private Vector3 _chargeDir; // locked direction for overshoot
    private float _chargeOvershootRemaining;
    private float _chargeTimer;

    private struct InputState : INetworkSerializable
    {
        public Vector2 move;
        public float turn;
        public float lookX;
        public bool lookFromGamepad;
        public bool firstPerson;
        public bool sprintHeld;
        public bool jumpPressed;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref move);
            serializer.SerializeValue(ref turn);
            serializer.SerializeValue(ref lookX);
            serializer.SerializeValue(ref lookFromGamepad);
            serializer.SerializeValue(ref firstPerson);
            serializer.SerializeValue(ref sprintHeld);
            serializer.SerializeValue(ref jumpPressed);
        }
    }

    public void SetFrozenByUI(bool frozen)
    {
        _frozenByUI = frozen;

        // When freezing, immediately send a "no input" state so server stops moving you
        if (IsOwner && _playerInput != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsClient)
        {
            var zero = new InputState
            {
                move = Vector2.zero,
                turn = 0f,
                lookX = 0f,
                lookFromGamepad = false,
                firstPerson = FirstPersonLocal,
                sprintHeld = false,
                jumpPressed = false
            };

            _latestInput = zero;
            SubmitInputServerRpc(zero);
        }
    }

    public override void OnNetworkSpawn()
    {
        if (!controller) controller = GetComponent<CharacterController>();

        if (IsServer)
        {
            Stamina.Value = maxStamina;
            NetPos.Value = transform.position;
            NetRot.Value = transform.rotation;
        }

        // Only the server should drive CharacterController.Move (authoritative sim).
        // BUT: Keep controller enabled on the OWNER client so trigger-based interactions work.
        // Disable it only on non-owner clients.
        if (!IsServer && !IsOwner && controller != null)
        {
            controller.enabled = false;
        }

        _playerInput = GetComponent<PlayerInput>();

        if (!IsOwner)
        {
            if (_playerInput) _playerInput.enabled = false;
            return;
        }

        // OWNER: ensure PlayerInput + actions are enabled after join/scene load
        if (_playerInput)
        {
            _playerInput.enabled = true;
            if (_playerInput.actions != null)
                _playerInput.actions.Enable();
        }

        // FORCE gameplay map
        const string gameplayMapName = "Gameplay";

        if (_playerInput.currentActionMap == null || _playerInput.currentActionMap.name != gameplayMapName)
        {
            Debug.Log($"[INPUT] Switching action map from '{_playerInput.currentActionMap?.name ?? "NULL"}' to '{gameplayMapName}'");
            _playerInput.SwitchCurrentActionMap(gameplayMapName);
        }

        // Pull actions from ACTIVE map
        var map = _playerInput.currentActionMap;

        _moveAction = map.FindAction("Move", true);
        _jumpAction = map.FindAction("Jump", true);
        _turnAction = map.FindAction("Turn", true);
        _lookAction = map.FindAction("Look", true);
        _sprintAction = map.FindAction("Sprint", true);

        // Make sure we aren't stuck frozen on spawn
        SetFrozenByUI(false);
    }

    private void Update()
    {
        if (!IsOwner || !NetworkManager.Singleton.IsClient)
            return;

        // Ensure PlayerInput stays enabled
        if (_playerInput != null)
        {
            if (!_playerInput.enabled)
                _playerInput.enabled = true;

            if (_playerInput.actions != null && !_playerInput.actions.enabled)
                _playerInput.actions.Enable();
        }

        if (_frozenByUI)
            return;

        if (_moveAction == null || _lookAction == null || _turnAction == null || _jumpAction == null)
            return;

        Vector2 move = _moveAction.ReadValue<Vector2>();

        bool lookFromGamepad =
            _lookAction.activeControl != null &&
            _lookAction.activeControl.device is Gamepad;

        var input = new InputState
        {
            move = move,
            turn = _turnAction.ReadValue<float>(),
            lookX = _lookAction.ReadValue<Vector2>().x,
            lookFromGamepad = lookFromGamepad,
            firstPerson = FirstPersonLocal,
            sprintHeld = _sprintAction != null && _sprintAction.IsPressed(),
            jumpPressed = _jumpAction.WasPressedThisFrame()
        };

        SubmitInputServerRpc(input);
    }

    private void FixedUpdate()
    {
        // SERVER: simulate and replicate
        if (IsServer)
        {
            Simulate(_latestInput, Time.fixedDeltaTime);

            NetPos.Value = transform.position;
            NetRot.Value = transform.rotation;
            return;
        }

        // CLIENTS: apply server replicated state (including the owning client on dedicated server)
        ApplyServerState(Time.fixedDeltaTime);
    }

    private void ApplyServerState(float dt)
    {
        Vector3 targetPos = NetPos.Value;
        Quaternion targetRot = NetRot.Value;

        float dist = Vector3.Distance(transform.position, targetPos);
        if (dist > snapDistance)
        {
            transform.SetPositionAndRotation(targetPos, targetRot);
            return;
        }

        float posT = 1f - Mathf.Exp(-positionLerp * dt);
        float rotT = 1f - Mathf.Exp(-rotationLerp * dt);

        transform.position = Vector3.Lerp(transform.position, targetPos, posT);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotT);
    }

    [ServerRpc(RequireOwnership = false)]
    private void SubmitInputServerRpc(InputState input, ServerRpcParams rpcParams = default)
    {
        // Only accept input from the owning client for this player object
        if (rpcParams.Receive.SenderClientId != OwnerClientId)
            return;

        _latestInput = input;
    }

    // ======== CHARGE API ========

    [ServerRpc(RequireOwnership = false)]
    public void BeginChargeServerRpc(ulong targetNetId, ServerRpcParams rpcParams = default)
    {
        if (!IsServer) return;
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        if (targetNetId == 0) return;

        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(targetNetId, out var targetNo) ||
            targetNo == null)
        {
            return;
        }

        _chargeActive = true;
        _chargeTargetNetId = targetNetId;
        _chargeTimer = 0f;
        _chargeOvershootRemaining = 0f;

        // lock initial direction (used for overshoot)
        Vector3 to = (targetNo.transform.position - transform.position);
        to.y = 0f;
        _chargeDir = to.sqrMagnitude > 0.001f ? to.normalized : transform.forward;
    }

    [ServerRpc(RequireOwnership = false)]
    public void CancelChargeServerRpc(ServerRpcParams rpcParams = default)
    {
        if (!IsServer) return;
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        CancelChargeInternal();
    }

    private void CancelChargeInternal()
    {
        _chargeActive = false;
        _chargeTargetNetId = 0;
        _chargeOvershootRemaining = 0f;
        _chargeTimer = 0f;
    }

    private void Simulate(InputState input, float dt)
    {
        // Grounding + vertical velocity
        bool grounded = controller.isGrounded;
        if (grounded && _velocity.y < 0f)
            _velocity.y = -2f;

        // Jump only when not charging
        if (!_chargeActive && input.jumpPressed && grounded)
            _velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);

        // Gravity
        _velocity.y += gravity * dt;

        // Rotation (allow rotation even while charging, but we also face target)
        float yawDelta = 0f;

        if (!input.firstPerson && Mathf.Abs(input.turn) > 0.001f)
            yawDelta += input.turn * turnSpeedDegreesPerSec * dt;

        if (input.firstPerson && Mathf.Abs(input.lookX) > 0.001f)
        {
            if (input.lookFromGamepad)
            {
                float lx = input.lookX;

                if (Mathf.Abs(lx) < gamepadLookDeadzone)
                {
                    lx = 0f;
                }
                else
                {
                    float sign = Mathf.Sign(lx);
                    lx = (Mathf.Abs(lx) - gamepadLookDeadzone) / (1f - gamepadLookDeadzone);
                    lx *= sign;
                }

                yawDelta += lx * gamepadYawDegreesPerSec * dt;
            }
            else
            {
                yawDelta += input.lookX * mouseYawDegreesPerDelta;
            }
        }

        if (Mathf.Abs(yawDelta) > 0.0001f)
            transform.Rotate(0f, yawDelta, 0f, Space.Self);

        Vector3 worldMove;

        // ===== CHARGE MOVEMENT OVERRIDE (server) =====
        if (_chargeActive)
        {
            _chargeTimer += dt;
            if (_chargeTimer >= chargeMaxSeconds)
            {
                CancelChargeInternal();
                worldMove = Vector3.zero;
            }
            else
            {
                Vector3 desiredDir = _chargeDir;

                // Try to steer toward target until we're at stop distance, then overshoot using locked dir.
                if (_chargeTargetNetId != 0 &&
                    NetworkManager.Singleton != null &&
                    NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(_chargeTargetNetId, out var targetNo) &&
                    targetNo != null)
                {
                    Vector3 toT = targetNo.transform.position - transform.position;
                    toT.y = 0f;
                    float dist = toT.magnitude;

                    if (dist > 0.001f)
                        desiredDir = toT / dist;

                    // face target while charging
                    if (desiredDir.sqrMagnitude > 0.001f)
                    {
                        Quaternion look = Quaternion.LookRotation(desiredDir, Vector3.up);
                        transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-16f * dt));
                    }

                    if (dist <= chargeStopDistance && _chargeOvershootRemaining <= 0f)
                    {
                        // enter overshoot phase
                        _chargeDir = desiredDir.sqrMagnitude > 0.001f ? desiredDir : _chargeDir;
                        _chargeOvershootRemaining = chargeOvershootDistance;
                    }
                }
                else
                {
                    // target vanished
                    CancelChargeInternal();
                }

                if (_chargeOvershootRemaining > 0f)
                {
                    float step = chargeSpeed * dt;
                    _chargeOvershootRemaining -= step;
                    worldMove = _chargeDir * chargeSpeed;
                    if (_chargeOvershootRemaining <= 0f)
                        CancelChargeInternal();
                }
                else
                {
                    worldMove = desiredDir * chargeSpeed;
                }
            }
        }
        else
        {
            // ===== NORMAL MOVEMENT =====
            // Sprint / stamina
            bool wantsSprint = input.sprintHeld && input.move.sqrMagnitude > (minMoveToSprint * minMoveToSprint);
            bool canSprint = Stamina.Value > minStaminaToSprint;

            if (wantsSprint && canSprint)
                _regenDelayTimer = regenDelaySeconds;
            else
                _regenDelayTimer = Mathf.Max(0f, _regenDelayTimer - dt);

            bool isSprinting = wantsSprint && canSprint;

            float speed = walkSpeed * (isSprinting ? sprintMultiplier : 1f);

            if (isSprinting)
            {
                Stamina.Value = Mathf.Max(0f, Stamina.Value - sprintDrainPerSec * dt);
                if (Stamina.Value <= 0f) Stamina.Value = 0f;
            }
            else
            {
                if (_regenDelayTimer <= 0f)
                    Stamina.Value = Mathf.Min(maxStamina, Stamina.Value + regenPerSec * dt);
            }

            Vector3 move = new Vector3(input.move.x, 0f, input.move.y);
            move = Vector3.ClampMagnitude(move, 1f);
            worldMove = (transform.right * move.x + transform.forward * move.z) * speed;
        }

        // Single CharacterController.Move call (stable)
        Vector3 finalMove = worldMove;
        finalMove.y = _velocity.y;
        controller.Move(finalMove * dt);
    }

    // Allows loading stamina from saved profile (server authoritative)
    [ServerRpc(RequireOwnership = false)]
    public void SetStaminaServerRpc(float newStamina)
    {
        Stamina.Value = Mathf.Clamp(newStamina, 0f, maxStamina);
    }
}
