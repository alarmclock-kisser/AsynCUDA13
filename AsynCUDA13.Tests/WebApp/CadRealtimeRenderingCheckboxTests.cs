using System.Globalization;
using System.Net;
using AsynCUDA13.WebApp.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AsynCUDA13.Tests.WebApp;

[TestClass]
public sealed class CadRealtimeRenderingCheckboxTests
{
    [TestMethod]
    [DataRow("de", false, "Echtzeit-Rendering bei Bewegung", "Am Ende der Bewegung")]
    [DataRow("de", true, "Echtzeit-Rendering bei Bewegung", "Echtzeit")]
    [DataRow("en", false, "Realtime rendering while moving", "On movement end")]
    [DataRow("en", true, "Realtime rendering while moving", "Realtime")]
    public async Task Render_UsesLanguageServiceAndReflectsRenderMode(
        string language, bool enabled, string label, string modeText)
    {
        // Arrange
        await using var context = new CadViewModelTestContext();
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            context.Language.SetLanguage(language);
            context.ViewModel.OnRealtimeRenderingChanged(enabled);
            await using var renderer = new HtmlRenderer(context.Services, context.Services.GetRequiredService<ILoggerFactory>());

            // Act
            string html = await renderer.Dispatcher.InvokeAsync(async () =>
                (await renderer.RenderComponentAsync<Cad>(ParameterView.Empty)).ToHtmlString());

            // Assert
            string decoded = WebUtility.HtmlDecode(html);
            decoded.ShouldContain(label);
            decoded.ShouldContain(modeText);
            decoded.ShouldContain("for=\"cad-realtime-rendering\"");
            decoded.ShouldContain("aria-describedby=\"cad-realtime-rendering-hint\"");
            string input = decoded.Split("<input").Single(part => part.StartsWith(" id=\"cad-realtime-rendering\""));
            input[..input.IndexOf('>')].Contains("checked", StringComparison.Ordinal).ShouldBe(enabled);
            decoded.ShouldNotContain("CadRealtimeRenderingHint");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }
}
