using System;
using Proto.Core;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class EggController : MonoBehaviour
{
    // 判定・安全制御用の定数
    private const string PanTag = "Pan";
    private const float ReverseDirectionDotThreshold = -0.3f;
    private const float MinReverseDampingMultiplier = 0.5f;

    // 難易度未適用時のフォールバック値
    private static readonly DifficultyParams DefaultDifficulty = new DifficultyParams
    {
        forceMultiplier = 1.0f,
        forceInterval = 2.0f,
        directionVariance = 0.1f,
        maxLinearSpeed = 2.0f,
        maxAngularSpeed = 5.0f,
    };

    public event Action OnEggLanded;

    [Header("基本設定（タマゴの暴れ具合）")]
    [Tooltip("1回の衝撃で加わる水平速度の基本値(m/s)。difficulty.forceMultiplier 倍される")]
    [SerializeField] private float baseForce = 0.15f;

    [Tooltip("1回の衝撃で加わる角速度の基本値(rad/s)。difficulty.forceMultiplier 倍される")]
    [SerializeField] private float baseTorque = 1.5f;

    [Header("安全制御（リミッター）")]
    [Tooltip("1回の衝撃で加わる速度の上限(m/s)")]
    [SerializeField] private float maxForceMagnitude = 1.0f;

    [Tooltip("すり抜け防止用のRigidbody全体の3次元速度上限(m/s)。落下速度を妨げない余裕値にする")]
    [SerializeField] private float maxRigidbodySpeed = 12.0f;

    [Header("中央アシスト設定")]
    [Tooltip("中心付近での引き戻し割合（0=完全ランダム、1=完全に中央向き）")]
    [Range(0.0f, 1.0f)] public float centerAssistWeight = 0.3f;

    [Tooltip("縁付近での引き戻し割合。中心より強くして落下直前の粘りを作る")]
    [Range(0.0f, 1.0f)] public float edgeCenterAssistWeight = 0.85f;

    [Tooltip("中央アシストの基準Transform。未指定ならAwakeでシーン内のPanControllerから自動取得")]
    [SerializeField] private Transform panCenter;

    [Header("現在の難易度状況")]
    [Tooltip("着地直後の初期パラメータ。PLAYING中はGameManagerが毎フレーム上書きする")]
    [SerializeField] private DifficultyParams difficulty = DefaultDifficulty;

    // 参照・実行時状態
    private Rigidbody _rb;
    private PanController _panController;
    private float _forceTimer;
    private bool _hasLanded;
    private Vector3 _initialPosition;
    private Quaternion _initialRotation;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();

        // シーンやプレハブに未初期化の0値が残っていた場合、着地直後に卵が固まるのを防ぐ
        if (difficulty.maxLinearSpeed <= 0.0f || difficulty.forceInterval <= 0.0f)
        {
            difficulty = DefaultDifficulty;
        }

        // 距離計算と基準座標の取得用にPanControllerを解決
        _panController = FindFirstObjectByType<PanController>();
        if (panCenter == null && _panController != null)
        {
            panCenter = _panController.transform;
        }

        if (panCenter == null)
        {
            Debug.LogWarning(
                $"[{nameof(EggController)}] panCenter が未設定で、シーン内に PanController も見つかりません。" +
                "中央アシストはワールド原点を基準に動作します。",
                this);
        }
    }

    private void Start()
    {
        // リセット復帰用の初期配置を記録
        _initialPosition = transform.position;
        _initialRotation = transform.rotation;
    }

    private void FixedUpdate()
    {
        // フライパン着地前は外力・速度制限を掛けず自然落下させる
        if (!_hasLanded) return;

        UpdateForceTimer();
        LimitVelocity();
    }

    // 一定間隔ごとにたまごへ不規則な力を加える
    private void UpdateForceTimer()
    {
        _forceTimer += Time.fixedDeltaTime;
        if (_forceTimer < difficulty.forceInterval) return;

        ApplyInternalForce();
        _forceTimer = 0f;
    }

    // ランダム方向と中央アシストを合成した衝撃を適用する
    private void ApplyInternalForce()
    {
        Vector3 forceDir = CalculateForceDirection(out float assistWeight);
        float reverseDamping = CalculateReverseDamping(forceDir, assistWeight);

        // 1回の衝撃が強すぎて吹き飛ばないよう上限でクランプ
        Vector3 velocityDelta = forceDir * (baseForce * difficulty.forceMultiplier * reverseDamping);
        velocityDelta = Vector3.ClampMagnitude(velocityDelta, maxForceMagnitude);

        Vector3 angularVelocityDelta = UnityEngine.Random.onUnitSphere * (baseTorque * difficulty.forceMultiplier);

        // 質量や慣性モーメントに依存させず速度増分を直接制御するため VelocityChange を使用
        _rb.AddForce(velocityDelta, ForceMode.VelocityChange);
        _rb.AddTorque(angularVelocityDelta, ForceMode.VelocityChange);
    }

    // 水平ランダム方向とパン中央方向を、縁からの距離に応じた重みで合成する
    private Vector3 CalculateForceDirection(out float assistWeight)
    {
        Vector2 randomCircle = UnityEngine.Random.insideUnitCircle.normalized;
        Vector3 randomDir = new Vector3(randomCircle.x, 0.0f, randomCircle.y);

        Vector3 targetCenter = panCenter != null ? panCenter.position : Vector3.zero;
        Vector3 toCenterDir = new Vector3(
            targetCenter.x - transform.position.x,
            0.0f,
            targetCenter.z - transform.position.z).normalized;

        // 縁に近いほど中央へ引き戻す割合を強める
        float normalizedDistance = _panController != null
            ? _panController.GetNormalizedDistanceFromCenter(transform.position)
            : 0.0f;

        assistWeight = Mathf.Lerp(centerAssistWeight, edgeCenterAssistWeight, normalizedDistance);
        return Vector3.Lerp(randomDir, toCenterDir, assistWeight).normalized;
    }

    // 現在の進行方向と逆向きの力が掛かる際の急反転を抑える減衰係数を算出する
    private float CalculateReverseDamping(Vector3 forceDir, float assistWeight)
    {
        float dot = Vector3.Dot(_rb.linearVelocity.normalized, forceDir);
        if (dot >= ReverseDirectionDotThreshold)
        {
            return 1.0f;
        }

        // 急な逆転を抑えつつ、縁付近で中央へ引き戻すアシストが強いときは減衰を弱める
        return Mathf.Lerp(MinReverseDampingMultiplier, 1.0f, assistWeight);
    }

    // 水平移動速度と角速度が難易度上限を超えないように制限する
    private void LimitVelocity()
    {
        // Y軸の落下速度を妨げないよう、水平成分のみを難易度上限でクランプする
        Vector3 velocity = _rb.linearVelocity;
        Vector3 horizontalVelocity = new Vector3(velocity.x, 0.0f, velocity.z);
        float maxLinearSpeed = Mathf.Max(0.0f, difficulty.maxLinearSpeed);

        if (horizontalVelocity.sqrMagnitude > maxLinearSpeed * maxLinearSpeed)
        {
            horizontalVelocity = horizontalVelocity.normalized * maxLinearSpeed;
            _rb.linearVelocity = new Vector3(horizontalVelocity.x, velocity.y, horizontalVelocity.z);
        }

        // 角速度の上限クランプ
        Vector3 angularVelocity = _rb.angularVelocity;
        float maxAngularSpeed = Mathf.Max(0.0f, difficulty.maxAngularSpeed);

        if (angularVelocity.sqrMagnitude > maxAngularSpeed * maxAngularSpeed)
        {
            _rb.angularVelocity = angularVelocity.normalized * maxAngularSpeed;
        }
    }

    /// <summary>
    /// 現在の難易度パラメータを適用する
    /// </summary>
    public void SetDifficulty(DifficultyParams newParams)
    {
        difficulty = newParams;

        // 3次元全体の速度上限には安全リミッターのみを設定し、落下速度が頭打ちにならないようにする
        if (_rb != null)
        {
            _rb.maxLinearVelocity = maxRigidbodySpeed;
        }
    }

    /// <summary>
    /// フライパン上への落下を開始する
    /// </summary>
    public void DropEgg()
    {
        _rb.isKinematic = false;
        _rb.linearVelocity = Vector3.zero;
        _rb.angularVelocity = Vector3.zero;
        _rb.maxLinearVelocity = maxRigidbodySpeed;
        _forceTimer = 0.0f;
    }

    /// <summary> /// タマゴの現在のワールド座標を返す /// </summary>
    public Vector3 GetPosition() => transform.position;

    /// <summary> /// タマゴの現在の速度の大きさを返す /// </summary>
    public float GetSpeed() => _rb.linearVelocity.magnitude;

    // ゲーム開始イベントを通知
    private void OnCollisionEnter(Collision collision)
    {
        if (_hasLanded || !collision.gameObject.CompareTag(PanTag)) return;

        _hasLanded = true;
        OnEggLanded?.Invoke();
    }

    /// <summary>
    /// 初期状態へ戻し、次の落下開始まで空中で静止させる。
    /// </summary>
    public void ResetEgg()
    {
        // すでにKinematic化されている場合の速度制限警告を避ける
        if (!_rb.isKinematic)
        {
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;             
        }

        _rb.isKinematic = true;
        transform.position = _initialPosition;
        transform.rotation = _initialRotation;

        _hasLanded = false;
        _forceTimer = 0.0f;
        difficulty = DefaultDifficulty;
        _rb.maxLinearVelocity = maxRigidbodySpeed;
    }
}