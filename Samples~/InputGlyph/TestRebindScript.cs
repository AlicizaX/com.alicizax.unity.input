#if INPUTSYSTEM_SUPPORT
using AlicizaX.Input;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 单条绑定的重绑定示例：按 <see cref="target"/> 修改键鼠或手柄绑定，改动先暂存，Apply 生效并保存，Discard 放弃。
/// 设置界面通常每个动作一行、键鼠和手柄各一列，每列就是一个这样的绑定。
/// </summary>
public sealed class TestRebindScript : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private Button rebindButton;
    [SerializeField] private Button applyButton;
    [SerializeField] private Button discardButton;
    [SerializeField] private Button resetButton;
    [SerializeField] private TextMeshProUGUI bindingText;
    [SerializeField] private TextMeshProUGUI statusText;
    [SerializeField] private Image bindingIcon;

    [Header("Binding")]
    [SerializeField] private InputActionReference actionReference;
    [Tooltip("Used when Action Reference is empty. Must be the full path, for example \"Gameplay/Jump\".")]
    [SerializeField] private string actionName = "Gameplay/Jump";
    [Tooltip("For composite bindings, use part names such as Up, Down, Left, or Right. Leave empty for a normal binding.")]
    [SerializeField] private string compositePartName;
    [SerializeField] private RebindTarget target = RebindTarget.KeyboardMouse;
    [SerializeField] private RebindConflictPolicy conflictPolicy = RebindConflictPolicy.Swap;

    private InputRebind _rebind;
    private InputWatch _watch;

    private void OnEnable()
    {
        Listen(rebindButton, StartRebind, true);
        Listen(applyButton, ApplyPrepared, true);
        Listen(discardButton, DiscardPrepared, true);
        Listen(resetButton, ResetBinding, true);

        // 缓存实例：输入层关闭后模块属性为 null，退订要对订阅时的实例进行。
        _rebind = UXInput.Rebind;
        _watch = UXInput.Watch;
        _rebind.OnRebindStarted += OnRebindStarted;
        _rebind.OnRebindEnded += OnRebindEnded;
        _rebind.OnPendingChanged += RefreshView;
        _rebind.OnBindingsChanged += RefreshView;
        _watch.OnLatestChanged += OnLatestChanged;

        RefreshView();
    }

    private void OnDisable()
    {
        Listen(rebindButton, StartRebind, false);
        Listen(applyButton, ApplyPrepared, false);
        Listen(discardButton, DiscardPrepared, false);
        Listen(resetButton, ResetBinding, false);

        _rebind.OnRebindStarted -= OnRebindStarted;
        _rebind.OnRebindEnded -= OnRebindEnded;
        _rebind.OnPendingChanged -= RefreshView;
        _rebind.OnBindingsChanged -= RefreshView;
        _watch.OnLatestChanged -= OnLatestChanged;
        _rebind = null;
        _watch = null;
    }

    private RebindRequest Request
    {
        get
        {
            RebindRequest request = RebindRequest.For(target).WithConflictPolicy(conflictPolicy);
            return string.IsNullOrWhiteSpace(compositePartName) ? request : request.WithCompositePart(compositePartName);
        }
    }

    private bool TryGetBinding(out InputBindingRef binding)
    {
        binding = default;
        InputAction action = actionReference != null && actionReference.action != null
            ? actionReference.action
            : UXInput.Reader.TryResolveAction(actionName, out InputAction found) ? found : null;
        return action != null && _rebind.TryResolve(action, Request, out binding);
    }

    private void StartRebind()
    {
        if (TryGetBinding(out InputBindingRef binding))
            _rebind.Begin(binding, Request);
        else
            SetStatus("No binding matches this action and device.");
    }

    private void ApplyPrepared()
    {
        SetStatus(_rebind.ApplyPrepared() ? "Bindings applied." : "Failed to save bindings.");
    }

    private void DiscardPrepared()
    {
        _rebind.DiscardPrepared();
        SetStatus("Changes discarded.");
    }

    private void ResetBinding()
    {
        if (TryGetBinding(out InputBindingRef binding))
            Report(_rebind.PrepareReset(binding, Request));
    }

    private void OnRebindStarted(InputBindingRef binding)
    {
        SetStatus(target == RebindTarget.Gamepad ? "Press a button. Start cancels." : "Press a key. Esc cancels.");
        SetInteractable(false);
    }

    private void OnRebindEnded(RebindResult result)
    {
        Report(result);
    }

    // 只在某类设备换了手柄或识别结果变了时刷新；在键鼠和手柄之间来回切换不会触发。
    private void OnLatestChanged(InputWatch.InputContext context)
    {
        RefreshView();
    }

    private void Report(in RebindResult result)
    {
        switch (result.Status)
        {
            case RebindStatus.Cancelled:
                SetStatus("Rebind cancelled.");
                break;
            case RebindStatus.Rejected:
                SetStatus("Already used by " + result.Conflicts[0] + ".");
                break;
            default:
                SetStatus(result.HasConflicts ? "Swapped with " + result.Conflicts[0] + ". Apply to keep." : "Apply to keep.");
                break;
        }

        RefreshView();
    }

    private void RefreshView()
    {
        bool hasBinding = TryGetBinding(out InputBindingRef binding);
        string path = hasBinding ? _rebind.GetPath(binding) : string.Empty;
        // 按目标设备类型最近用过的设备显示图标，不跟随当前设备：用键鼠操作手柄栏时，手柄栏仍显示上次那只手柄的图标。
        InputWatch.InputType inputType = target == RebindTarget.Gamepad ? InputWatch.InputType.Gamepad : InputWatch.InputType.KeyboardMouse;
        InputGlyphInfo glyph = UXInput.Glyph.Resolve(path, UXInput.Watch.GetLatest(inputType).InputProfile);

        if (bindingText != null)
        {
            string display = glyph.DisplayName;
            string text = !hasBinding ? "<none>" : string.IsNullOrEmpty(display) ? "<unbound>" : display;
            bindingText.text = hasBinding && _rebind.IsPending(binding) ? text + " *" : text;
        }

        if (bindingIcon != null)
        {
            bindingIcon.sprite = glyph.Sprite;
            bindingIcon.enabled = glyph.Sprite != null;
        }

        SetInteractable(!_rebind.IsRebinding);
    }

    private void SetInteractable(bool interactable)
    {
        bool hasPending = _rebind.HasPendingChanges;
        if (rebindButton != null) rebindButton.interactable = interactable;
        if (resetButton != null) resetButton.interactable = interactable;
        if (applyButton != null) applyButton.interactable = interactable && hasPending;
        if (discardButton != null) discardButton.interactable = interactable && hasPending;
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

    // 未赋值的序列化字段在编辑器里是“假 null”，不能用 ?. 判断。
    private static void Listen(Button button, UnityAction handler, bool add)
    {
        if (button == null) return;
        if (add) button.onClick.AddListener(handler);
        else button.onClick.RemoveListener(handler);
    }
}
#endif
