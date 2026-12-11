using Gameplay;
using Proto.Core;
using UnityEngine;

/// <summary>
/// 卵のフライパンからの落下および地面衝突を検知し、GameManagerへ状態遷移を通知する。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class EggFallDetectorInput : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("卵とパンの距離判定に使用するPanController")]
    [SerializeField] private PanController panController;

    [Tooltip("状態遷移の通知先GameManager")]
    [SerializeField] private GameManager gameManager;

    [Header("落下判定")]
    [Tooltip("この正規化距離以上でパンから落下したとみなす")]
    [SerializeField] private float fallThreshold = 1.0f;

    [Tooltip("地面衝突判定に使用するタグ名")]
    [SerializeField] private string groundTag = "Ground";

    // 落下イベントが発生したか？
    private bool _hasFallenThisRound;

    // パン中心からの距離を監視し、閾値を超えたら落下遷移を通知
    private void Update()
    {
        if (_hasFallenThisRound || panController == null || gameManager == null) return;
        if (gameManager.CurrentState != GameState.PLAYING) return;

        float normalizedDistance = panController.GetNormalizedDistanceFromCenter(transform.position);
        if (normalizedDistance < fallThreshold) return;

        _hasFallenThisRound = true;
        gameManager.HandleEggFall();
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (gameManager == null || gameManager.CurrentState != GameState.FALLING) return;
        if (!string.IsNullOrEmpty(groundTag) && !collision.gameObject.CompareTag(groundTag)) return;

        gameManager.HandleGroundImpact();
    }

    /// <summary>
    /// 落下検知フラグをリセットし、次ラウンドで再度検知できるようにする。
    /// </summary>
    public void ResetForTesting()
    {
        _hasFallenThisRound = false;
    }
}