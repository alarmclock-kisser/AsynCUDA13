using System.Text.Json;

namespace AsynCUDA13.Tests.WebApp;

[TestClass]
public sealed class CadEditorNavigationTests
{
    [TestMethod]
    public void RightDrag_PansCameraInViewPlaneAndPersistsTarget()
    {
        // Arrange
        var editor = new CadEditorTestHost();
        double[] before = editor.Camera;
        long revision = editor.LatestRevision;

        // Act
        editor.RightPan(80, 40);

        // Assert
        double[] after = editor.Camera;
        after.ShouldAllBe(value => double.IsFinite(value));
        after[0].ShouldNotBe(before[0]);
        after[1].ShouldNotBe(before[1]);
        editor.LatestRevision.ShouldBeGreaterThan(revision);
        double targetX = JsonDocument.Parse(editor.SavedState).RootElement
            .GetProperty("camera").GetProperty("target")[0].GetDouble();
        targetX.ShouldNotBe(0d);
    }

    [TestMethod]
    public void ShiftRightDrag_HorizontalFliesForwardAlongViewDirection()
    {
        // Arrange
        var editor = new CadEditorTestHost();
        double[] before = editor.Camera;

        // Act: drag right -> fly forward.
        editor.RightFly(60, 0);

        // Assert
        double[] after = editor.Camera;
        after.ShouldAllBe(value => double.IsFinite(value));
        double alongForward = Projection(after, before, 9);
        alongForward.ShouldBeGreaterThan(0d);
    }

    [TestMethod]
    [DataRow(-60, 1d)]
    [DataRow(60, -1d)]
    public void ShiftRightDrag_VerticalFliesUpAndDown(int deltaY, double expectedSign)
    {
        // Arrange
        var editor = new CadEditorTestHost();
        double[] before = editor.Camera;

        // Act: drag up -> fly up, drag down -> fly down.
        editor.RightFly(0, deltaY);

        // Assert
        double[] after = editor.Camera;
        after.ShouldAllBe(value => double.IsFinite(value));
        double alongUp = Projection(after, before, 6);
        if (expectedSign > 0)
        {
            alongUp.ShouldBeGreaterThan(0d);
        }
        else
        {
            alongUp.ShouldBeLessThan(0d);
        }
    }

    private static double Projection(double[] after, double[] before, int vectorOffset)
    {
        return (after[0] - before[0]) * before[vectorOffset]
            + (after[1] - before[1]) * before[vectorOffset + 1]
            + (after[2] - before[2]) * before[vectorOffset + 2];
    }

    [TestMethod]
    public void RightDrag_WhileSketchToolActive_StillNavigates()
    {
        // Arrange
        var editor = new CadEditorTestHost();
        editor.Execute("cadEditor.setTool('prism');");
        double[] before = editor.Camera;

        // Act
        editor.RightPan(60, 0);

        // Assert
        editor.Camera[0].ShouldNotBe(before[0]);
        editor.Camera.ShouldAllBe(value => double.IsFinite(value));
    }
}
