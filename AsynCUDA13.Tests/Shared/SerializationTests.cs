using AsynCUDA13.Shared.Api.Payloads;
using AsynCUDA13.Shared.Api.Requests;
using AsynCUDA13.Shared.RuntimeDtos;
using AsynCUDA13.Shared.Serialization;
using Newtonsoft.Json;
using Shouldly;

namespace AsynCUDA13.Tests.Shared;

[TestClass]
public sealed class SerializationTests : TestBase
{
    [TestMethod]
    [DataRow("byte")]
    [DataRow("int")]
    [DataRow("long")]
    [DataRow("float")]
    [DataRow("double")]
    public async Task OneDimensionalRoundTrip_PreservesUnmanagedValues(string type)
    {
        // Arrange, Act & Assert
        switch (type)
        {
            case "byte":
                await AssertRoundTripAsync<byte>([1, 2, 255]);
                break;
            case "int":
                await AssertRoundTripAsync<int>([-1, 0, 42, int.MaxValue]);
                break;
            case "long":
                await AssertRoundTripAsync<long>([-1, 0, long.MaxValue]);
                break;
            case "float":
                await AssertRoundTripAsync<float>([-1.5f, 0f, 42.25f]);
                break;
            case "double":
                await AssertRoundTripAsync<double>([-1.5, 0, Math.PI]);
                break;
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task TwoDimensionalRoundTrip_PreservesChunksAndAsyncFlag(bool asyncCall)
    {
        // Arrange
        int[][] source = [[1, 2, 3], [], [4, 5]];

        // Act
        var payload = await DataSerializer.SerializeAsync(source, asyncCall) as SimdPayload2D;
        var parsed = await DataParser.ParseAsync<int>(payload!);

        // Assert
        payload.ShouldNotBeNull();
        payload.AsyncCall.ShouldBe(asyncCall);
        payload.DataChunks.Count().ShouldBe(source.Length);
        parsed.ShouldNotBeNull();
        parsed.Length.ShouldBe(source.Length);
        parsed.Zip(source).ShouldAllBe(pair => pair.First.SequenceEqual(pair.Second));
    }

    [TestMethod]
    public async Task NonGenericOneDimensionalParser_SupportsValueTypes()
    {
        // Arrange
        int[] source = [1, 2, 3];
        var payload = (SimdPayload1D) (await DataSerializer.SerializeAsync(source))!;

        // Act
        var parsed = await DataParser.ParseAsync(payload, typeof(int).AssemblyQualifiedName!, this.Logger);

        // Assert
        parsed.ShouldNotBeNull();
        parsed.ShouldBe(source.Cast<object>());
    }

    [TestMethod]
    public async Task NonGenericTwoDimensionalParser_SupportsValueTypes()
    {
        // Arrange
        int[][] source = [[1, 2], [3, 4]];
        var payload = (SimdPayload2D) (await DataSerializer.SerializeAsync(source))!;

        // Act
        var parsed = await DataParser.ParseAsync(payload, typeof(int).AssemblyQualifiedName!, this.Logger);

        // Assert
        parsed.ShouldNotBeNull();
        parsed.Length.ShouldBe(2);
        parsed[0].ShouldBe(source[0].Cast<object>());
        parsed[1].ShouldBe(source[1].Cast<object>());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NewtonsoftSimdPayloadConverter_RoundTripsPayloadKinds(bool isTwoDimensional)
    {
        // Arrange
        ISimdPayload payload = isTwoDimensional
            ? new SimdPayload2D { ElementType = "float", AsyncCall = false, DataChunks = ["AQID", "BAUG"] }
            : new SimdPayload1D { ElementType = "float", AsyncCall = true, Data = "AQIDBAUG" };
        var request = new RuntimePushRequest { Payload = payload };

        // Act
        string json = JsonConvert.SerializeObject(request);
        var roundTrip = JsonConvert.DeserializeObject<RuntimePushRequest>(json);

        // Assert
        roundTrip.ShouldNotBeNull();
        if (isTwoDimensional)
        {
            var result = roundTrip.Payload.ShouldBeOfType<SimdPayload2D>();
            result.AsyncCall.ShouldBeFalse();
            result.DataChunks.ShouldBe(["AQID", "BAUG"]);
        }
        else
        {
            var result = roundTrip.Payload.ShouldBeOfType<SimdPayload1D>();
            result.AsyncCall.ShouldBeTrue();
            result.Data.ShouldBe("AQIDBAUG");
        }
    }

    [TestMethod]
    [DataRow(54, 24, 6)]
    [DataRow(17, 13, 1)]
    [DataRow(0, 5, 5)]
    [DataRow(5, 0, 5)]
    public void GreatCommonDivisor_ReturnsExpectedValue(int left, int right, int expected)
    {
        // Arrange & Act
        var result = DataSerializer.GreatCommonDivisor(left, right);

        // Assert
        result.ShouldBe(expected);
    }

    [TestMethod]
    [DataRow("extern \"C\" __global__ void Add(float* x) { }", "Add")]
    [DataRow("__kernel void fft(__global float* x) { }", "fft")]
    [DataRow("not a kernel", null)]
    public void ExtractKernelName_ReturnsExpectedName(string code, string? expected)
    {
        // Arrange & Act
        var name = DataParser.ExtractKernelName(code);

        // Assert
        name.ShouldBe(expected);
    }

    [TestMethod]
    [DataRow(true, "1", "2")]
    [DataRow(false, "1", 2)]
    public void AreAllArgumentsString_RecognizesHomogeneousArguments(bool expected, object first, object second)
    {
        // Arrange
        object[] arguments = [first, second];

        // Act
        var result = DataParser.AreAllArgumentsString(arguments);

        // Assert
        result.ShouldBe(expected);
    }

    [TestMethod]
    public void ParseArgumentValues_ConvertsDeclaredScalarTypes()
    {
        // Arrange
        string[] values = ["42", "1.5", "true", "text"];
        Type[] types = [typeof(int), typeof(float), typeof(bool), typeof(string)];

        // Act
        var parsed = DataParser.ParseArgumentValues(values, types);

        // Assert
        parsed.ShouldBe(new object[] { 42, 1.5f, true, "text" });
    }

    [TestMethod]
    [DataRow("Int32", "Single")]
    [DataRow("System.Int32", "System.Single")]
    [DataRow("int32", "single")]
    [DataRow("System.Int32, System.Private.CoreLib", "System.Single, System.Private.CoreLib")]
    public void ParseArgumentValues_ConvertsMixedCadArgumentsFromKernelInfo(string integerType, string floatType)
    {
        // Arrange
        var kernelInfo = new RuntimeKernelInfo
        {
            ArgumentNames = ["sceneData", "primitiveCount", "outputPixels", "width", "height", "eyeX", "focalLength"],
            ArgumentTypes = ["IntPtr", integerType, "IntPtr", integerType, integerType, floatType, floatType]
        };
        string[] values = ["123", "1", "456", "640", "480", "-1.25", "1.5e2"];
        object[] expected = [new IntPtr(123), 1, new IntPtr(456), 640, 480, -1.25f, 150f];

        // Act
        object[] parsedStrings = DataParser.ParseArgumentValues(values, kernelInfo);
        object[] parsedObjects = DataParser.ParseArgumentValues(values.Cast<object>(), kernelInfo);
        Type[] types = DataParser.ParseArgumentTypes([integerType, floatType]);

        // Assert
        parsedStrings.ShouldBe(expected);
        parsedObjects.ShouldBe(expected);
        types.ShouldBe([typeof(int), typeof(float)]);
    }

    [TestMethod]
    [DataRow("not-an-integer", "Int32")]
    [DataRow("not-a-float", "Single")]
    [DataRow("123", "UnknownType")]
    public void ParseArgumentValues_WithInvalidScalar_PreservesValueForValidation(string value, string type)
    {
        // Arrange
        var kernelInfo = new RuntimeKernelInfo { ArgumentNames = ["value"], ArgumentTypes = [type] };

        // Act
        object[] result = DataParser.ParseArgumentValues([value], kernelInfo);

        // Assert
        result.ShouldHaveSingleItem().ShouldBe(value);
    }

    [TestMethod]
    [DataRow("de-DE")]
    [DataRow("en-US")]
    public void ParseArgumentValues_UsesInvariantCultureForObjectArguments(string culture)
    {
        // Arrange
        var originalCulture = System.Globalization.CultureInfo.CurrentCulture;
        var kernelInfo = new RuntimeKernelInfo { ArgumentNames = ["value"], ArgumentTypes = ["Single"] };
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);

            // Act
            object[] result = DataParser.ParseArgumentValues(new object[] { "1.25" }, kernelInfo);

            // Assert
            result.ShouldHaveSingleItem().ShouldBe(1.25f);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [TestMethod]
    [DataRow("356000", 356000L)]
    [DataRow("0", 0L)]
    [DataRow("not-a-pointer", 0L)]
    public void ParseArgumentValues_ConvertsIntPtrArguments(string value, long expected)
    {
        // Arrange
        RuntimeKernelInfo kernelInfo = new()
        {
            ArgumentNames = ["sceneData"],
            ArgumentTypes = ["IntPtr"]
        };
        IntPtr expectedPointer = new(expected);

        // Act
        object[] parsedFromKernelInfo = DataParser.ParseArgumentValues([value], kernelInfo);
        object[] parsedFromTypes = DataParser.ParseArgumentValues([value], [typeof(IntPtr)]);

        // Assert
        parsedFromKernelInfo.ShouldHaveSingleItem().ShouldBe(expectedPointer);
        parsedFromTypes.ShouldHaveSingleItem().ShouldBe(expectedPointer);
        kernelInfo.PointerArgumentTypes.ContainsKey(0).ShouldBeTrue();
        kernelInfo.PointerArgumentTypes[0].ShouldBe("IntPtr");
        kernelInfo.IsPointerArgument(0).ShouldBe("IntPtr");
    }

    private static async Task AssertRoundTripAsync<T>(T[] source) where T : unmanaged
    {
        var payload = await DataSerializer.SerializeAsync(source) as SimdPayload1D;
        var parsed = await DataParser.ParseAsync<T>(payload!);

        payload.ShouldNotBeNull();
        payload.ElementType.ShouldBe(typeof(T).Name);
        parsed.ShouldBe(source);
    }
}
