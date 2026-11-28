using Microsoft.AspNetCore.Components;

namespace AsynCUDA13.Tests.WebApp;

[TestClass]
public sealed class CadViewModelRenderModeTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RealtimeRendering_ComesFromConfiguration(bool enabled)
    {
        // Arrange / Act
        await using var context = new CadViewModelTestContext(realtimeRendering: enabled);
        context.Language.SetLanguage("en");

        // Assert
        context.ViewModel.RealtimeRendering.ShouldBe(enabled);
        context.ViewModel.RenderModeText.ShouldBe(enabled ? "Realtime" : "On movement end");
    }

    [TestMethod]
    public async Task CheckboxChanged_InvokesJavaScriptAndUpdatesProperty()
    {
        // Arrange
        await using var context = new CadViewModelTestContext();

        // Act
        await context.ViewModel.OnRealtimeRenderingChangedAsync(new ChangeEventArgs { Value = true });

        // Assert
        context.ViewModel.RealtimeRendering.ShouldBeTrue();
        var invocation = context.JavaScript.Invocations.ShouldHaveSingleItem();
        invocation.Arguments[0].ShouldBe("cadEditor.setRealtimeRendering");
        invocation.Arguments[1].ShouldBeOfType<object[]>().ShouldHaveSingleItem().ShouldBe(true);
    }

    [TestMethod]
    public async Task JavaScriptCallback_SynchronizesPropertyWithoutEcho()
    {
        // Arrange
        await using var context = new CadViewModelTestContext();
        int notifications = 0;
        context.ViewModel.StateChanged += () => notifications++;

        // Act
        context.ViewModel.OnRealtimeRenderingChanged(true);
        context.ViewModel.OnRealtimeRenderingChanged(true);

        // Assert
        context.ViewModel.RealtimeRendering.ShouldBeTrue();
        notifications.ShouldBe(1);
        context.JavaScript.Invocations.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task JavaScriptCallback_AfterDisposal_DoesNotUpdateState()
    {
        // Arrange
        await using var context = new CadViewModelTestContext();
        await context.ViewModel.DisposeAsync();

        // Act
        context.ViewModel.OnRealtimeRenderingChanged(true);

        // Assert
        context.ViewModel.RealtimeRendering.ShouldBeFalse();
        context.JavaScript.Invocations.ShouldBeEmpty();
    }
}
