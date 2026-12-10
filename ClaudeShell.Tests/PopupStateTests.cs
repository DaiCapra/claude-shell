namespace ClaudeShell.Tests;

public class PopupStateTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void Toggles_closed_only_when_visible_and_active(bool isVisible, bool isActive, bool expected)
    {
        var state = new PopupState();

        Assert.Equal(expected, state.ShouldToggleClosed(isVisible, isActive));
    }

    [Fact]
    public void Ignores_deactivation_until_activated()
    {
        var state = new PopupState();

        state.Showing();

        Assert.False(state.ShouldHideOnDeactivate());
    }

    [Fact]
    public void Hides_on_deactivation_after_activated()
    {
        var state = new PopupState();

        state.Showing();
        state.Activated();

        Assert.True(state.ShouldHideOnDeactivate());
    }

    [Fact]
    public void Showing_again_rearms_the_grace_period()
    {
        var state = new PopupState();

        state.Showing();
        state.Activated();
        state.Showing();

        Assert.False(state.ShouldHideOnDeactivate());
    }
}
