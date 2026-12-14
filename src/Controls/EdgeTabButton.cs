using Avalonia.Controls.Primitives;

namespace pdf_fluent.Controls;

/// <summary>Only the selected workspace or document controls a tab's checked state.</summary>
public sealed class EdgeTabButton : ToggleButton
{
    protected override Type StyleKeyOverride => typeof(ToggleButton);

    protected override void OnClick()
    {
        if (IsChecked != true) base.OnClick();
    }

    // The selection command updates the one-way binding. Never uncheck a tab
    // locally, even momentarily, when activated with the mouse or keyboard.
    protected override void Toggle() { }
}
