using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class PanController : MonoBehaviour
{
    // センサー更新・数値ガード用の定数
    private const float GyroUpdateInterval = 1.0f / 60.0f;
    private const float MinValidGyroSqrMagnitude = 0.04f;
    private const float MinValidVectorSqrMagnitude = 1e-6f;
    private const float DegenerateAxisSqrMagnitude = 1e-4f;
    private const float MinFullTiltAngle = 1.0f;
    private const float MinDeadZoneRange = 1e-4f;

    /// <summary>傾きの取得元センサー</summary>
    public enum TiltSource
    {
        /// <summary>ジャイロが利用可能ならジャイロ、不可なら加速度センサーを使用</summary>
        Auto,
        Gyroscope,
        Accelerometer,
    }

    [Header("フライパンの操作設定")]
    [Tooltip("フライパンが傾く最大角度(度)")]
    [SerializeField] private float maxAngle = 16.0f;

    [Tooltip("フライパンが maxAngle に達する端末の傾き角度(度)。小さいほど高感度")]
    [SerializeField] private float fullTiltAngle = 25.0f;

    [Tooltip("入力カーブの指数。1.0で線形、大きいほど中央付近の微調整が緩やかになる")]
    [Range(1f, 3f)]
    [SerializeField] private float responseExponent = 1.3f;

    [Tooltip("手ブレによる微動を無視する正規化入力の不感帯(0〜1)")]
    [Range(0f, 0.3f)]
    [SerializeField] private float deadZone = 0.05f;

    [Header("応答")]
    [Tooltip("センサー入力を平滑化する時定数(秒)。大きいほど滑らかだが遅延が増える")]
    [SerializeField] private float inputSmoothTime = 0.02f;

    [Tooltip("目標角度への追従レート。大きいほど機敏に反応する")]
    [SerializeField] private float smoothSpeed = 45.0f;

    [Tooltip("センサー値スパイク時に卵が弾き飛ばされるのを防ぐ最大角速度(度/秒)")]
    [SerializeField] private float maxAngularSpeed = 300.0f;

    [Header("センサー")]
    [SerializeField] private TiltSource tiltSource = TiltSource.Auto;

    [Tooltip("前後(奥/手前)の傾きを反転する")]
    [SerializeField] private bool invertPitch = false;

    [Tooltip("左右の傾きを反転する")]
    [SerializeField] private bool invertRoll = false;

    [Header("フライパンの設定")]
    [Tooltip("中心から端までの半径(m)。危険度算出の基準距離となる")]
    [SerializeField] private float panRadius = 0.4f;

    // 物理・回転制御用の内部状態
    private Rigidbody _rb;
    private Quaternion _targetRotation = Quaternion.identity;

    // 水平基準の重力ベクトルと、それに直交するローカル基底軸
    private Vector3 _neutralGravity = Vector3.zero;
    private Vector3 _neutralRight = Vector3.right;
    private Vector3 _neutralForward = Vector3.forward;
    private bool _hasValidBasis;

    // センサー入力の平滑化・補正用状態
    private Vector2 _smoothedTilt = Vector2.zero;
    private bool _gyroAvailable;
    private float _gyroSign = 1.0f;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
    }

    private void Start()
    {
        _gyroAvailable = SystemInfo.supportsGyroscope;
        if (_gyroAvailable)
        {
            // 重力成分を分離できるジャイロを有効化する
            Input.gyro.enabled = true;
            Input.gyro.updateInterval = GyroUpdateInterval;
        }

        // 起動時の持ち方を水平基準として記録
        CalibrateNeutral();
    }

    private void Update()
    {
        Vector3 gravityDir = ReadGravityDirection();

        // 起動直後にセンサー値が未到達だった場合、初回取得タイミングで基準姿勢を取り直す
        if (_neutralGravity == Vector3.zero && gravityDir != Vector3.zero)
        {
            CalibrateNeutral();
            return;
        }

        Vector2 rawTilt = ComputeNormalizedTilt(gravityDir);

        // フレームレート非依存の一次遅れフィルタで高周波ノイズを抑える
        float inputAlpha = inputSmoothTime > 0f
            ? 1.0f - Mathf.Exp(-Time.deltaTime / inputSmoothTime)
            : 1.0f;
        _smoothedTilt = Vector2.Lerp(_smoothedTilt, rawTilt, inputAlpha);

        // 不感帯・応答カーブを通して目標回転角へ変換
        Vector2 shaped = ApplyDeadZoneAndCurve(_smoothedTilt);
        float pitch = (invertPitch ? -shaped.y : shaped.y) * maxAngle;
        float roll = (invertRoll ? shaped.x : -shaped.x) * maxAngle;

        _targetRotation = Quaternion.Euler(pitch, 0f, roll);
    }

    private void FixedUpdate()
    {
        // MoveRotation で更新する
        float deltaTime = Time.fixedDeltaTime;
        float alpha = 1f - Mathf.Exp(-smoothSpeed * deltaTime);
        Quaternion nextRot = Quaternion.Slerp(_rb.rotation, _targetRotation, alpha);

        // 急激な回転による卵の吹き飛びを防ぐため角速度を制限
        if (maxAngularSpeed > 0f)
        {
            nextRot = Quaternion.RotateTowards(_rb.rotation, nextRot, maxAngularSpeed * deltaTime);
        }

        _rb.MoveRotation(nextRot);
    }

    /// <summary>
    /// 現在の端末の持ち方を水平の基準姿勢として記憶する
    /// </summary>
    public void CalibrateNeutral()
    {
        UpdateGyroSign();

        _neutralGravity = ReadGravityDirection();
        RebuildNeutralBasis();

        // キャリブレーション直後の急回転を防ぐため入力状態を水平へ初期化
        _smoothedTilt = Vector2.zero;
        _targetRotation = Quaternion.identity;
    }

    /// <summary>
    /// フライパン中心から指定座標までの水平距離を、半径に対する割合で返す
    /// </summary>
    public float GetNormalizedDistanceFromCenter(Vector3 eggPosition)
    {
        if (panRadius <= 0.0f) return 1.0f;

        // 高さ(Y軸)を除いた平面上の距離のみで判定
        Vector3 offset = eggPosition - transform.position;
        offset.y = 0.0f;

        return Mathf.Clamp01(offset.magnitude / panRadius);
    }

    /// <summary>
    /// フライパンの角度と入力状態を水平にリセットする
    /// </summary>
    public void ResetPan()
    {
        _targetRotation = Quaternion.identity;
        _smoothedTilt = Vector2.zero;

        if (_rb != null)
        {
            _rb.rotation = Quaternion.identity;
        }

        transform.rotation = Quaternion.identity;
    }

    // 端末差によるジャイロ重力と加速度センサーの符号反転を内積で検出・補正する
    private void UpdateGyroSign()
    {
        if (!_gyroAvailable) return;

        Vector3 gyroGravity = Input.gyro.gravity;
        Vector3 accel = Input.acceleration;
        if (gyroGravity.sqrMagnitude > MinValidGyroSqrMagnitude && accel.sqrMagnitude > MinValidGyroSqrMagnitude)
        {
            _gyroSign = Vector3.Dot(gyroGravity, accel) < 0.0f ? -1.0f : 1.0f;
        }
    }

    // 基準重力に垂直な平面の直交基底を構築してキャッシュする
    private void RebuildNeutralBasis()
    {
        if (_neutralGravity == Vector3.zero)
        {
            _hasValidBasis = false;
            return;
        }

        // 基準重力に垂直な右軸を求める
        Vector3 right = Vector3.right - _neutralGravity * Vector3.Dot(Vector3.right, _neutralGravity);
        if (right.sqrMagnitude < DegenerateAxisSqrMagnitude)
        {
            // 端末を真横に倒した縮退姿勢では入力を無効化する
            _hasValidBasis = false;
            return;
        }

        _neutralRight = right.normalized;
        _neutralForward = Vector3.Cross(_neutralGravity, _neutralRight);
        _hasValidBasis = true;
    }

    // 正規化済みの重力方向を取得する（未取得時はゼロベクトル）
    private Vector3 ReadGravityDirection()
    {
        bool useGyro = tiltSource == TiltSource.Gyroscope
                       || (tiltSource == TiltSource.Auto && _gyroAvailable);

        Vector3 raw = useGyro ? Input.gyro.gravity * _gyroSign : Input.acceleration;

        // ジャイロ有効化直後の未初期化フレームは加速度センサーへフォールバック
        if (useGyro && raw.sqrMagnitude < MinValidGyroSqrMagnitude)
        {
            raw = Input.acceleration;
        }

        return raw.sqrMagnitude < MinValidVectorSqrMagnitude ? Vector3.zero : raw.normalized;
    }

    // 基準姿勢からの重力ズレを直交基底へ射影し、fullTiltAngle を 1.0 とする2次元傾きへ正規化する
    private Vector2 ComputeNormalizedTilt(Vector3 gravityDir)
    {
        if (!_hasValidBasis || gravityDir == Vector3.zero) return Vector2.zero;

        Vector3 perp = gravityDir - _neutralGravity * Vector3.Dot(gravityDir, _neutralGravity);
        float tiltRight = Vector3.Dot(perp, _neutralRight);
        float tiltForward = -Vector3.Dot(perp, _neutralForward);

        float scale = Mathf.Sin(Mathf.Max(fullTiltAngle, MinFullTiltAngle) * Mathf.Deg2Rad);
        return new Vector2(tiltRight, tiltForward) / scale;
    }

    // ベクトルの大きさに対して不感帯と応答カーブを適用する
    private Vector2 ApplyDeadZoneAndCurve(Vector2 input)
    {
        float sqrMag = input.sqrMagnitude;
        if (sqrMag <= deadZone * deadZone) return Vector2.zero;

        // 不感帯を抜けた先を 0〜1 に張り直し、境界での入力ジャンプを防ぐ
        float mag = Mathf.Sqrt(sqrMag);
        float normalized = Mathf.Clamp01((mag - deadZone) / Mathf.Max(1f - deadZone, MinDeadZoneRange));
        float curved = Mathf.Pow(normalized, responseExponent);

        return input * (curved / mag);
    }
}