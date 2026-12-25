using System;
using Cysharp.Threading.Tasks;
using Internal;
using UnityEngine;

namespace Global.UI;

public interface ILoadingScreen
{
    UniTask Show();
    void ShowInstantly();
    void Hide();

    // Hide only starts the fade: completes when nothing of the screen is left over the scene under it
    // (at once if it is not shown).
    UniTask WaitHidden(IReadOnlyLifetime lifetime);
}

[DisallowMultipleComponent]
public class LoadingScreen : MonoBehaviour, ILoadingScreen, IUpdatable, IScopeSetup
{
    [SerializeField] private CanvasGroup _group;
    [SerializeField] private Curve _curve;
    [SerializeField] private LoadingScreenAnimation _animation;

    private IUpdater _updater;
    private CurveInstance _curveInstance;
    private Direction2 _direction;
    private UniTaskCompletionSource _showCompletion;
    private UniTaskCompletionSource _hiddenCompletion;

    [Inject]
    public void Construct(IUpdater updater)
    {
        _updater = updater;
    }

    public void OnSetup(IReadOnlyLifetime lifetime)
    {
        _animation.Validate();
        _curveInstance = _curve.CreateInstance();
        _updater.Add(lifetime, this);
        lifetime.Listen(CancelPending);
    }

    public UniTask Show()
    {
        _direction = Direction2.Forward;

        if (_curveInstance.IsFinished == true)
            return UniTask.CompletedTask;

        _showCompletion ??= new UniTaskCompletionSource();
        return _showCompletion.Task;
    }

    public void ShowInstantly()
    {
        _direction = Direction2.Forward;

        // The curve goes to its end too: the next update takes the alpha from it.
        _curveInstance.StepForward(_curve.Time);
        _group.alpha = 1f;
        gameObject.SetActive(true);
        CompleteShow();
    }

    public void Hide()
    {
        _direction = Direction2.Backward;

        // A Hide during the fade in ends the wait: nothing is going to finish the fade in any more.
        CompleteShow();
    }

    public UniTask WaitHidden(IReadOnlyLifetime lifetime)
    {
        if (Mathf.Approximately(_group.alpha, 0f) == true)
            return UniTask.CompletedTask;

        if (lifetime.IsTerminated == true)
            return UniTask.FromCanceled(lifetime.Token);

        _hiddenCompletion ??= new UniTaskCompletionSource();
        return _hiddenCompletion.Task.AttachExternalCancellation(lifetime.Token);
    }

    public void OnUpdate(float delta)
    {
        _animation.UpdateAnimation(delta);

        var alpha = _direction switch
        {
            Direction2.Forward => _curveInstance.StepForward(delta),
            Direction2.Backward => _curveInstance.StepBack(delta),
            _ => throw new ArgumentOutOfRangeException()
        };

        _group.alpha = alpha;

        if (Mathf.Approximately(alpha, 0f) == true)
        {
            gameObject.SetActive(false);
            CompleteHidden();
        }
        else
        {
            gameObject.SetActive(true);
        }

        if (_direction == Direction2.Forward && _curveInstance.IsFinished == true)
            CompleteShow();
    }

    private void CompleteShow()
    {
        var completion = _showCompletion;
        _showCompletion = null;
        completion?.TrySetResult();
    }

    private void CompleteHidden()
    {
        var completion = _hiddenCompletion;
        _hiddenCompletion = null;
        completion?.TrySetResult();
    }

    private void CancelPending()
    {
        var show = _showCompletion;
        _showCompletion = null;
        show?.TrySetCanceled();

        var hidden = _hiddenCompletion;
        _hiddenCompletion = null;
        hidden?.TrySetCanceled();
    }
}