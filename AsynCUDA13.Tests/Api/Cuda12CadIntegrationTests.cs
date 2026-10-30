using System.Globalization;
using System.Net;
using AsynCUDA13.Api.Services.DtoBuilders;
using AsynCUDA13.Shared.Api.Requests;
using AsynCUDA13.Shared.Api.Responses;
using AsynCUDA13.Shared.Interfaces;
using AsynCUDA13.Shared.Utils;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace AsynCUDA13.Tests.Api;

[TestClass]
[DoNotParallelize]
public sealed class Cuda12CadIntegrationTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ExecuteCadScene_WithCuda12_RendersAllPixels(bool asyncCall)
    {
        // Arrange
        if (!CudaAvailabilityTester.IsCudaAvailable())
        {
            Assert.Inconclusive("No CUDA toolkit is available.");
        }

        await using var factory = new ApiTestFactory("CUDA");
        using var client = factory.CreateApiClient();
        var runtime = factory.Services.GetRequiredService<IRuntimeService>();
        if (runtime.GetType().Assembly.GetName().Name != "AsynCUDA12.Runtime")
        {
            Assert.Inconclusive("CUDA 12 was not selected on this machine.");
        }

        runtime.Initialize(0).ShouldBeTrue();
        string source = runtime.Compiler.GetKernelCode("cad_render_scene").ShouldNotBeNull();
        runtime.Compiler.CompileKernel(source).ShouldNotBeNull();
        var info = RuntimeInfosBuilder.BuildRuntimeKernelInfo(runtime, "cad_render_scene").ShouldNotBeNull();
        const int width = 17;
        const int height = 11;
        var scene = runtime.Register.PushData(new float[] { 1f, 0f, 2f, 0f, 2f, 2f, 2f, 0f, 0f, 0f }).ShouldNotBeNull();
        var image = runtime.Register.PushData(new float[width * height]).ShouldNotBeNull();
        float[] camera = [0f, 2f, 5f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, -1f, 25f];
        var request = new RuntimeExecuteRequest
        {
            KernelInfo = info,
            ArgumentValues = [scene.IndexPointer.ToString(), "1", image.IndexPointer.ToString(), width.ToString(CultureInfo.InvariantCulture), height.ToString(CultureInfo.InvariantCulture), .. camera.Select(value => value.ToString(CultureInfo.InvariantCulture))],
            AsyncCall = asyncCall
        };

        try
        {
            // Act
            using var response = await client.PostAsync("/execute-generic", ApiTestFactory.AsJson(request));

            // Assert
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            var execution = (await ApiTestFactory.ReadAsync<RuntimeExecuteResponse>(response)).ShouldNotBeNull();
            execution.Success.ShouldBeTrue();
            execution.KernelInfo.ShouldNotBeNull().FunctionName.ShouldBe("cad_render_scene");
            runtime.SetCurrent();
            float[] pixels = runtime.Register.PullData<float>(image.IndexPointer, keep: true).ShouldNotBeNull();
            pixels.Length.ShouldBe(width * height);
            pixels.ShouldAllBe(pixel => BitConverter.SingleToInt32Bits(pixel) != 0);

            request.ArgumentValues[1] = "0";
            using var backgroundResponse = await client.PostAsync("/execute-generic", ApiTestFactory.AsJson(request));
            backgroundResponse.StatusCode.ShouldBe(HttpStatusCode.OK, await backgroundResponse.Content.ReadAsStringAsync());
            (await ApiTestFactory.ReadAsync<RuntimeExecuteResponse>(backgroundResponse)).ShouldNotBeNull().Success.ShouldBeTrue();
            runtime.SetCurrent();
            float[] background = runtime.Register.PullData<float>(image.IndexPointer, keep: true).ShouldNotBeNull();
            int center = (height / 2) * width + width / 2;
            BitConverter.SingleToInt32Bits(pixels[center]).ShouldNotBe(BitConverter.SingleToInt32Bits(background[center]));

            request.ArgumentValues[1] = "not-an-integer";
            using var invalidResponse = await client.PostAsync("/execute-generic", ApiTestFactory.AsJson(request));
            invalidResponse.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
            (await ApiTestFactory.ReadAsync<ProblemDetails>(invalidResponse)).ShouldNotBeNull().Detail.ShouldNotBeNull().ShouldContain("cad_render_scene");
            var logger = factory.Services.GetRequiredService<IRollingFileMemoryLogger>();
            logger.GetLogLines(returnFilteredLog: null).ShouldContain(line => line.Contains("<1> String != Int32", StringComparison.Ordinal));
        }
        finally
        {
            runtime.SetCurrent();
            runtime.FreeMemory(scene.IndexPointer);
            runtime.FreeMemory(image.IndexPointer);
        }
    }
}