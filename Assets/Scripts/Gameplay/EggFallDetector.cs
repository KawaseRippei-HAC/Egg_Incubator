using System;
using UnityEngine;

[RequireComponent(typeof(Collider))]
public class EggFallDetector : MonoBehaviour
{
    [Tooltip("落下判定の対象とするタグ名")]
    public string targetTag = "Player";

    /// <summary>対象オブジェクトがトリガーエリアに侵入したときに発火する。</summary>
    public event Action OnEggFall;

    private void OnTriggerEnter(Collider other)
    {
        if (!other.CompareTag(targetTag)) return;

        OnEggFall?.Invoke();
    }
}