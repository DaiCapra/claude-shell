namespace ClaudeShell;

// Open/close decisions for the popup, kept free of WPF so they can be unit tested.
public class PopupState
{
    // False from Showing() until Activated(). Deactivation while false is the
    // focus churn during show, so it must not hide the window.
    bool _armed;

    // Hotkey while open: close instead of reopening.
    public bool ShouldToggleClosed(bool isVisible, bool isActive) => isVisible && isActive;

    // Call right before Show().
    public void Showing() => _armed = false;

    public void Activated() => _armed = true;

    public bool ShouldHideOnDeactivate() => _armed;
}
