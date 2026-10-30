using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using AsynCUDA13.Runtime;
using AsynCUDA13.Shared;
using AsynCUDA13.Shared.Interfaces;
using AsynCUDA13.Shared.Utils;

namespace AsynCUDA13.Api.Services;

internal static class CudaRuntimeSelector
{
    private static readonly string Cuda12AssemblyDirectory = Path.Combine(AppContext.BaseDirectory, "Cuda12Runtime");
    private static readonly List<Cuda12LoadContext> ActiveCuda12LoadContexts = [];

    internal static IRuntimeService Create(IRollingFileMemoryLogger logger)
    {
        IReadOnlyList<CudaToolkit> toolkits = DiscoverToolkits();
        if (toolkits.Count == 0)
        {
            throw new InvalidOperationException("No installed CUDA 12 or CUDA 13 toolkit with NVRTC and cuFFT was found.");
        }

        List<Exception> failures = [];
        foreach (CudaToolkit toolkit in toolkits)
        {
            AddNativeDirectoryToPath(toolkit.NativeDirectory);
            RuntimeCandidate? candidate = null;
            try
            {
                candidate = toolkit.MajorVersion == 13
                    ? CreateCuda13Candidate(logger)
                    : CreateCuda12Candidate(logger);

                IReadOnlyDictionary<int, Dictionary<string, string>> devices = candidate.Service.TotalAvailableDeviceProperties;
                if (devices.Count == 0)
                {
                    throw new InvalidOperationException($"CUDA {toolkit.MajorVersion}.{toolkit.MinorVersion} found no CUDA devices.");
                }

                bool compatible = true;
                foreach ((int deviceId, Dictionary<string, string> properties) in devices)
                {
                    if (!Version.TryParse(properties.GetValueOrDefault("ComputeCapability"), out Version? capability) ||
                        !SupportsArchitecture(toolkit.MajorVersion, capability))
                    {
                        logger.Log($"CUDA {toolkit.MajorVersion} does not support device {deviceId} compute capability '{properties.GetValueOrDefault("ComputeCapability")}'.");
                        compatible = false;
                        break;
                    }

                    if (!candidate.Probe(deviceId, out string reason))
                    {
                        logger.Log($"CUDA {toolkit.MajorVersion}.{toolkit.MinorVersion} compatibility probe failed on device {deviceId}: {reason}");
                        compatible = false;
                        break;
                    }
                }

                if (compatible)
                {
                    logger.Log($"Selected CUDA {toolkit.MajorVersion}.{toolkit.MinorVersion} runtime from '{toolkit.RootDirectory}'.");
                    return candidate.TransferService();
                }
            }
            catch (Exception exception)
            {
                failures.Add(exception);
                logger.Log($"CUDA {toolkit.MajorVersion}.{toolkit.MinorVersion} runtime could not be selected; trying the next installed version.", exception);
            }
            finally
            {
                candidate?.Dispose();
            }
        }

        throw new InvalidOperationException(
            "None of the installed CUDA toolkits can compile and load kernels for every available CUDA device.",
            failures.LastOrDefault());
    }

    private static RuntimeCandidate CreateCuda13Candidate(IRollingFileMemoryLogger logger)
    {
        CudaService service = new(logger);
        return new RuntimeCandidate(
            service,
            (int deviceId, out string reason) => CudaRuntimeCompatibility.IsCompatible(deviceId, out reason));
    }

    private static RuntimeCandidate CreateCuda12Candidate(IRollingFileMemoryLogger logger)
    {
        string assemblyPath = Path.Combine(Cuda12AssemblyDirectory, "AsynCUDA12.Runtime.dll");
        if (!File.Exists(assemblyPath))
        {
            throw new FileNotFoundException("The CUDA 12 runtime plugin was not copied to the application output.", assemblyPath);
        }

        Cuda12LoadContext loadContext = new(assemblyPath);
        try
        {
            Assembly runtimeAssembly = loadContext.LoadFromAssemblyPath(assemblyPath);
            Type serviceType = runtimeAssembly.GetType("AsynCUDA13.Runtime.CudaService", throwOnError: true)!;
            Type compatibilityType = runtimeAssembly.GetType("AsynCUDA13.Runtime.CudaRuntimeCompatibility", throwOnError: true)!;
            object serviceInstance = Activator.CreateInstance(serviceType, logger)
                ?? throw new InvalidOperationException("Could not create the CUDA 12 service.");

            if (serviceInstance is not ICudaRuntimeService service)
            {
                throw new InvalidOperationException("The CUDA 12 service does not implement the shared CUDA runtime contract.");
            }

            MethodInfo probe = compatibilityType.GetMethod("IsCompatible", BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException(compatibilityType.FullName, "IsCompatible");

            return new RuntimeCandidate(service, (int deviceId, out string reason) =>
            {
                object?[] parameters = [deviceId, null];
                bool result = (bool)(probe.Invoke(null, parameters)
                    ?? throw new InvalidOperationException("The CUDA 12 compatibility probe returned no result."));
                reason = parameters[1] as string ?? string.Empty;
                return result;
            }, loadContext);
        }
        catch
        {
            loadContext.Unload();
            throw;
        }
    }

    private static IReadOnlyList<CudaToolkit> DiscoverToolkits()
    {
        HashSet<string> roots = new(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name && name.StartsWith("CUDA_PATH", StringComparison.OrdinalIgnoreCase) && entry.Value is string value)
            {
                AddToolkitRootAncestors(value, roots);
            }
        }

        foreach (string cudaDirectory in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA GPU Computing Toolkit", "CUDA"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NVIDIA GPU Computing Toolkit", "CUDA")
        })
        {
            if (Directory.Exists(cudaDirectory))
            {
                foreach (string directory in Directory.EnumerateDirectories(cudaDirectory, "v*", SearchOption.TopDirectoryOnly))
                {
                    AddToolkitRootAncestors(directory, roots);
                }
            }
        }

        foreach (string pathEntry in CudaAvailabilityTester.GetCudaRuntimeDirectories())
        {
            AddToolkitRootAncestors(pathEntry, roots);
        }

        return roots
            .Select(TryCreateToolkit)
            .Where(toolkit => toolkit is not null)
            .Cast<CudaToolkit>()
            .Where(toolkit => toolkit.MajorVersion is 12 or 13)
            .OrderByDescending(toolkit => toolkit.MajorVersion)
            .ThenByDescending(toolkit => toolkit.MinorVersion)
            .ToArray();
    }

    private static void AddToolkitRootAncestors(string path, ISet<string> roots)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        DirectoryInfo? current = new(Path.GetFullPath(path));
        for (int depth = 0; depth < 6 && current is not null; depth++, current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "include", "cuda.h")))
            {
                roots.Add(current.FullName);
                return;
            }
        }
    }

    private static CudaToolkit? TryCreateToolkit(string root)
    {
        string folderName = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!folderName.StartsWith('v') || !Version.TryParse(folderName[1..], out Version? version))
        {
            return null;
        }

        string expectedNvrtc = $"nvrtc64_{version.Major}0_0.dll";
        string[] nativeDirectories =
        [
            Path.Combine(root, "bin"),
            Path.Combine(root, "bin", "x64")
        ];
        string? nativeDirectory = nativeDirectories.FirstOrDefault(directory =>
            File.Exists(Path.Combine(directory, expectedNvrtc)) &&
            File.Exists(Path.Combine(directory, $"cudart64_{version.Major}.dll")) &&
            Directory.EnumerateFiles(directory, "cufft64_*.dll", SearchOption.TopDirectoryOnly).Any());
        return nativeDirectory is null
            ? null
            : new CudaToolkit(version.Major, version.Minor, root, nativeDirectory);
    }

    private static bool SupportsArchitecture(int toolkitMajor, Version capability)
    {
        return toolkitMajor switch
        {
            13 => capability.Major > 7 || capability.Major == 7 && capability.Minor >= 5,
            12 => capability.Major > 5 || capability.Major == 5 && capability.Minor >= 0,
            _ => false
        };
    }

    private static void AddNativeDirectoryToPath(string nativeDirectory)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        bool alreadyPresent = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(entry => string.Equals(Path.GetFullPath(entry), nativeDirectory, StringComparison.OrdinalIgnoreCase));
        if (!alreadyPresent)
        {
            Environment.SetEnvironmentVariable("PATH", nativeDirectory + Path.PathSeparator + path);
        }
    }

    private sealed record CudaToolkit(int MajorVersion, int MinorVersion, string RootDirectory, string NativeDirectory);

    private sealed class RuntimeCandidate(
        ICudaRuntimeService service,
        CompatibilityProbe probe,
        Cuda12LoadContext? loadContext = null) : IDisposable
    {
        private bool transferred;

        public ICudaRuntimeService Service { get; } = service;

        public bool Probe(int deviceId, out string reason) => probe(deviceId, out reason);

        public IRuntimeService TransferService()
        {
            this.transferred = true;
            if (loadContext is not null)
            {
                ActiveCuda12LoadContexts.Add(loadContext);
            }
            return this.Service;
        }

        public void Dispose()
        {
            if (this.transferred)
            {
                return;
            }

            try
            {
                this.Service.Dispose();
            }
            finally
            {
                loadContext?.Unload();
            }
        }
    }

    private delegate bool CompatibilityProbe(int deviceId, out string reason);

    private sealed class Cuda12LoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver resolver;

        public Cuda12LoadContext(string mainAssemblyPath)
            : base(isCollectible: true)
        {
            this.resolver = new AssemblyDependencyResolver(mainAssemblyPath);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == typeof(IRuntimeService).Assembly.GetName().Name)
            {
                return typeof(IRuntimeService).Assembly;
            }

            string? assemblyPath = this.resolver.ResolveAssemblyToPath(assemblyName);
            return assemblyPath is null ? null : this.LoadFromAssemblyPath(assemblyPath);
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            string? libraryPath = this.resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return libraryPath is null ? IntPtr.Zero : this.LoadUnmanagedDllFromPath(libraryPath);
        }
    }
}
