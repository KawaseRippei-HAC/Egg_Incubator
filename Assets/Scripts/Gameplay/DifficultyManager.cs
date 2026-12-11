using Proto.Core;
using UnityEngine;

namespace Gameplay
{
    public class DifficultyManager :  MonoBehaviour
    {
        [Header("Force Multiplier (力の強さ")]
        [SerializeField] private float minForceMultiplier = 1.0f;
        [SerializeField] private float maxForceMultiplier = 5.0f;
        
        [Header("Force Interval (力を加える間隔)")]
        [SerializeField] private float maxForceInterval = 2.0f;
        [SerializeField] private float minForceInterval = 0.5f;

        [Header("Direction Variance (方向のばらつき)")]
        [SerializeField] private float minDirectionVariance = 0.1f;
        [SerializeField] private float maxDirectionVariance = 1.0f;

        [Header("Max Linear Speed (最高移動速度)")]
        [SerializeField] private float minMaxLinearSpeed = 2.0f;
        [SerializeField] private float maxMaxLinearSpeed = 8.0f;

        [Header("Max Angular Speed (最高回転速度)")]
        [SerializeField] private float minMaxAngularSpeed = 5.0f;
        [SerializeField] private float maxMaxAngularSpeed = 20.0f;

        [Header("難易度カーブ")]
        [Tooltip("進行度(0〜1)を各パラメータの補間位置へ変換するカーブ。未設定または空の場合は線形補間")]
        [SerializeField]
        private AnimationCurve difficultyCurve = AnimationCurve.Linear(0.0f, 0.0f, 1.0f, 1.0f);

        [Header("危険度カーブ")]
        [Tooltip("パン中心からの正規化距離(0〜1)を危険度へ変換するカーブ。未設定または空の場合は線形補間")]
        [SerializeField]
        private AnimationCurve dangerCurve = AnimationCurve.Linear(0.0f, 0.0f, 1.0f, 1.0f);

        /// <summary>
        /// ゲーム進行度に対応する難易度パラメータを算出して返す
        /// </summary>
        public DifficultyParams GetDifficultyParams(float progress)
        {
            // 緩急をつけた補間係数を求める
            float t = EvaluateCurve(difficultyCurve, progress);

            return new DifficultyParams
            {
                forceMultiplier = Mathf.Lerp(minForceMultiplier, maxForceMultiplier, t),
                // 間隔は進行するほど短く（激しく）するため max -> min の順で補間
                forceInterval = Mathf.Lerp(maxForceInterval, minForceInterval, t),
                directionVariance = Mathf.Lerp(minDirectionVariance, maxDirectionVariance, t),
                maxLinearSpeed = Mathf.Lerp(minMaxLinearSpeed, maxMaxLinearSpeed, t),
                maxAngularSpeed = Mathf.Lerp(minMaxAngularSpeed, maxMaxAngularSpeed, t),
            };
        }

        /// <summary>
        /// 難易度プリセットから各パラメータのレンジを差し替える。
        /// </summary>
        public void ApplyRanges(
            float minForce, float maxForce,
            float maxInterval, float minInterval,
            float minSpeed, float maxSpeed,
            float minAngular, float maxAngular)
        {
            minForceMultiplier = minForce;
            maxForceMultiplier = maxForce;
            maxForceInterval = maxInterval;
            minForceInterval = minInterval;
            minMaxLinearSpeed = minSpeed;
            maxMaxLinearSpeed = maxSpeed;
            minMaxAngularSpeed = minAngular;
            maxMaxAngularSpeed = maxAngular;
        }

        /// <summary>
        /// パン中心からの距離を危険度へ変換する
        /// </summary>
        public float CalculateDanger(float normalizedDistance)
        {
            return EvaluateCurve(dangerCurve, normalizedDistance);
        }

        // カーブを0〜1の範囲で評価する（カーブ未設定時は入力値をそのまま返す）
        private static float EvaluateCurve(AnimationCurve curve, float input)
        {
            float clamped = Mathf.Clamp01(input);
            if (curve == null || curve.length == 0)
            {
                return clamped;
            }

            return Mathf.Clamp01(curve.Evaluate(clamped));
        }
    }
}