using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace PasswordVault.Desktop;

/// <summary>
/// 输入框模板内 ✕ 清空按钮的命令：CommandParameter 绑定 TemplatedParent（输入框本体）。
/// 样式字典没有代码后置，命令是唯一能在纯 ResourceDictionary 里完成“点击→清空”的方式。
/// </summary>
public static class InputBoxActions
{
    public static ICommand ClearText { get; } = new ClearTextCommandImpl();

    private sealed class ClearTextCommandImpl : ICommand
    {
        // 命令恒可用：按钮可见性完全由样式触发器（文本非空且可编辑）控制
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) =>
            parameter is TextBoxBase or RevealablePasswordBox;

        public void Execute(object? parameter)
        {
            switch (parameter)
            {
                case RevealablePasswordBox reveal:
                    reveal.Clear();
                    reveal.Focus();
                    break;
                case TextBox text:
                    text.Clear();
                    text.Focus();
                    break;
                case PasswordBox pwd:
                    pwd.Password = string.Empty;
                    pwd.Focus();
                    break;
            }
        }
    }
}
