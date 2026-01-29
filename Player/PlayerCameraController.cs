using UnityEngine;
using Unity.Netcode;
using UnityEngine.InputSystem;
using Unity.Cinemachine; // Cinemachine 3 namespace (Unity 6)

public class PlayerCameraController : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private Transform cameraPivot;
    [SerializeField] private Transform cameraTarget;

    [Header("Defaults")]
    [SerializeField] private float defaultPitch = 18f;
    [SerializeField] private float defaultDistance = 7f;

    [Header("Sensitivity")]
    [SerializeField] private float mouseYawSensitivity = 0.12f;
    [SerializeField] private float mousePitchSensitivity = 0.12f;

    [SerializeField] private float gamepadYawSensitivity = 90f;   // degrees per second
    [SerializeField] private float gamepadPitchSensitivity = 90f;

    [SerializeField] private float minPitch = -35f;
    [SerializeField] private float maxPitch = 70f;

    [Header("Hard Lock Behind (Third Person, when RMB not held)")]
    [SerializeField] private float behindSmoothTime = 0f;

    [Header("Zoom")]
    [SerializeField] private float minDistance = 0.05f;
    [SerializeField] private float maxDistance = 12f;
    [SerializeField] private float zoomStep = 0.8f;
    [SerializeField] private float zoomSmooth = 12f;

    [Header("Third Person Offset")]
    [SerializeField] private float thirdPersonHeight = 1.1f;

    [Header("First Person")]
    [SerializeField] private float firstPersonThreshold = 1.0f;
    [SerializeField] private Vector3 firstPersonOffset = new Vector3(0f, 0.05f, 0.05f);
    [SerializeField] private float firstPersonPitchMin = -80f;
    [SerializeField] private float firstPersonPitchMax = 80f;

    [SerializeField] private Renderer[] hideInFirstPerson;

    [Header("Collision")]
    [SerializeField] private bool enableCollision = true;
    [SerializeField] private float cameraRadius = 0.2f;
    [SerializeField] private LayerMask collisionMask = ~0;
    [SerializeField] private float collisionPadding = 0.05f;

    // Input
    private PlayerInput _playerInput;
    private InputAction _lookAction;
    private InputAction _zoomAction;
    private InputAction _orbitHeldAction;

    // Cinemachine 3
    private CinemachineVirtualCameraBase _vcamBase;  // Base type recommended for upgrades
    private CinemachineCamera _cmCam;               // Concrete CM3 camera (often what you have in scene)
    private CinemachineOrbitalFollow _orbitalFollow; // CM3 replacement for Transposer-style follow offset
    private CinemachineHardLookAt _hardLookAt;       // CM3 rotation control behaviour

    // Motor
    private NetworkCharacterMotor _motor;

    // State
    private float _pitch;
    private float _yaw;
    private float _targetDistance;
    private float _currentDistance;
    private float _yawVel;

    private bool IsLocal => IsLocalPlayer; // one source of truth

    public override void OnNetworkSpawn()
    {
        // Find the Cinemachine camera under THIS player
        _vcamBase = GetComponentInChildren<CinemachineVirtualCameraBase>(true);
        if (_vcamBase == null)
        {
            Debug.LogError("PlayerCameraController: No CinemachineVirtualCameraBase found under this player.");
            enabled = false;
            return;
        }

        _cmCam = _vcamBase as CinemachineCamera; // most CM3 setups use this

        // Enable ONLY for local player
        _vcamBase.gameObject.SetActive(IsLocal);
        _vcamBase.enabled = IsLocal;
        _vcamBase.Priority = IsLocal ? 1000 : -1;

        if (!IsLocal)
        {
            enabled = false;
            return;
        }

        // Validate refs
        if (cameraPivot == null)
        {
            Debug.LogError("PlayerCameraController: cameraPivot is not assigned.");
            enabled = false;
            return;
        }

        // Input
        _playerInput = GetComponent<PlayerInput>();
        if (_playerInput == null)
        {
            Debug.LogError("PlayerCameraController: PlayerInput not found on local player.");
            enabled = false;
            return;
        }

        const string gameplayMapName = "Gameplay";
        if (_playerInput.currentActionMap == null || _playerInput.currentActionMap.name != gameplayMapName)
            _playerInput.SwitchCurrentActionMap(gameplayMapName);

        var map = _playerInput.currentActionMap;
        _lookAction = map.FindAction("Look", true);
        _zoomAction = map.FindAction("Zoom", true);
        _orbitHeldAction = map.FindAction("OrbitHeld", true);

        if (_lookAction == null || _zoomAction == null || _orbitHeldAction == null)
        {
            Debug.LogError("PlayerCameraController: Missing input actions (Look/Zoom/OrbitHeld). Check your Input Actions map names.");
            enabled = false;
            return;
        }

        _motor = GetComponent<NetworkCharacterMotor>();

        // Bind Follow / LookAt (works on CM3 base)
        _vcamBase.Follow = cameraPivot;
        _vcamBase.LookAt = cameraTarget != null ? cameraTarget : cameraPivot;

        // Grab CM3 pipeline components (OrbitalFollow replaces Transposer in CM3)
        if (_cmCam != null)
        {
            // CM3 API in your installed version: non-generic GetCinemachineComponent(stage)
            _orbitalFollow = _cmCam.GetCinemachineComponent(CinemachineCore.Stage.Body) as CinemachineOrbitalFollow;
            _hardLookAt = _cmCam.GetCinemachineComponent(CinemachineCore.Stage.Aim) as CinemachineHardLookAt;
        }

        if (_orbitalFollow == null)
        {
            Debug.LogError(
                "PlayerCameraController: CinemachineCamera is missing CinemachineOrbitalFollow.\n" +
                "Fix: Select your player CinemachineCamera and add: Cinemachine Orbital Follow (Body)."
            );
            enabled = false;
            return;
        }

        // Init state
        _pitch = Mathf.Clamp(defaultPitch, minPitch, maxPitch);
        _yaw = transform.eulerAngles.y;
        _targetDistance = Mathf.Clamp(defaultDistance, minDistance, maxDistance);
        _currentDistance = _targetDistance;

        // Set initial orbital follow
        _orbitalFollow.Radius = _currentDistance;
        _orbitalFollow.TargetOffset = new Vector3(0f, thirdPersonHeight, 0f);
        _orbitalFollow.HorizontalAxis.Value = _yaw;
        _orbitalFollow.VerticalAxis.Value = _pitch;

        // Only lock cursor if we're not currently in UI mode
        if (UIManager.Instance == null || !UIManager.Instance.IsInUIMode)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        Debug.Log($"[CAM] Local camera enabled. OwnerClientId={OwnerClientId}, LocalClientId={NetworkManager.Singleton?.LocalClientId}");
    }

    public override void OnNetworkDespawn()
    {
        if (_vcamBase != null && IsLocal)
            _vcamBase.Priority = -1;
    }

    private void LateUpdate()
    {
        if (!IsLocal) return;
        if (_lookAction == null || _zoomAction == null || _orbitHeldAction == null) return;
        if (_orbitalFollow == null) return;

        Vector2 look = _lookAction.ReadValue<Vector2>();
        float zoom = _zoomAction.ReadValue<float>();

        // Only allow zoom from mouse wheel or gamepad triggers
        var zc = _zoomAction.activeControl;
        if (zc != null)
        {
            string path = zc.path;
            bool isMouseScroll = (zc.device is Mouse) && path.ToLower().Contains("scroll");
            bool isGamepadTrigger = (zc.device is Gamepad) && (path.Contains("leftTrigger") || path.Contains("rightTrigger"));

            if (!isMouseScroll && !isGamepadTrigger)
                zoom = 0f;
        }

        if (Mathf.Abs(zoom) > 0.001f)
        {
            float zoomAmount = zoom * zoomStep * Time.deltaTime * 10f;
            _targetDistance = Mathf.Clamp(_targetDistance - zoomAmount, minDistance, maxDistance);
        }

        _currentDistance = Mathf.Lerp(_currentDistance, _targetDistance, 1f - Mathf.Exp(-zoomSmooth * Time.deltaTime));
        bool firstPerson = _currentDistance <= firstPersonThreshold;

        if (_motor != null)
            _motor.FirstPersonLocal = firstPerson;

        if (_hardLookAt != null)
            _hardLookAt.enabled = !firstPerson;

        if (firstPerson) FirstPersonLook(look);
        else ThirdPersonLook(look);

        float finalDistance = _currentDistance;
        if (enableCollision && !firstPerson)
            finalDistance = ApplyCameraCollision(_currentDistance);

        // Drive CM3 OrbitalFollow (replaces Transposer follow offset)
        if (firstPerson)
        {
            _orbitalFollow.TargetOffset = firstPersonOffset;
            _orbitalFollow.Radius = Mathf.Max(0.01f, finalDistance);
        }
        else
        {
            _orbitalFollow.TargetOffset = new Vector3(0f, thirdPersonHeight, 0f);
            _orbitalFollow.Radius = finalDistance;
        }

        // Feed axes (yaw/pitch) into CM3 orbital follow
        _orbitalFollow.HorizontalAxis.Value = _yaw;
        _orbitalFollow.VerticalAxis.Value = _pitch;

        if (hideInFirstPerson != null)
        {
            foreach (var r in hideInFirstPerson)
                if (r != null) r.enabled = !firstPerson;
        }
    }

    private void ThirdPersonLook(Vector2 look)
    {
        bool usingGamepad = LookCameFromGamepad();
        bool orbitHeld = _orbitHeldAction.IsPressed();

        if (usingGamepad)
        {
            _yaw += look.x * gamepadYawSensitivity * Time.deltaTime;
            _pitch = Mathf.Clamp(_pitch - look.y * gamepadPitchSensitivity * Time.deltaTime, minPitch, maxPitch);
        }
        else
        {
            if (orbitHeld)
            {
                _yaw += look.x * mouseYawSensitivity;
                _pitch = Mathf.Clamp(_pitch - look.y * mousePitchSensitivity, minPitch, maxPitch);
            }
            else
            {
                float targetYaw = transform.eulerAngles.y;
                _yaw = behindSmoothTime <= 0.0001f
                    ? targetYaw
                    : Mathf.SmoothDampAngle(_yaw, targetYaw, ref _yawVel, behindSmoothTime);
            }
        }

        cameraPivot.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
    }

    private void FirstPersonLook(Vector2 look)
    {
        float pitchSens = LookCameFromGamepad()
            ? gamepadPitchSensitivity * Time.deltaTime
            : mousePitchSensitivity;

        _pitch = Mathf.Clamp(_pitch - look.y * pitchSens, firstPersonPitchMin, firstPersonPitchMax);
        _yaw = transform.eulerAngles.y;
        cameraPivot.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
    }

    private float ApplyCameraCollision(float desiredDistance)
    {
        Vector3 origin = cameraPivot.position;
        Vector3 backDir = -cameraPivot.forward;

        RaycastHit[] hits = Physics.SphereCastAll(
            origin, cameraRadius, backDir, desiredDistance,
            collisionMask, QueryTriggerInteraction.Ignore
        );

        float closest = float.MaxValue;

        foreach (var hit in hits)
        {
            if (hit.collider != null && hit.collider.transform.IsChildOf(transform))
                continue;

            if (hit.distance < closest)
                closest = hit.distance;
        }

        if (closest != float.MaxValue)
            return Mathf.Max(0f, closest - collisionPadding);

        return desiredDistance;
    }

    private bool LookCameFromGamepad()
    {
        return _lookAction != null &&
               _lookAction.activeControl != null &&
               _lookAction.activeControl.device is Gamepad;
    }
}
