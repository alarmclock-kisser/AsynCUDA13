namespace AsynCUDA13.Tests.WebApp;

[TestClass]
public sealed class CadEditorRealtimeRenderingTests
{
    [TestMethod]
    public void SettledMode_MultipleCameraMoves_ProduceOneFrameAfterMovement()
    {
        // Arrange
        var editor = new CadEditorTestHost();
        int packetsBefore = editor.PacketCount;
        editor.RealtimeRendering.ShouldBeFalse();

        // Act
        editor.OrbitWithoutFlushing(10);
        editor.OrbitWithoutFlushing(20);
        editor.OrbitWithoutFlushing(30);

        // Assert: no packet was sent while the camera was still moving.
        editor.PacketCount.ShouldBe(packetsBefore);

        // Act: movement ended and the previously running frame came back.
        editor.DeliverLatestFrame();
        editor.FlushRender();

        // Assert
        editor.PacketCount.ShouldBe(packetsBefore + 1);
    }

    [TestMethod]
    public void RealtimeMode_MovementWhileFrameInFlight_IsSentAsSoonAsFrameReturns()
    {
        // Arrange
        var editor = new CadEditorTestHost(realtimeRendering: true);
        editor.RealtimeRendering.ShouldBeTrue();
        editor.RenderOption.ShouldBe(true);
        int packetsBefore = editor.PacketCount;
        long revisionBefore = editor.LatestRevision;
        editor.RenderInFlight.ShouldBeTrue();

        // Act: newer camera state arrives while the backend is still rendering revision N.
        editor.OrbitWithoutFlushing(25);
        editor.FlushFrame();

        // Assert: no second concurrent request; the newest state is kept pending.
        editor.PacketCount.ShouldBe(packetsBefore);
        editor.DeliverLatestFrame();
        editor.FlushFrame();

        // Assert
        editor.PacketCount.ShouldBe(packetsBefore + 1);
        editor.LatestRevision.ShouldBeGreaterThan(revisionBefore);
    }

    [TestMethod]
    public void RealtimeMode_SupersededFrame_IsDisplayedUntilNewestArrives()
    {
        // Arrange
        var editor = new CadEditorTestHost(realtimeRendering: true);
        long firstRevision = editor.RequestedRevision;
        editor.DrawnFrames.ShouldBe(0);

        // Act: the camera moves while the first backend frame is still in flight.
        editor.OrbitWithoutFlushing(25);
        editor.RequestedRevision.ShouldBeGreaterThan(firstRevision);
        editor.DeliverRevision(firstRevision);

        // Assert: the newest available frame is drawn even though the camera moved on.
        editor.DrawnFrames.ShouldBe(1);

        // Act / Assert: redelivering the same frame does not draw it twice.
        editor.DeliverRevision(firstRevision);
        editor.DrawnFrames.ShouldBe(1);
    }

    [TestMethod]
    public void ToggleRealtimeRendering_PersistsPreferenceWithoutEchoingToDotNet()
    {
        // Arrange
        var editor = new CadEditorTestHost();
        editor.RealtimeRendering.ShouldBeFalse();
        editor.RenderOption.ShouldBe(false);

        // Act
        editor.SetRealtimeRendering(true);

        // Assert: the toggle persists locally but does not echo back to .NET.
        editor.RealtimeRendering.ShouldBeTrue();
        editor.RenderOption.ShouldBe(false);
        editor.RenderSettingsState!.ShouldContain("\"realtimeRendering\":true");
    }

    [TestMethod]
    public void Initialize_UsesLocallyStoredRealtimePreferenceAndNotifiesDotNet()
    {
        // Arrange / Act
        var editor = new CadEditorTestHost(storedRealtimeRendering: true);

        // Assert
        editor.RealtimeRendering.ShouldBeTrue();
        editor.RenderOption.ShouldBe(true);
    }
}
