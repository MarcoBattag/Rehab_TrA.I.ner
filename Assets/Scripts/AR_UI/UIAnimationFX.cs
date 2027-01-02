using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Lightweight UI micro-animation helper for Rehab TrA.I.ner:
    /// - Smooth fade + scale-in when switching panels
    /// - Punch-scale bounce on the Rep counter number when a valid rep is completed
    /// - Brief mint-green highlight flash on the Rep counter card
    /// </summary>
    public class UIAnimationFX : MonoBehaviour
    {
        [SerializeField, Min(0.05f)] private float panelFadeDuration = 0.20f;
        [SerializeField, Min(0.05f)] private float punchDuration = 0.24f;
        [SerializeField, Range(1.05f, 1.6f)] private float punchScale = 1.28f;
        [SerializeField] private Color repFlashColor = new Color(0.75f, 0.98f, 0.88f, 0.96f);

        private readonly Dictionary<GameObject, Coroutine> _panelFadeRoutines = new Dictionary<GameObject, Coroutine>();
        private readonly Dictionary<Transform, Vector3> _activeBaseScales = new Dictionary<Transform, Vector3>();
        private Coroutine _repPunchRoutine;
        private Transform _activePunchTarget;
        private Coroutine _cardFlashRoutine;
        private Image _activeFlashImage;
        private Color _originalCardColor;
        private bool _hasOriginalCardColor;

        private void OnDisable()
        {
            foreach (var kv in _activeBaseScales)
            {
                if (kv.Key != null)
                    kv.Key.localScale = kv.Value;
            }
            _activeBaseScales.Clear();
            _panelFadeRoutines.Clear();
            _repPunchRoutine = null;
            _activePunchTarget = null;

            if (_activeFlashImage != null && _hasOriginalCardColor)
                _activeFlashImage.color = _originalCardColor;
            _cardFlashRoutine = null;
            _activeFlashImage = null;
        }

        /// <summary>
        /// Fades and subtly scales in a panel using a CanvasGroup (added automatically if missing).
        /// Stops any in-flight enter coroutine on the same panel so fast menu transitions never get stuck.
        /// </summary>
        public void PlayPanelEnter(GameObject panel)
        {
            if (panel == null || !panel.activeInHierarchy || !isActiveAndEnabled)
                return;

            CanvasGroup cg = panel.GetComponent<CanvasGroup>();
            if (cg == null)
                cg = panel.AddComponent<CanvasGroup>();

            Transform target = panel.transform;
            if (_panelFadeRoutines.TryGetValue(panel, out Coroutine running) && running != null)
            {
                StopCoroutine(running);
                if (_activeBaseScales.TryGetValue(target, out Vector3 prevBase))
                    target.localScale = prevBase;
            }

            Vector3 baseScale = _activeBaseScales.TryGetValue(target, out Vector3 cachedBase)
                ? cachedBase
                : target.localScale;
            _activeBaseScales[target] = baseScale;

            _panelFadeRoutines[panel] = StartCoroutine(FadeInRoutine(panel, cg, target, baseScale));
        }

        /// <summary>
        /// Plays a crisp punch-scale animation on the Rep number and a brief green flash on its card.
        /// </summary>
        public void PlayRepCompletedFX(Transform repTextTransform, Image repCardBackground)
        {
            if (!isActiveAndEnabled)
                return;

            if (repTextTransform != null)
            {
                if (_repPunchRoutine != null)
                {
                    StopCoroutine(_repPunchRoutine);
                    if (_activePunchTarget != null && _activeBaseScales.TryGetValue(_activePunchTarget, out Vector3 prevPunchBase))
                    {
                        _activePunchTarget.localScale = prevPunchBase;
                        if (_activePunchTarget != repTextTransform)
                            _activeBaseScales.Remove(_activePunchTarget);
                    }
                }

                Vector3 baseScale = _activeBaseScales.TryGetValue(repTextTransform, out Vector3 cachedBase)
                    ? cachedBase
                    : repTextTransform.localScale;
                _activeBaseScales[repTextTransform] = baseScale;
                _activePunchTarget = repTextTransform;
                _repPunchRoutine = StartCoroutine(PunchScaleRoutine(repTextTransform, baseScale));
            }

            if (repCardBackground != null)
            {
                if (!_hasOriginalCardColor)
                {
                    _originalCardColor = repCardBackground.color;
                    _hasOriginalCardColor = true;
                }

                if (_cardFlashRoutine != null)
                    StopCoroutine(_cardFlashRoutine);
                _activeFlashImage = repCardBackground;
                _cardFlashRoutine = StartCoroutine(FlashColorRoutine(repCardBackground, _originalCardColor));
            }
        }

        private IEnumerator FadeInRoutine(GameObject panel, CanvasGroup cg, Transform target, Vector3 baseScale)
        {
            float elapsed = 0f;
            float duration = Mathf.Max(0.05f, panelFadeDuration);
            Vector3 startScale = baseScale * 0.96f;

            cg.alpha = 0f;
            target.localScale = startScale;

            while (elapsed < duration)
            {
                if (cg == null || target == null) break;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = 1f - Mathf.Pow(1f - t, 3f); // EaseOutCubic

                cg.alpha = eased;
                target.localScale = Vector3.LerpUnclamped(startScale, baseScale, eased);
                yield return null;
            }

            if (cg != null)
            {
                cg.alpha = 1f;
            }

            if (target != null)
            {
                target.localScale = baseScale;
                _activeBaseScales.Remove(target);
            }

            if (panel != null)
                _panelFadeRoutines.Remove(panel);
        }

        private IEnumerator PunchScaleRoutine(Transform target, Vector3 baseScale)
        {
            float half = Mathf.Max(0.03f, punchDuration * 0.5f);
            float elapsed = 0f;
            Vector3 peak = baseScale * punchScale;

            while (elapsed < half)
            {
                if (target == null) yield break;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / half);
                target.localScale = Vector3.Lerp(baseScale, peak, t);
                yield return null;
            }

            elapsed = 0f;
            while (elapsed < half)
            {
                if (target == null) yield break;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / half);
                target.localScale = Vector3.Lerp(peak, baseScale, t);
                yield return null;
            }

            if (target != null)
            {
                target.localScale = baseScale;
                _activeBaseScales.Remove(target);
            }

            if (_activePunchTarget == target)
                _activePunchTarget = null;
            _repPunchRoutine = null;
        }

        private IEnumerator FlashColorRoutine(Image img, Color baseColor)
        {
            float duration = 0.35f;
            float elapsed = 0f;
            img.color = repFlashColor;

            while (elapsed < duration)
            {
                if (img == null) yield break;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                img.color = Color.Lerp(repFlashColor, baseColor, t);
                yield return null;
            }

            if (img != null)
                img.color = baseColor;
        }
    }
}
