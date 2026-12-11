using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace pdf_fluent.Controls;

public sealed class UnselectedMenuFlyout : MenuFlyout
{
    public static readonly StyledProperty<bool> UseScopedDismissOverlayProperty =
        AvaloniaProperty.Register<UnselectedMenuFlyout, bool>(nameof(UseScopedDismissOverlay));

    public static readonly StyledProperty<Panel?> DismissOverlayTargetProperty =
        AvaloniaProperty.Register<UnselectedMenuFlyout, Panel?>(nameof(DismissOverlayTarget));

    private TopLevel? _owner;
    private Control? _placementTarget;
    private Border? _dismissOverlay;

    public UnselectedMenuFlyout() => Closed += (_, _) => DetachScopedDismissOverlay();

    public bool UseScopedDismissOverlay
    {
        get => GetValue(UseScopedDismissOverlayProperty);
        set => SetValue(UseScopedDismissOverlayProperty, value);
    }

    public Panel? DismissOverlayTarget
    {
        get => GetValue(DismissOverlayTargetProperty);
        set => SetValue(DismissOverlayTargetProperty, value);
    }

    protected override bool ShowAtCore(Control placementTarget, bool showAtPointer = false)
    {
        // Toolbar menus leave the window interactive; only the PDF viewport gets a dismiss overlay.
        Popup.IsLightDismissEnabled = !UseScopedDismissOverlay;
        bool opened = base.ShowAtCore(placementTarget, showAtPointer);
        if (opened && Popup.Child is MenuFlyoutPresenter presenter) presenter.SelectedIndex = -1;
        if (opened && UseScopedDismissOverlay) AttachScopedDismissOverlay(placementTarget);
        return opened;
    }

    private void AttachScopedDismissOverlay(Control placementTarget)
    {
        _placementTarget = placementTarget;
        _owner = TopLevel.GetTopLevel(placementTarget);
        if (_owner is null) return;

        _owner.AddHandler(InputElement.PointerPressedEvent, OnOwnerPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _owner.AddHandler(InputElement.KeyDownEvent, OnOwnerKeyDown, RoutingStrategies.Tunnel);
        _owner.Closed += OnOwnerClosed;
        if (_owner is Window window) window.Deactivated += OnOwnerClosed;
        if (DismissOverlayTarget is { } target)
        {
            _dismissOverlay = new Border
            {
                Name = "MenuDismissOverlay",
                Background = Brushes.Transparent,
                Cursor = Cursor.Default,
            };
            target.Children.Add(_dismissOverlay);
        }
    }

    private void DetachScopedDismissOverlay()
    {
        if (_dismissOverlay?.Parent is Panel panel) panel.Children.Remove(_dismissOverlay);
        _dismissOverlay = null;
        if (_owner is { } owner)
        {
            owner.RemoveHandler(InputElement.PointerPressedEvent, OnOwnerPointerPressed);
            owner.RemoveHandler(InputElement.KeyDownEvent, OnOwnerKeyDown);
            owner.Closed -= OnOwnerClosed;
            if (owner is Window window) window.Deactivated -= OnOwnerClosed;
        }
        _owner = null;
        _placementTarget = null;
    }

    private void OnOwnerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsOpen || e.Source is not Visual source || Popup.IsInsidePopup(source) ||
            ReferenceEquals(source, _placementTarget) || _placementTarget?.IsVisualAncestorOf(source) == true) return;

        bool dismissOnly = ReferenceEquals(source, _dismissOverlay);
        Hide();
        if (dismissOnly) e.Handled = true;
    }

    private void OnOwnerKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !IsOpen) return;
        Control? target = _placementTarget;
        Hide();
        target?.Focus();
        e.Handled = true;
    }

    private void OnOwnerClosed(object? sender, EventArgs e) => Hide();
}
