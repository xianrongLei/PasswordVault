using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PasswordVault.Desktop;

/// <summary>
/// 带小眼睛开关的密码输入框：默认用圆点掩码，点击眼睛切换明文/掩码（点击切换，不是长按）。
/// WPF 的 PasswordBox 是 sealed 无法继承，因此这里做组合控件，但对外的
/// Password 属性（依赖属性，可绑定）、PasswordChanged 事件、Clear()/Focus()
/// 与 PasswordBox 用法一致，调用方无感。
/// </summary>
public class RevealablePasswordBox : Control
{
    private PasswordBox? _maskedBox;
    private TextBox? _revealBox;
    private bool _syncing;

    static RevealablePasswordBox()
    {
        // 焦点直接进内部输入子控件，外层不再占一个 Tab 停靠点
        FocusableProperty.OverrideMetadata(typeof(RevealablePasswordBox),
            new FrameworkPropertyMetadata(false));
    }

    /// <summary>密码文本（依赖属性：可绑定，也可像 PasswordBox.Password 一样读写）。</summary>
    public static readonly DependencyProperty PasswordProperty =
        DependencyProperty.Register(
            nameof(Password), typeof(string), typeof(RevealablePasswordBox),
            new FrameworkPropertyMetadata(
                string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPasswordPropertyChanged));

    public string Password
    {
        get => (string)GetValue(PasswordProperty);
        set => SetValue(PasswordProperty, value);
    }

    public static readonly RoutedEvent PasswordChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(PasswordChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(RevealablePasswordBox));

    /// <summary>密码变化（用户输入、程序赋值、Clear 都触发；签名与 PasswordBox.PasswordChanged 相同）。</summary>
    public event RoutedEventHandler PasswordChanged
    {
        add { AddHandler(PasswordChangedEvent, value); }
        remove { RemoveHandler(PasswordChangedEvent, value); }
    }

    /// <summary>是否显示明文（眼睛按钮双向绑定）。</summary>
    public static readonly DependencyProperty IsRevealedProperty =
        DependencyProperty.Register(
            nameof(IsRevealed), typeof(bool), typeof(RevealablePasswordBox),
            new PropertyMetadata(false, OnIsRevealedChanged));

    public bool IsRevealed
    {
        get => (bool)GetValue(IsRevealedProperty);
        set => SetValue(IsRevealedProperty, value);
    }

    public void Clear() => Password = string.Empty;

    /// <summary>把键盘焦点送进当前可见的输入子控件（Focusable=false 时基类 Focus 无效）。</summary>
    public new bool Focus()
    {
        var target = IsRevealed ? (Control?)_revealBox : _maskedBox;
        return target?.Focus() ?? false;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _maskedBox = GetTemplateChild("PART_MaskedBox") as PasswordBox;
        _revealBox = GetTemplateChild("PART_RevealBox") as TextBox;

        if (_maskedBox is not null)
        {
            _maskedBox.Password = Password;
            _maskedBox.PasswordChanged += (_, _) => SyncFromMasked();
        }

        if (_revealBox is not null)
        {
            _revealBox.Text = Password;
            _revealBox.TextChanged += (_, _) => SyncFromReveal();
        }

        UpdateRevealUi();
    }

    private void SyncFromMasked()
    {
        if (_maskedBox is null || _syncing)
        {
            return;
        }

        _syncing = true;
        try
        {
            SetCurrentValue(PasswordProperty, _maskedBox.Password);
            if (IsRevealed && _revealBox is not null && _revealBox.Text != _maskedBox.Password)
            {
                _revealBox.Text = _maskedBox.Password;
            }
        }
        finally
        {
            _syncing = false;
        }

        RaiseEvent(new RoutedEventArgs(PasswordChangedEvent, this));
    }

    private void SyncFromReveal()
    {
        if (_revealBox is null || _syncing)
        {
            return;
        }

        _syncing = true;
        try
        {
            SetCurrentValue(PasswordProperty, _revealBox.Text);
            if (_maskedBox is not null && _maskedBox.Password != _revealBox.Text)
            {
                _maskedBox.Password = _revealBox.Text;
            }
        }
        finally
        {
            _syncing = false;
        }

        RaiseEvent(new RoutedEventArgs(PasswordChangedEvent, this));
    }

    private static void OnPasswordPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (RevealablePasswordBox)d;
        var value = (string?)e.NewValue ?? string.Empty;

        if (!box._syncing)
        {
            box._syncing = true;
            try
            {
                if (box._maskedBox is not null && box._maskedBox.Password != value)
                {
                    box._maskedBox.Password = value;
                }

                if (box._revealBox is not null && box.IsRevealed && box._revealBox.Text != value)
                {
                    var caret = box._revealBox.CaretIndex;
                    box._revealBox.Text = value;
                    box._revealBox.CaretIndex = Math.Min(caret, value.Length);
                }
            }
            finally
            {
                box._syncing = false;
            }

            box.RaiseEvent(new RoutedEventArgs(PasswordChangedEvent, box));
        }
    }

    private static void OnIsRevealedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((RevealablePasswordBox)d).UpdateRevealUi();

    private void UpdateRevealUi()
    {
        if (_maskedBox is null || _revealBox is null)
        {
            return; // 模板尚未应用
        }

        if (IsRevealed)
        {
            _revealBox.Text = Password;
            _maskedBox.Visibility = Visibility.Collapsed;
            _revealBox.Visibility = Visibility.Visible;
            if (_maskedBox.IsKeyboardFocused)
            {
                _revealBox.Focus();
                _revealBox.CaretIndex = _revealBox.Text.Length;
            }
        }
        else
        {
            _maskedBox.Password = Password;
            _revealBox.Visibility = Visibility.Collapsed;
            _maskedBox.Visibility = Visibility.Visible;
            if (_revealBox.IsKeyboardFocused)
            {
                // WPF PasswordBox 无光标定位 API（只有 SelectAll，全选会被误打字吞掉），只移交焦点
                _maskedBox.Focus();
            }
        }
    }
}
