using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Collections;

namespace AsynCUDA13.Shared.Utils
{
    /// <summary>
    /// Checks the configured Windows environment paths for a CUDA runtime.
    /// </summary>
    public static class CudaAvailabilityTester
    {
        public static Boolean IsCudaAvailable() => GetCudaRuntimeDirectories().Any();

        public static IReadOnlyList<string> GetCudaRuntimeDirectories()
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
            {
                string? pathValue;
                try
                {
                    pathValue = Environment.GetEnvironmentVariable("Path", target);
                }
                catch (System.Security.SecurityException)
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(pathValue))
                {
                    continue;
                }

                foreach (var entry in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!entry.Contains("CUDA", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(entry))
                    {
                        continue;
                    }

                    try
                    {
                        if (Directory.EnumerateFiles(entry, "cudart64_*.dll", SearchOption.AllDirectories).Any())
                        {
                            result.Add(Path.GetFullPath(entry));
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }

            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is string name &&
                    name.StartsWith("CUDA_PATH", StringComparison.OrdinalIgnoreCase) &&
                    entry.Value is string root)
                {
                    AddRuntimeDirectories(root, result);
                }
            }

            foreach (string installRoot in new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA GPU Computing Toolkit", "CUDA"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NVIDIA GPU Computing Toolkit", "CUDA")
            })
            {
                if (Directory.Exists(installRoot))
                {
                    foreach (string toolkitRoot in Directory.EnumerateDirectories(installRoot, "v*", SearchOption.TopDirectoryOnly))
                    {
                        AddRuntimeDirectories(toolkitRoot, result);
                    }
                }
            }

            return result.ToArray();
        }

        private static void AddRuntimeDirectories(string toolkitRoot, ISet<string> result)
        {
            foreach (string runtimeDirectory in new[]
            {
                Path.Combine(toolkitRoot, "bin"),
                Path.Combine(toolkitRoot, "bin", "x64")
            })
            {
                if (!Directory.Exists(runtimeDirectory))
                {
                    continue;
                }

                try
                {
                    if (Directory.EnumerateFiles(runtimeDirectory, "cudart64_*.dll", SearchOption.TopDirectoryOnly).Any())
                    {
                        result.Add(Path.GetFullPath(runtimeDirectory));
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

    }
}
