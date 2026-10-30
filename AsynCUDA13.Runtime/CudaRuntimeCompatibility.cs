using ManagedCuda;
using ManagedCuda.NVRTC;

namespace AsynCUDA13.Runtime;

public static class CudaRuntimeCompatibility
{
    public static bool IsCompatible(int deviceId, out string reason)
    {
        try
        {
            using var context = new CudaContext(deviceId);
            context.SetCurrent();
            Version capability = context.GetDeviceInfo().ComputeCapability;
            using var compiler = new CudaRuntimeCompiler(
                "extern \"C\" __global__ void cuda_runtime_compatibility_probe(int* value) { if (threadIdx.x == 0) value[0] = 0; }",
                "cuda_runtime_compatibility_probe");
            compiler.Compile([$"--gpu-architecture=compute_{capability.Major}{capability.Minor}"]);
            var kernel = context.LoadKernelPTX(compiler.GetPTX(), "cuda_runtime_compatibility_probe");
            context.UnloadKernel(kernel);
            reason = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            reason = exception.Message;
            return false;
        }
    }
}
