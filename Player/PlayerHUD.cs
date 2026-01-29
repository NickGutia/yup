using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;

public class PlayerHUD : MonoBehaviour
{
    [Header("Fill RectTransforms (children)")]
    [SerializeField] private RectTransform healthFill;
    [SerializeField] private RectTransform staminaFill;

    [Header("Health Colors")]
    [SerializeField] private Color healthGreen = Color.green;
    [SerializeField] private Color healthYellow = Color.yellow;
    [SerializeField] private Color healthRed = Color.red;

    [Header("Health Thresholds (percent)")]
    [Range(0f, 1f)][SerializeField] private float yellowThreshold = 0.50f;
    [Range(0f, 1f)][SerializeField] private float redThreshold = 0.20f;

    private float _healthFullWidth = -1f;
    private float _staminaFullWidth = -1f;

    private NetworkCharacterMotor _motor;
    private PlayerVitals _vitals;

    void Update()
    {
        if (_motor == null || _vitals == null)
            TryBindLocalPlayer();

        if (_motor == null || _vitals == null) return;

        // --- HEALTH ---
        float maxHp = Mathf.Max(1f, _vitals.MaxHealth.Value);
        float hp01 = Mathf.Clamp01(_vitals.Health.Value / maxHp);
        SetBarWidth(healthFill, ref _healthFullWidth, hp01);

        var hImg = healthFill.GetComponent<Image>();
        if (hp01 <= redThreshold) hImg.color = healthRed;
        else if (hp01 <= yellowThreshold) hImg.color = healthYellow;
        else hImg.color = healthGreen;

        // --- STAMINA ---
        float maxStam = Mathf.Max(1f, _motor.MaxStamina); // we’ll add this property below
        float stam01 = Mathf.Clamp01(_motor.Stamina.Value / maxStam);
        SetBarWidth(staminaFill, ref _staminaFullWidth, stam01);
    }

    private void TryBindLocalPlayer()
    {
        if (!NetworkManager.Singleton) return;
        if (!NetworkManager.Singleton.IsClient) return;
        if (NetworkManager.Singleton.SpawnManager == null) return;

        var local = NetworkManager.Singleton.SpawnManager.GetLocalPlayerObject();
        if (local == null) return;

        _motor = local.GetComponent<NetworkCharacterMotor>();
        _vitals = local.GetComponent<PlayerVitals>();
    }

    private void SetBarWidth(RectTransform fill, ref float cachedFullWidth, float t)
    {
        if (!fill) return;

        if (cachedFullWidth < 0f)
            cachedFullWidth = fill.sizeDelta.x; // uses your configured “full width” in inspector

        fill.sizeDelta = new Vector2(cachedFullWidth * Mathf.Clamp01(t), fill.sizeDelta.y);
    }
}
