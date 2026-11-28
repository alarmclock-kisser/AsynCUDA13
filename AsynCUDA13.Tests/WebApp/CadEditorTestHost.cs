using System.Text.Json;
using Jint;

namespace AsynCUDA13.Tests.WebApp;

internal sealed class CadEditorTestHost
{
    private readonly Engine engine = new(options => options.TimeoutInterval(TimeSpan.FromSeconds(5)));

    internal CadEditorTestHost(string? savedState = null, bool realtimeRendering = false, bool? storedRealtimeRendering = null)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "WebApp");
        this.engine.Execute(File.ReadAllText(Path.Combine(directory, "CadEditorTestHost.js")));
        this.engine.SetValue("savedState", savedState);
        this.engine.Execute("test.storage = savedState;");
        if (storedRealtimeRendering.HasValue)
        {
            this.engine.SetValue("storedRenderSettings", System.Text.Json.JsonSerializer.Serialize(new { realtimeRendering = storedRealtimeRendering.Value }));
            this.Execute("test.renderStorage = storedRenderSettings;");
        }
        this.engine.Execute(File.ReadAllText(Path.Combine(directory, "cad-editor.js")));
        this.engine.SetValue("realtimeRendering", realtimeRendering);
        this.Execute("test.initialize({ realtimeRendering: realtimeRendering, settledDebounceMilliseconds: 70, realtimeDebounceMilliseconds: 0 });");
    }

    internal double[] Camera => JsonSerializer.Deserialize<double[]>(this.engine.Evaluate("JSON.stringify(test.packet.camera)").AsString())!;
    internal int PacketCount => (int)this.engine.Evaluate("test.packets.length").AsNumber();
    internal long LatestRevision => (long)this.engine.Evaluate("test.packet.revision").AsNumber();
    internal long RequestedRevision => (long)this.engine.Evaluate("cadEditor.getRenderState().revision").AsNumber();
    internal bool RealtimeRendering => this.engine.Evaluate("cadEditor.getRenderState().realtimeRendering").AsBoolean();
    internal bool RenderInFlight => this.engine.Evaluate("cadEditor.getRenderState().inFlight").AsBoolean();
    internal string? FrameError => this.engine.Evaluate("test.frameError").ToObject() as string;
    internal bool FrameCompleted => this.engine.Evaluate("test.frameCompleted").AsBoolean();
    internal int DrawnFrames => (int)this.engine.Evaluate("test.drawnFrames").AsNumber();
    internal bool? CameraOption => this.engine.Evaluate("test.cameraOption").ToObject() as bool?;
    internal bool? RenderOption => this.engine.Evaluate("test.renderOption").ToObject() as bool?;
    internal string? RenderSettingsState => this.engine.Evaluate("test.renderStorage").ToObject() as string;
    internal string SavedState => this.engine.Evaluate("test.storage").AsString();
    internal string ExportedState => this.engine.Evaluate("test.exported").AsString();
    internal JsonElement SavedCamera => JsonDocument.Parse(this.SavedState).RootElement.GetProperty("camera").Clone();

    internal void Execute(string script)
    {
        this.engine.Execute(script);
        this.engine.Advanced.ProcessTasks();
    }

    internal void Orbit(int deltaY)
    {
        this.engine.SetValue("deltaY", deltaY);
        this.Execute("test.orbit(deltaY);");
    }

    internal void SetAllowed(bool allowed)
    {
        this.engine.SetValue("allowed", allowed);
        this.Execute("cadEditor.setAllowBelowGround(allowed); test.completeCycle();");
    }

    internal void Pan(int deltaY)
    {
        this.engine.SetValue("deltaY", deltaY);
        this.Execute("test.pan(deltaY);");
    }

    internal void RightPan(int deltaX, int deltaY)
    {
        this.engine.SetValue("deltaX", deltaX);
        this.engine.SetValue("deltaY", deltaY);
        this.Execute("test.rightDrag(deltaX, deltaY, false);");
    }

    internal void RightFly(int deltaX, int deltaY)
    {
        this.engine.SetValue("deltaX", deltaX);
        this.engine.SetValue("deltaY", deltaY);
        this.Execute("test.rightDrag(deltaX, deltaY, true);");
    }

    internal void FlushRender()
    {
        this.Execute("test.flushRender();");
    }

    internal void FlushFrame()
    {
        this.Execute("test.flushFrame();");
    }

    internal void SetRealtimeRendering(bool enabled)
    {
        this.engine.SetValue("enabled", enabled);
        this.Execute("cadEditor.setRealtimeRendering(enabled); test.completeCycle();");
    }

    internal void OrbitWithoutFlushing(int deltaY)
    {
        this.engine.SetValue("deltaY", deltaY);
        this.Execute(@"
            (function () {
                var evt = { pointerId: 5, offsetX: 160, offsetY: 120, button: 0, preventDefault() {} };
                test.listeners.pointerdown(evt);
                var moved = { pointerId: evt.pointerId, offsetX: evt.offsetX, offsetY: evt.offsetY + deltaY, button: 0, preventDefault() {} };
                test.listeners.pointermove(moved);
                test.listeners.pointerup(moved);
            })();
        ");
    }

    internal void Zoom(int deltaY)
    {
        this.engine.SetValue("deltaY", deltaY);
        this.Execute("test.zoom(deltaY);");
    }

    internal void Import(string content)
    {
        this.engine.SetValue("content", content);
        this.Execute("test.importScene(content);");
    }

    internal void DeliverFrame(bool stale)
    {
        this.engine.SetValue("stale", stale);
        this.Execute("test.deliverFrame(stale);");
    }

    internal void DeliverRevision(long revision)
    {
        this.engine.SetValue("revision", revision);
        this.Execute("test.deliverRevision(revision);");
    }

    internal void DeliverLatestFrame()
    {
        this.Execute("test.deliverRevision(test.packet.revision);");
    }
}
